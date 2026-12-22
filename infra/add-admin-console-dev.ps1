# DEPRECATED (issue #280): use infra/deploy.ps1 (see README_AZURE_DEV.md). Kept for reference until a release has gone through it.
[CmdletBinding()]
param(
    # The image tag to run, e.g. sha-ab0aa08 (the merge commit on main). Dev apps are pinned to sha tags.
    [Parameter(Mandatory = $true)]
    [string]$ImageTag,
    [string]$ResourceGroupName = 'rg-samsync-orbit-dev-eu',
    [string]$EnvironmentName = 'dev',
    [string]$AllowedClientIp = $env:ALLOWED_CLIENT_IP
)

# Adds the Admin console (ca-admin-dev) to the EXISTING dev environment without a full Bicep redeploy.
# It reuses the database connection, sign-in key and internal key that the running apps already have,
# so nothing secret is typed or printed. If the automation app has no CONNECTOR_ENCRYPTION_KEY yet,
# it makes one, gives it to both apps and copies it to your clipboard so you can keep it in your password manager.
#
# The Admin console only accepts traffic from $env:ALLOWED_CLIENT_IP (the VPN range).
# It's created with internal-only ingress first and opened to that range after, so it's never open to the internet.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'secret-args.ps1')

if ([string]::IsNullOrWhiteSpace($AllowedClientIp)) {
    throw 'Set $env:ALLOWED_CLIENT_IP (the VPN CIDR) or pass -AllowedClientIp. The Admin console must not be open to the internet.'
}
if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw 'Azure CLI (az) is not installed. Run: winget install Microsoft.AzureCLI'
}

$autoApp  = "ca-auto-engine-$EnvironmentName"
$apiApp   = "ca-samsync-api-$EnvironmentName"
$adminApp = "ca-admin-$EnvironmentName"
$image    = "ghcr.io/owxn-r6/samsync-admin:$ImageTag"

function Get-AppSecret([string]$App, [string]$Name) {
    $names = az containerapp secret list -n $App -g $ResourceGroupName --query '[].name' -o tsv
    if ($LASTEXITCODE -ne 0) { throw "Couldn't list the secrets of $App." }
    if (@($names) -notcontains $Name) { return $null }
    $value = az containerapp secret show -n $App -g $ResourceGroupName --secret-name $Name --query value -o tsv
    if ($LASTEXITCODE -ne 0) { throw "Couldn't read secret '$Name' from $App." }
    return $value
}

Write-Host "Checking $ResourceGroupName..." -ForegroundColor Cyan
$existing = az containerapp list -g $ResourceGroupName --query "[?name=='$adminApp'].name" -o tsv
if ($existing) { throw "$adminApp already exists. To change its image use: az containerapp update -g $ResourceGroupName -n $adminApp --image $image" }

$envId = az containerapp show -n $autoApp -g $ResourceGroupName --query properties.environmentId -o tsv
if ($LASTEXITCODE -ne 0 -or -not $envId) { throw "Couldn't find $autoApp in $ResourceGroupName." }
$domain = az containerapp env show --ids $envId --query properties.defaultDomain -o tsv

$pgConn      = Get-AppSecret $autoApp 'pg-conn'
$internalKey = Get-AppSecret $autoApp 'internal-service-key'
$signingKey  = Get-AppSecret $apiApp 'auth-signing-key'
$encKey      = Get-AppSecret $autoApp 'connector-encryption-key'
if (-not $pgConn)     { throw "$autoApp has no pg-conn secret." }
if (-not $signingKey) { throw "$apiApp has no auth-signing-key secret, so Admin console sign-in wouldn't work." }

if (-not $encKey) {
    Write-Host "$autoApp has no CONNECTOR_ENCRYPTION_KEY yet. Making one..." -ForegroundColor Yellow
    # Works in Windows PowerShell 5.1 as well as PowerShell 7 (RandomNumberGenerator.Fill is 7-only)
    $bytes = New-Object byte[] 32
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    $encKey = [Convert]::ToBase64String($bytes)
    try { az containerapp secret set -n $autoApp -g $ResourceGroupName --secrets "connector-encryption-key=$(New-SecretArg $encKey)" --output none }
    finally { Remove-SecretArgFiles }
    if ($LASTEXITCODE -ne 0) { throw "Couldn't save the key on $autoApp." }
    az containerapp update -n $autoApp -g $ResourceGroupName --set-env-vars 'CONNECTOR_ENCRYPTION_KEY=secretref:connector-encryption-key' --output none
    if ($LASTEXITCODE -ne 0) { throw "Couldn't give $autoApp the key." }
    Set-Clipboard -Value $encKey
    Write-Host 'The new key is on your clipboard. Save it in your password manager now as CONNECTOR_ENCRYPTION_KEY.' -ForegroundColor Yellow
    Write-Host 'Set $env:CONNECTOR_ENCRYPTION_KEY to it before any future deploy-dev.ps1, or saved connector secrets stop working.' -ForegroundColor Yellow
    Read-Host 'Press Enter once it is saved'
    Set-Clipboard -Value ' '
}

$secrets = @("pg-conn=$(New-SecretArg $pgConn)", "auth-signing-key=$(New-SecretArg $signingKey)", "connector-encryption-key=$(New-SecretArg $encKey)")
$envVars = @(
    'ASPNETCORE_URLS=http://+:8080',
    'ASPNETCORE_ENVIRONMENT=Development',
    'ConnectionStrings__Default=secretref:pg-conn',
    'AUTH_SIGNING_KEY=secretref:auth-signing-key',
    'CONNECTOR_ENCRYPTION_KEY=secretref:connector-encryption-key',
    "AUTO_ENGINE_URL=https://$autoApp.internal.$domain",
    "SAMSYNC_SITE_URL=https://ca-samsync-site-$EnvironmentName.$domain"
)
if ($internalKey) {
    $secrets += "internal-service-key=$(New-SecretArg $internalKey)"
    $envVars += 'INTERNAL_SERVICE_KEY=secretref:internal-service-key'
}

# The GHCR images are private: reuse the registry sign-in the automation app already pulls with
$registryArgs = @()
$registry = az containerapp registry list -n $autoApp -g $ResourceGroupName --query "[?server=='ghcr.io'] | [0]" -o json | ConvertFrom-Json
if ($registry -and $registry.username -and $registry.passwordSecretRef) {
    $registryPassword = Get-AppSecret $autoApp $registry.passwordSecretRef
    if ($registryPassword) {
        $registryArgs = @('--registry-server', 'ghcr.io', '--registry-username', $registry.username, '--registry-password', (New-SecretArg $registryPassword))
    }
}
if (-not $registryArgs) { Write-Warning "$autoApp has no ghcr.io registry sign-in. That's fine only if the images are public." }

Write-Host "Creating $adminApp from $image (internal only for now)..." -ForegroundColor Cyan
try {
    az containerapp create -n $adminApp -g $ResourceGroupName --environment $envId `
        --image $image --target-port 8080 --ingress internal `
        --cpu 0.25 --memory 0.5Gi --min-replicas 0 --max-replicas 1 `
        @registryArgs --secrets @secrets --env-vars @envVars --output none
} finally { Remove-SecretArgFiles }
if ($LASTEXITCODE -ne 0) { throw "Couldn't create $adminApp." }

Write-Host "Allowing only $AllowedClientIp..." -ForegroundColor Cyan
az containerapp ingress access-restriction set -n $adminApp -g $ResourceGroupName `
    --rule-name AllowAdminVpn --ip-address $AllowedClientIp --action Allow --description 'Admin Console VPN / IP allowlist' --output none
if ($LASTEXITCODE -ne 0) { throw "Couldn't add the IP restriction. $adminApp is still internal only." }

az containerapp ingress update -n $adminApp -g $ResourceGroupName --type external --output none
if ($LASTEXITCODE -ne 0) { throw "Couldn't open $adminApp to the VPN range. It is still internal only." }

Write-Host ''
Write-Host "Admin console: https://$adminApp.$domain" -ForegroundColor Green
Write-Host 'Sign in with your SAMSync Admin account, then go to Connections.'

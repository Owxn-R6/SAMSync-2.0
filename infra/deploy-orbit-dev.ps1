[CmdletBinding()]
param(
    [string]$ResourceGroup = 'rg-samsync-orbit-dev',
    [string]$AcaEnv = 'cae-samsyncorbit-dev',
    [string]$ApiAppName = 'ca-orbit-api-dev',
    [string]$SiteAppName = 'ca-orbit-site-dev',
    [string]$SamSyncApiAppName = 'ca-samsync-api-dev',
    [string]$AllowedClientIp = $env:ALLOWED_CLIENT_IP,
    [string]$Tag = 'latest',
    [string]$GhcrOwner = 'owxn-r6',
    # People, roles and teams for ORBIT are managed here, and its menu links to it
    [string]$AdminAppName = 'ca-admin-dev',
    # SAMSync's site: the switcher on ORBIT's logo and each customer's Open in SAMSync button link to it
    [string]$SamSyncSiteAppName = 'ca-samsync-site-dev'
)

$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'secret-args.ps1')

# The corporate VPN range isn't kept in the repo (issue #18). Set it once, e.g. in your PowerShell profile:
#   $env:ALLOWED_CLIENT_IP = '<vpn-ip>/32'
if ([string]::IsNullOrWhiteSpace($AllowedClientIp)) {
    throw 'Set $env:ALLOWED_CLIENT_IP (the VPN CIDR, e.g. 203.0.113.10/32) or pass -AllowedClientIp. Without it the app would be open to the internet.'
}

function Wait-ContainerAppProvisioned {
    param(
        [string]$ResourceGroupName,
        [string]$ContainerAppName
    )

    for ($i = 0; $i -lt 30; $i++) {
        $provState = az containerapp show -g $ResourceGroupName -n $ContainerAppName --only-show-errors --query "properties.provisioningState" -o tsv 2>$null
        if ($LASTEXITCODE -eq 0 -and $provState -ne 'InProgress') {
            return
        }
        Start-Sleep -Seconds 3
    }
}

function Set-AppSecretsJson {
    param(
        [string]$SubscriptionId,
        [string]$ResourceGroupName,
        [string]$ContainerAppName,
        [array]$SecretsList
    )

    $payload = @{
        properties = @{
            configuration = @{
                secrets = $SecretsList
            }
        }
    } | ConvertTo-Json -Depth 6 -Compress

    $tmpFile = Join-Path $env:TEMP ("orbit_secrets_" + [guid]::NewGuid().ToString('N') + ".json")
    try {
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($tmpFile, $payload, $utf8NoBom)
        $uri = "https://management.azure.com/subscriptions/$SubscriptionId/resourceGroups/$ResourceGroupName/providers/Microsoft.App/containerApps/$ContainerAppName`?api-version=2024-03-01"
        az rest --method PATCH --url $uri --body "@$tmpFile" --only-show-errors | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Failed to PATCH secrets on '$ContainerAppName'." }
        Wait-ContainerAppProvisioned -ResourceGroupName $ResourceGroupName -ContainerAppName $ContainerAppName
    } finally {
        if (Test-Path $tmpFile) {
            Remove-Item -Path $tmpFile -Force -ErrorAction SilentlyContinue
        }
        $payload = $null
    }
}

Write-Host '=== SAMSync 2.0 Dev - ORBIT API & Web Deployment ===' -ForegroundColor Cyan

# Verify Azure CLI login
$accountJson = az account show --only-show-errors --query "{id:id, name:name, user:user.name}" -o json 2>$null
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($accountJson)) {
    throw 'Not logged into Azure CLI. Run "az login" first.'
}
$account = $accountJson | ConvertFrom-Json
$subId = $account.id
Write-Host "Subscription: $($account.name) ($($account.user))" -ForegroundColor Gray

# Resolve ACA default domain
$defaultDomain = az containerapp env show -g $ResourceGroup -n $AcaEnv --only-show-errors --query "properties.defaultDomain" -o tsv
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($defaultDomain)) {
    throw "Could not resolve Container Apps environment '$AcaEnv' default domain."
}

# Read shared environment & secrets in memory from ca-samsync-api-dev
Write-Host "[1/4] Syncing shared config & credentials from '$SamSyncApiAppName'..." -ForegroundColor Yellow
$apiMetaJson = az containerapp show -g $ResourceGroup -n $SamSyncApiAppName --only-show-errors --query "{registries:properties.configuration.registries, env:properties.template.containers[0].env}" -o json
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($apiMetaJson)) {
    throw "Failed to inspect '$SamSyncApiAppName'."
}
$apiMeta = $apiMetaJson | ConvertFrom-Json

$envLookup = @{}
foreach ($e in $apiMeta.env) {
    if ($e.name -and $e.value) { $envLookup[$e.name] = [string]$e.value }
}

$storageUrl = $envLookup['STORAGE_ACCOUNT_URL']
$notifyUrl = if ($envLookup.ContainsKey('NOTIFY_ENGINE_URL')) { $envLookup['NOTIFY_ENGINE_URL'] } else { "https://ca-notify-engine-dev.internal.$defaultDomain" }
$autoUrl = if ($envLookup.ContainsKey('AUTO_ENGINE_URL')) { $envLookup['AUTO_ENGINE_URL'] } else { "https://ca-auto-engine-dev.internal.$defaultDomain" }

$ghcrReg = $apiMeta.registries | Where-Object { $_.server -eq 'ghcr.io' } | Select-Object -First 1
$ghcrUser = if ($ghcrReg) { [string]$ghcrReg.username } else { '' }
$ghcrSecretName = if ($ghcrReg -and $ghcrReg.passwordSecretRef) { [string]$ghcrReg.passwordSecretRef } else { 'ghcrio-owxn-r6' }

$pgConn = az containerapp secret show -g $ResourceGroup -n $SamSyncApiAppName --secret-name 'pg-conn' --only-show-errors --query "value" -o tsv 2>$null
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($pgConn)) {
    throw "Could not read 'pg-conn' secret from '$SamSyncApiAppName'."
}
# Issue #140: the same server's separate demo database (made-up customers only), for the admin console's live/demo switch
$pgDemoConn = $pgConn -replace 'Database=[^;]+', 'Database=samsync_orbit_demo'
$signingKey = az containerapp secret show -g $ResourceGroup -n $SamSyncApiAppName --secret-name 'auth-signing-key' --only-show-errors --query "value" -o tsv 2>$null
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($signingKey)) {
    throw "Could not read 'auth-signing-key' secret from '$SamSyncApiAppName'."
}
$ghcrPat = az containerapp secret show -g $ResourceGroup -n $SamSyncApiAppName --secret-name $ghcrSecretName --only-show-errors --query "value" -o tsv 2>$null
if ($LASTEXITCODE -ne 0) { $ghcrPat = $null }

$miJson = az identity show -g $ResourceGroup -n 'mi-orbit-api-dev' --only-show-errors --query "{id:id, clientId:clientId}" -o json 2>$null
$miInfo = if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($miJson)) { $miJson | ConvertFrom-Json } else { $null }

$orbitApiImage = "ghcr.io/$GhcrOwner/orbit-api:$Tag"
$orbitSiteImage = "ghcr.io/$GhcrOwner/orbit-site:$Tag"
$orbitApiInternalUrl = "https://$ApiAppName.internal.$defaultDomain"
$orbitSiteUrl = "https://$SiteAppName.$defaultDomain"

# What locks the made-up customers' keys. Made once, then kept: a new one would mean connecting every customer again
$lockKey = $null; $others = @()
$oldApp = az containerapp show -g $ResourceGroup -n $ApiAppName --only-show-errors --query "{env:properties.template.containers[0].env, secrets:properties.configuration.secrets[].name}" -o json 2>$null
if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($oldApp)) {
    $old = $oldApp | ConvertFrom-Json
    # Azure replaces the whole list of secrets at once, so any this script doesn't know about are carried over
    foreach ($n in @($old.secrets | Where-Object { $_ -and $_ -notin 'pg-conn', 'pg-demo-conn', 'auth-signing-key', 'orbit-lock-key', $ghcrSecretName })) {
        $v = az containerapp secret show -g $ResourceGroup -n $ApiAppName --secret-name $n --only-show-errors --query "value" -o tsv 2>$null
        if ($LASTEXITCODE -ne 0) { throw "Could not read ORBIT's secret '$n', so nothing has been changed. Try again." }
        $others += @{ name = $n; value = [string]$v }
    }
    if ($old.secrets -contains 'orbit-lock-key') {
        $lockKey = az containerapp secret show -g $ResourceGroup -n $ApiAppName --secret-name 'orbit-lock-key' --only-show-errors --query "value" -o tsv 2>$null
        if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($lockKey)) { throw "Could not read ORBIT's lock key, so nothing has been changed. Try again." }
    }
}
if (-not $lockKey) {
    $random = New-Object byte[] 32
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create(); $rng.GetBytes($random); $rng.Dispose()
    $lockKey = [Convert]::ToBase64String($random)
}

# 2. Deploy ca-orbit-api-dev
Write-Host "[2/4] Deploying '$ApiAppName' ($orbitApiImage)..." -ForegroundColor Yellow
$apiExists = az containerapp show -g $ResourceGroup -n $ApiAppName --only-show-errors --query "name" -o tsv 2>$null
if ($LASTEXITCODE -ne 0) { $apiExists = $null }

$apiEnvVars = @(
    'ASPNETCORE_URLS=http://+:8080'
    'ASPNETCORE_ENVIRONMENT=Development'
    "NOTIFY_ENGINE_URL=$notifyUrl"
    "AUTO_ENGINE_URL=$autoUrl"
    "SAMSYNC_API_URL=https://$SamSyncApiAppName.internal.$defaultDomain"
    'ConnectionStrings__Default=secretref:pg-conn'
    'ConnectionStrings__Demo=secretref:pg-demo-conn'
    'AUTH_SIGNING_KEY=secretref:auth-signing-key'
    'ORBIT_SIGNIN=samsync'
    "ORBIT_ADMIN_SITE=https://$AdminAppName.$defaultDomain"
    # KEEP IN STEP with ORBIT_SAMSYNC_SITE in main.bicep. Without it ORBIT hides Open in SAMSync and the switcher
    "ORBIT_SAMSYNC_SITE=https://$SamSyncSiteAppName.$defaultDomain"
    'ORBIT_LOCK_KEY=secretref:orbit-lock-key'
)
if (-not [string]::IsNullOrWhiteSpace($storageUrl)) { $apiEnvVars += "STORAGE_ACCOUNT_URL=$storageUrl" }
if ($miInfo -and $miInfo.clientId) { $apiEnvVars += "AZURE_CLIENT_ID=$($miInfo.clientId)" }

$apiSecretsPayload = @(
    @{ name = 'pg-conn'; value = $pgConn }
    @{ name = 'pg-demo-conn'; value = $pgDemoConn }
    @{ name = 'auth-signing-key'; value = $signingKey }
    @{ name = 'orbit-lock-key'; value = $lockKey }
) + $others
if (-not [string]::IsNullOrWhiteSpace($ghcrPat)) {
    $apiSecretsPayload += @{ name = $ghcrSecretName; value = $ghcrPat }
}

if ([string]::IsNullOrWhiteSpace($apiExists)) {
    $createApiArgs = @(
        'containerapp', 'create',
        '-g', $ResourceGroup,
        '-n', $ApiAppName,
        '--environment', $AcaEnv,
        '--image', $orbitApiImage,
        '--ingress', 'internal',
        '--target-port', '8080',
        '--transport', 'auto',
        '--cpu', '0.25',
        '--memory', '0.5Gi',
        '--min-replicas', '0',
        '--max-replicas', '1',
        '--only-show-errors',
        '--secrets', 'pg-conn=pending-sync', 'pg-demo-conn=pending-sync', 'auth-signing-key=pending-sync', 'orbit-lock-key=pending-sync'
    )
    if ($miInfo -and $miInfo.id) {
        $createApiArgs += @('--user-assigned', $miInfo.id)
    }
    if (-not [string]::IsNullOrWhiteSpace($ghcrUser) -and -not [string]::IsNullOrWhiteSpace($ghcrPat)) {
        $createApiArgs += @('--registry-server', 'ghcr.io', '--registry-username', $ghcrUser, '--registry-password', (New-SecretArg $ghcrPat))
    }
    $createApiArgs += @('--env-vars') + $apiEnvVars

    try { & az @createApiArgs | Out-Null } finally { Remove-SecretArgFiles }
    if ($LASTEXITCODE -ne 0) { throw "Failed to create '$ApiAppName'." }

    # Patch exact UTF-8 secrets (pg-conn contains ';' and '=' which cmd.exe/az.cmd would split)
    Set-AppSecretsJson -SubscriptionId $subId -ResourceGroupName $ResourceGroup -ContainerAppName $ApiAppName -SecretsList $apiSecretsPayload
    $latestApiRev = az containerapp show -g $ResourceGroup -n $ApiAppName --only-show-errors --query "properties.latestRevisionName" -o tsv 2>$null
    if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($latestApiRev)) {
        az containerapp revision restart -g $ResourceGroup -n $ApiAppName --revision $latestApiRev --only-show-errors | Out-Null
        Wait-ContainerAppProvisioned -ResourceGroupName $ResourceGroup -ContainerAppName $ApiAppName
    }
} else {
    Set-AppSecretsJson -SubscriptionId $subId -ResourceGroupName $ResourceGroup -ContainerAppName $ApiAppName -SecretsList $apiSecretsPayload
    $updateApiArgs = @(
        'containerapp', 'update',
        '-g', $ResourceGroup,
        '-n', $ApiAppName,
        '--image', $orbitApiImage,
        '--only-show-errors',
        '--set-env-vars'
    ) + $apiEnvVars
    & az @updateApiArgs | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Failed to update '$ApiAppName'." }
    Wait-ContainerAppProvisioned -ResourceGroupName $ResourceGroup -ContainerAppName $ApiAppName
}

# 3. Deploy ca-orbit-site-dev
Write-Host "[3/4] Deploying '$SiteAppName' ($orbitSiteImage)..." -ForegroundColor Yellow
$siteExists = az containerapp show -g $ResourceGroup -n $SiteAppName --only-show-errors --query "name" -o tsv 2>$null
if ($LASTEXITCODE -ne 0) { $siteExists = $null }

$siteEnvVars = @("API_UPSTREAM_URL=$orbitApiInternalUrl")

if ([string]::IsNullOrWhiteSpace($siteExists)) {
    $createSiteArgs = @(
        'containerapp', 'create',
        '-g', $ResourceGroup,
        '-n', $SiteAppName,
        '--environment', $AcaEnv,
        '--image', $orbitSiteImage,
        '--ingress', 'external',
        '--target-port', '8080',
        '--transport', 'auto',
        '--cpu', '0.25',
        '--memory', '0.5Gi',
        '--min-replicas', '0',
        '--max-replicas', '1',
        '--only-show-errors'
    )
    if (-not [string]::IsNullOrWhiteSpace($ghcrUser) -and -not [string]::IsNullOrWhiteSpace($ghcrPat)) {
        $createSiteArgs += @('--registry-server', 'ghcr.io', '--registry-username', $ghcrUser, '--registry-password', (New-SecretArg $ghcrPat))
    }
    $createSiteArgs += @('--env-vars') + $siteEnvVars

    try { & az @createSiteArgs | Out-Null } finally { Remove-SecretArgFiles }
    if ($LASTEXITCODE -ne 0) { throw "Failed to create '$SiteAppName'." }
    Wait-ContainerAppProvisioned -ResourceGroupName $ResourceGroup -ContainerAppName $SiteAppName
} else {
    $updateSiteArgs = @(
        'containerapp', 'update',
        '-g', $ResourceGroup,
        '-n', $SiteAppName,
        '--image', $orbitSiteImage,
        '--only-show-errors',
        '--set-env-vars'
    ) + $siteEnvVars
    & az @updateSiteArgs | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Failed to update '$SiteAppName'." }
    Wait-ContainerAppProvisioned -ResourceGroupName $ResourceGroup -ContainerAppName $SiteAppName
    # A site created before nginx moved off port 80 still has the old ingress port
    az containerapp ingress update -g $ResourceGroup -n $SiteAppName --target-port 8080 --only-show-errors | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Failed to set the ingress port on '$SiteAppName'." }
    Wait-ContainerAppProvisioned -ResourceGroupName $ResourceGroup -ContainerAppName $SiteAppName
}

# Clear sensitive variables immediately
$pgConn = $null
$signingKey = $null
$lockKey = $null; $others = $null; $v = $null
$ghcrPat = $null
$apiSecretsPayload = $null

Write-Host "  Applying Softcat VPN allowlist ($AllowedClientIp) on '$SiteAppName'..." -ForegroundColor Yellow
az containerapp ingress access-restriction set `
    -g $ResourceGroup `
    -n $SiteAppName `
    --rule-name AllowSoftcatVpn `
    --description 'Softcat VPN egress IP' `
    --ip-address $AllowedClientIp `
    --action Allow `
    --only-show-errors | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Failed to apply VPN IP allowlist on '$SiteAppName'." }

# 4. Summary
Write-Host "[4/4] Checking ORBIT Container App states..." -ForegroundColor Yellow
$apiState = az containerapp show -g $ResourceGroup -n $ApiAppName --only-show-errors --query "{running:properties.runningStatus, rev:properties.latestReadyRevisionName}" -o json | ConvertFrom-Json
$siteState = az containerapp show -g $ResourceGroup -n $SiteAppName --only-show-errors --query "{running:properties.runningStatus, rev:properties.latestReadyRevisionName}" -o json | ConvertFrom-Json

Write-Host ''
Write-Host 'ORBIT Dev deployment complete.' -ForegroundColor Green
Write-Host "  ORBIT Web URL : $orbitSiteUrl (VPN-locked to $AllowedClientIp)" -ForegroundColor Cyan
Write-Host "  ca-orbit-api  : $($apiState.running) ($($apiState.rev))" -ForegroundColor Gray
Write-Host "  ca-orbit-site : $($siteState.running) ($($siteState.rev))" -ForegroundColor Gray

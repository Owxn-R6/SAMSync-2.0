# DEPRECATED (issue #280): use infra/deploy.ps1 (see README_AZURE_DEV.md). Kept for reference until a release has gone through it.
[CmdletBinding()]
param(
    [string]$ResourceGroup = 'rg-samsync-orbit-dev-eu',
    [string]$AcaEnv = 'cae-samsyncorbit-dev',
    [string]$AdminAppName = 'ca-admin-dev',
    [string]$SamSyncApiAppName = 'ca-samsync-api-dev',
    [string]$SamSyncSiteAppName = 'ca-samsync-site-dev',
    [string]$OrbitSiteAppName = 'ca-orbit-site-dev',
    [string]$N8nAppName = 'ca-n8n-dev',
    [string]$AllowedClientIp = $env:ALLOWED_CLIENT_IP,
    [string]$Tag = 'admin-console',
    [string]$GhcrOwner = 'owxn-r6',
    [switch]$AllowPublicAdmin,
    [switch]$WhatIfOnly
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'secret-args.ps1')

if ([string]::IsNullOrWhiteSpace($AllowedClientIp)) {
    if (-not $AllowPublicAdmin) {
        throw 'Set $env:ALLOWED_CLIENT_IP (the VPN CIDR) or pass -AllowedClientIp. To publish the Admin console to the whole internet on purpose, pass -AllowPublicAdmin.'
    }
    Write-Warning 'No IP allowlist: the Admin console will be reachable from the whole internet.'
}

function Invoke-AzOptional {
    param([scriptblock]$Action)
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = & $Action 2>$null
        if ($LASTEXITCODE -ne 0) { return $null }
        return $out
    } finally {
        $ErrorActionPreference = $prev
    }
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

    $tmpFile = Join-Path $env:TEMP ("admin_secrets_" + [guid]::NewGuid().ToString('N') + ".json")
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

Write-Host '=== SAMSync & ORBIT Dev - Unified Admin Console Deployment ===' -ForegroundColor Cyan

$accountJson = az account show --only-show-errors --query "{id:id, name:name, user:user.name}" -o json 2>$null
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($accountJson)) {
    throw 'Not logged into Azure CLI. Run "az login" first.'
}
$account = $accountJson | ConvertFrom-Json
$subId = $account.id
Write-Host "Subscription: $($account.name) ($($account.user))" -ForegroundColor Gray

$defaultDomain = az containerapp env show -g $ResourceGroup -n $AcaEnv --only-show-errors --query "properties.defaultDomain" -o tsv
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($defaultDomain)) {
    throw "Could not resolve Container Apps environment '$AcaEnv' default domain."
}

Write-Host "[1/3] Inspecting shared config & credentials from '$SamSyncApiAppName'..." -ForegroundColor Yellow
$apiMetaJson = az containerapp show -g $ResourceGroup -n $SamSyncApiAppName --only-show-errors --query "{registries:properties.configuration.registries, env:properties.template.containers[0].env}" -o json
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($apiMetaJson)) {
    throw "Failed to inspect '$SamSyncApiAppName'."
}
$apiMeta = $apiMetaJson | ConvertFrom-Json

$envLookup = @{}
foreach ($e in $apiMeta.env) {
    if ($e.name -and $e.value) { $envLookup[$e.name] = [string]$e.value }
}

$notifyUrl = if ($envLookup.ContainsKey('NOTIFY_ENGINE_URL')) { $envLookup['NOTIFY_ENGINE_URL'] } else { "https://ca-notify-engine-dev.internal.$defaultDomain" }
$autoUrl = if ($envLookup.ContainsKey('AUTO_ENGINE_URL')) { $envLookup['AUTO_ENGINE_URL'] } else { "https://ca-auto-engine-dev.internal.$defaultDomain" }

$adminImage = "ghcr.io/$GhcrOwner/samsync-admin:$Tag"
$adminUrl = "https://$AdminAppName.$defaultDomain"
$samsyncSiteUrl = "https://$SamSyncSiteAppName.$defaultDomain"
$orbitSiteUrl = "https://$OrbitSiteAppName.$defaultDomain"
$n8nUrl = "https://$N8nAppName.$defaultDomain"

$orbitExists = Invoke-AzOptional { az containerapp show -g $ResourceGroup -n $OrbitSiteAppName --only-show-errors --query "name" -o tsv }
$n8nExists = Invoke-AzOptional { az containerapp show -g $ResourceGroup -n $N8nAppName --only-show-errors --query "name" -o tsv }
$adminExists = Invoke-AzOptional { az containerapp show -g $ResourceGroup -n $AdminAppName --only-show-errors --query "name" -o tsv }

if ($WhatIfOnly) {
    Write-Host '[WhatIfOnly] Planned Admin Console configuration:' -ForegroundColor Cyan
    Write-Host "  Action         : $(if ([string]::IsNullOrWhiteSpace($adminExists)) { 'CREATE' } else { 'UPDATE' }) $AdminAppName"
    Write-Host "  Image          : $adminImage"
    Write-Host "  Target URL     : $adminUrl ($(if ([string]::IsNullOrWhiteSpace($AllowedClientIp)) { 'No IP lock' } else { "VPN lock: $AllowedClientIp" }))"
    Write-Host "  AUTO_ENGINE_URL: $autoUrl"
    Write-Host "  NOTIFY_ENGINE  : $notifyUrl"
    Write-Host "  SAMSYNC_SITE   : $samsyncSiteUrl"
    if ($orbitExists) { Write-Host "  ORBIT_SITE     : $orbitSiteUrl" }
    if ($n8nExists) { Write-Host "  VISUAL_WORKFLOW: $n8nUrl" }
    return
}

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
$internalKey = Invoke-AzOptional { az containerapp secret show -g $ResourceGroup -n $SamSyncApiAppName --secret-name 'internal-service-key' --only-show-errors --query "value" -o tsv }
$ghcrPat = Invoke-AzOptional { az containerapp secret show -g $ResourceGroup -n $SamSyncApiAppName --secret-name $ghcrSecretName --only-show-errors --query "value" -o tsv }

$miJson = Invoke-AzOptional { az identity show -g $ResourceGroup -n 'mi-admin-api-dev' --only-show-errors --query "{id:id, clientId:clientId}" -o json }
if ([string]::IsNullOrWhiteSpace($miJson)) {
    Write-Host "  Creating user-assigned identity 'mi-admin-api-dev'..." -ForegroundColor Yellow
    $rgLocation = az group show -n $ResourceGroup --only-show-errors --query location -o tsv
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($rgLocation)) {
        throw "Could not resolve location for resource group '$ResourceGroup'."
    }
    $miJson = az identity create -g $ResourceGroup -n 'mi-admin-api-dev' -l $rgLocation --only-show-errors --query "{id:id, clientId:clientId}" -o json
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($miJson)) {
        throw "Failed to create 'mi-admin-api-dev'."
    }
}
$miInfo = $miJson | ConvertFrom-Json

Write-Host "[2/3] Deploying '$AdminAppName' ($adminImage)..." -ForegroundColor Yellow

$envVars = @(
    'ASPNETCORE_URLS=http://+:8080'
    'ASPNETCORE_ENVIRONMENT=Development'
    "NOTIFY_ENGINE_URL=$notifyUrl"
    "AUTO_ENGINE_URL=$autoUrl"
    "SAMSYNC_SITE_URL=$samsyncSiteUrl"
    'ConnectionStrings__Default=secretref:pg-conn'
    'ConnectionStrings__Demo=secretref:pg-demo-conn'
    'AUTH_SIGNING_KEY=secretref:auth-signing-key'
)
if ($orbitExists) { $envVars += "ORBIT_SITE_URL=$orbitSiteUrl" }
if ($n8nExists) { $envVars += "VISUAL_WORKFLOW_URL=$n8nUrl" }
if (-not [string]::IsNullOrWhiteSpace($internalKey)) { $envVars += 'INTERNAL_SERVICE_KEY=secretref:internal-service-key' }
if ($miInfo -and $miInfo.clientId) { $envVars += "AZURE_CLIENT_ID=$($miInfo.clientId)" }

$secretsPayload = @(
    @{ name = 'pg-conn'; value = $pgConn }
    @{ name = 'pg-demo-conn'; value = $pgDemoConn }
    @{ name = 'auth-signing-key'; value = $signingKey }
)
if (-not [string]::IsNullOrWhiteSpace($internalKey)) {
    $secretsPayload += @{ name = 'internal-service-key'; value = $internalKey }
}
if (-not [string]::IsNullOrWhiteSpace($ghcrPat)) {
    $secretsPayload += @{ name = $ghcrSecretName; value = $ghcrPat }
}

if ([string]::IsNullOrWhiteSpace($adminExists)) {
    $initialSecrets = @('pg-conn=pending-sync', 'pg-demo-conn=pending-sync', 'auth-signing-key=pending-sync')
    if (-not [string]::IsNullOrWhiteSpace($internalKey)) {
        $initialSecrets += 'internal-service-key=pending-sync'
    }

    $createArgs = @(
        'containerapp', 'create',
        '-g', $ResourceGroup,
        '-n', $AdminAppName,
        '--environment', $AcaEnv,
        '--image', $adminImage,
        '--ingress', 'external',
        '--target-port', '8080',
        '--transport', 'auto',
        '--cpu', '0.25',
        '--memory', '0.5Gi',
        '--min-replicas', '0',
        '--max-replicas', '1',
        '--only-show-errors',
        '--secrets'
    ) + $initialSecrets
    if ($miInfo -and $miInfo.id) {
        $createArgs += @('--user-assigned', $miInfo.id)
    }
    if (-not [string]::IsNullOrWhiteSpace($ghcrUser) -and -not [string]::IsNullOrWhiteSpace($ghcrPat)) {
        $createArgs += @('--registry-server', 'ghcr.io', '--registry-username', $ghcrUser, '--registry-password', (New-SecretArg $ghcrPat))
    }
    $createArgs += @('--env-vars') + $envVars

    try { & az @createArgs | Out-Null } finally { Remove-SecretArgFiles }
    if ($LASTEXITCODE -ne 0) { throw "Failed to create '$AdminAppName'." }

    $actualRegSecretRef = az containerapp show -g $ResourceGroup -n $AdminAppName --only-show-errors --query "properties.configuration.registries[0].passwordSecretRef" -o tsv 2>$null
    $finalSecretsPayload = @(
        @{ name = 'pg-conn'; value = $pgConn }
        @{ name = 'pg-demo-conn'; value = $pgDemoConn }
        @{ name = 'auth-signing-key'; value = $signingKey }
    )
    if (-not [string]::IsNullOrWhiteSpace($internalKey)) {
        $finalSecretsPayload += @{ name = 'internal-service-key'; value = $internalKey }
    }
    if (-not [string]::IsNullOrWhiteSpace($ghcrPat)) {
        $regRef = if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($actualRegSecretRef)) { $actualRegSecretRef } else { $ghcrSecretName }
        $finalSecretsPayload += @{ name = $regRef; value = $ghcrPat }
    }

    Set-AppSecretsJson -SubscriptionId $subId -ResourceGroupName $ResourceGroup -ContainerAppName $AdminAppName -SecretsList $finalSecretsPayload
    $finalSecretsPayload = $null
    $latestRev = az containerapp show -g $ResourceGroup -n $AdminAppName --only-show-errors --query "properties.latestRevisionName" -o tsv 2>$null
    if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($latestRev)) {
        az containerapp revision restart -g $ResourceGroup -n $AdminAppName --revision $latestRev --only-show-errors | Out-Null
        Wait-ContainerAppProvisioned -ResourceGroupName $ResourceGroup -ContainerAppName $AdminAppName
    }
} else {
    $actualRegSecretRef = az containerapp show -g $ResourceGroup -n $AdminAppName --only-show-errors --query "properties.configuration.registries[0].passwordSecretRef" -o tsv 2>$null
    $finalSecretsPayload = @(
        @{ name = 'pg-conn'; value = $pgConn }
        @{ name = 'pg-demo-conn'; value = $pgDemoConn }
        @{ name = 'auth-signing-key'; value = $signingKey }
    )
    if (-not [string]::IsNullOrWhiteSpace($internalKey)) {
        $finalSecretsPayload += @{ name = 'internal-service-key'; value = $internalKey }
    }
    if (-not [string]::IsNullOrWhiteSpace($ghcrPat)) {
        $regRef = if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($actualRegSecretRef)) { $actualRegSecretRef } else { $ghcrSecretName }
        $finalSecretsPayload += @{ name = $regRef; value = $ghcrPat }
    }

    Set-AppSecretsJson -SubscriptionId $subId -ResourceGroupName $ResourceGroup -ContainerAppName $AdminAppName -SecretsList $finalSecretsPayload
    $finalSecretsPayload = $null
    $updateArgs = @(
        'containerapp', 'update',
        '-g', $ResourceGroup,
        '-n', $AdminAppName,
        '--image', $adminImage,
        '--only-show-errors',
        '--set-env-vars'
    ) + $envVars
    & az @updateArgs | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Failed to update '$AdminAppName'." }
    Wait-ContainerAppProvisioned -ResourceGroupName $ResourceGroup -ContainerAppName $AdminAppName
}

$pgConn = $null
$signingKey = $null
$internalKey = $null
$ghcrPat = $null
$secretsPayload = $null

if (-not [string]::IsNullOrWhiteSpace($AllowedClientIp)) {
    Write-Host "  Applying IP allowlist ($AllowedClientIp) on '$AdminAppName'..." -ForegroundColor Yellow
    az containerapp ingress access-restriction set `
        -g $ResourceGroup `
        -n $AdminAppName `
        --rule-name AllowAdminVpn `
        --description 'Admin Console IP allowlist' `
        --ip-address $AllowedClientIp `
        --action Allow `
        --only-show-errors | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Failed to apply IP allowlist on '$AdminAppName'." }
}

Write-Host '[3/3] Checking Admin Container App state...' -ForegroundColor Yellow
$state = az containerapp show -g $ResourceGroup -n $AdminAppName --only-show-errors --query "{running:properties.runningStatus, rev:properties.latestReadyRevisionName}" -o json | ConvertFrom-Json

Write-Host ''
Write-Host 'Admin Console Dev deployment complete.' -ForegroundColor Green
Write-Host "  Admin URL : $adminUrl ($(if ([string]::IsNullOrWhiteSpace($AllowedClientIp)) { 'No IP lock' } else { "IP-locked to $AllowedClientIp" }))" -ForegroundColor Cyan
Write-Host "  Status    : $($state.running) ($($state.rev))" -ForegroundColor Gray

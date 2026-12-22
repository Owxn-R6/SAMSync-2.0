# DEPRECATED (issue #280): infra/deploy.ps1 is the deploy path. n8n is being retired (#292).
# Usage: .\deploy-n8n-dev.ps1 -PgServerName <your-postgres-server-name>
[CmdletBinding()]
param(
    [string]$ResourceGroup = 'rg-samsync-orbit-dev',
    [string]$AcaEnv = 'cae-samsyncorbit-dev',
    [string]$AppName = 'ca-n8n-dev',
    [Parameter(Mandatory = $true)]
    [string]$PgServerName,
    [string]$PgDatabase = 'n8n_dev',
    [string]$PgAdminUser = 'pgadmin',
    [string]$AllowedClientIp = $env:ALLOWED_CLIENT_IP,
    [string]$N8nImage = 'ghcr.io/n8n-io/n8n:latest',
    [string]$ApiAppName = 'ca-samsync-api-dev',
    [switch]$PromptPassword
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

function Set-ContainerAppSecretsJson {
    param(
        [string]$SubscriptionId,
        [string]$ResourceGroupName,
        [string]$ContainerAppName,
        [string]$PostgresPassword,
        [string]$EncryptionKey
    )

    $payload = @{
        properties = @{
            configuration = @{
                secrets = @(
                    @{ name = 'pg-password'; value = $PostgresPassword }
                    @{ name = 'n8n-encryption-key'; value = $EncryptionKey }
                )
            }
        }
    } | ConvertTo-Json -Depth 5 -Compress

    $tmpFile = Join-Path $env:TEMP ("n8n_secrets_" + [guid]::NewGuid().ToString('N') + ".json")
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

Write-Host '=== SAMSync 2.0 Dev - n8n Visual Workflow Deployment ===' -ForegroundColor Cyan

# Verify Azure CLI login
$accountJson = az account show --only-show-errors --query "{id:id, name:name, user:user.name}" -o json 2>$null
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($accountJson)) {
    throw 'Not logged into Azure CLI. Run "az login" first.'
}
$account = $accountJson | ConvertFrom-Json
$subId = $account.id
Write-Host "Subscription: $($account.name) ($($account.user))" -ForegroundColor Gray

# 1. Ensure isolated Postgres database exists
Write-Host "[1/5] Ensuring Postgres database '$PgDatabase' exists on '$PgServerName'..." -ForegroundColor Yellow
$existingDb = az postgres flexible-server db show `
    -g $ResourceGroup `
    -s $PgServerName `
    -n $PgDatabase `
    --only-show-errors `
    --query "name" -o tsv 2>$null
if ($LASTEXITCODE -ne 0) { $existingDb = $null }

if ([string]::IsNullOrWhiteSpace($existingDb)) {
    az postgres flexible-server db create `
        -g $ResourceGroup `
        -s $PgServerName `
        -n $PgDatabase `
        --charset UTF8 `
        --collation en_US.utf8 `
        --only-show-errors | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Failed to create Postgres database '$PgDatabase'." }
    Write-Host "  Created database '$PgDatabase'." -ForegroundColor Green
} else {
    Write-Host "  Database '$PgDatabase' already present." -ForegroundColor Gray
}

# 2. Resolve Postgres credentials securely in memory (sync from API pg-conn or prompt)
$pgPassword = $null
if (-not $PromptPassword) {
    $pgConn = az containerapp secret show -g $ResourceGroup -n $ApiAppName --secret-name 'pg-conn' --only-show-errors --query "value" -o tsv 2>$null
    if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($pgConn)) {
        $pwMatch = [regex]::Match($pgConn, '(?i)(?:^|;)\s*Password\s*=\s*([^;]+)')
        if ($pwMatch.Success) {
            $pgPassword = $pwMatch.Groups[1].Value.Trim()
            if (($pgPassword.StartsWith('"') -and $pgPassword.EndsWith('"')) -or ($pgPassword.StartsWith("'") -and $pgPassword.EndsWith("'"))) {
                $pgPassword = $pgPassword.Substring(1, $pgPassword.Length - 2)
            }
            Write-Host "  Synced Postgres credentials in memory from '$ApiAppName' (pg-conn)." -ForegroundColor Gray
        }
        $userMatch = [regex]::Match($pgConn, '(?i)(?:^|;)\s*(?:Username|User Id|UID)\s*=\s*([^;]+)')
        if ($userMatch.Success) {
            $parsedUser = $userMatch.Groups[1].Value.Trim()
            if (-not [string]::IsNullOrWhiteSpace($parsedUser)) {
                $PgAdminUser = $parsedUser
            }
        }
    }
    $pgConn = $null
}

if ([string]::IsNullOrWhiteSpace($pgPassword)) {
    $pgPassSecure = Read-Host -Prompt "Enter PostgreSQL password for '$PgAdminUser' on '$PgServerName'" -AsSecureString
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($pgPassSecure)
    try {
        $pgPassword = [Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr)
    } finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
    }
}

if ([string]::IsNullOrWhiteSpace($pgPassword)) {
    throw 'PostgreSQL password cannot be empty.'
}

# Resolve ACA default domain & Postgres FQDN
$defaultDomain = az containerapp env show -g $ResourceGroup -n $AcaEnv --only-show-errors --query "properties.defaultDomain" -o tsv
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($defaultDomain)) {
    throw "Could not resolve Container Apps environment '$AcaEnv' default domain."
}
$pgHost = az postgres flexible-server show -g $ResourceGroup -n $PgServerName --only-show-errors --query "fullyQualifiedDomainName" -o tsv
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($pgHost)) {
    throw "Could not resolve PostgreSQL server '$PgServerName' FQDN."
}

$n8nHost = "$AppName.$defaultDomain"
$n8nUrl = "https://$n8nHost"

# Check if container app already exists (clean up Failed initial provisions automatically)
$existingApp = $null
$existingAppJson = az containerapp show -g $ResourceGroup -n $AppName --only-show-errors --query "{name:name, state:properties.provisioningState}" -o json 2>$null
if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($existingAppJson)) {
    $existingAppInfo = $existingAppJson | ConvertFrom-Json
    if ($existingAppInfo.state -eq 'Failed') {
        Write-Host "  Removing previous failed '$AppName' provisioning before fresh create..." -ForegroundColor Yellow
        az containerapp delete -g $ResourceGroup -n $AppName --yes --only-show-errors | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Failed to clean up previous failed '$AppName'." }
    } else {
        $existingApp = $existingAppInfo.name
    }
}

# Generate 32-byte hex key for n8n credential encryption when needed
$bytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
$generatedKey = ([System.BitConverter]::ToString($bytes) -replace '-', '').ToLowerInvariant()

$commonEnvVars = @(
    "N8N_HOST=$n8nHost"
    "N8N_PORT=5678"
    "N8N_PROTOCOL=https"
    "N8N_PROXY_HOPS=1"
    "WEBHOOK_URL=$n8nUrl/"
    "N8N_EDITOR_BASE_URL=$n8nUrl/"
    "N8N_PUSH_BACKEND=sse"
    "N8N_BLOCK_ENV_ACCESS_IN_NODE=true"
    "N8N_DIAGNOSTICS_ENABLED=false"
    "N8N_PERSONALIZATION_ENABLED=false"
    "GENERIC_TIMEZONE=Europe/London"
    "TZ=Europe/London"
    "EXECUTIONS_DATA_PRUNE=true"
    "EXECUTIONS_DATA_MAX_AGE=168"
    "DB_TYPE=postgresdb"
    "DB_POSTGRESDB_HOST=$pgHost"
    "DB_POSTGRESDB_PORT=5432"
    "DB_POSTGRESDB_DATABASE=$PgDatabase"
    "DB_POSTGRESDB_USER=$PgAdminUser"
    "DB_POSTGRESDB_PASSWORD=secretref:pg-password"
    "DB_POSTGRESDB_SSL_ENABLED=true"
    "DB_POSTGRESDB_SSL_REJECT_UNAUTHORIZED=false"
    "N8N_ENCRYPTION_KEY=secretref:n8n-encryption-key"
)

if ([string]::IsNullOrWhiteSpace($existingApp)) {
    Write-Host "[2/5] Creating Azure Container App '$AppName' ($N8nImage)..." -ForegroundColor Yellow
    $createArgs = @(
        'containerapp', 'create',
        '-g', $ResourceGroup,
        '-n', $AppName,
        '--environment', $AcaEnv,
        '--image', $N8nImage,
        '--ingress', 'external',
        '--target-port', '5678',
        '--transport', 'auto',
        '--cpu', '0.5',
        '--memory', '1.0Gi',
        '--min-replicas', '0',
        '--max-replicas', '1',
        '--only-show-errors',
        '--secrets', "pg-password=$(New-SecretArg $pgPassword)", "n8n-encryption-key=$(New-SecretArg $generatedKey)",
        '--env-vars'
    ) + $commonEnvVars

    try { & az @createArgs | Out-Null } finally { Remove-SecretArgFiles }
    if ($LASTEXITCODE -ne 0) { throw "Failed to create Container App '$AppName'." }

    # Ensure exact UTF-8 JSON secret fidelity (prevents cmd.exe special-character mangling)
    Set-ContainerAppSecretsJson -SubscriptionId $subId -ResourceGroupName $ResourceGroup -ContainerAppName $AppName -PostgresPassword $pgPassword -EncryptionKey $generatedKey
    $latestRev = az containerapp show -g $ResourceGroup -n $AppName --only-show-errors --query "properties.latestRevisionName" -o tsv 2>$null
    if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($latestRev)) {
        az containerapp revision restart -g $ResourceGroup -n $AppName --revision $latestRev --only-show-errors | Out-Null
        Wait-ContainerAppProvisioned -ResourceGroupName $ResourceGroup -ContainerAppName $AppName
    }
} else {
    Write-Host "[2/5] Updating existing Azure Container App '$AppName'..." -ForegroundColor Yellow
    $encKey = $null
    $existingEncKey = az containerapp secret show -g $ResourceGroup -n $AppName --secret-name 'n8n-encryption-key' --only-show-errors --query "value" -o tsv 2>$null
    if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($existingEncKey)) {
        $encKey = $existingEncKey.Trim()
    } else {
        $encKey = $generatedKey
    }
    $existingEncKey = $null

    Set-ContainerAppSecretsJson -SubscriptionId $subId -ResourceGroupName $ResourceGroup -ContainerAppName $AppName -PostgresPassword $pgPassword -EncryptionKey $encKey
    $encKey = $null

    $updateArgs = @(
        'containerapp', 'update',
        '-g', $ResourceGroup,
        '-n', $AppName,
        '--image', $N8nImage,
        '--only-show-errors',
        '--set-env-vars'
    ) + $commonEnvVars

    & az @updateArgs | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Failed to update Container App '$AppName'." }
    Wait-ContainerAppProvisioned -ResourceGroupName $ResourceGroup -ContainerAppName $AppName

    $latestRev = az containerapp show -g $ResourceGroup -n $AppName --only-show-errors --query "properties.latestRevisionName" -o tsv 2>$null
    if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($latestRev)) {
        az containerapp revision restart -g $ResourceGroup -n $AppName --revision $latestRev --only-show-errors | Out-Null
        Wait-ContainerAppProvisioned -ResourceGroupName $ResourceGroup -ContainerAppName $AppName
    }
}

# Clear sensitive values from script variables immediately after CLI call
$pgPassword = $null
$generatedKey = $null

# 3. Restrict external ingress to Softcat VPN IP
Write-Host "[3/5] Applying ingress IP allowlist ($AllowedClientIp)..." -ForegroundColor Yellow
az containerapp ingress access-restriction set `
    -g $ResourceGroup `
    -n $AppName `
    --rule-name AllowSoftcatVpn `
    --description 'Softcat VPN egress IP' `
    --ip-address $AllowedClientIp `
    --action Allow `
    --only-show-errors | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Failed to apply ingress IP restriction on '$AppName'." }

# 4. Wire VISUAL_WORKFLOW_URL into SAMSync API
Write-Host "[4/5] Wiring VISUAL_WORKFLOW_URL on '$ApiAppName'..." -ForegroundColor Yellow
$currentVisualUrl = az containerapp show -g $ResourceGroup -n $ApiAppName --only-show-errors --query "properties.template.containers[0].env[?name=='VISUAL_WORKFLOW_URL'].value | [0]" -o tsv 2>$null
if ($LASTEXITCODE -eq 0 -and $currentVisualUrl -eq $n8nUrl) {
    Write-Host "  VISUAL_WORKFLOW_URL already set to $n8nUrl." -ForegroundColor Gray
} else {
    az containerapp update `
        -g $ResourceGroup `
        -n $ApiAppName `
        --only-show-errors `
        --set-env-vars "VISUAL_WORKFLOW_URL=$n8nUrl" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Failed to set VISUAL_WORKFLOW_URL on '$ApiAppName'." }
}

# 5. Summary
Write-Host "[5/5] Verifying Container App status..." -ForegroundColor Yellow
$stateJson = az containerapp show -g $ResourceGroup -n $AppName --only-show-errors --query "{fqdn:properties.configuration.ingress.fqdn, runningStatus:properties.runningStatus, revision:properties.latestReadyRevisionName}" -o json
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($stateJson)) {
    throw "Failed to verify Container App '$AppName' status."
}
$state = $stateJson | ConvertFrom-Json

Write-Host ''
Write-Host 'n8n Visual Workflow deployment complete.' -ForegroundColor Green
Write-Host "  Editor URL : $n8nUrl" -ForegroundColor Cyan
Write-Host "  Ingress    : Restricted to $AllowedClientIp" -ForegroundColor Gray
Write-Host "  Status     : $($state.runningStatus) ($($state.revision))" -ForegroundColor Gray
Write-Host '  Note       : First boot on minReplicas=0 may take 15-30s to initialize PostgreSQL tables.' -ForegroundColor Gray

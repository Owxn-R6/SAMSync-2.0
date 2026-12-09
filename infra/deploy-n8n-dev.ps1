[CmdletBinding()]
param(
    [string]$ResourceGroup = 'rg-samsync-orbit-dev',
    [string]$AcaEnv = 'cae-samsyncorbit-dev',
    [string]$AppName = 'ca-n8n-dev',
    [string]$PgServerName = 'samsyncorbit-pg-dev-p7rdrk',
    [string]$PgDatabase = 'n8n_dev',
    [string]$PgAdminUser = 'pgadmin',
    [string]$AllowedClientIp = '149.13.201.77/32',
    [string]$N8nImage = 'ghcr.io/n8n-io/n8n:latest',
    [string]$ApiAppName = 'ca-samsync-api-dev'
)

$ErrorActionPreference = 'Continue'

Write-Host '=== SAMSync 2.0 Dev - n8n Visual Workflow Deployment ===' -ForegroundColor Cyan

# Verify Azure CLI login
$accountJson = az account show --only-show-errors --query "{name:name, user:user.name}" -o json 2>$null
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($accountJson)) {
    throw 'Not logged into Azure CLI. Run "az login" first.'
}
$account = $accountJson | ConvertFrom-Json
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

# 2. Prompt securely for Postgres admin password (never logged or saved to repo)
$pgPassSecure = Read-Host -Prompt "Enter PostgreSQL password for '$PgAdminUser' on '$PgServerName'" -AsSecureString
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($pgPassSecure)
$pgPassword = ''
try {
    $pgPassword = [Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr)
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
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
        '--secrets', "pg-password=$pgPassword", "n8n-encryption-key=$generatedKey",
        '--env-vars'
    ) + $commonEnvVars

    & az @createArgs | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Failed to create Container App '$AppName'." }
} else {
    Write-Host "[2/5] Updating existing Azure Container App '$AppName'..." -ForegroundColor Yellow
    $existingSecretsJson = az containerapp secret list -g $ResourceGroup -n $AppName --only-show-errors -o json 2>$null
    $secretNames = @()
    if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($existingSecretsJson)) {
        $secretNames = ($existingSecretsJson | ConvertFrom-Json) | ForEach-Object { $_.name }
    }

    if ($secretNames -contains 'n8n-encryption-key') {
        az containerapp secret set -g $ResourceGroup -n $AppName --only-show-errors --secrets "pg-password=$pgPassword" | Out-Null
    } else {
        az containerapp secret set -g $ResourceGroup -n $AppName --only-show-errors --secrets "pg-password=$pgPassword" "n8n-encryption-key=$generatedKey" | Out-Null
    }
    if ($LASTEXITCODE -ne 0) { throw "Failed to update secrets on '$AppName'." }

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
az containerapp update `
    -g $ResourceGroup `
    -n $ApiAppName `
    --only-show-errors `
    --set-env-vars "VISUAL_WORKFLOW_URL=$n8nUrl" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Failed to set VISUAL_WORKFLOW_URL on '$ApiAppName'." }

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

# DEPRECATED (issue #280): use infra/deploy.ps1 (see README_AZURE_DEV.md). Kept for reference until a release has gone through it.
[CmdletBinding()]
param(
    [string]$ResourceGroupName = 'rg-samsync-orbit-dev',
    [string]$Location = 'uksouth',
    [string]$AllowedClientIp = $env:ALLOWED_CLIENT_IP,
    [switch]$WhatIfOnly,
    [switch]$RunDeprecated
)

$ErrorActionPreference = 'Stop'

# On the running environment this drops the sign-in and connector keys, targets the wrong group and region, and resets images to :latest
if (-not $RunDeprecated) { throw 'deploy-dev.ps1 is deprecated and can break a running environment. Use infra\deploy.ps1.' }

# The corporate VPN range isn't kept in the repo (issue #18). Set it once, e.g. in your PowerShell profile:
#   $env:ALLOWED_CLIENT_IP = '<vpn-ip>/32'
if ([string]::IsNullOrWhiteSpace($AllowedClientIp)) {
    throw 'Set $env:ALLOWED_CLIENT_IP (the VPN CIDR, e.g. 203.0.113.10/32) or pass -AllowedClientIp. Without it the app would be open to the internet.'
}
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$bicepParamFile = Join-Path $scriptDir 'dev-free.bicepparam'

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw 'Azure CLI (az) is not installed. Run: winget install Microsoft.AzureCLI'
}

Write-Host 'Checking active Azure login...' -ForegroundColor Cyan
$account = az account show --query '{name:name, id:id}' -o json | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or -not $account) {
    throw 'Not signed in to Azure. Run: az login'
}
Write-Host "Using subscription: $($account.name) ($($account.id))" -ForegroundColor Green

# The engines' X-Internal-Key. Keep the live one, so the jobs added by the add-*-job-dev.ps1 scripts keep working
if ([string]::IsNullOrWhiteSpace($env:INTERNAL_SERVICE_KEY)) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $env:INTERNAL_SERVICE_KEY = az containerapp secret show -g $ResourceGroupName -n 'ca-samsync-api-dev' --secret-name 'internal-service-key' --only-show-errors --query 'value' -o tsv 2>$null
    $ErrorActionPreference = $prev
}
if ([string]::IsNullOrWhiteSpace($env:INTERNAL_SERVICE_KEY)) {
    # Works in Windows PowerShell 5.1 as well as PowerShell 7 (RandomNumberGenerator.Fill is 7-only)
    $bytes = New-Object byte[] 32
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    $env:INTERNAL_SERVICE_KEY = [Convert]::ToBase64String($bytes)
    Write-Host 'Made a new internal service key: re-run the add-*-job-dev.ps1 scripts so the jobs use it.' -ForegroundColor Yellow
}

# Detect caller public IP for temporary Dev PostgreSQL firewall access
$clientIp = ''
try {
    $clientIp = (Invoke-RestMethod -Uri 'https://api.ipify.org' -TimeoutSec 5).Trim()
    Write-Host "Detected public IP for Dev PostgreSQL firewall: $clientIp" -ForegroundColor Cyan
} catch {
    Write-Warning 'Could not auto-detect public IP. PostgreSQL AllowAzureServices will still be enabled.'
}

$securePwd = Read-Host -AsSecureString 'Enter a strong PostgreSQL admin password (never stored in repo)'
$bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePwd)
try {
    $plainPwd = [System.Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr)
} finally {
    [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
}

if ([string]::IsNullOrWhiteSpace($plainPwd) -or $plainPwd.Length -lt 12) {
    throw 'Password must be at least 12 characters long.'
}

$env:POSTGRES_ADMIN_PASSWORD = $plainPwd
$env:DEV_CLIENT_IP = $clientIp
$env:ALLOWED_CLIENT_IP = $AllowedClientIp

try {
    Write-Host "Ensuring resource group '$ResourceGroupName' exists in '$Location'..." -ForegroundColor Cyan
    az group create --name $ResourceGroupName --location $Location --output none
    if ($LASTEXITCODE -ne 0) { throw 'Failed to create or access resource group.' }

    Write-Host 'Running Bicep what-if preview...' -ForegroundColor Cyan
    az deployment group what-if `
        --resource-group $ResourceGroupName `
        --parameters $bicepParamFile
    if ($LASTEXITCODE -ne 0) { throw 'Bicep what-if failed.' }

    if ($WhatIfOnly) {
        Write-Host 'WhatIfOnly specified; stopping before deployment.' -ForegroundColor Yellow
        exit 0
    }

    $confirm = Read-Host 'Proceed with deployment? (y/N)'
    if ($confirm -notin @('y', 'Y', 'yes', 'YES')) {
        Write-Host 'Deployment cancelled.' -ForegroundColor Yellow
        exit 0
    }

    Write-Host 'Deploying $0 Dev infrastructure to Azure...' -ForegroundColor Cyan
    $result = az deployment group create `
        --resource-group $ResourceGroupName `
        --name "samsync-orbit-dev-$(Get-Date -Format 'yyyyMMddHHmmss')" `
        --parameters $bicepParamFile `
        --query 'properties.outputs' -o json | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or -not $result) { throw 'Azure deployment failed.' }

    Write-Host ''
    Write-Host 'Deployment Complete!' -ForegroundColor Green
    Write-Host "  Site URL        : $($result.samsyncSiteUrl.value)"
    Write-Host "  API Internal    : $($result.samsyncApiInternalFqdn.value)"
    Write-Host "  Postgres Host   : $($result.postgresHost.value)"
    Write-Host "  Postgres DB     : $($result.postgresDatabase.value)"
    Write-Host "  Storage Account : $($result.storageAccountName.value)"
    Write-Host "  ACA Environment : $($result.acaEnvironmentName.value)"
} finally {
    Remove-Item Env:POSTGRES_ADMIN_PASSWORD -ErrorAction SilentlyContinue
    Remove-Item Env:DEV_CLIENT_IP -ErrorAction SilentlyContinue
}

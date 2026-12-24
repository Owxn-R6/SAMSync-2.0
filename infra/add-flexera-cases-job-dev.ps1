# DEPRECATED (issue #280): use infra/deploy.ps1 (see README_AZURE_DEV.md). Kept for reference until a release has gone through it.
[CmdletBinding()]
param(
    # The image tag to run, e.g. sha-ab0aa08 (the merge commit on main). Dev is pinned to sha tags.
    [Parameter(Mandatory = $true)]
    [string]$ImageTag,
    [string]$ResourceGroupName = 'rg-samsync-orbit-dev-eu',
    [string]$EnvironmentName = 'dev'
)

# Adds the Flexera case job (job-flexera-cases-dev) to the EXISTING dev environment without a Bicep redeploy,
# or updates the one that's there. Every 30 minutes it signs in to the Flexera Community with a headless browser,
# reads the case list and sends the cases to the automation engine, which saves them in shared.cases (case_source 'Flexera').
#
# This script asks for no sign-in: enter it in the Admin console, on a connection with platform FlexeraCommunity,
# base URL https://community.flexera.com, with the username and password, and give it the dataset 'cases'.
# Works in Windows PowerShell 5.1 and PowerShell 7.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'secret-args.ps1')

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw 'Azure CLI (az) is not installed. Run: winget install Microsoft.AzureCLI'
}

$autoApp = "ca-auto-engine-$EnvironmentName"
$jobName = "job-flexera-cases-$EnvironmentName"
$image   = "ghcr.io/owxn-r6/samsync-flexera-cases:$ImageTag"

function Get-AppSecret([string]$App, [string]$Name) {
    $names = az containerapp secret list -n $App -g $ResourceGroupName --query '[].name' -o tsv
    if ($LASTEXITCODE -ne 0) { throw "Couldn't list the secrets of $App." }
    if (@($names) -notcontains $Name) { return $null }
    $value = az containerapp secret show -n $App -g $ResourceGroupName --secret-name $Name --query value -o tsv
    if ($LASTEXITCODE -ne 0) { throw "Couldn't read secret '$Name' from $App." }
    return $value
}

Write-Host "Checking $ResourceGroupName..." -ForegroundColor Cyan
$existing = az containerapp job list -g $ResourceGroupName --query "[?name=='$jobName'].name" -o tsv

$envId = az containerapp show -n $autoApp -g $ResourceGroupName --query properties.environmentId -o tsv
if ($LASTEXITCODE -ne 0 -or -not $envId) { throw "Couldn't find $autoApp in $ResourceGroupName." }
$domain = az containerapp env show --ids $envId --query properties.defaultDomain -o tsv

$internalKey = Get-AppSecret $autoApp 'internal-service-key'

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

# The sign-in itself is read from the Admin console's connection, with the same database and encryption key as the automation app
# (and its login; deploy.ps1 -Infrastructure gives the job its own, app_flexera_cases, issue #37)
$database = Get-AppSecret $autoApp 'pg-conn'
$encryptionKey = Get-AppSecret $autoApp 'connector-encryption-key'
if (-not $database -or -not $encryptionKey) { throw "$autoApp has no 'pg-conn' or 'connector-encryption-key' secret to copy. (With Key Vault, give the job an identity and KEY_VAULT_URL instead.)" }
$secrets = @("pg-conn=$(New-SecretArg $database)", "connector-encryption-key=$(New-SecretArg $encryptionKey)")
$envVars = @(
    'ConnectionStrings__Default=secretref:pg-conn',
    'CONNECTOR_ENCRYPTION_KEY=secretref:connector-encryption-key',
    "AUTO_ENGINE_URL=https://$autoApp.internal.$domain"
)
if ($internalKey) {
    $secrets += "internal-service-key=$(New-SecretArg $internalKey)"
    $envVars += 'INTERNAL_SERVICE_KEY=secretref:internal-service-key'
}

try {
    if ($existing) {
        # An older job keeps its own settings; it only gains the two needed to read the connection
        Write-Host "Updating $jobName to $image..." -ForegroundColor Cyan
        az containerapp job secret set -n $jobName -g $ResourceGroupName --secrets @($secrets[0], $secrets[1]) --output none
        if ($LASTEXITCODE -ne 0) { throw "Couldn't save the secrets on $jobName." }
        az containerapp job update -n $jobName -g $ResourceGroupName --image $image --set-env-vars @($envVars[0], $envVars[1]) --output none
    } else {
        Write-Host "Creating $jobName from $image (every 30 minutes)..." -ForegroundColor Cyan
        az containerapp job create -n $jobName -g $ResourceGroupName --environment $envId `
            --trigger-type Schedule --cron-expression '*/30 * * * *' `
            --replica-timeout 900 --replica-retry-limit 0 --parallelism 1 --replica-completion-count 1 `
            --image $image --cpu 1 --memory 2Gi `
            @registryArgs --secrets @secrets --env-vars @envVars --output none
    }
    if ($LASTEXITCODE -ne 0) { throw "Couldn't create or update $jobName." }
} finally { Remove-SecretArgFiles }
$secrets = $null

Write-Host ''
Write-Host "$jobName is ready. It runs on the hour and half hour." -ForegroundColor Green
Write-Host "Run it now:   az containerapp job start -n $jobName -g $ResourceGroupName"
Write-Host "Its runs:     az containerapp job execution list -n $jobName -g $ResourceGroupName -o table"
Write-Host 'Its result also shows on the FlexeraCommunity connection''s cases dataset in the Admin console.'
Write-Host "Stop it:      az containerapp job delete -n $jobName -g $ResourceGroupName   (run this script again to bring it back)"

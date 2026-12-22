# DEPRECATED (issue #280): use infra/deploy.ps1 (see README_AZURE_DEV.md). Kept for reference until a release has gone through it.
[CmdletBinding()]
param(
    # The image tag to run, e.g. sha-ab0aa08 (the merge commit on main). Dev is pinned to sha tags.
    [Parameter(Mandatory = $true)]
    [string]$ImageTag,
    [string]$ResourceGroupName = 'rg-samsync-orbit-dev-eu',
    [string]$EnvironmentName = 'dev',
    # When it runs each day, in UTC (cron). Default 05:30 UTC, before the working day.
    [string]$CronExpression = '30 5 * * *'
)

# Adds the Flexera release notes job (job-flexera-release-notes-dev) to the EXISTING dev environment, without a Bicep redeploy.
# Once a day it opens docs.flexera.com in an ordinary headless Chromium (no sign-in, under its own name), reads the release notes
# pages one at a time with a pause between them, and sends them to the automation engine (shared.vendor_release_notes).
# The first time Flexera's site refuses it, it stops for the day and records that on the connection's release_notes dataset.
#
# It uses the same image as the case job (samsync-flexera-cases) with the argument "release-notes".
# It needs no secrets of its own: it reuses the internal key and registry sign-in the automation app already has.
#
# Before the first run: a FlexeraDocs connection with the dataset 'release_notes' must exist (Admin console > Connections).
# Works in Windows PowerShell 5.1 and PowerShell 7.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'secret-args.ps1')

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw 'Azure CLI (az) is not installed. Run: winget install Microsoft.AzureCLI'
}

$autoApp = "ca-auto-engine-$EnvironmentName"
$jobName = "job-flexera-release-notes-$EnvironmentName"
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
if ($existing) { throw "$jobName already exists. To change its image use: az containerapp job update -g $ResourceGroupName -n $jobName --image $image" }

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

$secretArgs = @()
$envVars = @("AUTO_ENGINE_URL=https://$autoApp.internal.$domain")
if ($internalKey) {
    $secretArgs = @('--secrets', "internal-service-key=$(New-SecretArg $internalKey)")
    $envVars += 'INTERNAL_SERVICE_KEY=secretref:internal-service-key'
}

Write-Host "Creating $jobName from $image (daily, cron '$CronExpression' UTC)..." -ForegroundColor Cyan
try {
    az containerapp job create -n $jobName -g $ResourceGroupName --environment $envId `
        --trigger-type Schedule --cron-expression $CronExpression `
        --replica-timeout 3000 --replica-retry-limit 0 --parallelism 1 --replica-completion-count 1 `
        --image $image --args 'release-notes' --cpu 1 --memory 2Gi `
        @registryArgs @secretArgs --env-vars @envVars --output none
} finally { Remove-SecretArgFiles }
$internalKey = $null; $secretArgs = $null
if ($LASTEXITCODE -ne 0) { throw "Couldn't create $jobName." }

Write-Host ''
Write-Host "$jobName created. It runs once a day ($CronExpression UTC)." -ForegroundColor Green
Write-Host "Run it now:   az containerapp job start -n $jobName -g $ResourceGroupName"
Write-Host "Its runs:     az containerapp job execution list -n $jobName -g $ResourceGroupName -o table"
Write-Host 'Its result also shows on the FlexeraDocs connection''s release_notes dataset in the Admin console.'
Write-Host "Stop it:      az containerapp job delete -n $jobName -g $ResourceGroupName   (run this script again to bring it back)"

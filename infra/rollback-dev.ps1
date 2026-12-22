# DEPRECATED (issue #280): use infra/deploy.ps1 (see README_AZURE_DEV.md). Kept for reference until a release has gone through it.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-fA-F]{7,40}$')]
    [string]$Sha,

    [string]$ResourceGroupName = 'rg-samsync-orbit-dev',

    [string]$RegistryOwner = 'owxn-r6',

    [ValidateSet('ca-samsync-site-dev', 'ca-samsync-api-dev', 'ca-notify-engine-dev', 'ca-auto-engine-dev')]
    [string[]]$Apps = @('ca-samsync-site-dev', 'ca-samsync-api-dev', 'ca-notify-engine-dev', 'ca-auto-engine-dev')
)

$ErrorActionPreference = 'Stop'

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw 'Azure CLI (az) is not installed.'
}

$shortSha = $Sha.Substring(0, [Math]::Min(7, $Sha.Length)).ToLowerInvariant()

$imageMap = @{
    'ca-samsync-site-dev'  = "ghcr.io/$RegistryOwner/samsync-site:sha-$shortSha"
    'ca-samsync-api-dev'   = "ghcr.io/$RegistryOwner/samsync-api:sha-$shortSha"
    'ca-notify-engine-dev' = "ghcr.io/$RegistryOwner/samsync-notifications:sha-$shortSha"
    'ca-auto-engine-dev'   = "ghcr.io/$RegistryOwner/samsync-automation:sha-$shortSha"
}

Write-Host "Rolling back $($Apps.Count) Container App(s) in '$ResourceGroupName' to sha-$shortSha..." -ForegroundColor Cyan

foreach ($app in $Apps) {
    $targetImage = $imageMap[$app]
    Write-Host " -> Updating $app to $targetImage ..." -ForegroundColor Yellow
    $result = az containerapp update `
        --name $app `
        --resource-group $ResourceGroupName `
        --image $targetImage `
        --query '{name:name, provisioningState:properties.provisioningState, revision:properties.latestReadyRevisionName, image:properties.template.containers[0].image}' `
        -o json | ConvertFrom-Json

    if ($LASTEXITCODE -ne 0 -or -not $result) {
        throw "Rollback failed for $app ($targetImage)."
    }

    Write-Host "    $($result.name): $($result.provisioningState) | rev=$($result.revision)" -ForegroundColor Green
}

Write-Host ''
Write-Host "Rollback to sha-$shortSha complete." -ForegroundColor Green

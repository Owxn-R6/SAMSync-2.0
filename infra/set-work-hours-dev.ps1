<#
.SYNOPSIS
    Keeps the user-facing dev apps warm during working hours, without a full Bicep redeploy.

.DESCRIPTION
    Each app gets two scale rules:
      - http-requests: the normal "wake on a request" rule, so the apps still work out of hours.
      - work-hours:    a KEDA cron rule that holds one replica from -Start to -End in -TimeZone.
    minReplicas stays 0, so outside the window the apps scale to zero as before.

    Changing the scale rules creates a new revision of each app (a restart of a few seconds).
    The same rules are in infra/main.bicep (keepWarmDuringWorkHours), so a later full deploy keeps them.
    KEEP IN STEP with the httpScaleRule and workHoursScaleRule variables in infra/main.bicep.

    Use -Off to go back to the http-requests rule alone (scale to zero all day).

.EXAMPLE
    .\set-work-hours-dev.ps1
.EXAMPLE
    .\set-work-hours-dev.ps1 -Start '0 7 * * *' -End '0 19 * * *'   # every day, weekends too
.EXAMPLE
    .\set-work-hours-dev.ps1 -Off
#>
[CmdletBinding()]
param(
    [string]$ResourceGroup = 'rg-samsync-orbit-dev-eu',
    [string[]]$Apps = @('ca-samsync-api-dev', 'ca-samsync-site-dev', 'ca-orbit-api-dev', 'ca-orbit-site-dev', 'ca-admin-dev'),
    [string]$TimeZone = 'Europe/London',
    [string]$Start = '0 7 * * 1-5',
    [string]$End = '0 19 * * 1-5',
    [switch]$Off
)

$ErrorActionPreference = 'Stop'

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw 'Azure CLI (az) is not installed or not on PATH.'
}
az account show --only-show-errors -o none 2>$null
if ($LASTEXITCODE -ne 0) {
    throw 'Not signed in to Azure. Run: az login'
}

$httpRule = [ordered]@{
    name = 'http-requests'
    http = [ordered]@{ metadata = [ordered]@{ concurrentRequests = '10' } }
}
$cronRule = [ordered]@{
    name   = 'work-hours'
    custom = [ordered]@{
        type     = 'cron'
        metadata = [ordered]@{
            timezone        = $TimeZone
            start           = $Start
            end             = $End
            desiredReplicas = '1'
        }
    }
}
$rules = @($httpRule)
if (-not $Off) { $rules += $cronRule }

$bodyFile = Join-Path ([System.IO.Path]::GetTempPath()) "samsync-work-hours-$PID.json"
try {
    foreach ($app in $Apps) {
        $json = az containerapp show -g $ResourceGroup -n $app --only-show-errors `
            --query "{id:id, min:properties.template.scale.minReplicas, max:properties.template.scale.maxReplicas}" -o json 2>$null
        if ($LASTEXITCODE -ne 0 -or -not $json) {
            Write-Host "  skip  $app (not found in $ResourceGroup)" -ForegroundColor DarkGray
            continue
        }
        $current = $json | ConvertFrom-Json
        $min = if ($null -ne $current.min) { [int]$current.min } else { 0 }
        $max = if ($null -ne $current.max) { [int]$current.max } else { 1 }

        # PATCH only template.scale. Container Apps merges it into the existing app, so the
        # image, environment variables, secrets and ingress are left as they are.
        $body = [ordered]@{
            properties = [ordered]@{
                template = [ordered]@{
                    scale = [ordered]@{
                        minReplicas = $min
                        maxReplicas = $max
                        rules       = @($rules)
                    }
                }
            }
        }
        $body | ConvertTo-Json -Depth 10 | Set-Content -Path $bodyFile -Encoding utf8

        $url = "https://management.azure.com$($current.id)?api-version=2024-03-01"
        az rest --method patch --url $url --body "@$bodyFile" --headers 'Content-Type=application/json' --only-show-errors -o none
        if ($LASTEXITCODE -ne 0) {
            throw "Updating the scale rules of $app failed."
        }
        $state = if ($Off) { 'scale to zero all day' } else { "warm $Start to $End ($TimeZone)" }
        Write-Host "  done  $app  min=$min max=$max, $state" -ForegroundColor Green
    }
}
finally {
    Remove-Item -Path $bodyFile -ErrorAction SilentlyContinue
}

Write-Host ''
Write-Host 'Check one app with:' -ForegroundColor Gray
Write-Host "  az containerapp show -g $ResourceGroup -n $($Apps[0]) --query properties.template.scale -o jsonc" -ForegroundColor Gray

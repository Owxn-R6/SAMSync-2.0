# Self-check for migration-plan.ps1. Touches no database.  powershell -File db\test-migration-plan.ps1
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'migration-plan.ps1')

function Assert-Plan($Plan, [string]$Expected, [string]$What) {
    $got = ($Plan | ForEach-Object { "$($_.Name):$($_.Action)$(if ($_.Changed) { '!' })" }) -join ' '
    if ($got -ne $Expected) { throw "$What - expected '$Expected', got '$got'" }
    Write-Host "ok  $What"
}

$scripts = @(
    [pscustomobject]@{ Name = 'a.sql'; Path = 'a.sql'; Checksum = '1' },
    [pscustomobject]@{ Name = 'b.sql'; Path = 'b.sql'; Checksum = '2' }
)
$history = ConvertFrom-MigrationHistory 'a.sql=1'

Assert-Plan (Get-MigrationPlan $scripts @{}) 'a.sql:Run b.sql:Run' 'a database with no history runs everything'
Assert-Plan (Get-MigrationPlan $scripts $history) 'a.sql:Skip b.sql:Run' 'recorded scripts are skipped'
Assert-Plan (Get-MigrationPlan $scripts (ConvertFrom-MigrationHistory 'a.sql=old;b.sql=2')) 'a.sql:Skip! b.sql:Skip' 'a changed script is flagged, not re-run'
Assert-Plan (Get-MigrationPlan $scripts $history -Force) 'a.sql:Run b.sql:Run' '-Force runs recorded scripts again'
Assert-Plan (Get-MigrationPlan $scripts $history -Baseline) 'a.sql:Record b.sql:Record' '-Baseline records without running'

$temp = [IO.Path]::GetTempFileName()
try {
    [IO.File]::WriteAllText($temp, "x`ny`n"); $lf = Get-ScriptChecksum $temp
    [IO.File]::WriteAllText($temp, "x`r`ny`r`n")
    if ((Get-ScriptChecksum $temp) -ne $lf) { throw 'line endings changed the checksum' }
    Write-Host 'ok  line endings do not change the checksum'
} finally { Remove-Item $temp }

$folder = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
New-Item -ItemType Directory -Path $folder, (Join-Path $folder 'ops') | Out-Null
try {
    foreach ($name in '010_c.sql', '002_b.sql', '001_a.sql', 'notes.sql', 'ops\003_x.sql') { [IO.File]::WriteAllText((Join-Path $folder $name), '') }
    $got = (Get-NumberedScripts $folder | Split-Path -Leaf) -join ' '
    if ($got -ne '001_a.sql 002_b.sql 010_c.sql') { throw "wrong scripts or order: $got" }
    Write-Host 'ok  numbered scripts are found in order'
    [IO.File]::WriteAllText((Join-Path $folder '002_again.sql'), '')
    $failed = $false; try { Get-NumberedScripts $folder | Out-Null } catch { $failed = $true }
    if (-not $failed) { throw 'a duplicate number was accepted' }
    Write-Host 'ok  a duplicate number is refused'
} finally { Remove-Item -Recurse -Force $folder }

# Self-check for test-env.ps1 (issue #483): two ports run side by side, and stopping one leaves the other.
# Needs what test-env.ps1 needs (Docker, or PostgreSQL in $env:PGBIN).  powershell -File scripts\test-test-env.ps1
$ErrorActionPreference = 'Stop'
$env_ = Join-Path $PSScriptRoot 'test-env.ps1'

function Get-FreePort { $l = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0); $l.Start(); $p = $l.LocalEndpoint.Port; $l.Stop(); $p }
function Test-Listening([int]$Port) { try { $c = [Net.Sockets.TcpClient]::new('localhost', $Port); $c.Dispose(); $true } catch { $false } }
function Assert-True([bool]$Ok, [string]$What) { if (-not $Ok) { throw "FAILED: $What" }; Write-Host "ok  $What" }

$a = Get-FreePort; $b = Get-FreePort
while ($b -eq $a) { $b = Get-FreePort }
$dataA = Join-Path ([IO.Path]::GetTempPath()) "samsync-test-pg-$a"
try {
    & $env_ -Port $a | Out-Null
    & $env_ -Port $b | Out-Null
    Assert-True ((Test-Listening $a) -and (Test-Listening $b)) "two ports ($a, $b) run at once"
    Assert-True ($env:SAMSYNC_TEST_PG -like "*Port=$b*") 'the settings point at the last port started'

    & $env_ -Stop -Port $a | Out-Null
    Assert-True (-not (Test-Listening $a)) "stopping $a stops it"
    Assert-True (-not (Test-Path $dataA)) "stopping $a removes its data folder"
    Assert-True (Test-Listening $b) "stopping $a leaves $b running"
}
finally {
    & $env_ -Stop -Port $a | Out-Null
    & $env_ -Stop -Port $b | Out-Null
}
Assert-True (-not (Test-Listening $b)) "stopping $b stops it"

# Starts what the tests need and can't make themselves, then sets and prints the settings that point the tests at it:
#   SAMSYNC_TEST_PG and ORBIT_TEST_PG  a throwaway PostgreSQL 16 with citext and pgcrypto, as CI has
#   FLEXERA_TEST_CHROMIUM              a Chrome or Edge for the Flexera collectors' browser tests
# Without them those tests fail and say so; they never pass unchecked.
# PostgreSQL comes from Docker (the postgres:16 image CI uses) when it's installed, otherwise from PostgreSQL's own programs in
# $env:PGBIN or on the PATH. It listens only on this machine, trusts local sign-ins (no password), and its data is thrown away.
# Run from PowerShell (the settings stay in that window):  ./scripts/test-env.ps1        Stop it:  ./scripts/test-env.ps1 -Stop
# Each port gets its own container and data folder, so runs on different ports don't collide; stop one with the same -Port.
param([int]$Port = 5433, [switch]$Stop)
$ErrorActionPreference = 'Stop'
$name = "samsync-test-pg-$Port"
$data = Join-Path ([IO.Path]::GetTempPath()) $name
$docker = Get-Command docker -ErrorAction SilentlyContinue
$initdb = Get-Command initdb -ErrorAction SilentlyContinue
$bin = @($env:PGBIN, $(if ($initdb) { Split-Path $initdb.Source })) | Where-Object { $_ -and (Get-ChildItem $_ -Filter 'initdb*' -ErrorAction SilentlyContinue) } | Select-Object -First 1

if ($Stop) {
  if ($docker) { docker rm -f $name 2>$null | Out-Null }
  if ($bin -and (Test-Path $data)) { & "$bin/pg_ctl" -D $data stop -m fast | Out-Null; Remove-Item $data, "$data.log" -Recurse -Force -ErrorAction SilentlyContinue }
  "Stopped the throwaway PostgreSQL on port $Port."; return
}

if ($docker) {
  if (-not (docker ps -q -f "name=^$name$")) {
    docker run -d --rm --name $name -e POSTGRES_HOST_AUTH_METHOD=trust -p "127.0.0.1:${Port}:5432" postgres:16 | Out-Null
    if ($LASTEXITCODE) { throw 'Docker could not start postgres:16. Is Docker Desktop running?' }
  }
  $psql = { param($sql) docker exec $name psql -U postgres -tAc $sql }
  $ready = { docker exec $name pg_isready -U postgres -h localhost | Out-Null; $LASTEXITCODE -eq 0 }
} elseif ($bin) {
  if (-not (Test-Path $data)) {
    & "$bin/initdb" -D $data -U postgres -A trust -E UTF8 --locale=C | Out-Null
    Add-Content "$data/postgresql.conf" "listen_addresses='localhost'`nport=$Port" -Encoding ascii
  }
  # Started on its own: the server would otherwise hold this script's output open and it would never finish
  $hidden = if ($IsWindows -ne $false) { @{ WindowStyle = 'Hidden' } } else { @{} }
  $ready = { & "$bin/pg_isready" -h localhost -p $Port | Out-Null; $LASTEXITCODE -eq 0 }
  if (-not (& $ready)) { Start-Process "$bin/pg_ctl" -ArgumentList "-D `"$data`" -l `"$data.log`" start" @hidden }
  $psql = { param($sql) & "$bin/psql" -h localhost -p $Port -U postgres -tAc $sql }
} else {
  throw 'No PostgreSQL to start: install Docker Desktop (recommended), or PostgreSQL 16 and set $env:PGBIN to its bin folder.'
}

foreach ($i in 1..30) { if (& $ready) { break }; Start-Sleep 1 }
if (-not (& $ready)) { throw "PostgreSQL did not start on port $Port." }
# The db scripts need both; some builds (e.g. pip's pgserver) leave the contrib modules out
$have = & $psql "SELECT count(*) FROM pg_available_extensions WHERE name IN ('citext', 'pgcrypto')"
if ("$have".Trim() -ne '2') { throw 'This PostgreSQL has no citext or pgcrypto, which the db scripts need. Use Docker, or a full PostgreSQL 16 install.' }

$env:SAMSYNC_TEST_PG = $env:ORBIT_TEST_PG = "Host=localhost;Port=$Port;Username=postgres"
"Throwaway PostgreSQL 16 is running on port $Port. These are set in this window:"
"  `$env:SAMSYNC_TEST_PG = '$env:SAMSYNC_TEST_PG'"
"  `$env:ORBIT_TEST_PG = '$env:ORBIT_TEST_PG'"
$chromium = @("$env:ProgramFiles\Google\Chrome\Application\chrome.exe", "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
  '/usr/bin/google-chrome', '/usr/bin/chromium', '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome') | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($chromium) { $env:FLEXERA_TEST_CHROMIUM = $chromium; "  `$env:FLEXERA_TEST_CHROMIUM = '$chromium'" }
else { Write-Warning 'No Chrome or Edge found: set FLEXERA_TEST_CHROMIUM to one, or the Flexera browser tests will fail.' }
'Now run: dotnet test SamSync.sln   and/or   orbit/build.ps1'

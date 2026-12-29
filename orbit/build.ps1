# Builds ORBIT (new): checks the page, runs every test, then makes the desktop app in .\app and the Azure version in .\app-azure. If anything fails, the last working ones are left alone.
# Needs Microsoft's .NET 10 developer kit (SDK).
# Run:  powershell -ExecutionPolicy Bypass -File build.ps1            (add -NoDemo to leave out the made-up Snow Atlas, or -AzureOnly to leave the desktop app alone)
param([switch]$NoDemo, [switch]$AzureOnly)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot; $out = Join-Path $root 'app'; $new = Join-Path $root 'obj\publish'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_NOLOGO = '1'
$dotnet = @("$env:ProgramFiles\dotnet\dotnet.exe", (Get-Command dotnet -ErrorAction SilentlyContinue).Source) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $dotnet) { throw "Not built: the .NET 10 developer kit isn't installed on this PC." }
if (-not $AzureOnly -and (Get-Process Orbit -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$out\Orbit.exe" })) { throw 'Not built: ORBIT (new) is open. Close it first.' }

# 1. Every page file has to be listed in index.html, and every file listed there has to exist
$pages = Join-Path $root 'web\northstar'
$listed = [regex]::Matches([IO.File]::ReadAllText("$pages\index.html"), '(?:src|href)="([^".][^"]*\.(?:js|css))"') | ForEach-Object { $_.Groups[1].Value }
$there = Get-ChildItem $pages -Recurse -File -Include *.js, *.css | ForEach-Object { $_.FullName.Substring($pages.Length + 1).Replace('\', '/') }
$odd = Compare-Object @($listed) @($there) | ForEach-Object { "$($_.InputObject) ($(if ($_.SideIndicator -eq '<=') { 'listed in index.html, but the file is missing' } else { 'not listed in index.html' }))" }
if ($odd) { throw "Not built: $($odd -join '; ')" }

# 2. Open the page in a hidden Edge and make sure the sign-in form really appears. Edge also names any file with a mistake in it
$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($edge) {
  $tmp = Join-Path $env:TEMP ('orbit-check-' + [guid]::NewGuid().ToString('N')); New-Item -ItemType Directory $tmp | Out-Null
  $page = ([Uri]"$root\web\northstar\index.html").AbsoluteUri
  $run = Start-Process $edge -PassThru -WindowStyle Hidden -RedirectStandardOutput "$tmp\page.txt" -RedirectStandardError "$tmp\log.txt" `
    -ArgumentList '--headless', '--disable-gpu', '--no-first-run', '--enable-logging=stderr', "--user-data-dir=`"$tmp\profile`"", '--virtual-time-budget=3000', '--dump-dom', $page
  # Edge's helper programs can hold the file a little longer, so read it while shared and wait for the end of the page
  $dom = ''; $stop = (Get-Date).AddSeconds(30)
  while ($dom -notmatch '</html>' -and (Get-Date) -lt $stop) {
    Start-Sleep -Milliseconds 300
    $fs = New-Object IO.FileStream "$tmp\page.txt", 'Open', 'Read', 'ReadWrite'; $sr = New-Object IO.StreamReader $fs; $dom = $sr.ReadToEnd(); $sr.Close()
  }
  if (-not $run.WaitForExit(5000)) { $run.Kill() }
  $seen = [regex]::Replace($dom, '(?s)<script.*?</script>', '')   # what is on screen, without the code itself
  $slips = Get-Content "$tmp\log.txt" -Encoding UTF8 | Where-Object { $_ -match 'CONSOLE' -and $_ -match 'Uncaught' } | ForEach-Object { $_ -replace '^.*?CONSOLE[^"]*', '' -replace 'file:///.*?/northstar/', '' }
  try { Remove-Item $tmp -Recurse -Force -ErrorAction Stop } catch { }
  if ($slips) { throw "Not built: there's a mistake in the page code.`n$($slips -join "`n")" }
  if ($seen -notmatch 'id="signin"') { throw "Not built: the sign-in page didn't load, so there's a mistake in web\northstar." }
  "Page check passed: $(@($listed).Count) files, no mistakes, and the sign-in page loads"
} else { throw "Not built: Edge wasn't found, so the page can't be checked. Install Microsoft Edge." }

# The page code that can be tested without a browser. It needs Node.js
if (Get-Command node -ErrorAction SilentlyContinue) {
  foreach ($t in 'ask-rules', 'ask-answers', 'service-score', 'technical-health', 'customer-health', 'logos', 'team-day', 'raise-case', 'samsync-page', 'real-data', 'how-it-flows', 'customer-list', 'team-tables', 'customer-journey', 'light', 'contrast', 'beta', 'technical-actions', 'sow', 'health-pack', 'places', 'sign-in', 'ahead', 'phone', 'monday', 'menu', 'meeting-brief') { & node "$root\tests\$t.test.js"; if ($LASTEXITCODE) { throw 'Not built: a test of the page code failed.' } }
} else { throw "Not built: Node.js wasn't found, so the page code can't be tested. Install Node.js 22 or later." }

# 3. Build everything, then run every test. The database ones need ORBIT_TEST_PG: ..\scripts\test-env.ps1 starts a throwaway PostgreSQL and sets it
& $dotnet build "$root\Orbit.slnx" -c Release -v quiet
if ($LASTEXITCODE) { throw "Not built: there's a mistake in the code (see above)." }
$tests = & $dotnet run --project "$root\tests\Orbit.Tests" -c Release --no-build
if ($LASTEXITCODE) { $tests | Where-Object { $_ -cmatch '  FAIL  ' }; throw "Not built: a test failed." }
"Tests: $($tests | Select-Object -Last 1)"

# 4. Publish each to one side first, then swap it in. The Azure version runs on Windows or Linux
$demo = "-p:Demo=$(if ($NoDemo) { 'false' } else { 'true' })"; $azure = Join-Path $root 'app-azure'; $newAzure = Join-Path $root 'obj\publish-azure'
if (Test-Path $newAzure) { Remove-Item $newAzure -Recurse -Force }
& $dotnet publish "$root\src\Orbit.Web" -c Release -o $newAzure -v quiet $demo
if ($LASTEXITCODE -or -not (Test-Path "$newAzure\Orbit.Web.dll")) { throw 'Not built: publishing the Azure version failed.' }
if (Test-Path $azure) { Remove-Item $azure -Recurse -Force }
Move-Item $newAzure $azure
"Built $azure ($([Math]::Round((Get-ChildItem $azure -Recurse -File | Measure-Object Length -Sum).Sum / 1MB, 1)) MB in all)"
if ($AzureOnly) { return }
if (Test-Path $new) { Remove-Item $new -Recurse -Force }
& $dotnet publish "$root\src\Orbit.Desktop" -c Release -o $new -v quiet $demo
if ($LASTEXITCODE -or -not (Test-Path "$new\Orbit.exe")) { throw 'Not built: publishing failed.' }
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
Move-Item $new $out
"Built $out\Orbit.exe ($([Math]::Round((Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB, 1)) MB in all)"

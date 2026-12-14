# Collects technical health from every Snow Atlas customer and writes the scores for ORBIT's screens.
#   Demo:  powershell -ExecutionPolicy Bypass -File Run-TechHealth.ps1 -Demo     (starts the fake Snow Atlas and ServiceNow, then stops them)
# Output: web\data\tech-health.json, next to the pages. For demos only: ORBIT itself uses the C# engine in src\Orbit.Core.
param([switch]$Demo, [string]$Config = '')
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
Import-Module (Join-Path $here 'SnowAtlas.psm1') -Force
Import-Module (Join-Path $here 'TechHealth.psm1') -Force
if (-not $Config) { $Config = Join-Path $here $(if ($Demo) { 'customers.demo.json' } else { 'customers.json' }) }
$cfg = Get-Content $Config -Raw | ConvertFrom-Json
$life = Get-Content (Join-Path (Split-Path $here) 'src\Orbit.Core\agent-lifecycle.json') -Raw | ConvertFrom-Json   # Flexera's agent support dates

Import-Module (Join-Path $here 'ServiceNow.psm1') -Force
$fakes = @()
if ($Demo) {
  # Fakes left over from an earlier run would serve old demo data: stop them first, then start fresh ones
  Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -match 'Fake(Atlas|ServiceNow)\.ps1' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
  foreach ($s in 'fake-atlas\FakeAtlas.ps1', 'fake-servicenow\FakeServiceNow.ps1') {
    $fakes += Start-Process powershell -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$(Join-Path $here $s)`"" -WindowStyle Hidden -PassThru
  }
  for ($i = 0; $i -lt 60; $i++) { try { Invoke-RestMethod 'http://localhost:8796/extender/Extender_version.json' -TimeoutSec 2 | Out-Null; break } catch { Start-Sleep -Milliseconds 500 } }
  for ($i = 0; $i -lt 60; $i++) { try { Invoke-WebRequest 'http://localhost:8797/api/now/table/customer_account' -UseBasicParsing -TimeoutSec 2 | Out-Null; break } catch { if ($_.Exception.Response) { break }; Start-Sleep -Milliseconds 500 } }
}
try {
  $t0 = Get-Date
  # 1. Collect a snapshot per customer (a failing customer doesn't stop the others)
  $snaps = foreach ($c in $cfg.customers) {
    $cust = [pscustomobject]@{ id = $c.id; name = $c.name; baseUrl = $c.baseUrl; tenantId = $c.tenantId; clientId = $c.clientId; secret = $(if ($Demo) { $c.clientId.Replace("demo-", "demo-secret-") } else { $c.secret }); extenderVersionUrl = $cfg.extenderVersionUrl; spacingMs = $(if ($Demo) { 0 } else { 500 }) }
    try { Get-AtlasTechSnapshot $cust $(if ($c.reportingDays) { [int]$c.reportingDays } else { [int]$cfg.reportingDays }) -WithAgents }
    catch { [ordered]@{ id = $c.id; name = $c.name; platform = 'Snow Atlas'; errors = [ordered]@{ inventory = "Couldn't collect: $($_.Exception.Message)" } } }
  }
  # 2. Fleet-wide rules: which agent versions are current, and which Extender releases exist
  $credit = Get-AgentCredit $snaps
  $seen = @($snaps | ForEach-Object { @($_.extenders) } | Where-Object { $_ -and $_.release } | ForEach-Object { $_.release }) + @($snaps | Where-Object { $_.latestExtender } | ForEach-Object { $_.latestExtender })
  # 3. Score each customer against its own check-in target
  $scores = @(foreach ($s in $snaps) {
    $c = $cfg.customers | Where-Object { $_.id -eq $s.id } | Select-Object -First 1
    $target = $(if ($c.targetPct) { [int]$c.targetPct } else { [int]$cfg.defaultTargetPct })
    $h = Get-TechHealth $s $target $credit $seen $life
    # The customer's open ServiceNow cases, matched by its ServiceNow ID (account number)
    if ($cfg.serviceNow) { $sn = Get-SnCustomerCases $cfg.serviceNow ([string]$c.serviceNowId); $h.serviceNowId = $(if ($sn.account) { $sn.account } else { $c.serviceNowId }); $h.serviceNowSysId = $sn.sysId; $h.serviceNowName = $sn.accountName; $h.cases = @($sn.cases); $h.casesError = $sn.error }
    $h
  })
  # 4. Trend: keep one score per customer per day (90 days) and compare with a week ago
  $histFile = Join-Path $here 'data\tech-history.json'; New-Item -ItemType Directory -Force (Split-Path $histFile) | Out-Null
  $hist = @{}; if (Test-Path $histFile) { (Get-Content $histFile -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $hist[$_.Name] = @($_.Value) } }
  $today = (Get-Date).ToString('yyyy-MM-dd')
  foreach ($s in $scores) {
    if ($null -eq $s.score) { continue }
    $h = @(@($hist[$s.id]) | Where-Object { $_ -and $_.d -ne $today }) + @([pscustomobject]@{ d = $today; s = $s.score })
    $hist[$s.id] = @($h | Select-Object -Last 90)
    $wk = @($hist[$s.id] | Where-Object { ((Get-Date).Date - [datetime]$_.d).Days -ge 6 } | Select-Object -Last 1)
    $s.trend = $(if ($wk.Count) { $s.score - [int]$wk[0].s } else { $null })
  }
  ($hist | ConvertTo-Json -Depth 4 -Compress) | Set-Content $histFile -Encoding UTF8
  # 5. Write the result for the screens
  $out = [ordered]@{ generatedAt = (Get-Date).ToUniversalTime().ToString('o'); demo = [bool]$Demo; platform = 'Snow Atlas'
    rules = [ordered]@{ defaultTargetPct = [int]$cfg.defaultTargetPct; reportingDays = [int]$cfg.reportingDays; currentAgents = $credit.current; halfAgents = $credit.half
      agentLifecycle = [ordered]@{ checked = $life.checked; source = $life.source; lines = $life.lines } }
    customers = @($scores | Sort-Object { if ($null -eq $_.score) { 999 } else { $_.score } }) }
  $json = $out | ConvertTo-Json -Depth 8
  $utf8 = New-Object Text.UTF8Encoding $false
  foreach ($dest in @(Join-Path (Split-Path $here) 'web\data')) {
    New-Item -ItemType Directory -Force $dest | Out-Null; [IO.File]::WriteAllText((Join-Path $dest 'tech-health.json'), $json, $utf8)
  }
  "Scored $($scores.Count) customers in {0:N1}s" -f ((Get-Date) - $t0).TotalSeconds
  $scores | ForEach-Object { '{0,-22} {1,4}  {2,-6} {3}% reporting (target {4}%)  fixes: {5}' -f $_.name, $_.score, $_.band, $_.reportingPct, $_.target, @($_.fixes).Count }
} finally { foreach ($p in $fakes) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }

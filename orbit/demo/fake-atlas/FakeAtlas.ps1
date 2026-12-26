# FAKE SNOW ATLAS API (demo data only). Pretends to be https://<region>.snowsoftware.io for the calls ORBIT makes, with
# the same addresses, sign-in, paging, filters and response shapes, filled with the fictional customers in scenarios.json.
# ORBIT's real connector talks to it exactly as it would to Snow Atlas, so going live is just a real address and key.
#
# KEEP IN STEP: src\Orbit.Core\MadeUpAtlas.cs, the one ORBIT itself uses. This copy is only for Run-TechHealth.ps1
# Run:  powershell -ExecutionPolicy Bypass -File FakeAtlas.ps1            (listens on http://localhost:8796, localhost only)
param([int]$Port = 8796, [int]$ParentPid = 0)   # ParentPid: stop when that program closes (ORBIT passes its own)
$ErrorActionPreference = 'Stop'
$scen = Get-Content (Join-Path $PSScriptRoot 'scenarios.json') -Raw | ConvertFrom-Json
$now = (Get-Date).ToUniversalTime()
$iso = { param($d) $d.ToString('yyyy-MM-ddTHH:mm:ssZ') }

# ---------------------------------------------------------------- the demo estate, built once (same every run)
function New-Rng([string]$Seed) { $h = 0; foreach ($c in $Seed.ToCharArray()) { $h = ($h * 31 + [int]$c) % 2147483647 }; New-Object Random ([int]$h) }
# A system that really can run that agent. It comes from where the device is in the list, not a random number, so the scores stay as they were
function Get-MadeUpSystem([int]$I, [string]$Version) { $at = $I * 37 % 100
  if ($at -lt 58) { 'Microsoft Windows 11 Enterprise' } elseif ($at -lt 74) { 'Microsoft Windows Server 2022 Standard' } elseif ($at -lt 82) { $(if ($Version -like '26.*') { 'Microsoft Windows Server 2019 Standard' } else { 'Microsoft Windows Server 2012 R2 Standard' }) }
  elseif ($at -lt 91) { 'macOS 15.2' } else { 'Red Hat Enterprise Linux 9.4' } }
$estate = @{}
foreach ($t in $scen.tenants) {
  $rng = New-Rng $t.tenant
  $mix = @($t.agents.PSObject.Properties | ForEach-Object { [pscustomobject]@{ v = $_.Name; share = [double]$_.Value } })
  $pickVer = { $r = $rng.NextDouble(); $acc = 0.0; foreach ($m in $mix) { $acc += $m.share; if ($r -le $acc) { return $m.v } }; $mix[-1].v }
  $list = New-Object Collections.ArrayList
  $reporting = [int][Math]::Round($t.devices * $t.reportingPct / 100.0)
  $prefix = ($t.name -replace '[^A-Za-z]', '').Substring(0, 3).ToUpper()
  for ($i = 0; $i -lt $t.devices + $t.old90; $i++) {
    if ($i -lt $reporting) {
      # reporting: scanned within 7 days (the first one is the newest scan)
      $h = if ($i -eq 0) { [double]$t.newestScanHours } else { [double]$t.newestScanHours + $rng.NextDouble() * (168 - [double]$t.newestScanHours - 1) }
      $st = 'Active'
    } elseif ($i -lt $t.devices) { $h = 24 * (8 + $rng.NextDouble() * 70); $st = 'Active' }        # not reporting: 8-78 days
    else { $h = 24 * (95 + $rng.NextDouble() * 150); $st = $(if ($rng.NextDouble() -lt 0.5) { 'Quarantined' } else { 'Active' }) }   # 90+ days, should be cleaned up
    $v = & $pickVer
    if ($t.unixPct -and $rng.NextDouble() -lt [double]$t.unixPct) { $v = $t.unixAgent; $os = 'IBM AIX 7.3' } else { $os = Get-MadeUpSystem $i $v }
    [void]$list.Add([pscustomobject]@{ id = [guid]::NewGuid().ToString(); hostName = ('{0}-{1:D5}' -f $prefix, $i); status = $st
      lastScanDate = $now.AddHours(-$h); clientVersion = ('{0}.{1}' -f $v, $rng.Next(0, 4)); operatingSystem = $os; organizationId = $t.tenant })
  }
  $estate[$t.tenant] = @{ t = $t; computers = $list }
}

# ---------------------------------------------------------------- helpers
function Send-Json($Ctx, $Obj, [int]$Code = 200) {
  $b = [Text.Encoding]::UTF8.GetBytes(($Obj | ConvertTo-Json -Depth 8 -Compress))
  $Ctx.Response.StatusCode = $Code; $Ctx.Response.ContentType = 'application/json; charset=utf-8'
  $Ctx.Response.OutputStream.Write($b, 0, $b.Length); $Ctx.Response.Close()
}
function ConvertTo-B64Url([string]$S) { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($S)).TrimEnd('=').Replace('+', '-').Replace('/', '_') }
function Get-TenantFromToken($Ctx) {
  $a = [string]$Ctx.Request.Headers['Authorization']; if ($a -notmatch '^Bearer (.+)$') { return $null }
  try { $p = $Matches[1].Split('.')[1].Replace('-', '+').Replace('_', '/'); while ($p.Length % 4) { $p += '=' }
    $c = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($p)) | ConvertFrom-Json
    if ([long]$c.exp -lt [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()) { return $null }; $estate[[string]$c.tenant] } catch { $null }
}
# Snow Atlas filters look like: (status -eq "Active") -and (lastScanDate -ge 2026-12-04T10:00:00Z)
# Like the real one it refuses bad syntax: brackets are needed once there's -and, and a date in quotes is a string
function Test-Filter($Item, [string]$Filter) {
  if (-not $Filter) { return $true }
  $clauses = @($Filter -split '\s+-and\s+')
  foreach ($clause in $clauses) {
    $pattern = if ($clauses.Count -gt 1) { '^\s*\(\s*(\w+)\s+-(eq|ne|ge|gt|le|lt|contains)\s+("[^"]*"|[^\s"()]+)\s*\)\s*$' } else { '^\s*(\w+)\s+-(eq|ne|ge|gt|le|lt|contains)\s+("[^"]*"|[^\s"()]+)\s*$' }
    if ($clause -notmatch $pattern) { throw "BAD_FILTER" }
    $f = $Matches[1]; $op = $Matches[2]; $raw = $Matches[3]; $quoted = $raw.StartsWith('"'); $val = $raw.Trim('"'); $x = $Item.$f
    if ($x -is [datetime]) {
      if ($quoted) { throw "BAD_FILTER" }
      $y = [datetime]::Parse($val, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AdjustToUniversal -bor [Globalization.DateTimeStyles]::AssumeUniversal)
    } else { $x = [string]$x; $y = $val }
    $ok = switch ($op) { 'eq' { $x -eq $y } 'ne' { $x -ne $y } 'ge' { $x -ge $y } 'gt' { $x -gt $y } 'le' { $x -le $y } 'lt' { $x -lt $y } 'contains' { ([string]$x) -like "*$y*" } }
    if (-not $ok) { return $false }
  }
  $true
}
function Get-Page($Ctx, $Items, [int]$DefaultSize = 100) {
  $q = $Ctx.Request.QueryString; $size = $DefaultSize; $num = 1
  if ($q['page_size']) { $size = [Math]::Min(1000, [Math]::Max(1, [int]$q['page_size'])) }
  if ($q['page_number']) { $num = [Math]::Max(1, [int]$q['page_number']) }
  $all = @($Items); $total = $all.Count
  $slice = @($all | Select-Object -Skip (($num - 1) * $size) -First $size)
  @{ items = $slice; pagination = @{ page_number = $num; page_size = $size; total_items = $total; total_pages = [int][Math]::Ceiling($total / [double]$size) } }
}

# ---------------------------------------------------------------- the server
$l = New-Object Net.HttpListener; $l.Prefixes.Add("http://localhost:$Port/"); $l.Start()
"Fake Snow Atlas listening on http://localhost:$Port ($($scen.tenants.Count) demo customers)"
while ($l.IsListening) {
  $wait = $l.BeginGetContext($null, $null)
  while (-not $wait.AsyncWaitHandle.WaitOne(2000)) { if ($ParentPid -and -not (Get-Process -Id $ParentPid -ErrorAction SilentlyContinue)) { $l.Close(); exit }
    if ($ParentPid -and ([DateTime]::UtcNow - $now).TotalHours -gt 6) { $l.Close(); exit } }   # its scan dates are fixed when it starts, so start afresh for the next reading
  $ctx = $l.EndGetContext($wait); $path = $ctx.Request.Url.AbsolutePath; $m = $ctx.Request.HttpMethod
  try {
    # Sign-in: OAuth2 client credentials, as Snow Atlas's identity service does it
    if ($path -eq '/idp/api/connect/token' -and $m -eq 'POST') {
      $body = (New-Object IO.StreamReader $ctx.Request.InputStream).ReadToEnd(); $f = @{}
      foreach ($kv in $body.Split('&')) { $p = $kv.Split('=', 2); if ($p.Count -eq 2) { $f[[uri]::UnescapeDataString($p[0])] = [uri]::UnescapeDataString($p[1].Replace('+', ' ')) } }
      $t = $scen.tenants | Where-Object { $_.clientId -eq $f['client_id'] -and $_.clientId.Replace('demo-', 'demo-secret-') -eq $f['client_secret'] } | Select-Object -First 1
      if ($f['grant_type'] -ne 'client_credentials' -or -not $t) { Send-Json $ctx @{ error = 'invalid_client' } 400; continue }
      $exp = [DateTimeOffset]::UtcNow.AddHours(1).ToUnixTimeSeconds()
      $tok = (ConvertTo-B64Url '{"alg":"none","typ":"JWT"}') + '.' + (ConvertTo-B64Url (@{ tenant = $t.tenant; exp = $exp; scope = 'sam.computer.r saas.connectors.r appmanagement.clients.r id.applications.r sam.containers.health.r' } | ConvertTo-Json -Compress)) + '.demo'
      Send-Json $ctx @{ access_token = $tok; token_type = 'Bearer'; expires_in = 3600; scope = 'api://snowsoftware.io/api' }; continue
    }
    # Flexera's public "latest Extender release" file
    if ($path -eq '/extender/Extender_version.json') { Send-Json $ctx @{ version = $scen.latestExtender }; continue }
    $e = Get-TenantFromToken $ctx
    if (-not $e) { Send-Json $ctx @{ error = 'unauthorized' } 401; continue }
    $t = $e.t
    # Like the real one: an application registration can be missing a permission, and only answers for its own tenant
    $need = $(if ($path -like '/api/sam/estate/*') { 'sam.computer.r' } elseif ($path -like '/idp/api/tenants/*') { 'id.applications.r' } elseif ($path -like '/api/appmanagement/*') { 'appmanagement.clients.r' } elseif ($path -like '/api/saas/*') { 'saas.connectors.r' } elseif ($path -like '/api/sam/containers/*') { 'sam.containers.health.r' } elseif ($path -like '/api/sam/v1/*') { 'sam.license.r' })
    if ($need -and $need -in @($t.missing)) { Send-Json $ctx @{ error = 'forbidden' } 403; continue }
    if ($path -match '/tenants/([^/]+)/' -and [uri]::UnescapeDataString($Matches[1]) -ne $t.tenant) { Send-Json $ctx @{ error = 'not found' } 404; continue }
    if ($path -eq '/api/sam/estate/v1/computers') {
      $q = $ctx.Request.QueryString; $items = @($e.computers | Where-Object { Test-Filter $_ $q['filter'] })
      if ($q['sort'] -match '^(\w+):(asc|desc)$') { $items = @($items | Sort-Object -Property $Matches[1] -Descending:($Matches[2] -eq 'desc')) }
      $pg = Get-Page $ctx $items 25
      $pg.items = @($pg.items | ForEach-Object { [ordered]@{ id = $_.id; hostName = $_.hostName; status = $_.status; lastScanDate = (& $iso $_.lastScanDate); clientVersion = $_.clientVersion; operatingSystem = $_.operatingSystem; organizationId = $_.organizationId } })
      Send-Json $ctx $pg; continue
    }
    if ($path -match '^/idp/api/tenants/([^/]+)/applications$') {
      $apps = @($t.extenders | ForEach-Object { [ordered]@{ id = "app-$($_.name)"; clientId = "cid-$($_.name)"; displayName = $_.name; applicationType = 'extender' } }) +
              @($t.containers | ForEach-Object { [ordered]@{ id = "app-$($_.name)"; clientId = "cid-$($_.name)"; displayName = $_.name; applicationType = 'containeragent' } }) +
              @([ordered]@{ id = 'app-orbit'; clientId = $t.clientId; displayName = 'ORBIT'; applicationType = 'client_credentials' })
      Send-Json $ctx @{ items = $apps }; continue
    }
    if ($path -match '^/api/appmanagement/tenants/([^/]+)/clients$') {
      $cl = @($t.extenders | ForEach-Object { [ordered]@{ identityId = "app-$($_.name)"; applicationType = 'extender'; disabled = [bool]$_.disabled
          lastHeartbeat = [ordered]@{ status = $_.status; version = "$($_.release)+build-113"; timestamp = (& $iso $now.AddHours(-[double]$_.heartbeatHours)) }
          moduleHeartbeats = @([ordered]@{ moduleName = 'Inventory'; heartbeat = [ordered]@{ status = $_.status; version = $_.release; timestamp = (& $iso $now.AddHours(-[double]$_.heartbeatHours)) } }) } })
      Send-Json $ctx @{ items = $cl }; continue
    }
    if ($path -eq '/api/saas/system-management/v1/connectors') {
      $co = @($t.connectors | ForEach-Object { [ordered]@{ id = "con-$($_.name)"; name = $_.name; connectorType = $_.type
          status = [ordered]@{ settingsStatus = [int]$_.settings; aggregationStatus = [int]$_.sync; lastAggregation = (& $iso $now.AddHours(-[double]$_.lastSyncHours))
            lastSettingsTest = (& $iso $now.AddHours(-[double]$_.lastSyncHours)); aggregationStatusMessage = [string]$_.message } } })
      Send-Json $ctx @{ items = $co }; continue
    }
    if ($path -eq '/api/sam/v1/licenses') {
      $li = @($t.licences | Where-Object { $_ } | ForEach-Object { [ordered]@{ id = $_.ref; productDescription = $_.product; sku = $_.ref; quantity = [int]$_.quantity; isSubscription = $true
          subscriptionValidFrom = (& $iso $now.AddDays(-[double]$_.startedDaysAgo)); subscriptionValidTo = (& $iso $now.AddDays([double]$_.endsInDays)); status = 'Active'; vendor = $_.vendor; applicationId = $_.application } })
      Send-Json $ctx @{ items = $li; pagination = @{ page_number = 1; total_pages = 1 } }; continue
    }
    # Issue #548: an application's compliance summary from its licences (KEEP IN STEP with MadeUpAtlas.cs)
    if ($path -match '^/api/sam/v1/compliance/summary/(.+)$') {
      $app = [uri]::UnescapeDataString($Matches[1]); $mine = @($t.licences | Where-Object { $_ -and $_.application -eq $app })
      $items = $(if ($mine.Count) { @([ordered]@{ applicationId = $app; licensesPurchased = [int]($mine | Measure-Object quantity -Sum).Sum; licenseRequirement = [int]($mine | Measure-Object inUse -Sum).Sum }) } else { @() })
      Send-Json $ctx @{ items = $items }; continue
    }
    if ($path -match '^/api/sam/containers/health/v1/connectors/(.+)$') {
      $cid = [uri]::UnescapeDataString($Matches[1]); $c = $t.containers | Where-Object { "cid-$($_.name)" -eq $cid } | Select-Object -First 1
      if ($c) { Send-Json $ctx @{ status = $c.status } } else { Send-Json $ctx @{ error = 'not found' } 404 }; continue
    }
    Send-Json $ctx @{ error = 'not found' } 404
  } catch {
    try { if ($_.Exception.Message -eq 'BAD_FILTER') { Send-Json $ctx @{ error = 'invalid filter' } 400 } else { Send-Json $ctx @{ error = $_.Exception.Message } 500 } } catch { }
  }
}

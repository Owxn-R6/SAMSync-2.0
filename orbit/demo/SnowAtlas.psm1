# SNOW ATLAS CONNECTOR (read-only). Collects everything the technical health score needs for one customer.
# Works the same against real Snow Atlas (https://<region>.snowsoftware.io) and ORBIT's fake one (http://localhost:8796).
# Every call is a GET except the sign-in. Counts, names of Extenders/connectors and agent versions only: no device names.

$script:Tokens = @{}

# Snow Atlas rate-limits by IP as well as by client, so calls are spaced out and a "slow down" (429) is waited out
function Invoke-AtlasRetry([scriptblock]$Call) {
  for ($try = 0; ; $try++) {
    try { return (& $Call) }
    catch {
      $c = 0; try { $c = [int]$_.Exception.Response.StatusCode } catch { }
      if ($c -ne 429 -or $try -ge 2) { throw }
      $wait = 10; try { $ra = 0; if ([int]::TryParse([string]$_.Exception.Response.Headers['Retry-After'], [ref]$ra) -and $ra -gt 0) { $wait = $ra } } catch { }
      if ($wait -gt 60) { throw }
      Start-Sleep -Seconds $wait
    }
  }
}

# Sign in with the customer's app registration (OAuth2 client credentials). Tokens are reused until 2 minutes before expiry.
function Get-AtlasToken($Cust) {
  $key = "$($Cust.id)|$($Cust.clientId)"; $c = $script:Tokens[$key]
  if ($c -and $c.expires -gt (Get-Date).AddMinutes(2)) { return $c.token }
  $body = 'grant_type=client_credentials&client_id=' + [uri]::EscapeDataString($Cust.clientId) + '&client_secret=' + [uri]::EscapeDataString($Cust.secret)
  try { $r = Invoke-AtlasRetry { Invoke-RestMethod -Method Post -Uri "$($Cust.baseUrl)/idp/api/connect/token" -Body $body -ContentType 'application/x-www-form-urlencoded' -UseBasicParsing -TimeoutSec 30 } }
  catch { $code = 0; try { $code = [int]$_.Exception.Response.StatusCode } catch { }; if ($code -in 400, 401) { throw 'BAD_CLIENT' }; throw }
  if (-not $r.access_token) { throw 'BAD_CLIENT' }
  $life = 3600; $n = 0; if ([int]::TryParse([string]$r.expires_in, [ref]$n) -and $n -gt 0) { $life = $n }
  $script:Tokens[$key] = @{ token = [string]$r.access_token; expires = (Get-Date).AddSeconds($life) }
  [string]$r.access_token
}

function Invoke-AtlasGet($Cust, [string]$PathQuery) {
  $tok = Get-AtlasToken $Cust
  $r = Invoke-AtlasRetry { Invoke-RestMethod -Uri "$($Cust.baseUrl)$PathQuery" -Headers @{ Authorization = "Bearer $tok"; Accept = 'application/json' } -UseBasicParsing -TimeoutSec 30 }
  if ($r -is [string]) { throw 'NOT_JSON' }
  if ($Cust.spacingMs) { Start-Sleep -Milliseconds $Cust.spacingMs }
  $r
}
function Get-AtlasItems($R) { @($(if ($R -is [array]) { $R } elseif ($R.PSObject.Properties['items']) { $R.items } elseif ($R.PSObject.Properties['value']) { $R.value } else { @() }) | Where-Object { $_ }) }
function Get-AtlasCount($Cust, [string]$Filter) {
  $q = '/api/sam/estate/v1/computers?page_size=1'; if ($Filter) { $q += '&filter=' + [uri]::EscapeDataString($Filter) }
  $r = Invoke-AtlasGet $Cust $q; if ($r.pagination -and $null -ne $r.pagination.total_items) { [int]$r.pagination.total_items } else { $null }
}
function Get-AtlasError($Err) {
  $code = 0; try { $code = [int]$Err.Exception.Response.StatusCode } catch { }
  $msg = [string]$Err.Exception.Message
  if ($msg -eq 'BAD_CLIENT') { return 'Client ID or secret not accepted.' }
  if ($code -in 401, 403) { return 'Not allowed: add this read permission to ORBIT''s app registration.' }
  if ($code -eq 404) { return 'Not found at this address.' }
  if ($code -eq 429) { return 'Snow Atlas asked ORBIT to slow down; tried again next time.' }
  if ($code) { return "Snow Atlas answered HTTP $code." }
  "Couldn't reach Snow Atlas: $msg"
}

# Everything the technical health score needs, for one customer. A part that can't be read is left $null with its reason.
function Get-AtlasTechSnapshot($Cust, [int]$ReportingDays = 7, [switch]$WithAgents) {
  $now = (Get-Date).ToUniversalTime(); $iso = { param($d) $d.ToString('yyyy-MM-ddTHH:mm:ssZ') }
  $s = [ordered]@{ id = $Cust.id; name = $Cust.name; platform = 'Snow Atlas'; checkedAt = (& $iso $now); errors = [ordered]@{} }
  # 1 + 2. Inventory: active devices, how many scanned in the last N days, devices unscanned for 90+ days, and the newest scan
  try {
    $s.total = Get-AtlasCount $Cust 'status -eq "Active"'
    # Counted for every window a customer can be set to, so changing the window never needs a new read. The score uses this customer's own
    $s.reportingDays = $ReportingDays; $s.seen = [ordered]@{}
    # CAREFUL: Snow Atlas's filter syntax: "-and" between brackets, and dates unquoted (a quoted date is a string, and it answers 400)
    foreach ($d in @(@(7, 14, 30) + $ReportingDays | Sort-Object -Unique)) { $s.seen["$d"] = Get-AtlasCount $Cust ('(status -eq "Active") -and (lastScanDate -ge ' + (& $iso $now.AddDays(-$d)) + ')') }
    $s.reporting = $s.seen["$ReportingDays"]
    $s.old90 = Get-AtlasCount $Cust ('lastScanDate -lt ' + (& $iso $now.AddDays(-90)))
    # Not every field can be sorted on: if Snow Atlas refuses this sort, the newest scan stays unknown and the counts are kept
    $s.newestScan = $null
    try {
      $n = @((Invoke-AtlasGet $Cust '/api/sam/estate/v1/computers?page_size=1&sort=lastScanDate:desc').items) | Select-Object -First 1
      $s.newestScan = $(if ($n) { [string]$n.lastScanDate } else { $null })
    } catch { }
  } catch { $s.errors.inventory = Get-AtlasError $_ }
  # 5. Agent versions (weekly): counts per major.minor from the most recently scanned active devices, up to 5,000
  if ($WithAgents) {
    try {
      $vers = @{}; $seen = 0
      for ($p = 1; $p -le 10; $p++) {
        $r = Invoke-AtlasGet $Cust ('/api/sam/estate/v1/computers?page_size=500&page_number=' + $p + '&sort=lastScanDate:desc&filter=' + [uri]::EscapeDataString('status -eq "Active"'))
        $page = @($r.items)
        # Unix agents have their own support dates, so they're counted apart (key "unix 7.3")
        foreach ($x in $page) { $m = [regex]::Match([string]$x.clientVersion, '^\s*(\d+)\.(\d+)'); if ($m.Success) {
            $k = "$($m.Groups[1].Value).$($m.Groups[2].Value)"; if ([string]$x.operatingSystem -match '(?i)\b(aix|solaris|hp-?ux|unix)\b') { $k = "unix $k" }
            $vers[$k] = [int]$vers[$k] + 1; $seen++ } }
        if ($page.Count -lt 500) { break }
      }
      $s.agents = $vers; $s.agentsChecked = $seen
    } catch { $s.errors.agents = Get-AtlasError $_ }
  }
  # 3. Extenders (the console's own API, undocumented): status, release and last heartbeat; named from the app registrations
  $apps = @()
  try { $apps = @(Get-AtlasItems (Invoke-AtlasGet $Cust "/idp/api/tenants/$($Cust.tenantId)/applications")) } catch { $s.errors.names = Get-AtlasError $_ }
  try {
    $names = @{}; foreach ($a in $apps) { $names[[string]$a.id] = [string]$a.displayName }
    $s.extenders = @(Get-AtlasItems (Invoke-AtlasGet $Cust "/api/appmanagement/tenants/$($Cust.tenantId)/clients") | Where-Object { [string]$_.applicationType -in 'extender', '0', '' } | ForEach-Object {
      $h = $_.lastHeartbeat; $v = ([string]$h.version).Trim(); $at = [string]$h.timestamp
      $d = [datetime]::MinValue; if ($at -and [datetime]::TryParse($at, [ref]$d) -and $d.Year -lt 2000) { $at = $null }   # "never" comes back as year 1
      [ordered]@{ name = $(if ($names[[string]$_.identityId]) { $names[[string]$_.identityId] } else { 'Extender' }); disabled = [bool]$_.disabled
        status = [string]$h.status; release = $(if ($v -match '^(\d+\.\d+(\.\d+)?)') { $Matches[1] } else { $null }); lastHeartbeat = $at } })
  } catch { $s.errors.extenders = Get-AtlasError $_ }
  try { $s.latestExtender = [string](Invoke-RestMethod $Cust.extenderVersionUrl -UseBasicParsing -TimeoutSec 15).version } catch { $s.latestExtender = $null }
  # 4. Connectors: SaaS/cloud (settings check + last sync), and container agents (health)
  $setNames = @('Verified', 'Verification failed', 'Testing', 'Verification internal failure', 'Unknown')
  $synNames = @('Running', 'Finished', 'Connection failure', 'Internal failure', 'Unknown')
  $word = { param($v, $list) $n = 0; if ($null -ne $v -and [int]::TryParse([string]$v, [ref]$n) -and $n -ge 0 -and $n -lt $list.Count) { $list[$n] } else { [string]$v } }
  $con = @()
  try {
    $con += @(Get-AtlasItems (Invoke-AtlasGet $Cust '/api/saas/system-management/v1/connectors') | ForEach-Object { $st = $_.status
      [ordered]@{ name = [string]$_.name; type = [string]$_.connectorType; kind = 'SaaS / cloud'; settings = (& $word $st.settingsStatus $setNames); sync = (& $word $st.aggregationStatus $synNames)
        lastSync = [string]$st.lastAggregation; message = $(if ($st.aggregationStatusMessage) { ([string]$st.aggregationStatusMessage).Substring(0, [Math]::Min(150, ([string]$st.aggregationStatusMessage).Length)) }); archived = [bool]($st.archived -or $st.deleted) } })
  } catch { $s.errors.connectors = Get-AtlasError $_ }
  foreach ($a in @($apps | Where-Object { $_.applicationType -eq 'containeragent' })) {
    $st = $(try { [string](Invoke-AtlasGet $Cust "/api/sam/containers/health/v1/connectors/$([uri]::EscapeDataString($a.clientId))").status } catch { 'Not readable' })
    $con += [ordered]@{ name = [string]$a.displayName; type = 'Container agent'; kind = 'Container'; settings = $null; sync = $st; lastSync = $null; message = $null; archived = $false }
  }
  if (-not $s.errors.connectors) { $s.connectors = $con }
  $s
}

# The connection test: signs in, then reads one page from each API ORBIT uses. Each step says what it found, or what to fix.
# state: ok | bad | skip (nothing there to read). must = ORBIT can't work without it
function Test-AtlasConnection($Cust) {
  $step = { param($name, $perm, $must, [scriptblock]$do)
    $r = [ordered]@{ name = $name; perm = $perm; must = $must; state = 'ok'; text = '' }
    try { $t = & $do; if ($null -eq $t) { $r.state = 'skip'; $r.text = 'None to read' } else { $r.text = [string]$t } }
    catch {
      $r.state = 'bad'; $code = 0; try { $code = [int]$_.Exception.Response.StatusCode } catch { }
      $r.text = $(if ($code -in 401, 403) { 'Not allowed. Add this read permission to the application registration in Snow Atlas.' } elseif ($code -eq 404 -and $perm -match 'clients|applications') { "Snow Atlas doesn't recognise this tenant ID." }
        elseif ($_.Exception.Message -eq 'NOT_JSON') { "That address answered, but it isn't Snow Atlas." } elseif (-not $code -and $_.Exception.Message -ne 'BAD_CLIENT') { "Couldn't reach Snow Atlas. Check the region and this PC's connection." } else { Get-AtlasError $_ })
    }
    $r }
  $list = { param($n, $one, $names) if (-not $n) { return $null }; "$n $one$(if ($n -ne 1) { 's' }): $((@($names) | Select-Object -First 4) -join ', ')$(if ($n -gt 4) { '…' })" }
  $script:Tokens.Remove("$($Cust.id)|$($Cust.clientId)")   # always a fresh sign-in, never a remembered one
  $first = & $step 'Sign in' '' $true { [void](Get-AtlasToken $Cust); 'Client ID and secret accepted' }
  $first; if ($first.state -ne 'ok') { return }
  & $step 'Devices and scans' 'sam.computer.r' $true { $n = Get-AtlasCount $Cust 'status -eq "Active"'; "$(([int]$n).ToString('N0', [Globalization.CultureInfo]::InvariantCulture)) active devices" }
  $script:apps = @()
  & $step 'Extender names' 'id.applications.r' $false { $script:apps = @(Get-AtlasItems (Invoke-AtlasGet $Cust "/idp/api/tenants/$([uri]::EscapeDataString($Cust.tenantId))/applications")); "$($script:apps.Count) application registrations" }
  & $step 'Extenders' 'appmanagement.clients.r' $false { $x = @(Get-AtlasItems (Invoke-AtlasGet $Cust "/api/appmanagement/tenants/$([uri]::EscapeDataString($Cust.tenantId))/clients") | Where-Object { [string]$_.applicationType -in 'extender', '0', '' })
    & $list $x.Count 'Extender' @($x | ForEach-Object { $i = [string]$_.identityId; ($script:apps | Where-Object { [string]$_.id -eq $i } | Select-Object -First 1).displayName } | Where-Object { $_ }) }
  & $step 'SaaS and cloud connectors' 'saas.connectors.r' $false { $x = @(Get-AtlasItems (Invoke-AtlasGet $Cust '/api/saas/system-management/v1/connectors')); & $list $x.Count 'connector' @($x | ForEach-Object { $_.name }) }
  & $step 'Container connectors' 'sam.containers.health.r' $false { $x = @($script:apps | Where-Object { $_.applicationType -eq 'containeragent' }); if (-not $x.Count) { return $null }
    [void](Invoke-AtlasGet $Cust "/api/sam/containers/health/v1/connectors/$([uri]::EscapeDataString($x[0].clientId))"); & $list $x.Count 'connector' @($x | ForEach-Object { $_.displayName }) }
}

Export-ModuleMember -Function Get-AtlasTechSnapshot, Get-AtlasToken, Test-AtlasConnection

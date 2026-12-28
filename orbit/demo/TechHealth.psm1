# TECHNICAL HEALTH SCORE (agreed 11 Dec 2026, see review\07-technical-health-score.md). Pure calculation: it takes a
# snapshot from a connector (e.g. SnowAtlas.psm1) and returns the score, its five parts, and what to fix (with points).

# The weights live here, in one place, so they can be tuned once real numbers come in
$script:W = [ordered]@{ coverage = 40; arriving = 5; extenders = 20; connectors = 25; agents = 10 }
$script:Bands = @{ green = 75; amber = 50 }

function Get-HoursSince([string]$When, [datetime]$Now) {
  if (-not $When) { return $null }; $d = [datetime]::MinValue
  if (-not [datetime]::TryParse($When, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AdjustToUniversal, [ref]$d)) { return $null }
  ($Now - $d).TotalHours
}
function ConvertTo-Ver([string]$V) { $p = @(($V -replace '[^\d.].*$', '').Split('.') | Where-Object { $_ -ne '' }) + @('0', '0', '0'); [version]('{0}.{1}.{2}' -f [int]$p[0], [int]$p[1], [int]$p[2]) }
function Format-Ago([double]$H) { if ($H -lt 1) { 'under an hour ago' } elseif ($H -lt 48) { "$([int][Math]::Floor($H)) hours ago" } else { "$([int][Math]::Floor($H / 24)) days ago" } }

# Which agent versions count as current, judged across EVERY customer: the two newest major.minor releases on at least 5%
# of all devices are current (full credit), the next one in wide use gets half, anything older none.
function Get-AgentVer([string]$Key) { $Key -replace '^unix ', '' }
function Get-AgentCredit($Snapshots) {
  $all = @{}; $tot = 0; $keys = @{}
  foreach ($s in $Snapshots) { if ($s.agents) { foreach ($k in $s.agents.Keys) { $v = Get-AgentVer $k; $keys[$k] = 1; $all[$v] = [int]$all[$v] + [int]$s.agents[$k]; $tot += [int]$s.agents[$k] } } }
  $wide = @($all.Keys | Where-Object { $tot -gt 0 -and $all[$_] / $tot -ge 0.05 } | Sort-Object { ConvertTo-Ver $_ } -Descending)
  $credit = @{}
  foreach ($k in $keys.Keys) {
    $v = ConvertTo-Ver (Get-AgentVer $k)
    $credit[$k] = $(if ($wide.Count -ge 2 -and $v -ge (ConvertTo-Ver $wide[1])) { 1.0 } elseif ($wide.Count -ge 3 -and $v -ge (ConvertTo-Ver $wide[2])) { 0.5 } elseif ($wide.Count -lt 2 -and $wide.Count -and $v -ge (ConvertTo-Ver $wide[0])) { 1.0 } else { 0.0 })
  }
  @{ credit = $credit; current = @($wide | Select-Object -First 2); half = @($wide | Select-Object -Skip 2 -First 1) }
}

# Is this agent version still supported by Flexera? Uses agent-lifecycle.json (Flexera's announced dates).
# Returns state: supported | ending (end of life, support ending soon) | unsupported (support has ended)
function Get-AgentSupport([string]$Key, $Life, [datetime]$Now) {
  $unix = $Key -like 'unix *'; $maj = (ConvertTo-Ver (Get-AgentVer $Key)).Major
  $line = @($Life.lines | Where-Object { [int]$_.major -eq $maj }) | Select-Object -First 1
  if (-not $line) {
    $top = ($Life.lines | Measure-Object -Property major -Maximum).Maximum
    $line = $(if ($maj -le 5) { $Life.lines | Where-Object { [int]$_.major -eq 0 } | Select-Object -First 1 }
      elseif ($maj -gt $top) { [pscustomobject]@{ name = "$maj.x"; status = 'Supported'; note = 'Newer than ORBIT''s support list.' } }
      else { [pscustomobject]@{ name = "$maj.x"; status = 'Unknown' } })
    if ($line.status -eq 'Unknown') { return @{ state = 'supported'; line = $line.name; label = 'Not in ORBIT''s support list: check agent-lifecycle.json' } }
  }
  $rule = $(if ($unix -and $line.unix) { $line.unix } else { $line })
  $d = { param($s) [datetime]::ParseExact($s, 'yyyy-MM-dd', $null) }
  $fmt = { param($x) $x.ToString('d MMM yyyy', [Globalization.CultureInfo]::GetCultureInfo('en-GB')) }
  $name = "$($line.name)$(if ($unix) { ' (Unix)' })"
  if ($rule.endOfSupport) {
    $eos = & $d $rule.endOfSupport; $days = [int][Math]::Ceiling(($eos - $Now).TotalDays)
    if ($days -le 0) { return @{ state = 'unsupported'; line = $name; label = "Out of support since $(& $fmt $eos)" } }
    $eol = $(if ($rule.endOfLife) { & $d $rule.endOfLife })
    if (($eol -and $eol -le $Now) -or $days -le [int]$Life.warnDays) {
      return @{ state = 'ending'; line = $name; label = "$(if ($eol -and $eol -le $Now) { "End of life since $(& $fmt $eol); s" } else { 'S' })upport ends $(& $fmt $eos) (in $days days)" } }
    return @{ state = 'supported'; line = $name; label = "Supported until $(& $fmt $eos)" }
  }
  if ($rule.status -eq 'Unsupported') { return @{ state = 'unsupported'; line = $name; label = 'Out of support' } }
  @{ state = 'supported'; line = $name; label = 'Supported' }
}

# Releases behind Flexera's latest Extender, counting the releases actually seen (plus the latest) in order
function Get-ReleaseGap([string]$Release, [string]$Latest, $Seen) {
  if (-not $Release -or -not $Latest) { return $null }
  $mm = { param($v) $x = ConvertTo-Ver $v; "$($x.Major).$($x.Minor)" }
  $list = @(@($Seen) + $Latest | Where-Object { $_ } | ForEach-Object { & $mm $_ } | Sort-Object -Unique | Sort-Object { ConvertTo-Ver $_ } -Descending)
  $a = [array]::IndexOf($list, (& $mm $Release)); $b = [array]::IndexOf($list, (& $mm $Latest))
  if ($a -lt 0 -or $b -lt 0) { return $null }; [Math]::Max(0, $a - $b)
}

function Get-TechHealth($Snap, [int]$TargetPct, $AgentCredit, $ReleasesSeen, $Life, [datetime]$Now = (Get-Date).ToUniversalTime()) {
  $parts = New-Object Collections.ArrayList; $fixes = New-Object Collections.ArrayList
  $part = { param($key, $name, $max, $got, $note) [void]$parts.Add([ordered]@{ key = $key; name = $name; max = $max; got = $(if ($null -eq $got) { $null } else { [Math]::Round([double]$got, 1) }); note = $note }) }
  # Every problem has its own key (e.g. "connector|Microsoft 365") so it can have its own ServiceNow case, and a short case title
  $fix = { param($text, $pts, $level, $key, $title) if ($pts -gt 0.05) { [void]$fixes.Add([ordered]@{ text = $text; pts = [double]$pts; level = $level; key = $key; title = $title }) } }
  $pct = $null; $days = $(if ($Snap.reportingDays) { [int]$Snap.reportingDays } else { 7 })

  # 1. Inventory coverage (40): hitting the customer's target earns 30; below it falls to 0 at HALF the target (35% for a
  # 70% target), above it rises to 40 at 100%
  $W = $script:W.coverage; $atTarget = 0.75 * $W
  if ($null -ne $Snap.total -and $null -ne $Snap.reporting -and [int]$Snap.total -gt 0) {
    $pct = 100.0 * [int]$Snap.reporting / [int]$Snap.total
    $half = $TargetPct / 2.0
    $got = $(if ($pct -lt $TargetPct) { $atTarget * [Math]::Max(0.0, ($pct - $half) / $half) } else { $atTarget + ($W - $atTarget) * ($pct - $TargetPct) / [Math]::Max(1, 100 - $TargetPct) })
    $miss = [int][Math]::Ceiling([int]$Snap.total * $TargetPct / 100.0) - [int]$Snap.reporting
    & $part 'coverage' 'Inventory coverage' $W $got ("{0}% of {1:N0} active devices reporting (target {2}%)" -f [int][Math]::Floor($pct), [int]$Snap.total, $TargetPct)
    if ($pct -lt $TargetPct) { & $fix ("Only {0}% of devices are reporting, under the {1}% target: get {2:N0} more devices scanning." -f [int][Math]::Floor($pct), $TargetPct, $miss) ($atTarget - $got) 'red' 'coverage|inventory' ("Inventory coverage {0}% is below the {1}% target" -f [int][Math]::Floor($pct), $TargetPct) }
    elseif ($pct -lt 100) { & $fix ("{0:N0} active devices haven't scanned in {1} days." -f ([int]$Snap.total - [int]$Snap.reporting), $days) ($W - $got) 'info' 'coverage|unscanned' "Devices not scanning in the last $days days" }
    if ($Snap.old90 -gt 0) { & $fix ("{0:N0} devices not seen for 90+ days are still in the estate: archive or delete them." -f [int]$Snap.old90) 0.1 'info' 'housekeeping|old90' 'Devices unseen for 90+ days still in the estate' }
  } else { & $part 'coverage' 'Inventory coverage' $W $null $(if ($Snap.errors.inventory) { $Snap.errors.inventory } else { 'No devices to measure' }) }

  # 2. Data arriving (5): newest scan within 24 h = 5, within 72 h = 2.5, older = 0
  $W = $script:W.arriving; $h = Get-HoursSince $Snap.newestScan $Now
  if ($null -ne $h) {
    $got = $(if ($h -le 24) { $W } elseif ($h -le 72) { $W / 2 } else { 0 })
    & $part 'arriving' 'Data arriving' $W $got "Newest scan arrived $(Format-Ago $h)"
    if ($got -lt $W) { & $fix "No new scans for $((Format-Ago $h) -replace ' ago', ''): check the Extender and the agents are sending inventory." ($W - $got) $(if ($got -eq 0) { 'red' } else { 'amber' }) 'arriving|scans' "No new inventory scans for $((Format-Ago $h) -replace ' ago', '')" }
  } else { & $part 'arriving' 'Data arriving' $W $null 'Not known yet' }

  # 3. Extenders (20): status 14 (Running = full, warning/started = half, error/stopped/silent 24 h = none) + release 6
  $W = $script:W.extenders; $ex = @($Snap.extenders | Where-Object { $_ -and -not $_.disabled })
  if ($Snap.errors.extenders) { & $part 'extenders' 'Extenders' $W $null $Snap.errors.extenders }
  elseif (-not $ex.Count) { & $part 'extenders' 'Extenders' $W $null 'No Extenders: not counted' }
  else {
    $each = $W / $ex.Count; $sum = 0.0; $bad = 0
    foreach ($e in $ex) {
      $hb = Get-HoursSince $e.lastHeartbeat $Now; $st = [string]$e.status
      $sc = $(if ($null -eq $hb -or $hb -gt 24 -or $st -match '(?i)error|stopped') { 0.0 } elseif ($st -match '(?i)warning|started') { 0.5 } else { 1.0 })
      $gap = Get-ReleaseGap $e.release $Snap.latestExtender (@($ReleasesSeen) + @($Life.extenderReleases | ForEach-Object { $_.release }))
      $rc = $(if ($null -eq $gap) { 1.0 } elseif ($gap -le 1) { 1.0 } elseif ($gap -eq 2) { 0.5 } else { 0.0 })
      $got = $each * (0.7 * $sc + 0.3 * $rc); $sum += $got
      if ($sc -lt 1) { $bad++; & $fix $(if ($sc -eq 0) { "Extender $($e.name) is $(if ($st) { $st.ToLower() } else { 'not reporting' })$(if ($null -ne $hb -and $hb -gt 24) { ', last heartbeat ' + (Format-Ago $hb) }): restart it and check its log." } else { "Extender $($e.name) is $($st.ToLower()): check its log." }) ($each * 0.7 * (1 - $sc)) $(if ($sc -eq 0) { 'red' } else { 'amber' }) "extender|$($e.name)" "Snow Extender $($e.name) $(if ($st) { $st.ToLower() } else { 'not reporting' })" }
      if ($rc -lt 1) { & $fix "Extender $($e.name) is on $($e.release), $gap releases behind $($Snap.latestExtender): upgrade it." ($each * 0.3 * (1 - $rc)) 'amber' "extender-release|$($e.name)" "Upgrade Snow Extender $($e.name) from $($e.release) to $($Snap.latestExtender)" }
    }
    & $part 'extenders' 'Extenders' $W $sum $(if ($bad) { "$bad of $($ex.Count) not running properly" } else { "$($ex.Count) Extender$(if ($ex.Count -ne 1) { 's' }) running" })
  }

  # 4. Connectors (25): verified and synced within 48 h = full; 2-7 days or testing = half; any failure or 7+ days = none
  $W = $script:W.connectors; $co = @($Snap.connectors | Where-Object { $_ -and -not $_.archived })
  if ($Snap.errors.connectors) { & $part 'connectors' 'SaaS and cloud connectors' $W $null $Snap.errors.connectors }
  elseif (-not $co.Count) { & $part 'connectors' 'SaaS and cloud connectors' $W $null 'No connectors: not counted' }
  else {
    $each = $W / $co.Count; $sum = 0.0; $bad = 0
    foreach ($c in $co) {
      if ($c.kind -eq 'Container') { $s2 = [string]$c.sync; $sc = $(if ($s2 -match '(?i)warn') { 0.5 } elseif ($s2 -match '(?i)running|healthy|^ok$|active') { 1.0 } else { 0.0 }); $why = $s2 }
      else {
        $h = Get-HoursSince $c.lastSync $Now; $txt = "$($c.settings) $($c.sync)"
        $sc = $(if ($txt -match '(?i)fail') { 0.0 } elseif ($null -eq $h -or $h -gt 168) { 0.0 } elseif ($c.settings -eq 'Verified' -and $c.sync -in 'Finished', 'Running' -and $h -le 48) { 1.0 } else { 0.5 })
        $why = $(if ($txt -match '(?i)fail') { "$(if ($c.settings -match 'fail') { 'settings failing' } else { 'sync failing' })$(if ($null -ne $h) { ', last good sync ' + (Format-Ago $h) })" } elseif ($null -ne $h) { "last sync $(Format-Ago $h)" } else { 'never synced' })
      }
      $sum += $each * $sc
      if ($sc -lt 1) { $bad++; & $fix ("Connector $($c.name): $why" + $(if ($c.message) { " ($(([string]$c.message).TrimEnd('.')))" } else { '' }) + '.') ($each * (1 - $sc)) $(if ($sc -eq 0) { 'red' } else { 'amber' }) "connector|$($c.name)" "Snow Atlas connector $($c.name): $why" }
    }
    & $part 'connectors' 'SaaS and cloud connectors' $W $sum $(if ($bad) { "$bad of $($co.Count) not working fully" } else { "$($co.Count) connector$(if ($co.Count -ne 1) { 's' }) working" })
  }

  # 5. Agent versions (10): share of devices on a current agent. A version Flexera has ended (or is ending) support for
  # earns nothing, and is called out with its dates from agent-lifecycle.json.
  $W = $script:W.agents; $versions = @(); $supportSum = [ordered]@{ supported = 0; ending = 0; unsupported = 0 }
  if ($Snap.agents -and $Snap.agents.Count) {
    $n = 0; $cr = 0.0; $groups = [ordered]@{}; $older = 0; $behind = 0
    foreach ($k in $Snap.agents.Keys) { $n += [int]$Snap.agents[$k] }
    foreach ($k in ($Snap.agents.Keys | Sort-Object @{ e = { $_ -like 'unix *' } }, @{ e = { ConvertTo-Ver (Get-AgentVer $_) }; Descending = $true })) {
      $c = [int]$Snap.agents[$k]; $sup = Get-AgentSupport $k $Life $Now
      $credit = $(if ($sup.state -eq 'supported') { [double]$AgentCredit.credit[$k] } else { 0.0 })
      $cr += $c * $credit; $supportSum[$sup.state] += $c
      if ($sup.state -ne 'supported') { if (-not $groups[$sup.line]) { $groups[$sup.line] = @{ n = 0; sup = $sup } }; $groups[$sup.line].n += $c }
      elseif ($credit -lt 1) { $behind += $c; $older += $c * (1 - $credit) }
      $versions += [ordered]@{ version = "$(Get-AgentVer $k)$(if ($k -like 'unix *') { ' (Unix)' })"; devices = $c; pct = [Math]::Round(100.0 * $c / [Math]::Max(1, $n), 1)
        current = $(if ($credit -ge 1) { 'current' } elseif ($credit -gt 0) { 'one behind' } elseif ($sup.state -eq 'supported') { 'old' } else { $null }); support = $sup.state; supportLabel = $sup.label }
    }
    $share = $cr / [Math]::Max(1, $n); $endCount = $supportSum.ending + $supportSum.unsupported
    & $part 'agents' 'Agent versions' $W ($W * $share) (("{0}% on a current agent ({1})" -f [int][Math]::Floor(100 * $share), ($AgentCredit.current -join ' or ')) + $(if ($endCount) { "; {0:N0} on an end-of-support agent" -f $endCount } else { '' }))
    foreach ($g in $groups.Keys) {
      $x = $groups[$g]
      & $fix ("{0:N0} devices ({1}%) are on agent {2}: {3}. Upgrade them to {4}." -f $x.n, [Math]::Round(100.0 * $x.n / $n, 1), $g, ($x.sup.label.Substring(0, 1).ToLower() + $x.sup.label.Substring(1)), $AgentCredit.current[0]) ([Math]::Max(0.1, $W * $x.n / $n)) 'red' "agents|$g" ("Upgrade {0:N0} devices from Snow agent {1} (end of support)" -f $x.n, $g)
    }
    if ($older -ge 1) { & $fix ("{0:N0} devices are on an older (still supported) Snow agent: roll out {1}." -f $behind, $AgentCredit.current[0]) ($W * $older / $n) $(if ($share -lt 0.6) { 'amber' } else { 'info' }) 'agents|older' ("Upgrade {0:N0} devices to Snow agent {1}" -f $behind, $AgentCredit.current[0]) }
  } else { & $part 'agents' 'Agent versions' $W $null $(if ($Snap.errors.agents) { $Snap.errors.agents } else { 'Read once a week: not read yet' }) }

  # The score: points earned out of the points that could be measured, scaled to 100
  $possible = 0.0; $got = 0.0; foreach ($p in $parts) { if ($null -ne $p.got) { $possible += $p.max; $got += $p.got } }
  $score = $(if ($possible -ge 40) { [int][Math]::Round(100 * $got / $possible) } else { $null })
  $capped = $false
  if ($null -ne $score -and $null -ne $pct -and $pct -lt $TargetPct -and $score -ge $script:Bands.green) { $score = $script:Bands.green - 1; $capped = $true }
  $band = $(if ($null -eq $score) { 'unknown' } elseif ($score -ge $script:Bands.green) { 'green' } elseif ($score -ge $script:Bands.amber) { 'amber' } else { 'red' })
  $scale = $(if ($possible) { 100 / $possible } else { 0 })
  [ordered]@{ id = $Snap.id; name = $Snap.name; platform = $Snap.platform; checkedAt = $Snap.checkedAt; score = $score; band = $band; capped = $capped
    target = $TargetPct; reportingPct = $(if ($null -ne $pct) { [Math]::Round($pct, 1) } else { $null }); devices = $Snap.total; reporting = $Snap.reporting; days = $days; seen = $Snap.seen; old90 = $Snap.old90; newestScan = $Snap.newestScan
    measured = [int]$possible
    parts = @($parts)
    fixes = @($fixes | Sort-Object { -$_.pts } | ForEach-Object { [ordered]@{ text = $_.text; level = $_.level; points = [int][Math]::Round($_.pts * $scale); key = $_.key; title = $_.title } })
    extenders = @($Snap.extenders); connectors = @($Snap.connectors); agents = $Snap.agents; agentsChecked = $Snap.agentsChecked
    agentVersions = @($versions); agentSupport = $supportSum; latestExtender = $Snap.latestExtender }
}

Export-ModuleMember -Function Get-TechHealth, Get-AgentCredit

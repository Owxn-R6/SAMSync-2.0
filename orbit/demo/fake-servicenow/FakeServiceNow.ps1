# FAKE SERVICENOW (demo data only). Answers the ServiceNow Table API calls ORBIT makes (read-only), the same way a real
# instance does: basic sign-in, /api/now/table/<table> with sysparm_query, sysparm_fields and sysparm_limit, and a
# {"result": [...]} answer. Filled with the fictional accounts and cases in cases.json.
#
# Run:  powershell -ExecutionPolicy Bypass -File FakeServiceNow.ps1           (listens on http://localhost:8797, localhost only)
param([int]$Port = 8797)
$ErrorActionPreference = 'Stop'
$d = Get-Content (Join-Path $PSScriptRoot 'cases.json') -Raw | ConvertFrom-Json
$now = (Get-Date).ToUniversalTime(); $fmt = { param($x) $x.ToString('yyyy-MM-dd HH:mm:ss') }
$id = { param($s) $h = [Security.Cryptography.MD5]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($s)); -join ($h | ForEach-Object { $_.ToString('x2') }) }

# The two tables, as rows (sys_id is a stable 32-character id, like ServiceNow's)
$accounts = @($d.accounts | ForEach-Object { [ordered]@{ sys_id = (& $id $_.number); number = $_.number; name = $_.name } })
$cases = @(foreach ($a in $d.accounts) { foreach ($c in $a.cases) {
  [ordered]@{ sys_id = (& $id $c.number); number = $c.number; short_description = $c.short; state = $c.state; priority = $c.priority
    active = $(if ($c.state -in 'Closed', 'Resolved', 'Cancelled') { 'false' } else { 'true' }); account = (& $id $a.number); account_name = $a.name
    correlation_id = $(if ($c.issue) { "ORBIT|$($c.issue)" } else { '' }); assigned_to = $c.assigned; opened_at = (& $fmt $now.AddDays(-[double]$c.openedDays)); sys_updated_on = (& $fmt $now.AddHours(-[double]$c.updatedHours)) } } })
$tables = @{ customer_account = $accounts; sn_customerservice_case = $cases }

function Send-Json($Ctx, $Obj, [int]$Code = 200) {
  $b = [Text.Encoding]::UTF8.GetBytes(($Obj | ConvertTo-Json -Depth 6 -Compress))
  $Ctx.Response.StatusCode = $Code; $Ctx.Response.ContentType = 'application/json; charset=utf-8'
  $Ctx.Response.OutputStream.Write($b, 0, $b.Length); $Ctx.Response.Close()
}
# Encoded queries: field=value joined by ^, plus ORDERBY / ORDERBYDESC
function Select-Rows($Rows, [string]$Q) {
  $out = @($Rows); $order = $null; $desc = $false
  foreach ($p in ($Q -split '\^' | Where-Object { $_ })) {
    if ($p -match '^ORDERBYDESC(\w+)$') { $order = $Matches[1]; $desc = $true; continue }
    if ($p -match '^ORDERBY(\w+)$') { $order = $Matches[1]; continue }
    if ($p -match '^(\w+)(!=|=)(.*)$') { $f = $Matches[1]; $op = $Matches[2]; $v = $Matches[3]
      $out = @($out | Where-Object { if ($op -eq '=') { [string]$_[$f] -eq $v } else { [string]$_[$f] -ne $v } }) }
  }
  if ($order) { $out = @($out | Sort-Object { $_[$order] } -Descending:$desc) }
  $out
}

$l = New-Object Net.HttpListener; $l.Prefixes.Add("http://localhost:$Port/"); $l.Start()
"Fake ServiceNow listening on http://localhost:$Port ($($accounts.Count) demo accounts, $($cases.Count) cases)"
$expect = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("$($d.user):made-up-$($d.user)"))
while ($l.IsListening) {
  $ctx = $l.GetContext()
  try {
    if ([string]$ctx.Request.Headers['Authorization'] -ne $expect) { Send-Json $ctx @{ error = @{ message = 'User Not Authenticated' }; status = 'failure' } 401; continue }
    if ($ctx.Request.HttpMethod -ne 'GET' -or $ctx.Request.Url.AbsolutePath -notmatch '^/api/now/table/(\w+)$' -or -not $tables[$Matches[1]]) { Send-Json $ctx @{ error = @{ message = 'Invalid table' }; status = 'failure' } 400; continue }
    $q = $ctx.Request.QueryString; $rows = Select-Rows $tables[$Matches[1]] $q['sysparm_query']
    $lim = 1000; if ($q['sysparm_limit']) { $lim = [int]$q['sysparm_limit'] }; $rows = @($rows | Select-Object -First $lim)
    if ($q['sysparm_fields']) { $fs = $q['sysparm_fields'].Split(','); $rows = @($rows | ForEach-Object { $r = $_; $o = [ordered]@{}; foreach ($f in $fs) { $o[$f] = $r[$f] }; $o }) }
    $ctx.Response.Headers['X-Total-Count'] = [string]$rows.Count
    Send-Json $ctx @{ result = $rows }
  } catch { try { Send-Json $ctx @{ error = @{ message = $_.Exception.Message } } 500 } catch { } }
}

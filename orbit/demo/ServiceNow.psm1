# SERVICENOW CONNECTOR (read-only). Finds a customer's open cases, matched by the customer's ServiceNow account number
# (e.g. ACC0010001), so a case always lands on the right customer. Works the same against a real instance
# (https://<instance>.service-now.com) and ORBIT's fake one (http://localhost:8797).
# Table, account table and fields are settings, so they can follow however the team's ServiceNow is set up.

function Invoke-SnGet($Sn, [string]$Table, [hashtable]$Params) {
  $qs = ($Params.GetEnumerator() | ForEach-Object { "$($_.Key)=$([uri]::EscapeDataString([string]$_.Value))" }) -join '&'
  $auth = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("$($Sn.user):$(if ($Sn.password) { $Sn.password } else { "made-up-$($Sn.user)" })"))
  (Invoke-RestMethod -Uri "$($Sn.baseUrl)/api/now/table/$Table`?$qs" -Headers @{ Authorization = $auth; Accept = 'application/json' } -UseBasicParsing -TimeoutSec 30).result
}

# Open cases for one customer. Returns @{ account; sysId; accountName; cases; error }.
# The link is ServiceNow's sys_id: a permanent 32-character ID every record has, which never changes even if the account is
# renamed or renumbered, and is never shared by two records. People can enter either the sys_id or the account number
# (ACC...): an account number is looked up once and ORBIT then matches cases on its sys_id, so there's exactly one record.
function Get-SnCustomerCases($Sn, [string]$ServiceNowId) {
  $ServiceNowId = $ServiceNowId.Trim()
  if (-not $ServiceNowId) { return @{ error = 'No ServiceNow ID mapped to this customer yet.'; cases = @() } }
  try {
    $q = $(if ($ServiceNowId -match '^[0-9a-f]{32}$') { "sys_id=$ServiceNowId" } else { "number=$ServiceNowId" })
    $found = @(Invoke-SnGet $Sn $Sn.accountTable @{ sysparm_query = $q; sysparm_fields = 'sys_id,number,name'; sysparm_limit = 2 })
    if (-not $found.Count) { return @{ error = "ServiceNow has no account $ServiceNowId."; cases = @() } }
    if ($found.Count -gt 1) { return @{ error = "More than one ServiceNow account matches ${ServiceNowId}: use its sys_id instead."; cases = @() } }
    $acc = $found[0]
    $rows = @(Invoke-SnGet $Sn $Sn.caseTable @{ sysparm_query = "$($Sn.accountField)=$($acc.sys_id)^active=true^ORDERBYDESCsys_updated_on"
        sysparm_fields = 'sys_id,number,short_description,state,priority,assigned_to,opened_at,sys_updated_on,correlation_id'; sysparm_limit = 50 })
    $cases = @($rows | ForEach-Object { [ordered]@{ number = [string]$_.number; title = [string]$_.short_description; state = [string]$_.state
        priority = [string]$_.priority
        # ORBIT writes "ORBIT|<problem key>" into correlation_id when it raises a case, so each case maps to one problem
        issue = $(if ([string]$_.correlation_id -like 'ORBIT|*') { ([string]$_.correlation_id).Substring(6) } else { $null }); assignedTo = [string]$_.assigned_to; openedAt = [string]$_.opened_at; updatedAt = [string]$_.sys_updated_on
        url = "$($Sn.baseUrl)/nav_to.do?uri=$($Sn.caseTable).do?sys_id=$($_.sys_id)" } })
    @{ account = [string]$acc.number; sysId = [string]$acc.sys_id; accountName = [string]$acc.name; cases = $cases; error = $null }
  } catch {
    $code = 0; try { $code = [int]$_.Exception.Response.StatusCode } catch { }
    @{ cases = @(); error = $(if ($code -eq 401) { 'ServiceNow did not accept ORBIT''s sign-in.' } elseif ($code -eq 403) { 'ORBIT''s ServiceNow user cannot read cases.' } elseif ($code) { "ServiceNow answered HTTP $code." } else { "Couldn't reach ServiceNow." }) }
  }
}

Export-ModuleMember -Function Get-SnCustomerCases

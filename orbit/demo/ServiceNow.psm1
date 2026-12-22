# MADE-UP SERVICENOW CASES, for Run-TechHealth.ps1 -Demo. Reads fake-servicenow\cases.json: no address, no sign-in, no connection.
# ORBIT has no ServiceNow connection of its own: real cases come from SAMSync, through the Admin console's connection.

# Open cases for one customer, by account number. Returns @{ account; sysId; accountName; cases; error }
function Get-SnCustomerCases([string]$ServiceNowId) {
  $ServiceNowId = $ServiceNowId.Trim()
  if (-not $ServiceNowId) { return @{ error = 'No ServiceNow ID mapped to this customer yet.'; cases = @() } }
  $all = (Get-Content (Join-Path $PSScriptRoot 'fake-servicenow\cases.json') -Raw | ConvertFrom-Json).accounts
  $acc = $all | Where-Object { $_.number -eq $ServiceNowId } | Select-Object -First 1
  if (-not $acc) { return @{ error = "ServiceNow has no account $ServiceNowId."; cases = @() } }
  # KEEP IN STEP: the same IDs as src\Orbit.Core\MadeUpServiceNow.cs
  $id = { param($s) $h = [Security.Cryptography.MD5]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($s)); -join ($h | ForEach-Object { $_.ToString('x2') }) }
  $now = (Get-Date).ToUniversalTime(); $fmt = 'yyyy-MM-dd HH:mm:ss'
  $cases = @($acc.cases | Where-Object { $_.state -notin 'Closed', 'Resolved', 'Cancelled' } | Sort-Object { [double]$_.updatedHours } | ForEach-Object {
    [ordered]@{ number = [string]$_.number; title = [string]$_.short; state = [string]$_.state; priority = [string]$_.priority
      issue = $(if ($_.issue) { [string]$_.issue } else { $null }); assignedTo = [string]$_.assigned
      openedAt = $now.AddDays(-[double]$_.openedDays).ToString($fmt); updatedAt = $now.AddHours(-[double]$_.updatedHours).ToString($fmt); url = '' } })
  @{ account = [string]$acc.number; sysId = (& $id $acc.number); accountName = [string]$acc.name; cases = $cases; error = $null }
}

Export-ModuleMember -Function Get-SnCustomerCases

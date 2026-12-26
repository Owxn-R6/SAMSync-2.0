<#
.SYNOPSIS
    Read-only Snow License Manager (SLM 9 / SPE) Web API probe script for testing a demo or live box.
.DESCRIPTION
    Runs the same 6 read-only checks as Sync's SnowSLM connector:
      1. Sign in   (GET /api/customers?$top=1&$format=json)
      2. Customers (GET /api/customers?$top=100&$format=json)
      3. Computers (GET /api/customers/{cid}/computers?$top=1&$inlinecount=allpages&$format=json)
      4. Users     (GET /api/customers/{cid}/users?$top=1&$inlinecount=allpages&$format=json)
      5. Apps      (GET /api/customers/{cid}/applications?$top=1&$inlinecount=allpages&$format=json)
      6. Licences  (GET /api/customers/{cid}/licenses?$top=1&$inlinecount=allpages&$format=json)

    Compatible with Windows PowerShell 5.1+ and PowerShell 7+.
    Never prints credentials, device names, usernames, or raw payload values.
    With -DumpSampleSchema, prints ONLY the JSON property names of the first object returned
    by each endpoint so you can verify field names against your exact SLM build.
.EXAMPLE
    .\scripts\Test-SnowSlmApi.ps1 -BaseUrl "https://slm-demo.example.local" -DumpSampleSchema
.EXAMPLE
    .\scripts\Test-SnowSlmApi.ps1 -BaseUrl "https://slm-demo.example.local" -CustomerId "1" -SkipCertificateCheck
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$BaseUrl,

    [Parameter(Mandatory = $false)]
    [System.Management.Automation.PSCredential]$Credential,

    [Parameter(Mandatory = $false)]
    [string]$CustomerId,

    [Parameter(Mandatory = $false)]
    [ValidateSet(7, 14, 30)]
    [int]$ReportingDays = 7,

    [Parameter(Mandatory = $false)]
    [switch]$SkipCertificateCheck,

    [Parameter(Mandatory = $false)]
    [switch]$DumpSampleSchema,

    [Parameter(Mandatory = $false)]
    [switch]$NoFormatQuery
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $Credential) {
    $Credential = Get-Credential -Message "Enter Snow License Manager API Users credentials"
}

$cleanBase = $BaseUrl.Trim().TrimEnd('/')
if ($cleanBase -notmatch '^https?://') {
    throw "BaseUrl must start with https:// (or http:// for an isolated lab)."
}

# Build Basic Auth header in memory; never echoed to stdout
$networkCred = $Credential.GetNetworkCredential()
$basicToken = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("$($networkCred.UserName):$($networkCred.Password)"))
$headers = @{
    Authorization = "Basic $basicToken"
    Accept        = 'application/json'
}

$isPs7 = $PSVersionTable.PSVersion.Major -ge 7
if ($SkipCertificateCheck -and -not $isPs7) {
    # PowerShell 5.1 self-signed cert bypass scoped to this session only
    Add-Type @"
using System.Net;
using System.Security.Cryptography.X509Certificates;
public class SyncIgnoreCertPolicy : ICertificatePolicy {
    public bool CheckValidationResult(ServicePoint sp, X509Certificate cert, WebRequest req, int problem) { return true; }
}
"@ -ErrorAction SilentlyContinue
    [System.Net.ServicePointManager]::CertificatePolicy = New-Object SyncIgnoreCertPolicy
}
[System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12

function Invoke-SlmGet {
    param([string]$Path, [string]$Query)
    $qs = if ($NoFormatQuery) { $Query } elseif ($Query) { "$Query&`$format=json" } else { '$format=json' }
    $uri = if ($qs) { "$cleanBase$Path`?$qs" } else { "$cleanBase$Path" }

    $params = @{
        Uri             = $uri
        Method          = 'Get'
        Headers         = $headers
        TimeoutSec      = 30
        UseBasicParsing = $true
    }
    if ($SkipCertificateCheck -and $isPs7) {
        $params['SkipCertificateCheck'] = $true
    }

    Invoke-RestMethod @params
}

function Get-SlmItems {
    param($Payload)
    if ($null -eq $Payload) { return @() }
    if ($Payload -is [System.Array]) { return $Payload }
    foreach ($key in @('Body', 'items', 'customers', 'value', 'data', 'results')) {
        $prop = $Payload.PSObject.Properties | Where-Object { $_.Name -ieq $key } | Select-Object -First 1
        if ($null -ne $prop -and $null -ne $prop.Value) {
            if ($prop.Value -is [System.Array]) { return $prop.Value }
            return @($prop.Value)
        }
    }
    return @()
}

function Get-SlmCount {
    param($Payload, [int]$Fallback)
    if ($null -eq $Payload) { return $Fallback }
    $metaProp = $Payload.PSObject.Properties | Where-Object { $_.Name -ieq 'Meta' } | Select-Object -First 1
    if ($null -ne $metaProp -and $null -ne $metaProp.Value) {
        foreach ($k in @('Count', 'TotalCount', 'total', 'totalItems')) {
            $p = $metaProp.Value.PSObject.Properties | Where-Object { $_.Name -ieq $k } | Select-Object -First 1
            if ($null -ne $p -and $null -ne $p.Value) { return [int]$p.Value }
        }
    }
    foreach ($k in @('@odata.count', 'odata.count', 'totalCount', 'total_items', 'count')) {
        $p = $Payload.PSObject.Properties | Where-Object { $_.Name -ieq $k } | Select-Object -First 1
        if ($null -ne $p -and $null -ne $p.Value) { return [int]$p.Value }
    }
    return $Fallback
}

function ConvertFrom-SlmDate {
    param([string]$Raw)
    if ([string]::IsNullOrWhiteSpace($Raw)) { return $null }
    if ($Raw -match '^/Date\((-?\d+)(?:[+-]\d{4})?\)/$') {
        return [DateTimeOffset]::FromUnixTimeMilliseconds([long]$Matches[1])
    }
    $dto = [DateTimeOffset]::MinValue
    if ([DateTimeOffset]::TryParse($Raw, [ref]$dto)) { return $dto }
    return $null
}

function Write-StepResult {
    param([string]$Step, [string]$State, [string]$Detail)
    $colour = switch ($State) {
        'OK'   { 'Green' }
        'SKIP' { 'Yellow' }
        default { 'Red' }
    }
    Write-Host ("[{0,-4}] {1,-20} {2}" -f $State, $Step, $Detail) -ForegroundColor $colour
}

function Show-SchemaKeys {
    param([string]$Label, $Payload)
    if (-not $DumpSampleSchema) { return }
    $items = Get-SlmItems $Payload
    if ($items.Count -eq 0) {
        Write-Host "       Schema ($Label): no items returned" -ForegroundColor DarkGray
        return
    }
    $keys = ($items[0].PSObject.Properties | ForEach-Object { $_.Name } | Sort-Object) -join ', '
    Write-Host "       Schema ($Label) keys: $keys" -ForegroundColor DarkGray
}

function Get-FirstProp {
    param($Obj, [string[]]$Names)
    foreach ($n in $Names) {
        $p = $Obj.PSObject.Properties | Where-Object { $_.Name -ieq $n } | Select-Object -First 1
        if ($null -ne $p -and $null -ne $p.Value -and -not [string]::IsNullOrWhiteSpace([string]$p.Value)) {
            return [string]$p.Value
        }
    }
    return $null
}

Write-Host ""
Write-Host "Snow License Manager API probe (read-only)" -ForegroundColor Cyan
Write-Host "Target: $cleanBase" -ForegroundColor DarkGray
Write-Host ""

# 1. Sign in
try {
    $null = Invoke-SlmGet -Path '/api/customers' -Query '$top=1'
    Write-StepResult 'Sign in' 'OK' 'Credentials accepted'
}
catch {
    Write-StepResult 'Sign in' 'FAIL' "HTTP error or unreachable ($($_.Exception.Message))"
    exit 1
}

# 2. Customers
$customers = @()
try {
    $custPayload = Invoke-SlmGet -Path '/api/customers' -Query '$top=100'
    Show-SchemaKeys 'customers' $custPayload
    $custItems = Get-SlmItems $custPayload
    foreach ($c in $custItems) {
        $cidVal = Get-FirstProp $c @('CustomerId', 'CID', 'id')
        $nameVal = Get-FirstProp $c @('Name', 'CustomerName')
        if ($cidVal) {
            $customers += [PSCustomObject]@{ Id = $cidVal; Name = if ($nameVal) { $nameVal } else { $cidVal } }
        }
    }
    if ($customers.Count -gt 0) {
        $previewNames = ($customers | Select-Object -First 4 | ForEach-Object { "$($_.Name) ($($_.Id))" }) -join ', '
        Write-StepResult 'Customers' 'OK' "$($customers.Count) customer(s): $previewNames"
    }
    else {
        Write-StepResult 'Customers' 'SKIP' 'No customer records returned'
    }
}
catch {
    Write-StepResult 'Customers' 'FAIL' $_.Exception.Message
}

$targetCid = if (-not [string]::IsNullOrWhiteSpace($CustomerId)) {
    $CustomerId.Trim()
}
elseif ($customers.Count -gt 0) {
    $customers[0].Id
}
else {
    '1'
}

Write-Host "       Using Customer ID (CID): $targetCid" -ForegroundColor DarkGray

# 3. Devices and scans (sample up to 200 to compute health counts without storing PII)
try {
    $compPayload = Invoke-SlmGet -Path "/api/customers/$targetCid/computers" -Query '$top=200&$inlinecount=allpages'
    Show-SchemaKeys 'computers' $compPayload
    $compItems = Get-SlmItems $compPayload
    $totalReported = Get-SlmCount $compPayload $compItems.Count
    Write-StepResult 'Devices and scans' 'OK' "$totalReported total device(s) reported ($($compItems.Count) sampled)"

    $now = [DateTimeOffset]::UtcNow
    $active = 0; $quarantined = 0; $inactive = 0; $reporting = 0; $old90 = 0
    $newest = $null
    $agents = @{}
    $oses = @{}

    foreach ($d in $compItems) {
        $status = Get-FirstProp $d @('Status', 'ComputerStatus', 'DeviceStatus')
        if ($status -and $status -match 'quarantin') { $quarantined++; continue }
        if ($status -and $status -match '^(inactive|deleted|archived|retired|decommissioned)$') { $inactive++; continue }
        $active++

        $scanRaw = Get-FirstProp $d @('LastScanDate', 'MostRecentScan', 'MostRecentScanDate', 'ScanDate', 'UpdatedDate')
        $scan = ConvertFrom-SlmDate $scanRaw
        if ($scan) {
            if ($null -eq $newest -or $scan -gt $newest) { $newest = $scan }
            if ($scan -ge $now.AddDays(-$ReportingDays)) { $reporting++ }
            if ($scan -lt $now.AddDays(-90)) { $old90++ }
        }
        else {
            $old90++
        }

        $ver = Get-FirstProp $d @('ClientVersion', 'InventoryAgentVersion', 'ScannerVersion', 'AgentVersion')
        if ($ver -and $ver -match '^\s*(\d+\.\d+)') {
            $vk = $Matches[1]
            $agents[$vk] = [int]($agents[$vk]) + 1
        }
        $os = Get-FirstProp $d @('OperatingSystem', 'OS', 'OsName')
        $ok = if (-not $os) { 'Unknown' } elseif ($os -match 'windows') { 'Windows' } elseif ($os -match 'mac|os x|darwin') { 'macOS' } elseif ($os -match 'aix|solaris|hp-?ux|unix') { 'Unix' } elseif ($os -match 'linux|ubuntu|red hat|centos|debian|suse') { 'Linux' } else { 'Other' }
        $oses[$ok] = [int]($oses[$ok]) + 1
    }

    Write-Host ""
    Write-Host "Sample summary (no hostnames or usernames retained):" -ForegroundColor Cyan
    [PSCustomObject]@{
        'Active (sample)'      = $active
        "Scanned <= $ReportingDays d" = $reporting
        'Not seen 90+ days'    = $old90
        'Quarantined'          = $quarantined
        'Inactive'             = $inactive
        'Newest scan (UTC)'    = if ($newest) { $newest.UtcDateTime.ToString('yyyy-MM-dd HH:mm') } else { 'unknown' }
    } | Format-List

    if ($agents.Count -gt 0) {
        Write-Host "Agent versions (sample):" -ForegroundColor Cyan
        $agents.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 10 @{N='Version';E={$_.Key}}, @{N='Devices';E={$_.Value}} | Format-Table -AutoSize
    }
    if ($oses.Count -gt 0) {
        Write-Host "OS families (sample):" -ForegroundColor Cyan
        $oses.GetEnumerator() | Sort-Object Value -Descending | Select-Object @{N='OS';E={$_.Key}}, @{N='Devices';E={$_.Value}} | Format-Table -AutoSize
    }
}
catch {
    Write-StepResult 'Devices and scans' 'FAIL' $_.Exception.Message
}

# 4–6. Optional endpoints
foreach ($probe in @(
    @{ Name = 'Users'; Path = "/api/customers/$targetCid/users"; Key = 'users' },
    @{ Name = 'Applications'; Path = "/api/customers/$targetCid/applications"; Key = 'applications' },
    @{ Name = 'Licences'; Path = "/api/customers/$targetCid/licenses"; Key = 'licenses' }
)) {
    try {
        $p = Invoke-SlmGet -Path $probe.Path -Query '$top=1&$inlinecount=allpages'
        Show-SchemaKeys $probe.Key $p
        $items = Get-SlmItems $p
        $cnt = Get-SlmCount $p $items.Count
        Write-StepResult $probe.Name $(if ($cnt -gt 0) { 'OK' } else { 'SKIP' }) "$cnt record(s)"
    }
    catch {
        Write-StepResult $probe.Name 'FAIL' $_.Exception.Message
    }
}

Write-Host ""
Write-Host "Done." -ForegroundColor Cyan

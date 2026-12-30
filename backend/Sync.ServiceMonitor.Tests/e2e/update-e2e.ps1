# CI only: installs real MSIs and runs the service and its updater. Never run this on a machine you care about.
# Builds test MSIs with a throwaway key, then: tampered installer refused, good update applied, broken one rolled back.
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'This installs software and a service: CI only.' }

$installer = 'backend/Sync.ServiceMonitor.Installer'
$work = Join-Path $env:RUNNER_TEMP 'monitor-e2e'
New-Item -ItemType Directory -Force $work | Out-Null
$config = 'C:\ProgramData\Sync\ServiceMonitor\config.json'
$updates = 'C:\ProgramData\Sync\ServiceMonitor\updates'
$heartbeats = Join-Path $work 'heartbeats.jsonl'

$key = [System.Security.Cryptography.ECDsa]::Create([System.Security.Cryptography.ECCurve+NamedCurves]::nistP256)
$keys = Join-Path $work 'update-keys.json'
ConvertTo-Json -InputObject @(@{ keyId = 'ci'; publicKeyPem = $key.ExportSubjectPublicKeyInfoPem() }) | Set-Content $keys

$msi = @{}
foreach ($version in '2.0.10', '2.0.11', '2.0.12') {
  & "./$installer/build-msi.ps1" -Configuration Release -Version $version -AgentProperties '-p:MonitorTestBuild=true', "-p:TestUpdateKeysFile=$keys"
  $msi[$version] = Join-Path $work "$version.msi"
  Move-Item "$installer/artifacts/SyncServiceMonitor-win-x64.msi" $msi[$version] -Force
}

function New-Offer($version) {
  $manifest = [System.Text.Encoding]::UTF8.GetBytes((@{
    schema = 1; product = 'Sync.ServiceMonitor'; version = $version; commit = 'ci'
    msiSha256 = (Get-FileHash $msi[$version] -Algorithm SHA256).Hash.ToLowerInvariant()
    msiSize = (Get-Item $msi[$version]).Length; builtAt = [DateTime]::UtcNow.ToString('o')
  } | ConvertTo-Json -Compress))
  $signature = $key.SignData($manifest, [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
  $path = Join-Path $work "offer-$version.json"
  @{ version = $version; keyId = 'ci'; manifest = [Convert]::ToBase64String($manifest); signature = [Convert]::ToBase64String($signature) } |
    ConvertTo-Json | Set-Content $path
  $path
}

function Set-Control($round, $offer, $file, $reject) {
  @{ round = $round; offer = $offer; msi = $file; rejectVersion = $reject } | ConvertTo-Json | Set-Content (Join-Path $work 'control.json')
}

function Wait-Heartbeat($what, [scriptblock]$match, $minutes = 6) {
  $deadline = (Get-Date).AddMinutes($minutes)
  while ((Get-Date) -lt $deadline) {
    if (Test-Path $heartbeats) {
      foreach ($line in Get-Content $heartbeats) {
        $beat = $line | ConvertFrom-Json
        if (& $match $beat) { Write-Host "OK: $what"; return $beat }
      }
    }
    Start-Sleep 3
  }
  throw "Timed out waiting for: $what"
}

function Install-Msi([string[]]$MsiArgs) {
  $p = Start-Process msiexec -ArgumentList ($MsiArgs + '/qn') -Wait -PassThru
  if ($p.ExitCode -ne 0) { throw "msiexec $MsiArgs ended with $($p.ExitCode)" }
}

function Assert-Server($version, $expectedConfig) {
  $installed = @(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*' | Where-Object DisplayName -eq 'Sync Service Monitor')
  if ($installed.Count -ne 1 -or $installed[0].DisplayVersion -ne $version) { throw "Expected $version installed, found: $($installed.DisplayVersion)" }
  if ((Get-Service SyncServiceMonitor).Status -notin 'Running', 'StartPending') { throw 'The monitor is not running' }
  if ((Get-Content $config -Raw) -cne $expectedConfig) { throw 'config.json changed' }
  if (Get-ScheduledTask -TaskName SyncServiceMonitorUpdate -ErrorAction SilentlyContinue) { throw 'The updater task was left behind' }
}

Set-Control 0 $null $null ''
$server = Start-Process pwsh -PassThru -ArgumentList '-NoProfile', '-File', 'backend/Sync.ServiceMonitor.Tests/e2e/fake-sync.ps1', '-Root', $work
try {
  Install-Msi '/i', $msi['2.0.10'], 'SYNC_BASE_URL=http://localhost:5199', 'CLIENT_ID=ci', 'CLIENT_SECRET=ci-only', 'SERVER_NAME=CI01', 'PURPOSE=SIM', 'INTERVAL_SECONDS=10'
  # The fake Sync is plain http on this machine only
  $settings = Get-Content $config -Raw | ConvertFrom-Json
  $settings.Monitor.AllowInsecureHttpForDev = $true
  $settings | ConvertTo-Json -Depth 10 | Set-Content $config
  Restart-Service SyncServiceMonitor
  $before = Get-Content $config -Raw
  Wait-Heartbeat '2.0.10 reports in' { param($b) $b.agentVersion -eq '2.0.10' } 3 | Out-Null

  # 1. Same size, one byte different: refused
  $tampered = Join-Path $work 'tampered.msi'
  $bytes = [System.IO.File]::ReadAllBytes($msi['2.0.11'])
  $bytes[$bytes.Length - 100] = $bytes[$bytes.Length - 100] -bxor 1
  [System.IO.File]::WriteAllBytes($tampered, $bytes)
  Set-Control 1 (New-Offer '2.0.11') $tampered ''
  $beat = Wait-Heartbeat 'tampered installer reported' { param($b) $b.update.state -eq 'failed' -and $b.update.version -eq '2.0.11' }
  if ($beat.update.error -notmatch 'signed hash') { throw "Unexpected error: $($beat.update.error)" }
  Assert-Server '2.0.10' $before
  if (Test-Path "$updates\update.msi") { throw 'The tampered file was kept' }
  $others = (Get-Acl $updates).Access | Where-Object { $_.IdentityReference.Value -notin 'NT AUTHORITY\SYSTEM', 'BUILTIN\Administrators' }
  if ($others) { throw "Others can reach the update folder: $($others.IdentityReference)" }

  # 2. The real 2.0.11 installs itself and keeps the settings
  Set-Control 2 (New-Offer '2.0.11') $msi['2.0.11'] ''
  Wait-Heartbeat '2.0.11 healthy' { param($b) $b.agentVersion -eq '2.0.11' -and $b.update.state -eq 'healthy' } | Out-Null
  Assert-Server '2.0.11' $before

  # 3. Sync never accepts a heartbeat from 2.0.12, so it goes back to 2.0.11
  Set-Control 3 (New-Offer '2.0.12') $msi['2.0.12'] '2.0.12'
  Wait-Heartbeat '2.0.12 rolled back' { param($b) $b.agentVersion -eq '2.0.11' -and $b.update.state -eq 'rolledBack' -and $b.update.version -eq '2.0.12' } 8 | Out-Null
  Assert-Server '2.0.11' $before

  Install-Msi '/x', $msi['2.0.11']
}
catch {
  foreach ($file in "$updates\state.json", "$updates\updater.log", $heartbeats) {
    if (Test-Path $file) { Write-Host "---- $file"; Get-Content $file -Tail 20 }
  }
  if (Test-Path "$updates\msiexec.log") { Write-Host '---- msiexec.log'; Get-Content "$updates\msiexec.log" -Tail 60 }
  Get-ScheduledTask -TaskName SyncServiceMonitorUpdate -ErrorAction SilentlyContinue | Get-ScheduledTaskInfo
  Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-20) } -ErrorAction SilentlyContinue |
    Where-Object { $_.ProviderName -match 'Sync|\.NET' } | Select-Object -First 20 TimeCreated, Message | Format-List
  throw
}
finally {
  Stop-Process -Id $server.Id -ErrorAction SilentlyContinue
}

# Checks deploy.ps1 against a pretend Azure: powershell -File infra/test-deploy.ps1 (or pwsh). Touches nothing.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'deploy-lib.ps1')
$deploy = Join-Path $PSScriptRoot 'deploy.ps1'
function Assert($Condition, $Message) { if (-not $Condition) { throw "FAILED: $Message" } }
function Assert-Throws([scriptblock]$Action, $Like) {
    try { & $Action; $message = '(no error)' } catch { $message = $_.Exception.Message }
    Assert ($message -like $Like) "expected '$Like', got '$message'"
}

Assert ((ConvertTo-ImageTag 'ABCDEF0123456789') -eq 'sha-abcdef0') 'full sha'
Assert ((ConvertTo-ImageTag 'sha-1234567') -eq 'sha-1234567') 'sha tag'
Assert-Throws { ConvertTo-ImageTag 'latest' } '*never deployed*'

$old = [pscustomobject]@{ Kind = 'app'; Name = 'a'; Image = 'ghcr.io/o/a:sha-1111111' }
$other = [pscustomobject]@{ Kind = 'job'; Name = 'j'; Image = 'ghcr.io/o/j:sha-2222222' }
Assert ((Get-RollbackCommands @($old) dev rg) -like '*-ImageTag sha-1111111 *') 'one-command rollback'
Assert (@(Get-RollbackCommands @($old, $other) dev rg)[1] -like 'az containerapp job update*sha-2222222') 'mixed rollback'

$change = [pscustomobject]@{
    changeType = 'Modify'; resourceId = '/x/providers/Microsoft.App/containerApps/api'
    before = @{ properties = @{ configuration = @{ registries = @(@{ server = 'ghcr.io'; passwordSecretRef = 'old-pat' }) }; template = @{ containers = @(@{ env = @(@{ name = 'KEEP' }, @{ name = 'BY_HAND' }) }) } } }
    after  = @{ properties = @{ configuration = @{ registries = @(@{ server = 'ghcr.io' }); secrets = @(@{ name = 'pg-conn' }) }; template = @{ containers = @(@{ env = @(@{ name = 'KEEP' }) }) } } }
}
$new = [pscustomobject]@{ changeType = 'Create'; resourceId = '/x/providers/Microsoft.DBforPostgreSQL/flexibleServers/pg2' }
$risks = @(Get-WhatIfRisks @($change, $new) @{ api = @('pg-conn', 'old-pat', 'extra') } $true)
Assert ($risks.Count -eq 3) "three risks, got: $risks"
Assert (($risks -join ' ') -like "*BY_HAND*extra*pg2*") 'risks named'
Assert (@(Get-WhatIfRisks @($new) @{} $false).Count -eq 0) 'a new environment may create a server'
# What-if leaves lists built from other resources as one expression; the names are read from its text
$unworked = [pscustomobject]@{
    changeType = 'Modify'; resourceId = '/x/providers/Microsoft.App/containerApps/api'
    before = @{ properties = @{ configuration = @{ registries = @(@{ server = 'ghcr.io' }) }; template = @{ containers = @(@{ env = @(@{ name = 'KEEP' }, @{ name = 'GONE' }) }) } } }
    after  = @{ properties = @{ configuration = @{ registries = "[if(true(), createArray(createObject('server', 'ghcr.io', 'username', 'u')), createArray())]"
                secrets = "[concat(createArray(createObject('name', 'pg-conn', 'value', parameters('p'))))]" }
                template = @{ containers = @(@{ env = "[concat(createArray(createObject('name', 'KEEP', 'value', reference('x').fqdn)))]" }) } } }
}
$risks = @(Get-WhatIfRisks @($unworked) @{ api = @('pg-conn', 'old') } $true)
Assert (($risks -join '|') -eq "removes setting 'GONE' from api|removes secret 'old' from api") "names from unworked expressions, got: $risks"
Assert ((Get-PendingScripts @('Skip   001_a.sql', 'Run    052_b.sql')) -eq '052_b.sql') 'pending scripts'

# Issue #37: app database logins
$passwords = @(1..20 | ForEach-Object { New-DbPassword })
Assert (@($passwords | Where-Object { $_ -cmatch '^[A-Za-z0-9]{40}$' }).Count -eq 20) 'passwords are 40 letters and digits'
Assert (@($passwords | Sort-Object -Unique).Count -eq 20) 'passwords differ'
Assert ((Get-ConnectionPart 'Host=h;Database=d;Username=app_x;Password=p1;Ssl Mode=Require;' 'Username') -eq 'app_x') 'connection username'
Assert ((Get-ConnectionPart 'Host=h;Username=u;Password=p1;' 'Password') -eq 'p1') 'connection password'
Assert ((Get-ConnectionPart '' 'Password') -eq '') 'no connection'
$logins = @(Get-AppDbLogins 'dev')
Assert ($logins.Count -eq 6 -and ($logins | Where-Object App -eq 'job-flexera-cases-dev').Login -eq 'app_flexera_cases') 'one login per app'
foreach ($l in $logins) {
    Assert (Select-String -Path (Join-Path $PSScriptRoot 'env/dev.bicepparam') -SimpleMatch "'$($l.Variable)'" -Quiet) "dev.bicepparam reads $($l.Variable)"
    Assert (Select-String -Path (Join-Path $PSScriptRoot '../db/087_app_logins.sql') -SimpleMatch "'$($l.Login)'" -Quiet) "db/087 makes $($l.Login)"
}

foreach ($file in Get-ChildItem (Join-Path $PSScriptRoot 'env/*.bicepparam')) {
    Assert (-not (Select-String -Path $file -Pattern '^param .*:latest')) "$($file.Name) uses :latest"
}

# The whole script, with az and the registry faked
$global:calls = @()
function global:az {
    $line = $args -join ' '; $global:calls += $line; $global:LASTEXITCODE = 0
    $app = { param($n) @{ name = $n; properties = @{ latestRevisionName = 'r2'; latestReadyRevisionName = 'r2'
                configuration = @{ ingress = @{ targetPort = 8080; fqdn = 'localhost:1' } }
                template = @{ containers = @(@{ image = "ghcr.io/owxn-r6/x:sha-1111111" }) } } } }
    if ($line -like 'account show*') { '{"name":"pretend"}' }
    elseif ($line -like 'containerapp list*') { ConvertTo-Json -Depth 9 @((& $app 'ca-samsync-api-dev'), (& $app 'ca-samsync-site-dev')) }
    elseif ($line -like 'containerapp job list*') { '[]' }
    elseif ($line -like 'containerapp show*') { ConvertTo-Json -Depth 9 (& $app 'ca-samsync-api-dev') }
    elseif ($line -like '*secret list*') { '' }
}
function global:Invoke-RestMethod { @{ token = 't' } }
function global:Invoke-WebRequest { }
try {
    Assert-Throws { & $deploy -Environment dev -ImageTag sha-2222222 -SkipDatabase -AppDbLogins 6>$null } '*need -Infrastructure*'
    Assert-Throws { & $deploy -Environment dev -ImageTag sha-2222222 -Infrastructure -AppDbLogins -AdminDbLogin 6>$null } '*not both*'
    & $deploy -Environment dev -ImageTag sha-2222222 -SkipDatabase 6>$null
    Assert (-not ($global:calls -match ' update | create ')) 'a preview changes nothing'
    # localhost:1 answers nothing, so the smoke checks must fail loudly after the update
    Assert-Throws { & $deploy -Environment dev -ImageTag sha-2222222 -SkipDatabase -Apply -SmokeAttempts 1 6>$null } '*checks failed*'
    Assert (@($global:calls -match '^containerapp update .*:sha-2222222').Count -eq 2) 'both apps pinned'
} finally { Remove-Item function:global:az, function:global:Invoke-RestMethod, function:global:Invoke-WebRequest }
Write-Host 'deploy.ps1 checks passed.' -ForegroundColor Green

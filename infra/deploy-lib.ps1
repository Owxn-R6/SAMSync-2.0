# The parts of deploy.ps1 that only work things out, so test-deploy.ps1 can check them without Azure.

# sha-1234567, from either that or a commit sha. Anything else (latest, a branch) is refused.
function ConvertTo-ImageTag([string]$Tag) {
    if ($Tag -notmatch '^(sha-)?([0-9a-fA-F]{7,40})$') { throw "'$Tag' isn't a commit. Use sha-1234567 (or the commit sha); :latest and branch tags are never deployed." }
    return 'sha-' + $Matches[2].Substring(0, 7).ToLowerInvariant()
}

# Every app and job that runs one of our images, in the order to update them
function Get-Workloads([string]$Environment) {
    $rows = @(
        @('app', 'ca-samsync-api', 'samsync-api'), @('app', 'ca-samsync-site', 'samsync-site'), @('app', 'ca-admin', 'samsync-admin'),
        @('app', 'ca-orbit-api', 'orbit-api'), @('app', 'ca-orbit-site', 'orbit-site'),
        @('app', 'ca-notify-engine', 'samsync-notifications'), @('app', 'ca-auto-engine', 'samsync-automation'),
        @('job', 'job-flexera-cases', 'samsync-flexera-cases'), @('job', 'job-flexera-release-notes', 'samsync-flexera-cases')
    )
    foreach ($r in $rows) { [pscustomobject]@{ Kind = $r[0]; Name = "$($r[1])-$Environment"; Image = $r[2] } }
}

# $Before: objects with Kind, Name, Image (the full image running now)
function Get-RollbackCommands($Before, [string]$Environment, [string]$ResourceGroup) {
    $tags = @($Before | ForEach-Object { ($_.Image -split ':')[-1] } | Sort-Object -Unique)
    if ($tags.Count -eq 1 -and $tags[0] -match '^sha-[0-9a-f]{7}$') {
        return ".\infra\deploy.ps1 -Environment $Environment -ImageTag $($tags[0]) -SkipDatabase -Apply"
    }
    foreach ($w in $Before) {
        $job = if ($w.Kind -eq 'job') { 'job ' } else { '' }
        "az containerapp ${job}update -g $ResourceGroup -n $($w.Name) --image $($w.Image)"
    }
}

# The $Key values of a what-if list. A list built from other resources (an app's URL, a secret) comes back
# as one unworked '[concat(...)]' expression, so the names are read out of its text.
# shortcut: a name inside an if() what-if couldn't decide (one on a secure parameter) counts as kept; main.bicep
# tests only non-secure parameters except for optional secrets that deploy.ps1 copies from the running apps.
function Get-WhatIfNames($List, [string]$Key) {
    foreach ($item in @($List)) {
        if ($item -is [string]) { foreach ($m in [regex]::Matches($item, "'$Key', '([^']+)'")) { $m.Groups[1].Value } }
        elseif ($item) { $item.$Key }
    }
}

# What a Bicep apply would take away from the running environment, from `az deployment group what-if --no-pretty-print`.
# $LiveSecrets: app or job name -> its secret names (what-if doesn't reliably show them).
function Get-WhatIfRisks($Changes, [hashtable]$LiveSecrets, [bool]$Exists) {
    foreach ($c in $Changes) {
        $id = [string]$c.resourceId
        $name = ($id -split '/')[-1]
        if ($c.changeType -eq 'Delete') { "deletes $name"; continue }
        # A new one of these beside the old means the names don't match, and the apps would be moved to an empty one
        if ($Exists -and $c.changeType -eq 'Create' -and $id -match '/(flexibleServers|storageAccounts|managedEnvironments|workspaces)/[^/]+$') {
            "creates a new $($Matches[1]) '$name' although this environment already exists"
        }
        if ($c.changeType -ne 'Modify' -or $id -notmatch '/Microsoft\.App/(containerApps|jobs)/[^/]+$') { continue }
        $b = $c.before.properties; $a = $c.after.properties
        $gone = {
            param($what, $old, $new)
            foreach ($o in @($old)) { if ($o -and @($new) -notcontains $o) { "removes $what '$o' from $name" } }
        }
        & $gone 'setting' @($b.template.containers | ForEach-Object { $_.env.name }) @($a.template.containers | ForEach-Object { Get-WhatIfNames $_.env 'name' })
        & $gone 'IP rule' @($b.configuration.ingress.ipSecurityRestrictions.name) @(Get-WhatIfNames $a.configuration.ingress.ipSecurityRestrictions 'name')
        & $gone 'registry' @($b.configuration.registries.server) @(Get-WhatIfNames $a.configuration.registries 'server')
        # A registry's password secret is renamed along with the registry entry, so that one isn't a loss
        $registrySecrets = @($b.configuration.registries.passwordSecretRef)
        & $gone 'secret' @($LiveSecrets[$name] | Where-Object { $registrySecrets -notcontains $_ }) @(Get-WhatIfNames $a.configuration.secrets 'name')
    }
}

# The "Run  NNN_x.sql" lines of apply-db.ps1 -DryRun
function Get-PendingScripts($Output) {
    foreach ($line in $Output) { if ("$line" -match '^Run\s+(\S+)') { $Matches[1] } }
}

# Issue #37: each app's own database login (db/087), and the environment variable env\<environment>.bicepparam reads its password from
function Get-AppDbLogins([string]$Environment) {
    $rows = @(
        @('ca-samsync-api', 'app_samsync_api', 'DB_PASSWORD_SAMSYNC_API'), @('ca-orbit-api', 'app_orbit_api', 'DB_PASSWORD_ORBIT_API'),
        @('ca-admin', 'app_admin_api', 'DB_PASSWORD_ADMIN'), @('ca-notify-engine', 'app_notify_engine', 'DB_PASSWORD_NOTIFY_ENGINE'),
        @('ca-auto-engine', 'app_auto_engine', 'DB_PASSWORD_AUTO_ENGINE'), @('job-flexera-cases', 'app_flexera_cases', 'DB_PASSWORD_FLEXERA_CASES')
    )
    foreach ($r in $rows) { [pscustomobject]@{ App = "$($r[0])-$Environment"; Login = $r[1]; Variable = $r[2] } }
}

# One part of a Npgsql connection string (Username, Password, Host...), or '' when it isn't there
function Get-ConnectionPart([string]$Connection, [string]$Key) {
    return [regex]::Match("$Connection", "(?:^|;)\s*$Key=([^;]*)").Groups[1].Value
}

# Letters and digits only, so it needs no quoting in a connection string or in SQL. 40 of 62 characters is about 238 bits.
function New-DbPassword {
    $chars = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789'
    $bytes = New-Object byte[] 64
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $out = New-Object System.Text.StringBuilder
        while ($out.Length -lt 40) {
            $rng.GetBytes($bytes)
            # 248 = 4 x 62: higher bytes are dropped so every character is equally likely
            foreach ($b in $bytes) { if ($b -lt 248 -and $out.Length -lt 40) { [void]$out.Append($chars[$b % 62]) } }
        }
        return $out.ToString()
    } finally { $rng.Dispose() }
}

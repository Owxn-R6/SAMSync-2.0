<#
.SYNOPSIS
    The one way to deploy an environment (issue #280). Previews by default; nothing changes without -Apply.

.DESCRIPTION
    1. Checks every image for the commit exists.
    2. Shows what each app and job runs now and what it would run.
       With -Infrastructure, also a Bicep what-if, refused if it would take anything away from the running apps.
    3. Database: apply-db.ps1 -DryRun on the live and demo databases; -ApplyDatabase runs the new scripts.
    4. -Apply: pins every app and job to the commit (or applies main.bicep with -Infrastructure).
    5. Smoke checks, and the command that rolls back.

    Secrets are read from the running apps (or -KeyVaultName, or for a new environment your environment variables).
    None are ever generated or changed, except app database passwords with -AppDbLogins (issue #37, see
    docs/runbooks/app-db-logins.md). Works in Windows PowerShell 5.1 and PowerShell 7.

.EXAMPLE
    .\infra\deploy.ps1 -Environment dev -ImageTag sha-1234567                          # preview
    .\infra\deploy.ps1 -Environment dev -ImageTag sha-1234567 -ApplyDatabase -Apply    # release
    .\infra\deploy.ps1 -Environment dev -ImageTag sha-1234567 -Infrastructure          # preview Bicep changes too
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][ValidateSet('dev', 'test', 'prod')][string]$Environment,
    # The commit to run, e.g. sha-1234567
    [Parameter(Mandatory = $true)][string]$ImageTag,
    [switch]$Apply,
    # Apply main.bicep with env\<environment>.bicepparam, not only the images
    [switch]$Infrastructure,
    # With -Apply: run the new database scripts before the new images
    [switch]$ApplyDatabase,
    # Don't look at the database (rollback, or no database access from here)
    [switch]$SkipDatabase,
    # Go ahead although the what-if takes something away. Read the list first.
    [switch]$AllowRemove,
    # A new environment with no IP allowlist
    [switch]$AllowPublic,
    # Read secrets the running apps don't have from this Key Vault (secret names like AUTH-SIGNING-KEY)
    [string]$KeyVaultName,
    # With -Infrastructure: give every app that still signs in to the database as the admin its own login (db/087), with a new password
    [switch]$AppDbLogins,
    # With -Infrastructure: switch every app back to the admin login (the rollback for -AppDbLogins)
    [switch]$AdminDbLogin,
    [int]$SmokeAttempts = 8
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'deploy-lib.ps1')
if ($AppDbLogins -and $AdminDbLogin) { throw 'Use -AppDbLogins or -AdminDbLogin, not both.' }
if (($AppDbLogins -or $AdminDbLogin) -and -not $Infrastructure) { throw '-AppDbLogins and -AdminDbLogin change secrets, so they need -Infrastructure.' }

$tag = ConvertTo-ImageTag $ImageTag
$rg = (Import-PowerShellDataFile (Join-Path $PSScriptRoot 'env\environments.psd1'))[$Environment].ResourceGroup
$paramFile = Join-Path $PSScriptRoot "env\$Environment.bicepparam"

function Invoke-Az {
    $out = & az @args --only-show-errors
    if ($LASTEXITCODE -ne 0) { throw "az $($args[0..2] -join ' ') failed." }
    return $out
}
function Get-AzJson { (Invoke-Az @args -o json) -join "`n" | ConvertFrom-Json }

$account = Get-AzJson account show
Write-Host "$Environment : $rg in subscription '$($account.name)', images $tag" -ForegroundColor Cyan

# --- What is running ---
$apps = @{}; foreach ($x in (Get-AzJson containerapp list -g $rg)) { if ($x) { $apps[$x.name] = $x } }
$jobs = @{}; foreach ($x in (Get-AzJson containerapp job list -g $rg)) { if ($x) { $jobs[$x.name] = $x } }
$apiName = "ca-samsync-api-$Environment"; $autoName = "ca-auto-engine-$Environment"
$exists = $apps.ContainsKey($apiName)
if (-not $exists -and -not $Infrastructure) { throw "There is no $apiName in $rg. For a new environment, add -Infrastructure." }

$running = @(foreach ($w in Get-Workloads $Environment) {
        $live = if ($w.Kind -eq 'app') { $apps[$w.Name] } else { $jobs[$w.Name] }
        if ($live) { [pscustomobject]@{ Kind = $w.Kind; Name = $w.Name; Repo = $w.Image; Image = $live.properties.template.containers[0].image } }
        elseif ($exists) { Write-Warning "$($w.Name) isn't deployed. -Infrastructure creates it." }
    })

function Get-SecretNames([string]$Name) {
    $job = @(); if ($jobs.ContainsKey($Name)) { $job = @('job') }
    Invoke-Az containerapp @job secret list -g $rg -n $Name --query '[].name' -o tsv
}
# $null only when the app, job or secret isn't there; a failed read stops the script, so nothing gets blanked
function Get-AppSecret([string]$App, [string]$Name) {
    if (-not ($apps.ContainsKey($App) -or $jobs.ContainsKey($App)) -or @(Get-SecretNames $App) -notcontains $Name) { return $null }
    $job = @(); if ($jobs.ContainsKey($App)) { $job = @('job') }
    return (Invoke-Az containerapp @job secret show -g $rg -n $App --secret-name $Name --query value -o tsv)
}
function Get-AppSetting([string]$App, [string]$Name) {
    if (-not $apps.ContainsKey($App)) { return $null }
    return ($apps[$App].properties.template.containers[0].env | Where-Object { $_.name -eq $Name }).value
}

$setByUs = New-Object System.Collections.Generic.List[string]
$newLogins = @{}
function Set-DeployVariable([string]$Name, [string]$Live, [switch]$Required) {
    $current = [Environment]::GetEnvironmentVariable($Name)
    $value = $Live
    if (-not $value -and $KeyVaultName) {
        $secret = $Name.Replace('_', '-')
        if (Invoke-Az keyvault secret list --vault-name $KeyVaultName --query "[?name=='$secret'].name" -o tsv) {
            $value = Invoke-Az keyvault secret show --vault-name $KeyVaultName --name $secret --query value -o tsv
        }
    }
    if ($value) {
        if ($current -and $current -ne $value) { Write-Warning "`$env:$Name differs from the running value, which is kept." }
        [Environment]::SetEnvironmentVariable($Name, $value)
        $setByUs.Add($Name)
    } elseif ($Required -and -not $current) {
        throw "No $Name in the running environment or Key Vault. Set `$env:$Name to the existing value (a new environment: a new one, kept in your password manager)."
    }
}

try {
    # --- Settings and secrets from the running environment ---
    # Issue #37: once the API signs in as its own login, the admin password is kept only in its pg-admin-password secret
    $pgConn = Get-AppSecret $apiName 'pg-conn'
    $adminPassword = Get-AppSecret $apiName 'pg-admin-password'
    if (-not $adminPassword -and (Get-ConnectionPart $pgConn 'Username') -notlike 'app_*') { $adminPassword = Get-ConnectionPart $pgConn 'Password' }
    Set-DeployVariable POSTGRES_ADMIN_PASSWORD $adminPassword -Required:($Infrastructure -or -not $SkipDatabase)
    $registry = $null
    if ($apps.ContainsKey($autoName)) { $registry = $apps[$autoName].properties.configuration.registries | Where-Object { $_.server -eq 'ghcr.io' } | Select-Object -First 1 }
    Set-DeployVariable GHCR_USERNAME $registry.username
    Set-DeployVariable GHCR_PASSWORD $(if ($registry.passwordSecretRef) { Get-AppSecret $autoName $registry.passwordSecretRef })

    # --- 1. Images exist ---
    $headers = @{}
    if ($env:GHCR_USERNAME -and $env:GHCR_PASSWORD) {
        $headers.Authorization = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("$($env:GHCR_USERNAME):$($env:GHCR_PASSWORD)"))
    }
    foreach ($repo in (Get-Workloads $Environment | ForEach-Object { $_.Image } | Sort-Object -Unique)) {
        try {
            $token = (Invoke-RestMethod -Uri "https://ghcr.io/token?service=ghcr.io&scope=repository:owxn-r6/${repo}:pull" -Headers $headers).token
            $null = Invoke-WebRequest -UseBasicParsing -Method Head -Uri "https://ghcr.io/v2/owxn-r6/$repo/manifests/$tag" -Headers @{
                Authorization = "Bearer $token"; Accept = 'application/vnd.oci.image.index.v1+json,application/vnd.oci.image.manifest.v1+json,application/vnd.docker.distribution.manifest.v2+json,application/vnd.docker.distribution.manifest.list.v2+json'
            }
        } catch { throw "No image $repo`:$tag (or no access). Images are built from main by GitHub Actions: check the run for that commit. $($_.Exception.Message)" }
    }

    # --- 2. Preview ---
    Write-Host "`nApps and jobs:" -ForegroundColor Cyan
    foreach ($w in $running) { Write-Host "  $($w.Name): $(($w.Image -split '/')[-1]) -> $($w.Repo):$tag" }
    $rollback = @(if ($running) { Get-RollbackCommands $running $Environment $rg })

    if (-not $Infrastructure) {
        foreach ($site in "ca-samsync-site-$Environment", "ca-orbit-site-$Environment") {
            $port = $apps[$site].properties.configuration.ingress.targetPort
            if ($port -and $port -ne 8080) { throw "$site listens on port $port but the images use 8080. Run: az containerapp ingress update -g $rg -n $site --target-port 8080" }
        }
    } else {
        Set-DeployVariable AUTH_SIGNING_KEY (Get-AppSecret $apiName 'auth-signing-key') -Required
        Set-DeployVariable INTERNAL_SERVICE_KEY (Get-AppSecret $apiName 'internal-service-key') -Required
        Set-DeployVariable CONNECTOR_ENCRYPTION_KEY (Get-AppSecret $autoName 'connector-encryption-key') -Required
        Set-DeployVariable NOTIFICATION_WEBHOOK_URL (Get-AppSecret "ca-notify-engine-$Environment" 'notification-webhook-url')
        Set-DeployVariable BOOTSTRAP_ADMIN_EMAILS (Get-AppSetting $apiName 'Bootstrap__AdminEmails')
        Set-DeployVariable AI_SUMMARIES_ENDPOINT (Get-AppSetting $autoName 'AzureOpenAI__Endpoint')
        Set-DeployVariable AI_SUMMARIES_DEPLOYMENT (Get-AppSetting $autoName 'AzureOpenAI__Deployment')
        Set-DeployVariable CONNECTOR_ALLOWED_PRIVATE_HOSTS (Get-AppSetting $autoName 'CONNECTOR_ALLOWED_PRIVATE_HOSTS')
        Set-DeployVariable ORBIT_FIRST_ADMIN (Get-AppSetting "ca-orbit-api-$Environment" 'ORBIT_FIRST_ADMIN')
        Set-DeployVariable FLEXERA_USERNAME (Get-AppSecret "job-flexera-cases-$Environment" 'flexera-username')
        Set-DeployVariable FLEXERA_PASSWORD (Get-AppSecret "job-flexera-cases-$Environment" 'flexera-password')
        # Issue #666: keeps the running key; the first time, makes one
        Set-DeployVariable FLEXERA_JOB_KEY (Get-AppSecret $autoName 'flexera-job-key')
        if (-not $env:FLEXERA_JOB_KEY) { $env:FLEXERA_JOB_KEY = New-DbPassword; $setByUs.Add('FLEXERA_JOB_KEY') }
        Set-DeployVariable ALLOWED_CLIENT_IP ($apps["ca-samsync-site-$Environment"].properties.configuration.ingress.ipSecurityRestrictions | Select-Object -First 1).ipAddressRange
        Set-DeployVariable ADMIN_ALLOWED_CLIENT_IP ($apps["ca-admin-$Environment"].properties.configuration.ingress.ipSecurityRestrictions | Select-Object -First 1).ipAddressRange
        $groups = Get-AzJson resource list -g $rg --resource-type Microsoft.Insights/actionGroups
        if (@($groups.name) -contains "ag-samsync-$Environment") {
            Set-DeployVariable ALERT_EMAIL (Invoke-Az resource show -g $rg --resource-type Microsoft.Insights/actionGroups -n "ag-samsync-$Environment" --query 'properties.emailReceivers[0].emailAddress' -o tsv)
        }
        if (-not $env:ALLOWED_CLIENT_IP) {
            if (-not $exists -and -not $AllowPublic) { throw 'Set $env:ALLOWED_CLIENT_IP, or pass -AllowPublic to open the new sites to the internet.' }
            Write-Warning 'No IP allowlist: the sites are open to the internet.'
        }
        [Environment]::SetEnvironmentVariable('IMAGE_TAG', $tag); $setByUs.Add('IMAGE_TAG')

        # Issue #37: an app keeps the login it signs in with now; -AppDbLogins moves the others to their own, -AdminDbLogin all back
        Write-Host "`nDatabase logins:" -ForegroundColor Cyan
        foreach ($l in Get-AppDbLogins $Environment) {
            [Environment]::SetEnvironmentVariable($l.Variable, $null)   # only what is worked out here reaches main.bicep
            if (-not ($apps.ContainsKey($l.App) -or $jobs.ContainsKey($l.App))) { continue }
            $conn = Get-AppSecret $l.App 'pg-conn'
            $now = Get-ConnectionPart $conn 'Username'
            if ($AdminDbLogin) { $next = 'the admin login' }
            elseif ($now -eq $l.Login) { Set-DeployVariable $l.Variable (Get-ConnectionPart $conn 'Password'); $next = $l.Login }
            elseif ($AppDbLogins) {
                $newLogins[$l.Login] = New-DbPassword
                [Environment]::SetEnvironmentVariable($l.Variable, $newLogins[$l.Login]); $setByUs.Add($l.Variable)
                $next = "$($l.Login) (new password)"
            } else { $next = 'the admin login' }
            Write-Host "  $($l.App): $now -> $next"
        }
        if ($newLogins.Count -and $SkipDatabase) { throw '-AppDbLogins sets the new passwords in the database, so it can''t run with -SkipDatabase.' }

        Write-Host "`nBicep what-if:" -ForegroundColor Cyan
        Invoke-Az deployment group what-if -g $rg --parameters $paramFile
        $whatIf = Get-AzJson deployment group what-if -g $rg --parameters $paramFile --no-pretty-print
        $liveSecrets = @{}
        foreach ($name in @($apps.Keys) + @($jobs.Keys)) { $liveSecrets[$name] = @(Get-SecretNames $name) }
        $risks = @(Get-WhatIfRisks $whatIf.changes $liveSecrets $exists)
        if ($risks) {
            Write-Host "`nThis would take things away from the running environment:" -ForegroundColor Yellow
            $risks | ForEach-Object { Write-Host "  - $_" -ForegroundColor Yellow }
            if ($Apply -and -not $AllowRemove) { throw 'Nothing changed. Put them in main.bicep or the parameter file, or pass -AllowRemove if losing them is intended.' }
        }
    }

    # --- 3. Database ---
    function Invoke-Database([switch]$DryRun, [hashtable]$LoginPasswords) {
        $conn = Get-AppSecret $apiName 'pg-conn'
        $server = [regex]::Match($conn, 'Host=([^;.]+)').Groups[1].Value
        $database = [regex]::Match($conn, 'Database=([^;]+)').Groups[1].Value
        $script = Join-Path $PSScriptRoot '..\db\apply-db.ps1'
        foreach ($demo in $false, $true) {
            $extra = @{ DryRun = [bool]$DryRun; Demo = $demo }
            if (-not $demo) { $extra.DatabaseName = $database; if ($LoginPasswords) { $extra.LoginPasswords = $LoginPasswords } }
            & $script -PostgresServerName $server -ResourceGroupName $rg @extra
        }
    }
    if ($exists -and -not $SkipDatabase) {
        Write-Host "`nDatabase (dry run, live then demo):" -ForegroundColor Cyan
        $dry = @(Invoke-Database -DryRun 6>&1)
        $dry | ForEach-Object { Write-Host "  $_" }
        $pending = @(Get-PendingScripts $dry)
        if ($pending -and $Apply -and -not $ApplyDatabase) { throw "New database scripts haven't run: $($pending -join ', '). Add -ApplyDatabase (or -SkipDatabase if they have)." }
    }

    if (-not $Apply) {
        Write-Host "`nPreview only: nothing was changed. Add -Apply to deploy." -ForegroundColor Green
        return
    }

    if ($rollback) {
        Write-Host "`nTo roll back (the database is not rolled back):" -ForegroundColor Cyan
        $rollback | ForEach-Object { Write-Host "  $_" }
    }

    # --- 4. Apply. An existing database is updated before the code that needs it; a new one after it exists ---
    if ($exists -and $ApplyDatabase -and -not $SkipDatabase) { Invoke-Database }
    # Before the apps get them: a login is made by db/087 without a password, so it can't sign in until here
    if ($exists -and $newLogins.Count) { Invoke-Database -LoginPasswords $newLogins }
    if ($Infrastructure) {
        $null = Invoke-Az deployment group create -g $rg -n "samsync-$Environment-$(Get-Date -Format yyyyMMddHHmmss)" --parameters $paramFile -o none
        if (-not $exists) {
            foreach ($x in (Get-AzJson containerapp list -g $rg)) { $apps[$x.name] = $x }
            if ($ApplyDatabase -and -not $SkipDatabase) { Invoke-Database }
        }
    } else {
        foreach ($w in $running) {
            Write-Host "Updating $($w.Name)..."
            $job = @(); if ($w.Kind -eq 'job') { $job = @('job') }
            $null = Invoke-Az containerapp @job update -g $rg -n $w.Name --image "ghcr.io/owxn-r6/$($w.Repo):$tag" -o none
        }
    }

    # --- 5. Smoke checks ---
    function Get-HttpStatus([string]$Url) {
        try {
            $request = [System.Net.HttpWebRequest]::Create($Url)
            $request.AllowAutoRedirect = $false
            $request.Timeout = 60000
            $response = $request.GetResponse()
        } catch [System.Net.WebException] { $response = $_.Exception.Response } catch { $response = $null }
        if (-not $response) { return 0 }
        try { return [int]$response.StatusCode } finally { $response.Close() }
    }
    Write-Host "`nSmoke checks:" -ForegroundColor Cyan
    $failed = @()
    $checks = @(
        @("ca-samsync-site-$Environment", '/', 200), @("ca-samsync-site-$Environment", '/api/health', 200),
        @("ca-admin-$Environment", '/', 200), @("ca-admin-$Environment", '/api/health', 200),
        @("ca-orbit-site-$Environment", '/', 302)
    )
    foreach ($check in $checks) {
        $app, $path, $want = $check
        if (-not $apps.ContainsKey($app)) { continue }
        $url = "https://$($apps[$app].properties.configuration.ingress.fqdn)$path"
        for ($i = 1; ; $i++) {
            $got = Get-HttpStatus $url
            if ($got -eq $want -or $i -ge $SmokeAttempts) { break }
            Start-Sleep -Seconds 10
        }
        Write-Host "  $app $path : $got (want $want)"
        if ($got -ne $want) { $failed += "$app $path gave $got" }
    }
    # The engines and the API have no public address, so check their new revision came up
    foreach ($w in ($running | Where-Object Kind -eq 'app')) {
        for ($i = 1; ; $i++) {
            $p = (Get-AzJson containerapp show -g $rg -n $w.Name).properties
            if ($p.latestReadyRevisionName -eq $p.latestRevisionName -or $i -ge $SmokeAttempts) { break }
            Start-Sleep -Seconds 10
        }
        if ($p.latestReadyRevisionName -ne $p.latestRevisionName) { $failed += "$($w.Name): revision $($p.latestRevisionName) isn't ready" }
    }
    if ($failed) { throw "Deployed, but checks failed: $($failed -join '; '). A 403 means you're outside the IP allowlist. Roll back with the command above." }
    Write-Host "`n$Environment is running $tag." -ForegroundColor Green
} finally {
    foreach ($name in $setByUs) { [Environment]::SetEnvironmentVariable($name, $null) }
}

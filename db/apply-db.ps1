[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$PostgresServerName,
    [string]$ResourceGroupName = 'rg-samsync-orbit-dev',
    [string]$DatabaseName,
    [string]$AdminUser = 'pgadmin',
    # Issue #140: build the separate demo database instead. Only the demo database gets made-up seed data.
    [switch]$Demo,
    # Which scripts have run is kept in public.schema_migrations, and those are skipped.
    # -Baseline: record every script as already run, without running any. Once, for a database set up before the record existed.
    [switch]$Baseline,
    # -Force: run recorded scripts again (they are written to be safe to repeat).
    [switch]$Force,
    # -DryRun: only list what would happen. Changes nothing.
    [switch]$DryRun,
    # Issue #37: app login -> password, set after the scripts (db/087 makes the logins without one). infra/deploy.ps1 -AppDbLogins
    # passes them; logins belong to the whole server, so once is enough for live and demo.
    [hashtable]$LoginPasswords
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $scriptDir 'migration-plan.ps1')
. (Join-Path $scriptDir '..\infra\secret-args.ps1')
if ($Baseline -and $Force) { throw 'Use -Baseline or -Force, not both.' }
foreach ($login in @(if ($LoginPasswords) { $LoginPasswords.Keys })) {  # @($null.Keys) would be one $null entry
    # Both go into SQL as they are, so only what infra/deploy.ps1 makes is accepted
    if ($login -notmatch '^app_[a-z_]+$') { throw "'$login' isn't an app login." }
    if ($LoginPasswords[$login] -cnotmatch '^[A-Za-z0-9]{32,}$') { throw "The password for $login must be 32 or more letters and digits." }
}
if (-not $DatabaseName) { $DatabaseName = if ($Demo) { 'samsync_orbit_demo' } else { 'samsync_orbit_dev' } }
if ($Demo -and $DatabaseName -notlike '*demo*') { throw "With -Demo the database name must contain 'demo', so made-up data never lands in a live database." }
if (-not $Demo -and $DatabaseName -like '*demo*') { throw "'$DatabaseName' looks like the demo database. Add -Demo." }
# Every db\NNN_*.sql, in number order, so a new script needs no edit here.
# Run by hand only, never from here: 014 asks everyone to choose a new password.
$manualScripts = @('014_password_rules_everyone_rechooses.sql')
$sqlFiles = @(Get-NumberedScripts $scriptDir | Where-Object { $manualScripts -notcontains (Split-Path -Leaf $_) })

# Made-up customers, cases, renewals and projects go only into the demo database (issue #140).
$seedFiles = @('003_seed_dev_data.sql', '007_orbit_seed_demo.sql')
if ($Demo) {
    $sqlFiles += (Join-Path $scriptDir 'demo\demo_seed.sql')
    $sqlFiles += (Join-Path $scriptDir 'demo\demo_seed_consultancy.sql')
    $sqlFiles += (Join-Path $scriptDir 'demo\demo_seed_servers.sql')
    $sqlFiles += (Join-Path $scriptDir 'demo\demo_seed_showcase.sql')
    $sqlFiles += (Join-Path $scriptDir 'demo\demo_seed_quarterly.sql')
} else {
    $sqlFiles = $sqlFiles | Where-Object { $seedFiles -notcontains (Split-Path -Leaf $_) }
}

# infra/deploy.ps1 passes the password it read from the running app, so it isn't typed twice
$plainPwd = $env:POSTGRES_ADMIN_PASSWORD
if (-not $plainPwd) {
    $securePwd = Read-Host -AsSecureString "Enter PostgreSQL password for '$AdminUser'"
    $bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePwd)
    try {
        $plainPwd = [System.Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr)
    } finally {
        [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
    }
}

$usePsql = $null -ne (Get-Command psql -ErrorAction SilentlyContinue)
$hasAz = $null -ne (Get-Command az -ErrorAction SilentlyContinue)
if (-not $usePsql -and -not $hasAz) {
    throw 'Neither psql nor Azure CLI (az) is installed.'
}

$shortServer = $PostgresServerName -replace '\.postgres\.database\.azure\.com$', ''

if ($hasAz -and -not $DryRun) {
    Write-Host "Allowlisting 'citext' and 'pgcrypto' extensions on '$shortServer'..." -ForegroundColor Cyan
    az postgres flexible-server parameter set `
        --resource-group $ResourceGroupName `
        --server-name $shortServer `
        --name azure.extensions `
        --value 'citext,pgcrypto' `
        --output none
    if ($LASTEXITCODE -ne 0) { throw 'Failed to allowlist azure.extensions parameter.' }
}

if ($Demo -and $hasAz -and -not $DryRun) {
    Write-Host "Making sure database '$DatabaseName' exists on '$shortServer'..." -ForegroundColor Cyan
    az postgres flexible-server db create --resource-group $ResourceGroupName --server-name $shortServer --name $DatabaseName --output none
    if ($LASTEXITCODE -ne 0) { throw "Failed to create database '$DatabaseName'." }
}

if (-not $usePsql) {
    Write-Host 'Ensuring Azure CLI rdbms-connect extension is available...' -ForegroundColor Cyan
    az extension add --name rdbms-connect --upgrade --only-show-errors | Out-Null
}

$pgHost = if ($PostgresServerName -like '*.postgres.database.azure.com') { $PostgresServerName } else { "$PostgresServerName.postgres.database.azure.com" }

# Runs a .sql file, or with -Query returns the single value a query gives back. Throws if the database reports an error.
function Invoke-Sql([string]$File, [string]$Query) {
    if ($usePsql) {
        $env:PGPASSWORD = $plainPwd
        try {
            $connection = "host=$pgHost port=5432 dbname=$DatabaseName user=$AdminUser sslmode=require"
            if ($Query) { $out = psql $connection -v ON_ERROR_STOP=1 -t -A -c $Query }
            else { psql $connection -v ON_ERROR_STOP=1 -f $File | Out-Host }
            if ($LASTEXITCODE -ne 0) { throw "psql failed on $File$Query" }
            if ($Query) { return "$out".Trim() }
        } finally {
            Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
        }
    } else {
        $what = if ($Query) { @('--querytext', $Query, '--output', 'json') } else { @('--file-path', $File) }
        # #227: the password goes to az through a temp file, not the command line
        try {
            $out = az postgres flexible-server execute --name $shortServer --admin-user $AdminUser --admin-password (New-SecretArg $plainPwd) --database-name $DatabaseName @what
        } finally { Remove-SecretArgFiles }
        if ($LASTEXITCODE -ne 0) { throw "az postgres flexible-server execute failed on $File$Query" }
        if ($Query) { return [string](($out -join "`n") | ConvertFrom-Json).value }
        $out | Out-Host
    }
}

function Invoke-SqlText([string]$Sql) {
    $temp = [IO.Path]::GetTempFileName()
    try { [IO.File]::WriteAllText($temp, $Sql); Invoke-Sql -File $temp } finally { Remove-Item $temp }
}

if (-not $DryRun) {
    Invoke-SqlText 'CREATE TABLE IF NOT EXISTS public.schema_migrations (script_name text PRIMARY KEY, checksum text NOT NULL, applied_at timestamptz NOT NULL DEFAULT now(), applied_by text NOT NULL);'
}

# One value, not one row per script: az only returns the first 30 rows.
$history = ''
if ((Invoke-Sql -Query "SELECT CASE WHEN to_regclass('public.schema_migrations') IS NULL THEN 'no' ELSE 'yes' END AS value") -eq 'yes') {
    $history = Invoke-Sql -Query "SELECT coalesce(string_agg(script_name || '=' || checksum, ';'), '') AS value FROM public.schema_migrations"
}

$scripts = $sqlFiles | ForEach-Object {
    [pscustomobject]@{ Name = $_.Substring($scriptDir.Length + 1).Replace('\', '/'); Path = $_; Checksum = Get-ScriptChecksum $_ }
}
$plan = @(Get-MigrationPlan $scripts (ConvertFrom-MigrationHistory $history) -Baseline:$Baseline -Force:$Force)
$appliedBy = "$env:USERNAME".Replace("'", "''")

foreach ($step in $plan) {
    if ($step.Changed) { Write-Warning "$($step.Name) has changed since it was recorded. Put changes in a new numbered script, or use -Force to run it again." }
    if ($DryRun) { Write-Host "$($step.Action.PadRight(6)) $($step.Name)"; continue }
    if ($step.Action -eq 'Skip') { continue }
    if ($step.Action -eq 'Run') {
        Write-Host "Applying $($step.Name)..." -ForegroundColor Cyan
        Invoke-Sql -File $step.Path
    } else {
        Write-Host "Recording $($step.Name) as already applied..." -ForegroundColor Cyan
    }
    Invoke-SqlText "INSERT INTO public.schema_migrations (script_name, checksum, applied_by) VALUES ('$($step.Name)', '$($step.Checksum)', '$appliedBy / ' || current_user) ON CONFLICT (script_name) DO UPDATE SET checksum = excluded.checksum, applied_at = now(), applied_by = excluded.applied_by;"
}

if ($DryRun) { Write-Host 'Dry run: nothing was changed.' -ForegroundColor Green; return }
foreach ($login in @(if ($LoginPasswords) { $LoginPasswords.Keys })) {  # @($null.Keys) would be one $null entry
    Write-Host "Setting the password of $login..." -ForegroundColor Cyan
    Invoke-SqlText "ALTER ROLE $login WITH LOGIN PASSWORD '$($LoginPasswords[$login])';"
}
Write-Host "Database is up to date: $(@($plan | Where-Object Action -eq 'Run').Count) run, $(@($plan | Where-Object Action -eq 'Record').Count) recorded, $(@($plan | Where-Object Action -eq 'Skip').Count) skipped." -ForegroundColor Green

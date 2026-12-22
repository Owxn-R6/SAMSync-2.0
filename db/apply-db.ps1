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
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $scriptDir 'migration-plan.ps1')
. (Join-Path $scriptDir '..\infra\secret-args.ps1')
if ($Baseline -and $Force) { throw 'Use -Baseline or -Force, not both.' }
if (-not $DatabaseName) { $DatabaseName = if ($Demo) { 'samsync_orbit_demo' } else { 'samsync_orbit_dev' } }
if ($Demo -and $DatabaseName -notlike '*demo*') { throw "With -Demo the database name must contain 'demo', so made-up data never lands in a live database." }
if (-not $Demo -and $DatabaseName -like '*demo*') { throw "'$DatabaseName' looks like the demo database. Add -Demo." }
$sqlFiles = @(
    (Join-Path $scriptDir '001_schemas_and_roles.sql'),
    (Join-Path $scriptDir '002_init_40_tables.sql'),
    (Join-Path $scriptDir '003_seed_dev_data.sql'),   # made-up data: demo database only (filtered below)
    (Join-Path $scriptDir '004_auth_credentials.sql'),
    (Join-Path $scriptDir '005_access_requests.sql'),
    (Join-Path $scriptDir '006_automation_rules.sql'),
    (Join-Path $scriptDir '007_orbit_seed_demo.sql'),   # ORBIT's fictional sample customers (Dev only)
    (Join-Path $scriptDir '008_api_clients_and_pages.sql'),
    (Join-Path $scriptDir '009_orbit_read_snapshots.sql'),
    (Join-Path $scriptDir '010_samsync_calendar.sql'),
    (Join-Path $scriptDir '011_admin_console_and_shared_pages.sql'),
    (Join-Path $scriptDir '012_connector_platform.sql'),
    (Join-Path $scriptDir '013_document_generator.sql'),
    (Join-Path $scriptDir '015_account_dropdown_lookups.sql'),   # 014 is a one-off, run by hand
    (Join-Path $scriptDir '016_account_people_lists.sql'),
    (Join-Path $scriptDir '017_orbit_account_indicators.sql'),
    (Join-Path $scriptDir '018_orbit_reads_samsync.sql'),
    (Join-Path $scriptDir '019_account_retirement.sql'),
    (Join-Path $scriptDir '020_admin_reads_snow_atlas_health.sql'),
    (Join-Path $scriptDir '021_flexera_release_notes.sql'),
    (Join-Path $scriptDir '022_flexera_community_cases.sql'),
    (Join-Path $scriptDir '023_samsync_reads_snow_atlas.sql'),
    (Join-Path $scriptDir '024_case_vendor_flag.sql'),
    (Join-Path $scriptDir '025_samsync_saves_release_notes.sql'),
    (Join-Path $scriptDir '026_case_customer_reference.sql'),
    (Join-Path $scriptDir '027_case_servicenow_assignee.sql'),
    (Join-Path $scriptDir '028_hot_customer_history.sql'),
    (Join-Path $scriptDir '029_hot_customer_reasons.sql'),
    (Join-Path $scriptDir '030_orbit_reads_hot_customers.sql'),
    (Join-Path $scriptDir '031_user_sub_role.sql'),
    (Join-Path $scriptDir '032_app_data_mode.sql'),
    (Join-Path $scriptDir '033_case_ai_summaries.sql'),
    (Join-Path $scriptDir '034_case_categories.sql'),
    (Join-Path $scriptDir '035_renewal_workbench.sql'),
    (Join-Path $scriptDir '036_document_review.sql'),
    (Join-Path $scriptDir '037_document_versions.sql'),
    (Join-Path $scriptDir '038_renewal_product_allocations.sql'),
    (Join-Path $scriptDir '039_account_activities.sql'),
    (Join-Path $scriptDir '040_user_session_version.sql'),
    (Join-Path $scriptDir '041_statement_of_work_type.sql'),
    (Join-Path $scriptDir '042_xensam_and_cco_connections.sql'),
    (Join-Path $scriptDir '043_orbit_account_score_history.sql'),
    (Join-Path $scriptDir '044_resolved_closed_cases_inactive.sql'),
    (Join-Path $scriptDir '045_one_built_in_rule_per_job.sql'),
    (Join-Path $scriptDir '046_contact_stakeholders.sql'),
    (Join-Path $scriptDir '047_escalation_engine_grants.sql'),
    (Join-Path $scriptDir '048_servicenow_not_sent.sql'),
    (Join-Path $scriptDir '051_servicenow_codes_orbit_requests.sql')
)

# Made-up customers, cases, renewals and projects go only into the demo database (issue #140).
$seedFiles = @('003_seed_dev_data.sql', '007_orbit_seed_demo.sql')
if ($Demo) {
    $sqlFiles += (Join-Path $scriptDir 'demo\demo_seed.sql')
} else {
    $sqlFiles = $sqlFiles | Where-Object { $seedFiles -notcontains (Split-Path -Leaf $_) }
}

$securePwd = Read-Host -AsSecureString "Enter PostgreSQL password for '$AdminUser'"
$bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePwd)
try {
    $plainPwd = [System.Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr)
} finally {
    [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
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
Write-Host "Database is up to date: $(@($plan | Where-Object Action -eq 'Run').Count) run, $(@($plan | Where-Object Action -eq 'Record').Count) recorded, $(@($plan | Where-Object Action -eq 'Skip').Count) skipped." -ForegroundColor Green

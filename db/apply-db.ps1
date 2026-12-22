[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$PostgresServerName,
    [string]$ResourceGroupName = 'rg-samsync-orbit-dev',
    [string]$DatabaseName,
    [string]$AdminUser = 'pgadmin',
    # Issue #140: build the separate demo database instead. Only the demo database gets made-up seed data.
    [switch]$Demo
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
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
    (Join-Path $scriptDir '039_account_activities.sql')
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

if ($hasAz) {
    Write-Host "Allowlisting 'citext' and 'pgcrypto' extensions on '$shortServer'..." -ForegroundColor Cyan
    az postgres flexible-server parameter set `
        --resource-group $ResourceGroupName `
        --server-name $shortServer `
        --name azure.extensions `
        --value 'citext,pgcrypto' `
        --output none
    if ($LASTEXITCODE -ne 0) { throw 'Failed to allowlist azure.extensions parameter.' }
}

if ($Demo -and $hasAz) {
    Write-Host "Making sure database '$DatabaseName' exists on '$shortServer'..." -ForegroundColor Cyan
    az postgres flexible-server db create --resource-group $ResourceGroupName --server-name $shortServer --database-name $DatabaseName --output none
    if ($LASTEXITCODE -ne 0) { throw "Failed to create database '$DatabaseName'." }
}

if (-not $usePsql) {
    Write-Host 'Ensuring Azure CLI rdbms-connect extension is available...' -ForegroundColor Cyan
    az extension add --name rdbms-connect --upgrade --only-show-errors | Out-Null
}

foreach ($file in $sqlFiles) {
    $fileName = Split-Path -Leaf $file
    Write-Host "Applying $fileName..." -ForegroundColor Cyan
    if ($usePsql) {
        $pgHost = if ($PostgresServerName -like '*.postgres.database.azure.com') { $PostgresServerName } else { "$PostgresServerName.postgres.database.azure.com" }
        $env:PGPASSWORD = $plainPwd
        try {
            psql "host=$pgHost port=5432 dbname=$DatabaseName user=$AdminUser sslmode=require" -v ON_ERROR_STOP=1 -f $file
            if ($LASTEXITCODE -ne 0) { throw "psql failed on $fileName" }
        } finally {
            Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
        }
    } else {
        az postgres flexible-server execute `
            --name $shortServer `
            --admin-user $AdminUser `
            --admin-password $plainPwd `
            --database-name $DatabaseName `
            --file-path $file
        if ($LASTEXITCODE -ne 0) { throw "az postgres flexible-server execute failed on $fileName" }
    }
}

Write-Host 'All SQL bootstrap and seed scripts applied cleanly!' -ForegroundColor Green

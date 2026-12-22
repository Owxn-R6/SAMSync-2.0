[CmdletBinding()]
param(
    # The image tag to run, e.g. sha-ab0aa08 (the merge commit on main). Dev is pinned to sha tags.
    [Parameter(Mandatory = $true)]
    [string]$ImageTag,
    [string]$ResourceGroupName = 'rg-samsync-orbit-dev-eu',
    [string]$EnvironmentName = 'dev',
    # Only change the Flexera Community sign-in on the existing job (e.g. when the bot account replaces a personal one)
    [switch]$UpdateSignIn
)

# Adds the Flexera case job (job-flexera-cases-dev) to the EXISTING dev environment without a Bicep redeploy.
# Every 30 minutes it signs in to the Flexera Community with a headless browser, reads the case list and
# sends the cases to the automation engine, which saves them in shared.cases (case_source 'Flexera').
#
# The Flexera Community username and password are asked for here and stored only as secrets on the job.
# They are never printed, never saved to a file and never go anywhere except the job.
# It reuses the internal key and registry sign-in the automation app already has.
#
# Before the first run: in the Admin console add a connection with platform FlexeraCommunity,
# base URL https://community.flexera.com, auth None, and give it the dataset 'cases'.
# Works in Windows PowerShell 5.1 and PowerShell 7.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'secret-args.ps1')

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw 'Azure CLI (az) is not installed. Run: winget install Microsoft.AzureCLI'
}

$autoApp = "ca-auto-engine-$EnvironmentName"
$jobName = "job-flexera-cases-$EnvironmentName"
$image   = "ghcr.io/owxn-r6/samsync-flexera-cases:$ImageTag"

function Get-AppSecret([string]$App, [string]$Name) {
    $names = az containerapp secret list -n $App -g $ResourceGroupName --query '[].name' -o tsv
    if ($LASTEXITCODE -ne 0) { throw "Couldn't list the secrets of $App." }
    if (@($names) -notcontains $Name) { return $null }
    $value = az containerapp secret show -n $App -g $ResourceGroupName --secret-name $Name --query value -o tsv
    if ($LASTEXITCODE -ne 0) { throw "Couldn't read secret '$Name' from $App." }
    return $value
}

function Read-SignIn {
    $user = Read-Host 'Flexera Community username'
    if ([string]::IsNullOrWhiteSpace($user)) { throw 'A username is required.' }
    $secure = Read-Host 'Flexera Community password' -AsSecureString
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { $pw = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
    if ([string]::IsNullOrEmpty($pw)) { throw 'A password is required.' }
    return @($user.Trim(), $pw)
}

# az on Windows is a .cmd file, so cmd.exe re-reads its arguments: a password with & | < > ^ or % is cut short or
# treated as a redirect ("The system cannot find the file specified"). So the sign-in never goes on az's command line:
# it is written to a private temp file that az rest reads (@file), and the file is deleted straight away.
function Set-SignInSecrets([string]$User, [string]$Password) {
    $subId = az account show --query id -o tsv
    if ($LASTEXITCODE -ne 0 -or -not $subId) { throw 'Run az login first.' }
    $uri = "https://management.azure.com/subscriptions/$subId/resourceGroups/$ResourceGroupName/providers/Microsoft.App/jobs/${jobName}?api-version=2024-03-01"

    $job = az rest --method get --uri $uri -o json | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or -not $job) { throw "Couldn't read $jobName." }

    # A PATCH replaces the whole secret list, so keep the job's other secrets (internal key, registry password) as they are.
    $secrets = @()
    $names = az containerapp job secret list -n $jobName -g $ResourceGroupName --query '[].name' -o tsv
    foreach ($name in @($names)) {
        if (-not $name -or $name -eq 'flexera-username' -or $name -eq 'flexera-password') { continue }
        $value = az containerapp job secret show -n $jobName -g $ResourceGroupName --secret-name $name --query value -o tsv
        if ($LASTEXITCODE -ne 0) { throw "Couldn't read secret '$name' from $jobName." }
        $secrets += @{ name = $name; value = $value }
    }
    $secrets += @{ name = 'flexera-username'; value = $User }
    $secrets += @{ name = 'flexera-password'; value = $Password }

    $config = $job.properties.configuration
    $config | Add-Member -NotePropertyName secrets -NotePropertyValue $secrets -Force
    $body = @{ properties = @{ configuration = $config } } | ConvertTo-Json -Depth 30 -Compress

    $file = Join-Path ([IO.Path]::GetTempPath()) ("flexera-signin-" + [Guid]::NewGuid().ToString('N') + '.json')
    try {
        [IO.File]::WriteAllText($file, $body, (New-Object Text.UTF8Encoding $false))
        az rest --method patch --uri $uri --body "@$file" --headers 'Content-Type=application/json' --output none
        if ($LASTEXITCODE -ne 0) { throw "Couldn't save the sign-in on $jobName." }
    }
    finally {
        if (Test-Path $file) { Remove-Item $file -Force }
        $body = $null; $secrets = $null
    }
}

Write-Host "Checking $ResourceGroupName..." -ForegroundColor Cyan
$existing = az containerapp job list -g $ResourceGroupName --query "[?name=='$jobName'].name" -o tsv

if ($UpdateSignIn) {
    if (-not $existing) { throw "$jobName doesn't exist yet. Run this script without -UpdateSignIn first." }
    $signIn = Read-SignIn
    try { Set-SignInSecrets $signIn[0] $signIn[1] } finally { $signIn = $null }
    Write-Host "Updated. The next run (on the hour or half hour) uses the new sign-in." -ForegroundColor Green
    return
}

if ($existing) { throw "$jobName already exists. To change its image use: az containerapp job update -g $ResourceGroupName -n $jobName --image $image" }

$envId = az containerapp show -n $autoApp -g $ResourceGroupName --query properties.environmentId -o tsv
if ($LASTEXITCODE -ne 0 -or -not $envId) { throw "Couldn't find $autoApp in $ResourceGroupName." }
$domain = az containerapp env show --ids $envId --query properties.defaultDomain -o tsv

$internalKey = Get-AppSecret $autoApp 'internal-service-key'

# The GHCR images are private: reuse the registry sign-in the automation app already pulls with
$registryArgs = @()
$registry = az containerapp registry list -n $autoApp -g $ResourceGroupName --query "[?server=='ghcr.io'] | [0]" -o json | ConvertFrom-Json
if ($registry -and $registry.username -and $registry.passwordSecretRef) {
    $registryPassword = Get-AppSecret $autoApp $registry.passwordSecretRef
    if ($registryPassword) {
        $registryArgs = @('--registry-server', 'ghcr.io', '--registry-username', $registry.username, '--registry-password', (New-SecretArg $registryPassword))
    }
}
if (-not $registryArgs) { Write-Warning "$autoApp has no ghcr.io registry sign-in. That's fine only if the images are public." }

$signIn = Read-SignIn
# Placeholders first (the env vars need the secrets to exist); the real sign-in is set below without going through cmd.exe.
$secrets = @('flexera-username=pending', 'flexera-password=pending')
$envVars = @(
    'FLEXERA_COMMUNITY_USERNAME=secretref:flexera-username',
    'FLEXERA_COMMUNITY_PASSWORD=secretref:flexera-password',
    "AUTO_ENGINE_URL=https://$autoApp.internal.$domain"
)
if ($internalKey) {
    $secrets += "internal-service-key=$(New-SecretArg $internalKey)"
    $envVars += 'INTERNAL_SERVICE_KEY=secretref:internal-service-key'
}

Write-Host "Creating $jobName from $image (every 30 minutes)..." -ForegroundColor Cyan
try {
    az containerapp job create -n $jobName -g $ResourceGroupName --environment $envId `
        --trigger-type Schedule --cron-expression '*/30 * * * *' `
        --replica-timeout 900 --replica-retry-limit 0 --parallelism 1 --replica-completion-count 1 `
        --image $image --cpu 1 --memory 2Gi `
        @registryArgs --secrets @secrets --env-vars @envVars --output none
} finally { Remove-SecretArgFiles }
$secrets = $null
if ($LASTEXITCODE -ne 0) { $signIn = $null; throw "Couldn't create $jobName." }
try { Set-SignInSecrets $signIn[0] $signIn[1] } finally { $signIn = $null }

Write-Host ''
Write-Host "$jobName created. It runs on the hour and half hour." -ForegroundColor Green
Write-Host "Run it now:   az containerapp job start -n $jobName -g $ResourceGroupName"
Write-Host "Its runs:     az containerapp job execution list -n $jobName -g $ResourceGroupName -o table"
Write-Host 'Its result also shows on the FlexeraCommunity connection''s cases dataset in the Admin console.'
Write-Host "Stop it:      az containerapp job delete -n $jobName -g $ResourceGroupName   (run this script again to bring it back)"

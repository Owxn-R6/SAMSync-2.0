[CmdletBinding()]
param(
    # Where the monthly cost alerts go.
    [Parameter(Mandatory = $true)]
    [string]$AlertEmail,
    [string]$ResourceGroupName = 'rg-samsync-orbit-dev-eu',
    [string]$EnvironmentName = 'dev',
    # Globally unique: it becomes https://<name>.openai.azure.com
    [Parameter(Mandatory = $true)]
    [string]$AccountName,
    # Sweden Central with a regional (Standard) deployment keeps case text in Sweden. The Free Trial subscription has
    # no North Europe or EU Data Zone quota (checked 2026-12-21), and gpt-4o-mini can no longer be deployed regionally
    # (retired for new deployments 2026-03-31), so dev uses gpt-4o. Production will likely move to a UK region.
    [string]$Location = 'swedencentral',
    [string]$Model = 'gpt-4o',
    [string]$ModelVersion = '2024-11-20',
    [string]$DeploymentSku = 'Standard',
    # Thousands of tokens a minute. 10 is plenty for one case at a time.
    [int]$Capacity = 10,
    [int]$MonthlyBudget = 10
)

# Issue #141: sets up AI case summaries in the EXISTING dev environment without a Bicep redeploy.
#   1. An Azure OpenAI account that only accepts Entra sign-in (no keys), with its audit logs going to the
#      environment's Log Analytics workspace, and one model deployment.
#   2. Lets the automation engine's managed identity (mi-auto-engine-<env>) call it.
#   3. Points the automation engine at it (AzureOpenAI__Endpoint, AzureOpenAI__Deployment, AZURE_CLIENT_ID).
#   4. A monthly budget on the resource group, emailing at 80% and 100%.
# Usage: .\add-ai-summaries-dev.ps1 -AlertEmail <address> -AccountName <globally-unique-name>
# Safe to run again. Summaries stay off until an Admin picks Manual or Automatic in the admin console
# (db/033 starts them on Manual), and only run on cases someone asks for until then.
# Works in Windows PowerShell 5.1 and PowerShell 7.

$ErrorActionPreference = 'Stop'

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw 'Azure CLI (az) is not installed. Run: winget install Microsoft.AzureCLI'
}
$subId = az account show --query id -o tsv
if ($LASTEXITCODE -ne 0 -or -not $subId) { throw 'Run az login first.' }

$autoApp = "ca-auto-engine-$EnvironmentName"
$identity = "mi-auto-engine-$EnvironmentName"

Write-Host "1/4 Azure OpenAI account $AccountName in $Location" -ForegroundColor Cyan
# A list, not "show": in Windows PowerShell 5.1 az's "not found" on stderr stops the script.
$accountId = az cognitiveservices account list -g $ResourceGroupName --query "[?name=='$AccountName'].id | [0]" -o tsv
if (-not $accountId) {
    az cognitiveservices account create -n $AccountName -g $ResourceGroupName -l $Location `
        --kind OpenAI --sku S0 --custom-domain $AccountName --yes --only-show-errors -o none
    if ($LASTEXITCODE -ne 0) { throw "Couldn't create the Azure OpenAI account." }
    $accountId = az cognitiveservices account list -g $ResourceGroupName --query "[?name=='$AccountName'].id | [0]" -o tsv
}
if (-not $accountId) { throw "Azure OpenAI account $AccountName wasn't found after creating it." }
# Entra sign-in only: the account's keys stop working.
az resource update --ids $accountId --set properties.disableLocalAuth=true --only-show-errors -o none
if ($LASTEXITCODE -ne 0) { throw "Couldn't turn off key sign-in on $AccountName." }
# Who called the account and when (Audit logs), kept in the environment's existing Log Analytics workspace (log-*-<env>).
$workspaceId = az monitor log-analytics workspace list -g $ResourceGroupName --query "[?starts_with(name, 'log-') && ends_with(name, '-$EnvironmentName')].id | [0]" -o tsv
if (-not $workspaceId) { throw "No Log Analytics workspace (log-*-$EnvironmentName) found in $ResourceGroupName." }
# Creating it again with the same name updates it, so this is safe to rerun. The JSON goes in a temp file because az
# on Windows re-reads its arguments through cmd.exe, which mangles the quotes.
$logsFile = New-TemporaryFile
try {
    Set-Content -Path $logsFile -Value '[{"category":"Audit","enabled":true}]' -Encoding ascii
    az monitor diagnostic-settings create -n audit-logs --resource $accountId --workspace $workspaceId `
        --logs "@$logsFile" --only-show-errors -o none
    if ($LASTEXITCODE -ne 0) { throw "Couldn't send $AccountName's audit logs to Log Analytics." }
} finally {
    Remove-Item $logsFile -Force
}
$endpoint = (az cognitiveservices account show -n $AccountName -g $ResourceGroupName --query properties.endpoint -o tsv).TrimEnd('/')

$existing = az cognitiveservices account deployment list -n $AccountName -g $ResourceGroupName --query "[?name=='$Model'].name" -o tsv
if (-not $existing) {
    az cognitiveservices account deployment create -n $AccountName -g $ResourceGroupName --deployment-name $Model `
        --model-name $Model --model-version $ModelVersion --model-format OpenAI `
        --sku-name $DeploymentSku --sku-capacity $Capacity --only-show-errors -o none
    if ($LASTEXITCODE -ne 0) { throw "Couldn't deploy $Model. Check the subscription has $DeploymentSku quota for it in $Location." }
}

Write-Host "2/4 Letting $identity call it" -ForegroundColor Cyan
$principalId = az identity show -n $identity -g $ResourceGroupName --query principalId -o tsv
$clientId = az identity show -n $identity -g $ResourceGroupName --query clientId -o tsv
if (-not $principalId) { throw "Managed identity $identity not found." }
$role = 'Cognitive Services OpenAI User'
$assigned = az role assignment list --assignee $principalId --scope $accountId --role $role --query '[0].id' -o tsv
if (-not $assigned) {
    az role assignment create --assignee-object-id $principalId --assignee-principal-type ServicePrincipal `
        --role $role --scope $accountId --only-show-errors -o none
    if ($LASTEXITCODE -ne 0) { throw "Couldn't give $identity the '$role' role." }
}

Write-Host "3/4 Pointing $autoApp at $endpoint" -ForegroundColor Cyan
az containerapp update -n $autoApp -g $ResourceGroupName --only-show-errors -o none --set-env-vars `
    "AzureOpenAI__Endpoint=$endpoint" "AzureOpenAI__Deployment=$Model" "AZURE_CLIENT_ID=$clientId"
if ($LASTEXITCODE -ne 0) { throw "Couldn't update $autoApp." }

Write-Host "4/4 Monthly budget of $MonthlyBudget on $ResourceGroupName" -ForegroundColor Cyan
$start = (Get-Date -Day 1).ToString('yyyy-MM-01')
$budget = @{
    properties = @{
        category  = 'Cost'
        amount    = $MonthlyBudget
        timeGrain = 'Monthly'
        timePeriod = @{ startDate = $start }
        notifications = @{
            actual80  = @{ enabled = $true; operator = 'GreaterThanOrEqualTo'; threshold = 80;  contactEmails = @($AlertEmail) }
            actual100 = @{ enabled = $true; operator = 'GreaterThanOrEqualTo'; threshold = 100; contactEmails = @($AlertEmail) }
        }
    }
} | ConvertTo-Json -Depth 6
# az on Windows re-reads its arguments through cmd.exe, so the body goes in a temp file, not on the command line.
$tmp = New-TemporaryFile
try {
    Set-Content -Path $tmp -Value $budget -Encoding ascii
    az rest --method put --only-show-errors -o none `
        --uri "https://management.azure.com/subscriptions/$subId/resourceGroups/$ResourceGroupName/providers/Microsoft.Consumption/budgets/samsync-ai-summaries?api-version=2023-05-01" `
        --body "@$tmp"
    if ($LASTEXITCODE -ne 0) { Write-Warning "Couldn't create the budget. Add one in the portal: Cost Management > Budgets." }
} finally {
    Remove-Item $tmp -Force
}

Write-Host ''
Write-Host "Done. AI summaries can now run on $autoApp, using $Model at $endpoint." -ForegroundColor Green
Write-Host 'Next: in the admin console Overview, check AI case summaries is on Manual, then press Summarise on a few cases.'

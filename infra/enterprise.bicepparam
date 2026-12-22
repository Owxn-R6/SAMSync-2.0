using './main.bicep'

// Enterprise Azure Profile (for promotion from Dev Essentials -> Corporate Enterprise Subscription)
param environmentName = 'prod'
param location = 'uksouth'
param namePrefix = 'samsyncorbit'
param postgresAdminLogin = 'pgadmin'
param postgresAdminPassword = readEnvironmentVariable('POSTGRES_ADMIN_PASSWORD')
// Required: the automation and notification engines refuse to start in Azure without it
param internalServiceKey = readEnvironmentVariable('INTERNAL_SERVICE_KEY')
param postgresSkuName = 'Standard_D2ds_v4'
param postgresStorageSizeGb = 128
param minReplicas = 1
param logDailyCapGb = '5'
param alertEmail = readEnvironmentVariable('ALERT_EMAIL', '')

// Enable full Enterprise isolation and PaaS services
param enableAcr = true
param enableServiceBus = true
param enableKeyVault = true
param enablePrivateEndpoints = true

// Replace with Enterprise ACR image paths at promotion time
param samsyncApiImage = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'
param samsyncSiteImage = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'
param notifyEngineImage = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'
param autoEngineImage = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'

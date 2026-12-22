using './main.bicep'

// Strict $0.00 Azure Dev Essentials Profile
param environmentName = 'dev'
param location = 'uksouth'
param namePrefix = 'samsyncorbit'
param postgresAdminLogin = 'pgadmin'
param postgresAdminPassword = readEnvironmentVariable('POSTGRES_ADMIN_PASSWORD')
param devClientIp = readEnvironmentVariable('DEV_CLIENT_IP', '')
// No default on purpose: an empty value would leave the apps open to the internet. deploy-dev.ps1 sets it.
param allowedClientIp = readEnvironmentVariable('ALLOWED_CLIENT_IP')
param authSigningKey = readEnvironmentVariable('AUTH_SIGNING_KEY', '')
// No default on purpose: without it the engines' endpoints would be open to the rest of the environment. deploy-dev.ps1 sets it.
param internalServiceKey = readEnvironmentVariable('INTERNAL_SERVICE_KEY')
param postgresSkuName = 'Standard_B1ms'
param postgresStorageSizeGb = 32
param minReplicas = 0
// One warm replica of each user-facing app, 7am to 7pm UK time, Monday to Friday
param keepWarmDuringWorkHours = true
param logDailyCapGb = '0.5'
param alertEmail = readEnvironmentVariable('ALERT_EMAIL', '')

// Enterprise features disabled in $0 Dev
param enableAcr = false
param enableServiceBus = false
param enableKeyVault = false
param enablePrivateEndpoints = false
param enableVisualWorkflow = true
param n8nEncryptionKey = readEnvironmentVariable('N8N_ENCRYPTION_KEY', '')
param connectorEncryptionKey = readEnvironmentVariable('CONNECTOR_ENCRYPTION_KEY', '')

// GHCR container images built by .github/workflows/build-containers.yml
param samsyncApiImage = 'ghcr.io/owxn-r6/samsync-api:latest'
param samsyncSiteImage = 'ghcr.io/owxn-r6/samsync-site:latest'
param notifyEngineImage = 'ghcr.io/owxn-r6/samsync-notifications:latest'
param autoEngineImage = 'ghcr.io/owxn-r6/samsync-automation:latest'

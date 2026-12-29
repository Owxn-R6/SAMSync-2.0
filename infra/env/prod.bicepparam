using '../main.bicep'

// Not deployed yet. Sizes, region and flags are a starting point: see docs/production-readiness-plan.md
// (private networking is #36, database HA is #37).
param environmentName = 'prod'
param namePrefix = 'samsyncorbit'
param postgresAdminLogin = 'pgadmin'
param location = 'northeurope'
param postgresSkuName = 'Standard_D2ds_v4'
param postgresStorageSizeGb = 128
param minReplicas = 1
param appCpu = '0.5'
param appMemory = '1.0Gi'
param maxReplicas = 3
param httpConcurrentRequests = 10
param cpuScalePercent = 70   // adds a replica when the average passes 70%; needs minReplicas 1 or more
param keepWarmDuringWorkHours = false
param logDailyCapGb = '5'
param enableOrbit = true
param enableAdminConsole = true
param enableFlexeraJobs = true
param enableKeyVault = false

// Secrets and live-only settings come from environment variables that infra/deploy.ps1 fills from the running
// environment (or Key Vault). It makes new ones only for -AppDbLogins (issue #37). Nothing secret belongs in this file.
param postgresAdminPassword = readEnvironmentVariable('POSTGRES_ADMIN_PASSWORD')
// Issue #37: each app's own database login. Empty = the admin login. deploy.ps1 reads them from the running apps, or makes them with -AppDbLogins
param appDbPasswords = {
  samsyncApi: readEnvironmentVariable('DB_PASSWORD_SAMSYNC_API', '')
  orbitApi: readEnvironmentVariable('DB_PASSWORD_ORBIT_API', '')
  admin: readEnvironmentVariable('DB_PASSWORD_ADMIN', '')
  notifyEngine: readEnvironmentVariable('DB_PASSWORD_NOTIFY_ENGINE', '')
  autoEngine: readEnvironmentVariable('DB_PASSWORD_AUTO_ENGINE', '')
  flexeraCases: readEnvironmentVariable('DB_PASSWORD_FLEXERA_CASES', '')
}
param authSigningKey = readEnvironmentVariable('AUTH_SIGNING_KEY')
param internalServiceKey = readEnvironmentVariable('INTERNAL_SERVICE_KEY')
param connectorEncryptionKey = readEnvironmentVariable('CONNECTOR_ENCRYPTION_KEY')
param notificationWebhookUrl = readEnvironmentVariable('NOTIFICATION_WEBHOOK_URL', '')
param ghcrUsername = readEnvironmentVariable('GHCR_USERNAME', '')
param ghcrPassword = readEnvironmentVariable('GHCR_PASSWORD', '')
param allowedClientIp = readEnvironmentVariable('ALLOWED_CLIENT_IP', '')
param adminAllowedClientIp = readEnvironmentVariable('ADMIN_ALLOWED_CLIENT_IP', '')
param alertEmail = readEnvironmentVariable('ALERT_EMAIL', '')
param bootstrapAdminEmails = readEnvironmentVariable('BOOTSTRAP_ADMIN_EMAILS', '')
param aiSummariesEndpoint = readEnvironmentVariable('AI_SUMMARIES_ENDPOINT', '')
param aiSummariesDeployment = readEnvironmentVariable('AI_SUMMARIES_DEPLOYMENT', '')
param connectorAllowedPrivateHosts = readEnvironmentVariable('CONNECTOR_ALLOWED_PRIVATE_HOSTS', '')

// Always a commit's images, never :latest (deploy.ps1 -ImageTag sets IMAGE_TAG)
param samsyncApiImage = 'ghcr.io/owxn-r6/samsync-api:${readEnvironmentVariable('IMAGE_TAG')}'
param samsyncSiteImage = 'ghcr.io/owxn-r6/samsync-site:${readEnvironmentVariable('IMAGE_TAG')}'
param notifyEngineImage = 'ghcr.io/owxn-r6/samsync-notifications:${readEnvironmentVariable('IMAGE_TAG')}'
param autoEngineImage = 'ghcr.io/owxn-r6/samsync-automation:${readEnvironmentVariable('IMAGE_TAG')}'
param adminImage = 'ghcr.io/owxn-r6/samsync-admin:${readEnvironmentVariable('IMAGE_TAG')}'
param orbitApiImage = 'ghcr.io/owxn-r6/orbit-api:${readEnvironmentVariable('IMAGE_TAG')}'
param orbitSiteImage = 'ghcr.io/owxn-r6/orbit-site:${readEnvironmentVariable('IMAGE_TAG')}'
param flexeraImage = 'ghcr.io/owxn-r6/samsync-flexera-cases:${readEnvironmentVariable('IMAGE_TAG')}'
param flexeraJobKey = readEnvironmentVariable('FLEXERA_JOB_KEY', '')

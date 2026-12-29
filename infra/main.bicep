targetScope = 'resourceGroup'

@description('Deployment environment name (dev, test, prod)')
@allowed([
  'dev'
  'test'
  'prod'
])
param environmentName string = 'dev'

@description('Azure region for all resources')
param location string = resourceGroup().location

@description('Short alphanumeric prefix for globally unique resource names')
@minLength(3)
@maxLength(16)
param namePrefix string = 'samsyncorbit'

@description('PostgreSQL administrator login')
param postgresAdminLogin string = 'pgadmin'

@description('PostgreSQL administrator password (passed securely at deploy time)')
@secure()
param postgresAdminPassword string

@description('Issue #37: each app\'s own database password (samsyncApi, orbitApi, admin, notifyEngine, autoEngine, flexeraCases). An app without one signs in as the admin. infra/deploy.ps1 -AppDbLogins makes them; never in the repo.')
@secure()
param appDbPasswords object = {}

@description('PostgreSQL Flexible Server SKU (Standard_B1ms is 12-mo free tier eligible)')
param postgresSkuName string = 'Standard_B1ms'

@description('PostgreSQL storage size in GB (32 GB is 12-mo free tier eligible)')
param postgresStorageSizeGb int = 32

@description('Optional developer client IPv4 address for initial Dev PostgreSQL access')
param devClientIp string = ''

@description('Minimum container replicas (0 = scale to zero for $0 Dev)')
param minReplicas int = 0

@description('Minimum replicas for the Sync API only. 1 keeps it warm so the first request after a quiet spell is not a cold start')
param syncApiMinReplicas int = 1

@description('vCPU for each SAMSync, ORBIT, admin console and engine app. Container Apps pairs it with memory at 1 vCPU : 2 GiB')
param appCpu string = '0.25'

@description('Memory for the same apps')
param appMemory string = '0.5Gi'

@description('vCPU for the PDF renderer (Chromium). Container Apps pairs it with memory at 1 vCPU : 2 GiB')
param pdfRendererCpu string = '1.0'

@description('Memory for the PDF renderer')
param pdfRendererMemory string = '2.0Gi'

@description('Most replicas of the SAMSync API and site and the ORBIT site. The admin console stops at 2 and the ORBIT API and engines at 1, whatever this says')
param maxReplicas int = environmentName == 'dev' ? 1 : 3

@description('Concurrent requests a user-facing replica takes before Container Apps adds another')
@minValue(1)
param httpConcurrentRequests int = 10

@description('Average CPU % of a user-facing replica before Container Apps adds another. 0 = no CPU rule. Container Apps cannot scale to zero on CPU, so the rule is only added when minReplicas is 1 or more')
@minValue(0)
@maxValue(100)
param cpuScalePercent int = 0

@description('Keep the user-facing apps (SAMSync API and site, ORBIT API and site, admin console) at one warm replica during working hours, so the first visit of the day does not wait for a cold start. Outside these hours they still scale to zero.')
param keepWarmDuringWorkHours bool = false

@description('IANA time zone for the working-hours window')
param workHoursTimeZone string = 'Europe/London'

@description('Cron expression for when the warm window starts (minute hour day-of-month month day-of-week)')
param workHoursStart string = '0 7 * * 1-5'

@description('Cron expression for when the warm window ends')
param workHoursEnd string = '0 19 * * 1-5'

@description('Log Analytics daily ingestion cap in GB. Logs past the cap are lost until it resets, so monitoring.bicep warns at 80%. The first 5 GB a month are free; a full 0.5 GB every day is about 10 GB a month over that')
param logDailyCapGb string = '0.5'

@description('Email address for alerts. Empty = no action group (alerts still show in the portal)')
param alertEmail string = ''

@description('Container image for SAMSync 2.0 API')
param samsyncApiImage string = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'

@description('Container image for SAMSync 2.0 Site')
param samsyncSiteImage string = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'

@description('Container image for Shared Notification Engine')
param notifyEngineImage string = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'

@description('Container image for Shared Automation Engine')
param autoEngineImage string = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'

@description('Optional GHCR username when pulling private container images. Give the password too')
param ghcrUsername string = ''

@description('Optional GHCR read:packages PAT when pulling private container images')
@secure()
param ghcrPassword string = ''

@description('Enterprise feature flag: provision Azure Key Vault')
param enableKeyVault bool = false

@description('Optional CIDR IP allowed to access ca-samsync-site ingress (e.g. office VPN egress IP)')
param allowedClientIp string = ''

@description('HMAC-SHA256 signing key (>= 32 chars) for signed session cookies')
@secure()
param authSigningKey string

@description('Shared secret for internal service-to-service calls (X-Internal-Key). The automation and notification engines refuse to start in Azure without it')
@secure()
param internalServiceKey string

@description('Optional incoming webhook URL (Teams/Slack/dev webhook) for Notification Engine alerts')
@secure()
param notificationWebhookUrl string = ''

@description('Feature flag: deploy the parallel ORBIT API and Site Container Apps (off by default, so existing deploys are unchanged)')
param enableOrbit bool = false

@description('Container image for ORBIT API')
param orbitApiImage string = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'

@description('Container image for ORBIT Site')
param orbitSiteImage string = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'


@description('Feature flag: deploy the Unified Platform Admin Console container app (off by default)')
param enableAdminConsole bool = false

@description('Container image for Unified Platform Admin Console (Option A1 single container)')
param adminImage string = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'

@description('Optional CIDR IP allowlist for ca-admin ingress (falls back to allowedClientIp when empty)')
param adminAllowedClientIp string = ''

@description('32-byte encryption key (Base64 or 64-char hex) for AES-256-GCM connector credential storage')
@secure()
param connectorEncryptionKey string

@description('Container image for scheduled connector poller and outbound queue processor job')
param connectorPollerImage string = 'quay.io/curl/curl:8.11.1'

@description('Optional comma-separated hostnames or CIDRs allowlisted for private/RFC1918 connector targets')
param connectorAllowedPrivateHosts string = ''

@description('Container image for Gotenberg PDF renderer')
param pdfRendererImage string = 'docker.io/gotenberg/gotenberg:8.15.2'

@description('Comma-separated addresses the SAMSync API gives a first temporary password (Bootstrap:AdminEmails). Empty = none')
param bootstrapAdminEmails string = ''

@description('Azure OpenAI endpoint for AI case summaries (infra/add-ai-summaries-dev.ps1 makes the account). Empty = not set')
param aiSummariesEndpoint string = ''

@description('Azure OpenAI model deployment name for AI case summaries')
param aiSummariesDeployment string = ''

@description('Feature flag: deploy the two scheduled Flexera jobs (cases and release notes)')
param enableFlexeraJobs bool = false

@description('Container image for both Flexera jobs')
param flexeraImage string = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'

@description('Deprecated Flexera community sign-in for the cases job (the Admin console connection is used first). Empty = not set')
@secure()
param flexeraUsername string = ''

@secure()
param flexeraPassword string = ''

@description('Issue #666: the Flexera case job\'s own key into the automation engine (its sign-in and sending cases, nothing else). Empty: the job reads the database as before')
@secure()
param flexeraJobKey string = ''

var flexeraJobKeySecrets = empty(flexeraJobKey) ? [] : [
  {
    name: 'flexera-job-key'
    value: flexeraJobKey
  }
]
var flexeraJobKeyEnv = empty(flexeraJobKey) ? [] : [
  {
    name: 'FLEXERA_JOB_KEY'
    secretRef: 'flexera-job-key'
  }
]

@description('Lets the automation engine read real Snow Atlas tenants (off until the security sign-off)')
param snowAtlasRealTenants bool = false

@description('ORBIT_FIRST_ADMIN: the email that may set ORBIT up the first time with Microsoft sign-in. Empty = not set')
param orbitFirstAdmin string = ''

// GHCR sign-in, for the apps and jobs that pull private images.
// Conditions here and below test only non-secure parameters: what-if can't evaluate secure ones, and then
// shows the whole secrets or env list as one unreadable expression (issue #388).
var ghcrRegistries = !empty(ghcrUsername) ? [
  {
    server: 'ghcr.io'
    username: ghcrUsername
    passwordSecretRef: 'ghcr-pat'
  }
] : []
var ghcrSecrets = !empty(ghcrUsername) ? [
  {
    name: 'ghcr-pat'
    value: ghcrPassword
  }
] : []

// Startup, liveness and readiness for an app. Liveness and readiness wait until startup has passed.
// Container Apps caps failureThreshold at 10, so periodSeconds sets how long a slow start may take (about 100 seconds).
// The .NET apps and ORBIT have /health/live, which never touches the database (a restart wouldn't fix a database blip),
// and /health/ready, which also checks the database can be reached (issue #38).
// An empty path means a plain port check: for readiness where a request would be passed on to another app and stop it scaling to zero.
func appProbes(port int, readinessPath string, livenessPath string, startupPeriodSeconds int) array => [
  {
    type: 'Startup'
    tcpSocket: { port: port }
    initialDelaySeconds: 1
    periodSeconds: startupPeriodSeconds
    failureThreshold: 10
  }
  union(
    {
      type: 'Liveness'
      initialDelaySeconds: 10
      periodSeconds: 30
    },
    empty(livenessPath) ? { tcpSocket: { port: port } } : { httpGet: { path: livenessPath, port: port } }
  )
  union(
    {
      type: 'Readiness'
      periodSeconds: 30
      timeoutSeconds: 10
    },
    empty(readinessPath) ? { tcpSocket: { port: port } } : { httpGet: { path: readinessPath, port: port } }
  )
]

var uniqueSuffix = take(uniqueString(resourceGroup().id, environmentName), 6)
var cleanPrefix = toLower(replace(namePrefix, '-', ''))
var storageAccountName = take('${cleanPrefix}${environmentName}${uniqueSuffix}', 24)
var pgServerName = '${namePrefix}-pg-${environmentName}-${uniqueSuffix}'
var pgDbName = 'samsync_orbit_${environmentName}'
// Issue #140: the separate demo database (made-up customers only), shown when the admin console switches to demo data.
// Only SAMSync's API, ORBIT and the admin console get its connection; connectors and engines only ever see live.
var pgDemoDbName = 'samsync_orbit_demo'

// Issue #37: the login each app signs in with, on the live and the demo database (roles belong to the whole server). db/087 makes the
// logins; with no password for an app it keeps the admin login, which is also how to switch an app back.
var adminDbLogin = { user: postgresAdminLogin, password: postgresAdminPassword }
var dbLogins = {
  samsyncApi: empty(appDbPasswords.?samsyncApi ?? '') ? adminDbLogin : { user: 'app_samsync_api', password: appDbPasswords.samsyncApi }
  orbitApi: empty(appDbPasswords.?orbitApi ?? '') ? adminDbLogin : { user: 'app_orbit_api', password: appDbPasswords.orbitApi }
  admin: empty(appDbPasswords.?admin ?? '') ? adminDbLogin : { user: 'app_admin_api', password: appDbPasswords.admin }
  notifyEngine: empty(appDbPasswords.?notifyEngine ?? '') ? adminDbLogin : { user: 'app_notify_engine', password: appDbPasswords.notifyEngine }
  autoEngine: empty(appDbPasswords.?autoEngine ?? '') ? adminDbLogin : { user: 'app_auto_engine', password: appDbPasswords.autoEngine }
  flexeraCases: empty(appDbPasswords.?flexeraCases ?? '') ? adminDbLogin : { user: 'app_flexera_cases', password: appDbPasswords.flexeraCases }
}
func pgConn(host string, database string, login object) string => 'Host=${host};Database=${database};Username=${login.user};Password=${login.password};Ssl Mode=Require;'
var acaEnvName = 'cae-${namePrefix}-${environmentName}'
// Scale rules for the user-facing apps. Defining any rule replaces Container Apps'
// implicit HTTP rule, so the HTTP rule is listed explicitly and a request still wakes
// an app outside working hours. KEEP IN STEP with infra/set-work-hours-dev.ps1.
var httpScaleRule = {
  name: 'http-requests'
  http: {
    metadata: {
      concurrentRequests: string(httpConcurrentRequests)
    }
  }
}
var workHoursScaleRule = {
  name: 'work-hours'
  custom: {
    type: 'cron'
    metadata: {
      timezone: workHoursTimeZone
      start: workHoursStart
      end: workHoursEnd
      desiredReplicas: '1'
    }
  }
}
var cpuScaleRule = {
  name: 'cpu'
  custom: {
    type: 'cpu'
    metadata: {
      type: 'Utilization'
      value: string(cpuScalePercent)
    }
  }
}
var userFacingScaleRules = concat(
  keepWarmDuringWorkHours ? [httpScaleRule, workHoursScaleRule] : [httpScaleRule],
  cpuScalePercent > 0 && minReplicas > 0 ? [cpuScaleRule] : []
)

var logAnalyticsName = 'log-${namePrefix}-${environmentName}'
var keyVaultName = take('kv-${namePrefix}-${environmentName}-${uniqueSuffix}', 24)
var storageBlobDataContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'
var keyVaultSecretsUserRoleId = '4633458b-17de-408a-b874-0445c86b69e6'
var keyVaultSecretsOfficerRoleId = 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7'

// -----------------------------------------------------------------------------
// 1. Observability (capped Log Analytics; alerts are at the end)
// -----------------------------------------------------------------------------
resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2022-10-01' = {
  name: logAnalyticsName
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
    workspaceCapping: {
      dailyQuotaGb: json(logDailyCapGb)
    }
  }
}

// -----------------------------------------------------------------------------
// 2. User-Assigned Managed Identities ($0 in Azure)
// -----------------------------------------------------------------------------
resource miSamsyncApi 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'mi-samsync-api-${environmentName}'
  location: location
}

resource miOrbitApi 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'mi-orbit-api-${environmentName}'
  location: location
}

resource miNotifyEngine 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'mi-notify-engine-${environmentName}'
  location: location
}

resource miAutoEngine 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'mi-auto-engine-${environmentName}'
  location: location
}

resource miAdminApi 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'mi-admin-api-${environmentName}'
  location: location
}

// -----------------------------------------------------------------------------
// 3. Shared Azure Blob Storage (12-mo free tier up to 5 GB LRS in Dev)
// -----------------------------------------------------------------------------
resource storageAccount 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: storageAccountName
  location: location
  sku: {
    name: 'Standard_LRS'
  }
  kind: 'StorageV2'
  properties: {
    accessTier: 'Hot'
    allowBlobPublicAccess: false
    allowSharedKeyAccess: true
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    publicNetworkAccess: 'Enabled'
  }
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storageAccount
  name: 'default'
}

var blobContainers = [
  'samsync-docs'
  'samsync-imports'
  'orbit-attachments'
  'generated-files'
]

resource containers 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = [for c in blobContainers: {
  parent: blobService
  name: c
  properties: {
    publicAccess: 'None'
  }
}]

// Who read, wrote or deleted which file, kept in the capped Log Analytics workspace. Logs only: no metrics
resource blobAccessLogs 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'access-logs'
  scope: blobService
  properties: {
    workspaceId: logAnalytics.id
    logs: [
      { category: 'StorageRead', enabled: true }
      { category: 'StorageWrite', enabled: true }
      { category: 'StorageDelete', enabled: true }
    ]
  }
}

resource samsyncBlobRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storageAccount.id, miSamsyncApi.id, storageBlobDataContributorRoleId)
  scope: storageAccount
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', storageBlobDataContributorRoleId)
    principalId: miSamsyncApi.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource orbitBlobRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storageAccount.id, miOrbitApi.id, storageBlobDataContributorRoleId)
  scope: storageAccount
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', storageBlobDataContributorRoleId)
    principalId: miOrbitApi.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource adminBlobRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storageAccount.id, miAdminApi.id, storageBlobDataContributorRoleId)
  scope: storageAccount
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', storageBlobDataContributorRoleId)
    principalId: miAdminApi.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

// -----------------------------------------------------------------------------
// 4. Shared Azure Database for PostgreSQL Flexible Server (16)
// -----------------------------------------------------------------------------
resource postgresServer 'Microsoft.DBforPostgreSQL/flexibleServers@2023-06-01-preview' = {
  name: pgServerName
  location: location
  sku: {
    name: postgresSkuName
    tier: startsWith(postgresSkuName, 'Standard_B') ? 'Burstable' : 'GeneralPurpose'
  }
  properties: {
    version: '16'
    administratorLogin: postgresAdminLogin
    administratorLoginPassword: postgresAdminPassword
    storage: {
      storageSizeGB: postgresStorageSizeGb
    }
    backup: {
      backupRetentionDays: 7
      geoRedundantBackup: 'Disabled'
    }
    highAvailability: {
      mode: 'Disabled'
    }
    network: {
      publicNetworkAccess: 'Enabled'
    }
    authConfig: {
      activeDirectoryAuth: 'Enabled'
      passwordAuth: 'Enabled'
    }
  }
}

resource postgresDb 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2023-06-01-preview' = {
  parent: postgresServer
  name: pgDbName
  properties: {
    charset: 'UTF8'
    collation: 'en_US.utf8'
  }
}

resource postgresDemoDb 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2023-06-01-preview' = {
  parent: postgresServer
  name: pgDemoDbName
  properties: {
    charset: 'UTF8'
    collation: 'en_US.utf8'
  }
}

resource pgExtensions 'Microsoft.DBforPostgreSQL/flexibleServers/configurations@2023-06-01-preview' = {
  parent: postgresServer
  name: 'azure.extensions'
  properties: {
    value: 'citext,pgcrypto'
    source: 'user-override'
  }
}

resource pgFirewallAzure 'Microsoft.DBforPostgreSQL/flexibleServers/firewallRules@2023-06-01-preview' = {
  parent: postgresServer
  name: 'AllowAzureServices'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

resource pgFirewallDevIp 'Microsoft.DBforPostgreSQL/flexibleServers/firewallRules@2023-06-01-preview' = if (!empty(devClientIp)) {
  parent: postgresServer
  name: 'AllowDevClientIp'
  properties: {
    startIpAddress: devClientIp
    endIpAddress: devClientIp
  }
}

// The server log (sign-ins, failed sign-ins, errors) in the capped Log Analytics workspace. Only this category:
// sessions and Query Store would cost more for little gain on dev
resource postgresAccessLogs 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'access-logs'
  scope: postgresServer
  properties: {
    workspaceId: logAnalytics.id
    logs: [
      { category: 'PostgreSQLLogs', enabled: true }
    ]
  }
}

// -----------------------------------------------------------------------------
// 5. Conditional Enterprise Services (Disabled in $0 Dev)
// -----------------------------------------------------------------------------
resource keyVault 'Microsoft.KeyVault/vaults@2023-07-01' = if (enableKeyVault) {
  name: keyVaultName
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    enableRbacAuthorization: true
    publicNetworkAccess: 'Enabled'
  }
}

// -----------------------------------------------------------------------------
// 6. Azure Container Apps Environment & SAMSync 2.0 Dev Apps
// -----------------------------------------------------------------------------
resource acaEnv 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: acaEnvName
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logAnalytics.properties.customerId
        sharedKey: logAnalytics.listKeys().primarySharedKey
      }
    }
    workloadProfiles: [
      {
        name: 'Consumption'
        workloadProfileType: 'Consumption'
      }
    ]
  }
}

resource samsyncApiApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'ca-samsync-api-${environmentName}'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${miSamsyncApi.id}': {}
    }
  }
  properties: {
    managedEnvironmentId: acaEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: false
        targetPort: 8080
        transport: 'auto'
      }
      registries: ghcrRegistries
      secrets: concat(
        ghcrSecrets,
        [
          {
            name: 'pg-conn'
            value: pgConn(postgresServer.properties.fullyQualifiedDomainName, pgDbName, dbLogins.samsyncApi)
          }
          {
            name: 'pg-demo-conn'
            value: pgConn(postgresServer.properties.fullyQualifiedDomainName, pgDemoDbName, dbLogins.samsyncApi)
          }
          {
            // Issue #37: where deploy.ps1 and the rollback read the admin password once no app signs in with it. No setting
            // refers to it, so the app never sees it.
            name: 'pg-admin-password'
            value: postgresAdminPassword
          }
        ],
        [
          {
            name: 'auth-signing-key'
            value: authSigningKey
          }
        ],
        [
          {
            name: 'internal-service-key'
            value: internalServiceKey
          }
        ]
      )
    }
    template: {
      containers: [
        {
          name: 'samsync-api'
          probes: appProbes(8080, '/health/ready', '/health/live', 10)
          image: samsyncApiImage
          resources: {
            cpu: json(appCpu)
            memory: appMemory
          }
          env: concat(
            [
              {
                name: 'ASPNETCORE_URLS'
                value: 'http://+:8080'
              }
              {
                name: 'ASPNETCORE_ENVIRONMENT'
                value: environmentName == 'prod' ? 'Production' : 'Development'
              }
              {
                name: 'AZURE_CLIENT_ID'
                value: miSamsyncApi.properties.clientId
              }
              {
                name: 'STORAGE_ACCOUNT_URL'
                value: storageAccount.properties.primaryEndpoints.blob
              }
              {
                name: 'PDF_RENDERER_URL'
                value: 'https://${pdfRendererApp.properties.configuration.ingress.fqdn}'
              }
              {
                name: 'NOTIFY_ENGINE_URL'
                value: 'https://${notifyEngineApp.properties.configuration.ingress.fqdn}'
              }
              {
                name: 'AUTO_ENGINE_URL'
                value: 'https://ca-auto-engine-${environmentName}.internal.${acaEnv.properties.defaultDomain}'
              }
              {
                // Issue #148: set-your-password and reset links point here, never at the request's Host header.
                // Built from the name, because the site app refers to this one
                name: 'SAMSYNC_SITE_URL'
                value: 'https://ca-samsync-site-${environmentName}.${acaEnv.properties.defaultDomain}'
              }
              {
                name: 'ConnectionStrings__Default'
                secretRef: 'pg-conn'
              }
              {
                name: 'ConnectionStrings__Demo'
                secretRef: 'pg-demo-conn'
              }
            ],
            empty(bootstrapAdminEmails) ? [] : [
              {
                name: 'Bootstrap__AdminEmails'
                value: bootstrapAdminEmails
              }
            ],
            [
              {
                name: 'AUTH_SIGNING_KEY'
                secretRef: 'auth-signing-key'
              }
              {
                name: 'AUTH_ACCEPT_LEGACY_SIGNATURES'
                value: 'false'
              }
            ],
            [
              {
                name: 'INTERNAL_SERVICE_KEY'
                secretRef: 'internal-service-key'
              }
            ],
            enableAdminConsole ? [
              {
                name: 'ADMIN_CONSOLE_URL'
                value: 'https://ca-admin-${environmentName}.${acaEnv.properties.defaultDomain}'
              }
            ] : [],
            // For the SAMSync / ORBIT switcher on the logo
            enableOrbit ? [
              {
                name: 'ORBIT_SITE_URL'
                value: 'https://ca-orbit-site-${environmentName}.${acaEnv.properties.defaultDomain}'
              }
            ] : []
          )
        }
      ]
      scale: {
        minReplicas: max(minReplicas, syncApiMinReplicas)
        maxReplicas: maxReplicas
        rules: userFacingScaleRules
      }
    }
  }
}

resource samsyncSiteApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'ca-samsync-site-${environmentName}'
  location: location
  properties: {
    managedEnvironmentId: acaEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        ipSecurityRestrictions: empty(allowedClientIp) ? [] : [
          {
            name: 'AllowOfficeVpn'
            description: 'Office VPN egress IP'
            ipAddressRange: allowedClientIp
            action: 'Allow'
          }
        ]
      }
      registries: ghcrRegistries
      secrets: ghcrSecrets
    }
    template: {
      containers: [
        {
          name: 'samsync-site'
          probes: appProbes(8080, '/', '/', 10)
          image: samsyncSiteImage
          resources: {
            cpu: json(appCpu)
            memory: appMemory
          }
          env: [
            {
              name: 'API_UPSTREAM_URL'
              value: 'https://${samsyncApiApp.properties.configuration.ingress.fqdn}'
            }
          ]
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
        rules: userFacingScaleRules
      }
    }
  }
}

resource notifyEngineApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'ca-notify-engine-${environmentName}'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${miNotifyEngine.id}': {}
    }
  }
  properties: {
    managedEnvironmentId: acaEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: false
        targetPort: 8080
        transport: 'auto'
      }
      registries: ghcrRegistries
      secrets: concat(
        [
          {
            name: 'pg-conn'
            value: pgConn(postgresServer.properties.fullyQualifiedDomainName, pgDbName, dbLogins.notifyEngine)
          }
        ],
        ghcrSecrets,
        [
          {
            name: 'internal-service-key'
            value: internalServiceKey
          }
        ],
        empty(notificationWebhookUrl) ? [] : [
          {
            name: 'notification-webhook-url'
            value: notificationWebhookUrl
          }
        ],
        // Reads the email and webhook sign-ins saved in the admin console
        [
          {
            name: 'connector-encryption-key'
            value: connectorEncryptionKey
          }
        ]
      )
    }
    template: {
      containers: [
        {
          name: 'notify-engine'
          probes: appProbes(8080, '/health/ready', '/health/live', 10)
          image: notifyEngineImage
          resources: {
            cpu: json(appCpu)
            memory: appMemory
          }
          env: concat(
            [
              {
                name: 'ASPNETCORE_URLS'
                value: 'http://+:8080'
              }
              {
                name: 'ASPNETCORE_ENVIRONMENT'
                value: environmentName == 'prod' ? 'Production' : 'Development'
              }
              {
                name: 'ConnectionStrings__Default'
                secretRef: 'pg-conn'
              }
            ],
            [
              {
                name: 'INTERNAL_SERVICE_KEY'
                secretRef: 'internal-service-key'
              }
            ],
            enableKeyVault ? [
              {
                name: 'KEY_VAULT_URL'
                value: 'https://${keyVaultName}${environment().suffixes.keyvaultDns}/'
              }
              {
                name: 'AZURE_CLIENT_ID'
                value: miNotifyEngine.properties.clientId
              }
            ] : [],
            [
              {
                name: 'CONNECTOR_ENCRYPTION_KEY'
                secretRef: 'connector-encryption-key'
              }
            ],
            empty(notificationWebhookUrl) ? [] : [
              {
                name: 'NOTIFICATION_WEBHOOK_URL'
                secretRef: 'notification-webhook-url'
              }
            ]
          )
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: 1
      }
    }
  }
}

resource notifyEngineKeyVaultRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (enableKeyVault) {
  name: guid(resourceGroup().id, keyVaultName, miNotifyEngine.id, keyVaultSecretsUserRoleId)
  scope: keyVault
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', keyVaultSecretsUserRoleId)
    principalId: miNotifyEngine.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource autoEngineApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'ca-auto-engine-${environmentName}'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${miAutoEngine.id}': {}
    }
  }
  properties: {
    managedEnvironmentId: acaEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: false
        targetPort: 8080
        transport: 'auto'
      }
      registries: ghcrRegistries
      secrets: concat(
        [
          {
            name: 'pg-conn'
            value: pgConn(postgresServer.properties.fullyQualifiedDomainName, pgDbName, dbLogins.autoEngine)
          }
          {
            // Issue #561: only the demo feed uses it, to write made-up readings for the demo customers (DemoFeed.cs)
            name: 'pg-demo-conn'
            value: pgConn(postgresServer.properties.fullyQualifiedDomainName, pgDemoDbName, dbLogins.autoEngine)
          }
        ],
        ghcrSecrets,
        flexeraJobKeySecrets,
        [
          {
            name: 'internal-service-key'
            value: internalServiceKey
          }
        ],
        [
          {
            name: 'connector-encryption-key'
            value: connectorEncryptionKey
          }
        ]
      )
    }
    template: {
      containers: [
        {
          name: 'auto-engine'
          probes: appProbes(8080, '/health/ready', '/health/live', 10)
          image: autoEngineImage
          resources: {
            cpu: json(appCpu)
            memory: appMemory
          }
          env: concat(
            [
              {
                name: 'ASPNETCORE_URLS'
                value: 'http://+:8080'
              }
              {
                name: 'ASPNETCORE_ENVIRONMENT'
                value: environmentName == 'prod' ? 'Production' : 'Development'
              }
              {
                name: 'AZURE_CLIENT_ID'
                value: miAutoEngine.properties.clientId
              }
              {
                name: 'NOTIFY_ENGINE_URL'
                value: 'https://${notifyEngineApp.properties.configuration.ingress.fqdn}'
              }
              {
                name: 'SAMSYNC_SITE_URL'
                value: 'https://${samsyncSiteApp.properties.configuration.ingress.fqdn}'
              }
              {
                name: 'ConnectionStrings__Default'
                secretRef: 'pg-conn'
              }
              {
                name: 'ConnectionStrings__Demo'
                secretRef: 'pg-demo-conn'
              }
            ],
            empty(aiSummariesEndpoint) ? [] : [
              {
                name: 'AzureOpenAI__Endpoint'
                value: aiSummariesEndpoint
              }
              {
                name: 'AzureOpenAI__Deployment'
                value: aiSummariesDeployment
              }
            ],
            enableKeyVault ? [
              {
                name: 'KEY_VAULT_URL'
                value: 'https://${keyVaultName}${environment().suffixes.keyvaultDns}/'
              }
            ] : [],
            [
              {
                name: 'CONNECTOR_ENCRYPTION_KEY'
                secretRef: 'connector-encryption-key'
              }
            ],
            empty(connectorAllowedPrivateHosts) ? [] : [
              {
                name: 'CONNECTOR_ALLOWED_PRIVATE_HOSTS'
                value: connectorAllowedPrivateHosts
              }
            ],
            snowAtlasRealTenants ? [
              {
                name: 'SNOW_ATLAS_REAL_TENANTS'
                value: 'true'
              }
            ] : [],
            [
              {
                name: 'INTERNAL_SERVICE_KEY'
                secretRef: 'internal-service-key'
              }
            ],
            flexeraJobKeyEnv
          )
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: 1
      }
    }
  }
}

resource autoEngineKeyVaultRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (enableKeyVault) {
  name: guid(resourceGroup().id, keyVaultName, miAutoEngine.id, keyVaultSecretsUserRoleId)
  scope: keyVault
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', keyVaultSecretsUserRoleId)
    principalId: miAutoEngine.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource pdfRendererApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'ca-pdf-renderer-${environmentName}'
  location: location
  properties: {
    managedEnvironmentId: acaEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: false
        targetPort: 3000
        transport: 'auto'
      }
    }
    template: {
      containers: [
        {
          name: 'pdf-renderer'
          image: pdfRendererImage
          command: [
            'gotenberg'
          ]
          args: [
            '--chromium-disable-javascript=true'
            '--chromium-deny-list=(^file:(?!///tmp/).*)|(^https?://.*)'
            '--api-timeout=60s'
          ]
          resources: {
            cpu: json(pdfRendererCpu)
            memory: pdfRendererMemory
          }
          probes: appProbes(3000, '/health', '/health', 10) // Gotenberg's own health check
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: environmentName == 'dev' ? 2 : 3
        rules: [
          {
            name: 'http-requests'
            http: { metadata: { concurrentRequests: '5' } } // each request is a Chromium render
          }
        ]
      }
    }
  }
}

resource connectorPollerJob 'Microsoft.App/jobs@2024-03-01' = {
  name: 'job-connector-poller-${environmentName}'
  location: location
  dependsOn: [
    autoEngineApp
  ]
  properties: {
    environmentId: acaEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      triggerType: 'Schedule'
      replicaTimeout: 300
      replicaRetryLimit: 1
      scheduleTriggerConfig: {
        cronExpression: '*/5 * * * *'
        parallelism: 1
        replicaCompletionCount: 1
      }
      secrets: [
        {
          name: 'internal-service-key'
          value: internalServiceKey
        }
      ]
    }
    template: {
      containers: [
        {
          name: 'connector-poller'
          image: connectorPollerImage
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          command: [
            '/bin/sh'
            '-c'
          ]
          args: [
            'set -e; CURL_OPTS="-fsS --connect-timeout 15 --max-time 120 --retry 2 --retry-delay 5 --retry-all-errors -X POST"; curl $CURL_OPTS -H "X-Internal-Key: $INTERNAL_SERVICE_KEY" "$AUTO_ENGINE_URL/api/connectors/poll-due"; curl $CURL_OPTS -H "X-Internal-Key: $INTERNAL_SERVICE_KEY" "$AUTO_ENGINE_URL/api/connectors/outbound/process"'
          ]
          env: concat(
            [
              {
                name: 'AUTO_ENGINE_URL'
                value: 'https://ca-auto-engine-${environmentName}.internal.${acaEnv.properties.defaultDomain}'
              }
            ],
            [
              {
                name: 'INTERNAL_SERVICE_KEY'
                secretRef: 'internal-service-key'
              }
            ]
          )
        }
      ]
    }
  }
}

// KEEP IN STEP with infra/add-flexera-cases-job-dev.ps1 and add-flexera-release-notes-job-dev.ps1
var internalKeySecrets = [
  {
    name: 'internal-service-key'
    value: internalServiceKey
  }
]
var flexeraEnv = concat(
  [
    {
      name: 'AUTO_ENGINE_URL'
      value: 'https://ca-auto-engine-${environmentName}.internal.${acaEnv.properties.defaultDomain}'
    }
  ],
  [
    {
      name: 'INTERNAL_SERVICE_KEY'
      secretRef: 'internal-service-key'
    }
  ]
)

resource flexeraCasesJob 'Microsoft.App/jobs@2024-03-01' = if (enableFlexeraJobs) {
  name: 'job-flexera-cases-${environmentName}'
  location: location
  dependsOn: [
    autoEngineApp
  ]
  properties: {
    environmentId: acaEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      triggerType: 'Schedule'
      replicaTimeout: 900
      replicaRetryLimit: 0
      scheduleTriggerConfig: {
        cronExpression: '*/30 * * * *'
        parallelism: 1
        replicaCompletionCount: 1
      }
      registries: ghcrRegistries
      secrets: concat(
        ghcrSecrets,
        internalKeySecrets,
        flexeraJobKeySecrets,
        [
          {
            name: 'pg-conn'
            value: pgConn(postgresServer.properties.fullyQualifiedDomainName, pgDbName, dbLogins.flexeraCases)
          }
        ],
        [
          {
            name: 'connector-encryption-key'
            value: connectorEncryptionKey
          }
        ],
        empty(flexeraUsername) ? [] : [
          {
            name: 'flexera-username'
            value: flexeraUsername
          }
          {
            name: 'flexera-password'
            value: flexeraPassword
          }
        ]
      )
    }
    template: {
      containers: [
        {
          name: 'job-flexera-cases-${environmentName}'
          image: flexeraImage
          resources: {
            cpu: json('1.0')
            memory: '2.0Gi'
          }
          env: concat(
            flexeraEnv,
            flexeraJobKeyEnv,
            [
              {
                name: 'ConnectionStrings__Default'
                secretRef: 'pg-conn'
              }
            ],
            [
              {
                name: 'CONNECTOR_ENCRYPTION_KEY'
                secretRef: 'connector-encryption-key'
              }
            ],
            empty(flexeraUsername) ? [] : [
              {
                name: 'FLEXERA_COMMUNITY_USERNAME'
                secretRef: 'flexera-username'
              }
              {
                name: 'FLEXERA_COMMUNITY_PASSWORD'
                secretRef: 'flexera-password'
              }
            ]
          )
        }
      ]
    }
  }
}

resource flexeraReleaseNotesJob 'Microsoft.App/jobs@2024-03-01' = if (enableFlexeraJobs) {
  name: 'job-flexera-release-notes-${environmentName}'
  location: location
  dependsOn: [
    autoEngineApp
  ]
  properties: {
    environmentId: acaEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      triggerType: 'Schedule'
      replicaTimeout: 3000
      replicaRetryLimit: 0
      scheduleTriggerConfig: {
        cronExpression: '30 5 * * *'
        parallelism: 1
        replicaCompletionCount: 1
      }
      registries: ghcrRegistries
      secrets: concat(ghcrSecrets, internalKeySecrets)
    }
    template: {
      containers: [
        {
          name: 'job-flexera-release-notes-${environmentName}'
          image: flexeraImage
          args: [
            'release-notes'
          ]
          resources: {
            cpu: json('1.0')
            memory: '2.0Gi'
          }
          env: flexeraEnv
        }
      ]
    }
  }
}

// -----------------------------------------------------------------------------
// 7. ORBIT (parallel to SAMSync, same environment, own identity and images).
//    Off unless enableOrbit = true. Nothing above changes when it is off.
//    Zero connector secret access: ca-orbit-api never receives KEY_VAULT_URL or CONNECTOR_ENCRYPTION_KEY;
//    all connector credential reads and outbound HTTP calls happen solely in ca-auto-engine.
// -----------------------------------------------------------------------------
resource orbitApiApp 'Microsoft.App/containerApps@2024-03-01' = if (enableOrbit) {
  name: 'ca-orbit-api-${environmentName}'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${miOrbitApi.id}': {}
    }
  }
  properties: {
    managedEnvironmentId: acaEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: false
        targetPort: 8080
        transport: 'auto'
      }
      registries: ghcrRegistries
      secrets: concat(
        [
          {
            name: 'pg-conn'
            value: pgConn(postgresServer.properties.fullyQualifiedDomainName, pgDbName, dbLogins.orbitApi)
          }
          {
            name: 'pg-demo-conn'
            value: pgConn(postgresServer.properties.fullyQualifiedDomainName, pgDemoDbName, dbLogins.orbitApi)
          }
        ],
        ghcrSecrets,
        [
          {
            name: 'auth-signing-key'
            value: authSigningKey
          }
        ],
        [
          {
            name: 'internal-service-key'
            value: internalServiceKey
          }
        ]
      )
    }
    template: {
      containers: [
        {
          name: 'orbit-api'
          image: orbitApiImage
          resources: {
            cpu: json(appCpu)
            memory: appMemory
          }
          probes: appProbes(8080, '/health/ready', '/health/live', 10)
          env: concat(
            [
              {
                name: 'ASPNETCORE_URLS'
                value: 'http://+:8080'
              }
              {
                name: 'ASPNETCORE_ENVIRONMENT'
                value: environmentName == 'prod' ? 'Production' : 'Development'
              }
              {
                name: 'ORBIT_SIGNIN'
                value: 'samsync'
              }

              {
                name: 'ORBIT_ADMIN_SITE'
                value: enableAdminConsole ? 'https://ca-admin-${environmentName}.${acaEnv.properties.defaultDomain}' : ''
              }
              {
                // For the ORBIT / SAMSync switcher on the logo
                name: 'ORBIT_SAMSYNC_SITE'
                value: 'https://ca-samsync-site-${environmentName}.${acaEnv.properties.defaultDomain}'
              }
              {
                name: 'ConnectionStrings__Default'
                secretRef: 'pg-conn'
              }
              {
                name: 'ConnectionStrings__Demo'
                secretRef: 'pg-demo-conn'
              }
            ],
            empty(orbitFirstAdmin) ? [] : [
              {
                name: 'ORBIT_FIRST_ADMIN'
                value: orbitFirstAdmin
              }
            ],
            [
              {
                name: 'AUTH_SIGNING_KEY'
                secretRef: 'auth-signing-key'
              }
              {
                name: 'AUTH_ACCEPT_LEGACY_SIGNATURES'
                value: 'false'
              }
            ],
            [
              {
                name: 'INTERNAL_SERVICE_KEY'
                secretRef: 'internal-service-key'
              }
            ]
          )
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: 1 // ORBIT remembers who is signed in itself, so one copy for now
        rules: userFacingScaleRules
      }
    }
  }
}

resource orbitSiteApp 'Microsoft.App/containerApps@2024-03-01' = if (enableOrbit) {
  name: 'ca-orbit-site-${environmentName}'
  location: location
  properties: {
    managedEnvironmentId: acaEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        ipSecurityRestrictions: empty(allowedClientIp) ? [] : [
          {
            name: 'AllowOfficeVpn'
            description: 'Office VPN egress IP'
            ipAddressRange: allowedClientIp
            action: 'Allow'
          }
        ]
      }
      registries: ghcrRegistries
      secrets: ghcrSecrets
    }
    template: {
      containers: [
        {
          name: 'orbit-site'
          probes: appProbes(8080, '', '', 10)
          image: orbitSiteImage
          resources: {
            cpu: json(appCpu)
            memory: appMemory
          }
          env: [
            {
              name: 'API_UPSTREAM_URL'
              value: 'https://ca-orbit-api-${environmentName}.internal.${acaEnv.properties.defaultDomain}'
            }
          ]
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
        rules: userFacingScaleRules
      }
    }
  }
}

output samsyncSiteUrl string = 'https://${samsyncSiteApp.properties.configuration.ingress.fqdn}'
output samsyncApiInternalFqdn string = samsyncApiApp.properties.configuration.ingress.fqdn
output notifyEngineInternalFqdn string = notifyEngineApp.properties.configuration.ingress.fqdn
output autoEngineInternalFqdn string = autoEngineApp.properties.configuration.ingress.fqdn
output pdfRendererInternalFqdn string = pdfRendererApp.properties.configuration.ingress.fqdn
output postgresHost string = postgresServer.properties.fullyQualifiedDomainName
output postgresDatabase string = pgDbName
output storageAccountName string = storageAccount.name
output acaEnvironmentName string = acaEnv.name
output miSamsyncApiId string = miSamsyncApi.id
output miOrbitApiId string = miOrbitApi.id
output orbitSiteUrl string = enableOrbit ? 'https://ca-orbit-site-${environmentName}.${acaEnv.properties.defaultDomain}' : ''
output orbitApiInternalFqdn string = enableOrbit ? 'ca-orbit-api-${environmentName}.internal.${acaEnv.properties.defaultDomain}' : ''
output miNotifyEngineId string = miNotifyEngine.id
output miAutoEngineId string = miAutoEngine.id

// -----------------------------------------------------------------------------
// 8. Unified Platform Admin Console (Option A1 single container: Admin.Api + SPA)
// -----------------------------------------------------------------------------
var effectiveAdminAllowedIp = !empty(adminAllowedClientIp) ? adminAllowedClientIp : allowedClientIp

resource adminKeyVaultRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (enableAdminConsole && enableKeyVault) {
  name: guid(resourceGroup().id, keyVaultName, miAdminApi.id, keyVaultSecretsOfficerRoleId)
  scope: keyVault
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', keyVaultSecretsOfficerRoleId)
    principalId: miAdminApi.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

// Issue #565: the admin console's Run now starts the scheduled Container Apps jobs and reads how their runs went. Only that:
// not their secrets (listSecrets) and nothing it could change. The built-in Container Apps Jobs Operator role would allow both.
// No managedEnvironments/join/action: that is for creating an app or job in the environment, and starting one creates nothing.
resource jobStarterRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' = if (enableAdminConsole) {
  name: guid(resourceGroup().id, 'samsync-container-app-job-starter')
  properties: {
    roleName: 'Sync scheduled job starter (${resourceGroup().name})'
    description: 'Starts the Container Apps jobs in this resource group and reads their runs. Nothing else.'
    type: 'CustomRole'
    permissions: [
      {
        actions: [
          'Microsoft.App/jobs/read'
          'Microsoft.App/jobs/start/action'
          'Microsoft.App/jobs/executions/read'
        ]
        notActions: []
      }
    ]
    assignableScopes: [
      resourceGroup().id
    ]
  }
}

resource adminJobStarterRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (enableAdminConsole) {
  name: guid(resourceGroup().id, miAdminApi.id, 'samsync-container-app-job-starter')
  properties: {
    roleDefinitionId: jobStarterRole.id
    principalId: miAdminApi.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource adminApp 'Microsoft.App/containerApps@2024-03-01' = if (enableAdminConsole) {
  name: 'ca-admin-${environmentName}'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${miAdminApi.id}': {}
    }
  }
  properties: {
    managedEnvironmentId: acaEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        ipSecurityRestrictions: empty(effectiveAdminAllowedIp) ? [] : [
          {
            name: 'AllowAdminVpn'
            description: 'Admin Console VPN / IP allowlist'
            ipAddressRange: effectiveAdminAllowedIp
            action: 'Allow'
          }
        ]
      }
      registries: ghcrRegistries
      secrets: concat(
        [
          {
            name: 'pg-conn'
            value: pgConn(postgresServer.properties.fullyQualifiedDomainName, pgDbName, dbLogins.admin)
          }
          {
            name: 'pg-demo-conn'
            value: pgConn(postgresServer.properties.fullyQualifiedDomainName, pgDemoDbName, dbLogins.admin)
          }
        ],
        ghcrSecrets,
        [
          {
            name: 'auth-signing-key'
            value: authSigningKey
          }
        ],
        [
          {
            name: 'internal-service-key'
            value: internalServiceKey
          }
        ],
        [
          {
            name: 'connector-encryption-key'
            value: connectorEncryptionKey
          }
        ]
      )
    }
    template: {
      containers: [
        {
          name: 'ca-admin-${environmentName}'
          image: adminImage
          resources: {
            cpu: json(appCpu)
            memory: appMemory
          }
          probes: appProbes(8080, '/health/ready', '/health/live', 10)
          env: concat(
            [
              {
                name: 'ASPNETCORE_URLS'
                value: 'http://+:8080'
              }
              {
                name: 'ASPNETCORE_ENVIRONMENT'
                value: environmentName == 'prod' ? 'Production' : 'Development'
              }
              {
                name: 'AZURE_CLIENT_ID'
                value: miAdminApi.properties.clientId
              }
              {
                // Issue #565: the scheduled jobs' resource IDs ({0} is connector-poller, flexera-cases or flexera-release-notes)
                name: 'CONTAINER_APP_JOB_ID_FORMAT'
                value: '${resourceGroup().id}/providers/Microsoft.App/jobs/job-{0}-${environmentName}'
              }
              {
                name: 'STORAGE_ACCOUNT_URL'
                value: storageAccount.properties.primaryEndpoints.blob
              }
              {
                name: 'PDF_RENDERER_URL'
                value: 'https://${pdfRendererApp.properties.configuration.ingress.fqdn}'
              }
              {
                name: 'AUTO_ENGINE_URL'
                value: 'https://ca-auto-engine-${environmentName}.internal.${acaEnv.properties.defaultDomain}'
              }
              {
                name: 'NOTIFY_ENGINE_URL'
                value: 'https://${notifyEngineApp.properties.configuration.ingress.fqdn}'
              }
              {
                name: 'SAMSYNC_SITE_URL'
                value: 'https://${samsyncSiteApp.properties.configuration.ingress.fqdn}'
              }
              {
                name: 'ConnectionStrings__Default'
                secretRef: 'pg-conn'
              }
              {
                name: 'ConnectionStrings__Demo'
                secretRef: 'pg-demo-conn'
              }
            ],
            enableKeyVault ? [
              {
                name: 'KEY_VAULT_URL'
                value: 'https://${keyVaultName}${environment().suffixes.keyvaultDns}/'
              }
            ] : [],
            [
              {
                name: 'CONNECTOR_ENCRYPTION_KEY'
                secretRef: 'connector-encryption-key'
              }
            ],
            enableOrbit ? [
              {
                name: 'ORBIT_SITE_URL'
                value: 'https://ca-orbit-site-${environmentName}.${acaEnv.properties.defaultDomain}'
              }
            ] : [],
            [
              {
                name: 'AUTH_SIGNING_KEY'
                secretRef: 'auth-signing-key'
              }
              {
                name: 'AUTH_ACCEPT_LEGACY_SIGNATURES'
                value: 'false'
              }
            ],
            [
              {
                name: 'INTERNAL_SERVICE_KEY'
                secretRef: 'internal-service-key'
              }
            ]
          )
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: min(maxReplicas, 2)
        rules: userFacingScaleRules
      }
    }
  }
}

output adminConsoleUrl string = enableAdminConsole ? 'https://ca-admin-${environmentName}.${acaEnv.properties.defaultDomain}' : ''
output miAdminApiId string = enableAdminConsole ? miAdminApi.id : ''

// -----------------------------------------------------------------------------
// 9. Alerts
// -----------------------------------------------------------------------------
module monitoring 'monitoring.bicep' = {
  name: 'monitoring-${environmentName}'
  params: {
    location: location
    environmentName: environmentName
    logAnalyticsName: logAnalytics.name
    postgresServerName: postgresServer.name
    alertEmail: alertEmail
    logDailyCapGb: logDailyCapGb
    alertOnNoReplicas: minReplicas > 0
    appNames: concat(
      [samsyncApiApp.name, samsyncSiteApp.name, notifyEngineApp.name, autoEngineApp.name, pdfRendererApp.name],
      enableOrbit ? ['ca-orbit-api-${environmentName}', 'ca-orbit-site-${environmentName}'] : [],
      enableAdminConsole ? ['ca-admin-${environmentName}'] : []
    )
  }
  // The alert rules can't be created before the apps they watch
  dependsOn: [
    orbitApiApp
    orbitSiteApp
    adminApp
  ]
}

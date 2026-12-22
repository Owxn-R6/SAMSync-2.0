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

@description('PostgreSQL Flexible Server SKU (Standard_B1ms is 12-mo free tier eligible)')
param postgresSkuName string = 'Standard_B1ms'

@description('PostgreSQL storage size in GB (32 GB is 12-mo free tier eligible)')
param postgresStorageSizeGb int = 32

@description('Optional developer client IPv4 address for initial Dev PostgreSQL access')
param devClientIp string = ''

@description('Minimum container replicas (0 = scale to zero for $0 Dev)')
param minReplicas int = 0

@description('vCPU for each SAMSync, ORBIT, admin console and engine app. Container Apps pairs it with memory at 1 vCPU : 2 GiB')
param appCpu string = '0.25'

@description('Memory for the same apps')
param appMemory string = '0.5Gi'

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

@description('Optional GHCR username when pulling private container images')
param ghcrUsername string = ''

@description('Optional GHCR read:packages PAT when pulling private container images')
@secure()
param ghcrPassword string = ''

@description('Enterprise feature flag: provision Azure Container Registry')
param enableAcr bool = false

@description('Enterprise feature flag: provision Azure Service Bus')
param enableServiceBus bool = false

@description('Enterprise feature flag: provision Azure Key Vault')
param enableKeyVault bool = false

@description('Enterprise feature flag: disable public access and prepare for Private Endpoints')
param enablePrivateEndpoints bool = false

@description('Optional CIDR IP allowed to access ca-samsync-site ingress (e.g. Softcat VPN egress IP)')
param allowedClientIp string = ''

@description('HMAC-SHA256 signing key (>= 32 chars) for signed session cookies')
@secure()
param authSigningKey string = ''

@description('Shared secret for internal service-to-service calls (X-Internal-Key). The automation and notification engines refuse to start in Azure without it')
@secure()
param internalServiceKey string = ''

@description('Optional incoming webhook URL (Teams/Slack/dev webhook) for Notification Engine alerts')
@secure()
param notificationWebhookUrl string = ''

@description('Feature flag: deploy n8n Community Edition visual workflow editor container')
param enableVisualWorkflow bool = false

@description('Container image for n8n Community Edition visual workflow editor')
param n8nImage string = 'ghcr.io/n8n-io/n8n:latest'

@description('32-byte hex encryption key for n8n credential storage')
@secure()
param n8nEncryptionKey string = ''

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

@description('32-byte encryption key (Base64 or 64-char hex) for AES-256-GCM connector credential storage when Key Vault is disabled')
@secure()
param connectorEncryptionKey string = ''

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

// GHCR sign-in, for the apps and jobs that pull private images
var ghcrRegistries = !empty(ghcrUsername) && !empty(ghcrPassword) ? [
  {
    server: 'ghcr.io'
    username: ghcrUsername
    passwordSecretRef: 'ghcr-pat'
  }
] : []
var ghcrSecrets = !empty(ghcrPassword) ? [
  {
    name: 'ghcr-pat'
    value: ghcrPassword
  }
] : []

// Startup, liveness and readiness for an app. Liveness and readiness wait until startup has passed.
// Container Apps caps failureThreshold at 10, so periodSeconds sets how long a slow start may take (about 100 seconds).
// An empty path means a plain port check: for liveness where health needs the database (a restart wouldn't fix that),
// and for readiness where a request would be passed on to another app and stop it scaling to zero.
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
var acrName = take('${cleanPrefix}acr${environmentName}${uniqueSuffix}', 50)
var pgServerName = '${namePrefix}-pg-${environmentName}-${uniqueSuffix}'
var pgDbName = 'samsync_orbit_${environmentName}'
// Issue #140: the separate demo database (made-up customers only), shown when the admin console switches to demo data.
// Only SAMSync's API, ORBIT and the admin console get its connection; connectors and engines only ever see live.
var pgDemoDbName = 'samsync_orbit_demo'
var acaEnvName = 'cae-${namePrefix}-${environmentName}'
// Scale rules for the user-facing apps. Defining any rule replaces Container Apps'
// implicit HTTP rule, so the HTTP rule is listed explicitly and a request still wakes
// an app outside working hours. KEEP IN STEP with infra/set-work-hours-dev.ps1.
var httpScaleRule = {
  name: 'http-requests'
  http: {
    metadata: {
      concurrentRequests: '10'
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
var userFacingScaleRules = keepWarmDuringWorkHours ? [httpScaleRule, workHoursScaleRule] : [httpScaleRule]

var logAnalyticsName = 'log-${namePrefix}-${environmentName}'
var serviceBusName = 'sb-${namePrefix}-${environmentName}-${uniqueSuffix}'
var keyVaultName = take('kv-${namePrefix}-${environmentName}-${uniqueSuffix}', 24)
var storageBlobDataContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'
var keyVaultSecretsUserRoleId = '4633458b-17de-408a-b874-0445c86b69e6'
var keyVaultSecretsOfficerRoleId = 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7'

// -----------------------------------------------------------------------------
// 1. Observability (capped Log Analytics, workspace-based Application Insights; alerts are at the end)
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

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-${namePrefix}-${environmentName}'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalytics.id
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
    publicNetworkAccess: enablePrivateEndpoints ? 'Disabled' : 'Enabled'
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
      publicNetworkAccess: enablePrivateEndpoints ? 'Disabled' : 'Enabled'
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

resource n8nDb 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2023-06-01-preview' = if (enableVisualWorkflow) {
  parent: postgresServer
  name: 'n8n_${environmentName}'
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

resource pgFirewallAzure 'Microsoft.DBforPostgreSQL/flexibleServers/firewallRules@2023-06-01-preview' = if (!enablePrivateEndpoints) {
  parent: postgresServer
  name: 'AllowAzureServices'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

resource pgFirewallDevIp 'Microsoft.DBforPostgreSQL/flexibleServers/firewallRules@2023-06-01-preview' = if (!enablePrivateEndpoints && !empty(devClientIp)) {
  parent: postgresServer
  name: 'AllowDevClientIp'
  properties: {
    startIpAddress: devClientIp
    endIpAddress: devClientIp
  }
}

// -----------------------------------------------------------------------------
// 5. Conditional Enterprise Services (Disabled in $0 Dev)
// -----------------------------------------------------------------------------
resource acr 'Microsoft.ContainerRegistry/registries@2023-07-01' = if (enableAcr) {
  name: acrName
  location: location
  sku: {
    name: 'Basic'
  }
  properties: {
    adminUserEnabled: false
  }
}

resource serviceBus 'Microsoft.ServiceBus/namespaces@2022-10-01-preview' = if (enableServiceBus) {
  name: serviceBusName
  location: location
  sku: {
    name: 'Standard'
    tier: 'Standard'
  }
  properties: {
    publicNetworkAccess: enablePrivateEndpoints ? 'Disabled' : 'Enabled'
  }
}

resource sbNotifyQueue 'Microsoft.ServiceBus/namespaces/queues@2022-10-01-preview' = if (enableServiceBus) {
  parent: serviceBus
  name: 'notifications-dispatch'
}

resource sbAutoQueue 'Microsoft.ServiceBus/namespaces/queues@2022-10-01-preview' = if (enableServiceBus) {
  parent: serviceBus
  name: 'automations-trigger'
}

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
    publicNetworkAccess: enablePrivateEndpoints ? 'Disabled' : 'Enabled'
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
            value: 'Host=${postgresServer.properties.fullyQualifiedDomainName};Database=${pgDbName};Username=${postgresAdminLogin};Password=${postgresAdminPassword};Ssl Mode=Require;'
          }
          {
            name: 'pg-demo-conn'
            value: 'Host=${postgresServer.properties.fullyQualifiedDomainName};Database=${pgDemoDbName};Username=${postgresAdminLogin};Password=${postgresAdminPassword};Ssl Mode=Require;'
          }
        ],
        empty(authSigningKey) ? [] : [
          {
            name: 'auth-signing-key'
            value: authSigningKey
          }
        ],
        empty(internalServiceKey) ? [] : [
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
          probes: appProbes(8080, '/api/health', '', 10)
          image: samsyncApiImage
          resources: {
            cpu: json(appCpu)
            memory: appMemory
          }
          env: concat(
            [
              {
                name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
                value: appInsights.properties.ConnectionString
              }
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
            empty(authSigningKey) ? [] : [
              {
                name: 'AUTH_SIGNING_KEY'
                secretRef: 'auth-signing-key'
              }
            ],
            empty(internalServiceKey) ? [] : [
              {
                name: 'INTERNAL_SERVICE_KEY'
                secretRef: 'internal-service-key'
              }
            ],
            enableVisualWorkflow ? [
              {
                name: 'VISUAL_WORKFLOW_URL'
                value: 'https://ca-n8n-${environmentName}.${acaEnv.properties.defaultDomain}'
              }
            ] : [],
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
        minReplicas: minReplicas
        maxReplicas: environmentName == 'dev' ? 1 : 3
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
            name: 'AllowSoftcatVpn'
            description: 'Softcat VPN egress IP'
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
        maxReplicas: environmentName == 'dev' ? 1 : 3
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
      registries: !empty(ghcrUsername) && !empty(ghcrPassword) ? [
        {
          server: 'ghcr.io'
          username: ghcrUsername
          passwordSecretRef: 'ghcr-pat'
        }
      ] : []
      secrets: concat(
        [
          {
            name: 'pg-conn'
            value: 'Host=${postgresServer.properties.fullyQualifiedDomainName};Database=${pgDbName};Username=${postgresAdminLogin};Password=${postgresAdminPassword};Ssl Mode=Require;'
          }
        ],
        !empty(ghcrPassword) ? [
          {
            name: 'ghcr-pat'
            value: ghcrPassword
          }
        ] : [],
        empty(internalServiceKey) ? [] : [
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
        empty(connectorEncryptionKey) ? [] : [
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
          probes: appProbes(8080, '/health', '', 10)
          image: notifyEngineImage
          resources: {
            cpu: json(appCpu)
            memory: appMemory
          }
          env: concat(
            [
              {
                name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
                value: appInsights.properties.ConnectionString
              }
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
            empty(internalServiceKey) ? [] : [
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
            empty(connectorEncryptionKey) ? [] : [
              {
                name: 'CONNECTOR_ENCRYPTION_KEY'
                secretRef: 'connector-encryption-key'
              }
            ],
            enableVisualWorkflow ? [
              {
                name: 'VISUAL_WORKFLOW_URL'
                value: 'https://ca-n8n-${environmentName}.${acaEnv.properties.defaultDomain}'
              }
            ] : [],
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
      registries: !empty(ghcrUsername) && !empty(ghcrPassword) ? [
        {
          server: 'ghcr.io'
          username: ghcrUsername
          passwordSecretRef: 'ghcr-pat'
        }
      ] : []
      secrets: concat(
        [
          {
            name: 'pg-conn'
            value: 'Host=${postgresServer.properties.fullyQualifiedDomainName};Database=${pgDbName};Username=${postgresAdminLogin};Password=${postgresAdminPassword};Ssl Mode=Require;'
          }
        ],
        !empty(ghcrPassword) ? [
          {
            name: 'ghcr-pat'
            value: ghcrPassword
          }
        ] : [],
        empty(internalServiceKey) ? [] : [
          {
            name: 'internal-service-key'
            value: internalServiceKey
          }
        ],
        empty(connectorEncryptionKey) ? [] : [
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
          probes: appProbes(8080, '/health', '', 10)
          image: autoEngineImage
          resources: {
            cpu: json(appCpu)
            memory: appMemory
          }
          env: concat(
            [
              {
                name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
                value: appInsights.properties.ConnectionString
              }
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
                name: 'SAMSYNC_API_URL'
                value: 'https://${samsyncApiApp.properties.configuration.ingress.fqdn}'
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
            empty(connectorEncryptionKey) ? [] : [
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
            empty(internalServiceKey) ? [] : [
              {
                name: 'INTERNAL_SERVICE_KEY'
                secretRef: 'internal-service-key'
              }
            ],
            enableVisualWorkflow ? [
              {
                name: 'VISUAL_WORKFLOW_URL'
                value: 'https://ca-n8n-${environmentName}.${acaEnv.properties.defaultDomain}'
              }
            ] : [],
            enableOrbit ? [
              {
                name: 'ORBIT_API_URL'
                value: 'https://ca-orbit-api-${environmentName}.internal.${acaEnv.properties.defaultDomain}'
              }
            ] : []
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
            cpu: json('1.0')
            memory: '2.0Gi'
          }
          probes: appProbes(3000, '/health', '/health', 10)
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: environmentName == 'dev' ? 1 : 3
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
      secrets: empty(internalServiceKey) ? [] : [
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
            'set -e; CURL_OPTS="-fsS --connect-timeout 15 --max-time 120 --retry 2 --retry-delay 5 --retry-all-errors -X POST"; if [ -n "$INTERNAL_SERVICE_KEY" ]; then curl $CURL_OPTS -H "X-Internal-Key: $INTERNAL_SERVICE_KEY" "$AUTO_ENGINE_URL/api/connectors/poll-due"; curl $CURL_OPTS -H "X-Internal-Key: $INTERNAL_SERVICE_KEY" "$AUTO_ENGINE_URL/api/connectors/outbound/process"; else curl $CURL_OPTS "$AUTO_ENGINE_URL/api/connectors/poll-due"; curl $CURL_OPTS "$AUTO_ENGINE_URL/api/connectors/outbound/process"; fi'
          ]
          env: concat(
            [
              {
                name: 'AUTO_ENGINE_URL'
                value: 'https://ca-auto-engine-${environmentName}.internal.${acaEnv.properties.defaultDomain}'
              }
            ],
            empty(internalServiceKey) ? [] : [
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
var internalKeySecrets = empty(internalServiceKey) ? [] : [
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
  empty(internalServiceKey) ? [] : [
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
        [
          {
            name: 'pg-conn'
            value: 'Host=${postgresServer.properties.fullyQualifiedDomainName};Database=${pgDbName};Username=${postgresAdminLogin};Password=${postgresAdminPassword};Ssl Mode=Require;'
          }
        ],
        empty(connectorEncryptionKey) ? [] : [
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
          name: 'job-flexera-cases-${environmentName}'
          image: flexeraImage
          resources: {
            cpu: json('1.0')
            memory: '2.0Gi'
          }
          env: concat(
            flexeraEnv,
            [
              {
                name: 'ConnectionStrings__Default'
                secretRef: 'pg-conn'
              }
            ],
            empty(connectorEncryptionKey) ? [] : [
              {
                name: 'CONNECTOR_ENCRYPTION_KEY'
                secretRef: 'connector-encryption-key'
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
      registries: !empty(ghcrUsername) && !empty(ghcrPassword) ? [
        {
          server: 'ghcr.io'
          username: ghcrUsername
          passwordSecretRef: 'ghcr-pat'
        }
      ] : []
      secrets: concat(
        [
          {
            name: 'pg-conn'
            value: 'Host=${postgresServer.properties.fullyQualifiedDomainName};Database=${pgDbName};Username=${postgresAdminLogin};Password=${postgresAdminPassword};Ssl Mode=Require;'
          }
          {
            name: 'pg-demo-conn'
            value: 'Host=${postgresServer.properties.fullyQualifiedDomainName};Database=${pgDemoDbName};Username=${postgresAdminLogin};Password=${postgresAdminPassword};Ssl Mode=Require;'
          }
        ],
        !empty(ghcrPassword) ? [
          {
            name: 'ghcr-pat'
            value: ghcrPassword
          }
        ] : [],
        empty(authSigningKey) ? [] : [
          {
            name: 'auth-signing-key'
            value: authSigningKey
          }
        ],
        empty(internalServiceKey) ? [] : [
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
          probes: appProbes(8080, '/health', '/health', 10)
          env: concat(
            [
              {
                name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
                value: appInsights.properties.ConnectionString
              }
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
                value: miOrbitApi.properties.clientId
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
                name: 'SAMSYNC_API_URL'
                value: 'https://${samsyncApiApp.properties.configuration.ingress.fqdn}'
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
            empty(authSigningKey) ? [] : [
              {
                name: 'AUTH_SIGNING_KEY'
                secretRef: 'auth-signing-key'
              }
            ],
            empty(internalServiceKey) ? [] : [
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
            name: 'AllowSoftcatVpn'
            description: 'Softcat VPN egress IP'
            ipAddressRange: allowedClientIp
            action: 'Allow'
          }
        ]
      }
      registries: !empty(ghcrUsername) && !empty(ghcrPassword) ? [
        {
          server: 'ghcr.io'
          username: ghcrUsername
          passwordSecretRef: 'ghcr-pat'
        }
      ] : []
      secrets: !empty(ghcrPassword) ? [
        {
          name: 'ghcr-pat'
          value: ghcrPassword
        }
      ] : []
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
        maxReplicas: environmentName == 'dev' ? 1 : 3
        rules: userFacingScaleRules
      }
    }
  }
}

resource n8nApp 'Microsoft.App/containerApps@2024-03-01' = if (enableVisualWorkflow) {
  name: 'ca-n8n-${environmentName}'
  location: location
  properties: {
    managedEnvironmentId: acaEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 5678
        transport: 'auto'
        ipSecurityRestrictions: empty(allowedClientIp) ? [] : [
          {
            name: 'AllowSoftcatVpn'
            description: 'Softcat VPN egress IP'
            ipAddressRange: allowedClientIp
            action: 'Allow'
          }
        ]
      }
      secrets: concat(
        [
          {
            name: 'pg-password'
            value: postgresAdminPassword
          }
        ],
        empty(n8nEncryptionKey) ? [] : [
          {
            name: 'n8n-encryption-key'
            value: n8nEncryptionKey
          }
        ]
      )
    }
    template: {
      containers: [
        {
          name: 'n8n'
          probes: appProbes(5678, '/healthz/readiness', '/healthz', 30)
          image: n8nImage
          resources: {
            cpu: json('0.5')
            memory: '1.0Gi'
          }
          env: concat(
            [
              {
                name: 'N8N_HOST'
                value: 'ca-n8n-${environmentName}.${acaEnv.properties.defaultDomain}'
              }
              {
                name: 'N8N_PORT'
                value: '5678'
              }
              {
                name: 'N8N_PROTOCOL'
                value: 'https'
              }
              {
                name: 'N8N_PROXY_HOPS'
                value: '1'
              }
              {
                name: 'WEBHOOK_URL'
                value: 'https://ca-n8n-${environmentName}.${acaEnv.properties.defaultDomain}/'
              }
              {
                name: 'N8N_EDITOR_BASE_URL'
                value: 'https://ca-n8n-${environmentName}.${acaEnv.properties.defaultDomain}/'
              }
              {
                name: 'N8N_PUSH_BACKEND'
                value: 'sse'
              }
              {
                name: 'N8N_BLOCK_ENV_ACCESS_IN_NODE'
                value: 'true'
              }
              {
                name: 'N8N_DIAGNOSTICS_ENABLED'
                value: 'false'
              }
              {
                name: 'DB_TYPE'
                value: 'postgresdb'
              }
              {
                name: 'DB_POSTGRESDB_HOST'
                value: postgresServer.properties.fullyQualifiedDomainName
              }
              {
                name: 'DB_POSTGRESDB_PORT'
                value: '5432'
              }
              {
                name: 'DB_POSTGRESDB_DATABASE'
                value: 'n8n_${environmentName}'
              }
              {
                name: 'DB_POSTGRESDB_USER'
                value: postgresAdminLogin
              }
              {
                name: 'DB_POSTGRESDB_PASSWORD'
                secretRef: 'pg-password'
              }
              {
                name: 'DB_POSTGRESDB_SSL_ENABLED'
                value: 'true'
              }
              {
                name: 'DB_POSTGRESDB_SSL_REJECT_UNAUTHORIZED'
                value: 'false'
              }
            ],
            empty(n8nEncryptionKey) ? [] : [
              {
                name: 'N8N_ENCRYPTION_KEY'
                secretRef: 'n8n-encryption-key'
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

output samsyncSiteUrl string = 'https://${samsyncSiteApp.properties.configuration.ingress.fqdn}'
output samsyncApiInternalFqdn string = samsyncApiApp.properties.configuration.ingress.fqdn
output notifyEngineInternalFqdn string = notifyEngineApp.properties.configuration.ingress.fqdn
output autoEngineInternalFqdn string = autoEngineApp.properties.configuration.ingress.fqdn
output pdfRendererInternalFqdn string = pdfRendererApp.properties.configuration.ingress.fqdn
output n8nUrl string = enableVisualWorkflow ? 'https://ca-n8n-${environmentName}.${acaEnv.properties.defaultDomain}' : ''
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
      registries: !empty(ghcrUsername) && !empty(ghcrPassword) ? [
        {
          server: 'ghcr.io'
          username: ghcrUsername
          passwordSecretRef: 'ghcr-pat'
        }
      ] : []
      secrets: concat(
        [
          {
            name: 'pg-conn'
            value: 'Host=${postgresServer.properties.fullyQualifiedDomainName};Database=${pgDbName};Username=${postgresAdminLogin};Password=${postgresAdminPassword};Ssl Mode=Require;'
          }
          {
            name: 'pg-demo-conn'
            value: 'Host=${postgresServer.properties.fullyQualifiedDomainName};Database=${pgDemoDbName};Username=${postgresAdminLogin};Password=${postgresAdminPassword};Ssl Mode=Require;'
          }
        ],
        !empty(ghcrPassword) ? [
          {
            name: 'ghcr-pat'
            value: ghcrPassword
          }
        ] : [],
        empty(authSigningKey) ? [] : [
          {
            name: 'auth-signing-key'
            value: authSigningKey
          }
        ],
        empty(internalServiceKey) ? [] : [
          {
            name: 'internal-service-key'
            value: internalServiceKey
          }
        ],
        empty(connectorEncryptionKey) ? [] : [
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
          name: 'samsync-admin'
          image: adminImage
          resources: {
            cpu: json(appCpu)
            memory: appMemory
          }
          probes: appProbes(8080, '/api/health', '/api/health', 10)
          env: concat(
            [
              {
                name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
                value: appInsights.properties.ConnectionString
              }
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
            empty(connectorEncryptionKey) ? [] : [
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
            enableVisualWorkflow ? [
              {
                name: 'VISUAL_WORKFLOW_URL'
                value: 'https://ca-n8n-${environmentName}.${acaEnv.properties.defaultDomain}'
              }
            ] : [],
            empty(authSigningKey) ? [] : [
              {
                name: 'AUTH_SIGNING_KEY'
                secretRef: 'auth-signing-key'
              }
            ],
            empty(internalServiceKey) ? [] : [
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
        maxReplicas: environmentName == 'dev' ? 1 : 2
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
      enableVisualWorkflow ? ['ca-n8n-${environmentName}'] : [],
      enableAdminConsole ? ['ca-admin-${environmentName}'] : []
    )
  }
  // The alert rules can't be created before the apps they watch
  dependsOn: [
    orbitApiApp
    orbitSiteApp
    n8nApp
    adminApp
  ]
}

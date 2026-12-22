// Alert rules and the action group they notify. main.bicep uses this as a module; it can also be deployed
// on its own against an existing environment, without touching the apps.

param location string = resourceGroup().location
param environmentName string = 'dev'

@description('Log Analytics workspace the Container Apps environment writes to')
param logAnalyticsName string

@description('PostgreSQL flexible server name')
param postgresServerName string

@description('Container App names to watch. Every name must exist, or the deployment fails')
param appNames array = [
  'ca-samsync-api-${environmentName}'
  'ca-samsync-site-${environmentName}'
  'ca-notify-engine-${environmentName}'
  'ca-auto-engine-${environmentName}'
]

@description('Who gets alert emails. Empty = no action group: alerts still fire and show in the portal, but nobody is told')
param alertEmail string = ''

@description('The workspace daily cap in GB, used for the warning at 80%. -1 = no cap, no warning')
param logDailyCapGb string = '0.5'

@description('Alert when an app has no replicas. Only useful where minReplicas is above 0: scale-to-zero apps sit at 0 by design')
param alertOnNoReplicas bool = false

@description('5xx responses from one app in 5 minutes before alerting')
param http5xxThreshold int = 10

@description('Failed PostgreSQL connections in 5 minutes before alerting')
param failedConnectionsThreshold int = 10

resource actionGroup 'Microsoft.Insights/actionGroups@2023-01-01' = if (!empty(alertEmail)) {
  name: 'ag-samsync-${environmentName}'
  location: 'global'
  properties: {
    groupShortName: 'samsync'
    enabled: true
    emailReceivers: [
      {
        name: 'alerts'
        emailAddress: alertEmail
        useCommonAlertSchema: true
      }
    ]
  }
}

var actions = empty(alertEmail) ? [] : [{ actionGroupId: actionGroup.id }]

var appRules = concat(
  [
    { key: 'restarts', metric: 'RestartCount', aggregation: 'Maximum', operator: 'GreaterThan', threshold: 3, dimensions: [], severity: 2 }
    { key: '5xx', metric: 'Requests', aggregation: 'Total', operator: 'GreaterThan', threshold: http5xxThreshold, dimensions: [{ name: 'statusCodeCategory', operator: 'Include', values: ['5xx'] }], severity: 2 }
  ],
  alertOnNoReplicas ? [
    { key: 'no-replicas', metric: 'Replicas', aggregation: 'Maximum', operator: 'LessThan', threshold: 1, dimensions: [], severity: 1 }
  ] : []
)

var pgRules = [
  { key: 'cpu', metric: 'cpu_percent', aggregation: 'Average', threshold: 80, window: 'PT15M' }
  { key: 'storage', metric: 'storage_percent', aggregation: 'Average', threshold: 80, window: 'PT15M' }
  { key: 'failed-connections', metric: 'connections_failed', aggregation: 'Total', threshold: failedConnectionsThreshold, window: 'PT5M' }
]

// One rule per app and condition
var appAlerts = flatten(map(appNames, app => map(appRules, rule => { app: app, rule: rule })))

resource appMetricAlerts 'Microsoft.Insights/metricAlerts@2018-03-01' = [for a in appAlerts: {
  name: 'alert-${a.app}-${a.rule.key}'
  location: 'global'
  properties: {
    severity: a.rule.severity
    enabled: true
    scopes: [resourceId('Microsoft.App/containerApps', a.app)]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT5M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: a.rule.key
          criterionType: 'StaticThresholdCriterion'
          metricName: a.rule.metric
          dimensions: a.rule.dimensions
          operator: a.rule.operator
          threshold: a.rule.threshold
          timeAggregation: a.rule.aggregation
        }
      ]
    }
    actions: actions
  }
}]

resource pgMetricAlerts 'Microsoft.Insights/metricAlerts@2018-03-01' = [for rule in pgRules: {
  name: 'alert-${postgresServerName}-${rule.key}'
  location: 'global'
  properties: {
    severity: 2
    enabled: true
    scopes: [resourceId('Microsoft.DBforPostgreSQL/flexibleServers', postgresServerName)]
    evaluationFrequency: 'PT5M'
    windowSize: rule.window
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: rule.key
          criterionType: 'StaticThresholdCriterion'
          metricName: rule.metric
          operator: 'GreaterThan'
          threshold: rule.threshold
          timeAggregation: rule.aggregation
        }
      ]
    }
    actions: actions
  }
}]

// Warns before the daily cap stops ingestion. Looks at the last 24 hours, so it doesn't depend on the hour the cap resets
resource logCapAlert 'Microsoft.Insights/scheduledQueryRules@2021-08-01' = if (logDailyCapGb != '-1') {
  name: 'alert-${logAnalyticsName}-daily-cap'
  location: location
  properties: {
    severity: 2
    enabled: true
    scopes: [resourceId('Microsoft.OperationalInsights/workspaces', logAnalyticsName)]
    evaluationFrequency: 'PT1H'
    windowSize: 'P1D'
    criteria: {
      allOf: [
        {
          query: 'Usage | where IsBillable | summarize UsedGb = sum(Quantity) / 1000.0 | where UsedGb > 0.8 * ${logDailyCapGb}'
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
        }
      ]
    }
    actions: {
      actionGroups: empty(alertEmail) ? [] : [actionGroup.id]
    }
  }
}

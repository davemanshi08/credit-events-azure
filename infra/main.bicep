// Disputes platform: API (App Service), Functions, Service Bus, SQL, Storage + Event Grid, Key Vault, App Insights.
// Everything authenticates with managed identity; no connection-string secrets for Service Bus.
targetScope = 'resourceGroup'

@allowed(['dev', 'test', 'prod'])
param env string = 'dev'
param location string = resourceGroup().location
@description('Entra ID object id of the SQL admin group')
param sqlAdminGroupObjectId string
param sqlAdminGroupName string = 'sql-admins'

var prefix = 'disputes-${env}'
var unique = uniqueString(resourceGroup().id)

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${prefix}-logs'
  location: location
  properties: { sku: { name: 'PerGB2018' }, retentionInDays: 30 }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: '${prefix}-ai'
  location: location
  kind: 'web'
  properties: { Application_Type: 'web', WorkspaceResourceId: logs.id }
}

resource sb 'Microsoft.ServiceBus/namespaces@2022-10-01-preview' = {
  name: '${prefix}-sb-${unique}'
  location: location
  sku: { name: 'Standard', tier: 'Standard' }
  properties: { disableLocalAuth: true }
}

resource topic 'Microsoft.ServiceBus/namespaces/topics@2022-10-01-preview' = {
  parent: sb
  name: 'dispute-events'
  properties: { requiresDuplicateDetection: true, duplicateDetectionHistoryTimeWindow: 'PT10M', supportOrdering: true }
}

resource furnisherSub 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2022-10-01-preview' = {
  parent: topic
  name: 'furnisher-notifications'
  properties: { requiresSession: true, maxDeliveryCount: 5, deadLetteringOnMessageExpiration: true, lockDuration: 'PT1M' }
}

resource furnisherRule 'Microsoft.ServiceBus/namespaces/topics/subscriptions/rules@2022-10-01-preview' = {
  parent: furnisherSub
  name: 'opened-only'
  properties: { filterType: 'SqlFilter', sqlFilter: { sqlExpression: 'eventType = \'DisputeOpened\'' } }
}

resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: 'stdisp${env}${take(unique, 8)}'
  location: location
  sku: { name: 'Standard_LRS' }
  kind: 'StorageV2'
  properties: { allowBlobPublicAccess: false, minimumTlsVersion: 'TLS1_2', supportsHttpsTrafficOnly: true }
}

resource blobs 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storage
  name: 'default'
}

resource evidence 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobs
  name: 'evidence'
  properties: { publicAccess: 'None' }
}

resource sql 'Microsoft.Sql/servers@2023-08-01-preview' = {
  name: '${prefix}-sql-${unique}'
  location: location
  properties: {
    minimalTlsVersion: '1.2'
    administrators: {
      administratorType: 'ActiveDirectory'
      azureADOnlyAuthentication: true
      login: sqlAdminGroupName
      sid: sqlAdminGroupObjectId
      tenantId: subscription().tenantId
      principalType: 'Group'
    }
  }
}

resource db 'Microsoft.Sql/servers/databases@2023-08-01-preview' = {
  parent: sql
  name: 'Disputes'
  location: location
  sku: { name: env == 'prod' ? 'S2' : 'Basic' }
}

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: '${prefix}-plan'
  location: location
  sku: { name: env == 'prod' ? 'P1v3' : 'B1' }
  kind: 'linux'
  properties: { reserved: true }
}

var sbNamespace = '${sb.name}.servicebus.windows.net'
var sqlConn = 'Server=tcp:${sql.properties.fullyQualifiedDomainName},1433;Database=Disputes;Authentication=Active Directory Default;Encrypt=True'

resource api 'Microsoft.Web/sites@2023-12-01' = {
  name: '${prefix}-api-${unique}'
  location: location
  identity: { type: 'SystemAssigned' }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|8.0'
      healthCheckPath: '/health'
      minTlsVersion: '1.2'
      appSettings: [
        { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsights.properties.ConnectionString }
        { name: 'ServiceBus__FullyQualifiedNamespace', value: sbNamespace }
        { name: 'ConnectionStrings__Disputes', value: sqlConn }
      ]
    }
  }
}

resource func 'Microsoft.Web/sites@2023-12-01' = {
  name: '${prefix}-func-${unique}'
  location: location
  kind: 'functionapp,linux'
  identity: { type: 'SystemAssigned' }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNET-ISOLATED|8.0'
      appSettings: [
        { name: 'FUNCTIONS_EXTENSION_VERSION', value: '~4' }
        { name: 'FUNCTIONS_WORKER_RUNTIME', value: 'dotnet-isolated' }
        { name: 'AzureWebJobsStorage__accountName', value: storage.name }
        { name: 'ServiceBus__fullyQualifiedNamespace', value: sbNamespace }
        { name: 'ServiceBus__FullyQualifiedNamespace', value: sbNamespace }
        { name: 'ConnectionStrings__Disputes', value: sqlConn }
        { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsights.properties.ConnectionString }
      ]
    }
  }
}

// RBAC: API sends, Functions send + receive, Functions use storage via identity.
var sbSender = '69a216fc-b8fb-44d8-bc22-1f3c2cd27a39'
var sbReceiver = '4f6d3b9b-027b-4f4c-9142-0e5a2a2247e0'
var blobOwner = 'b7e6dc6d-f1e8-4753-8033-0f276bb0955b'

resource apiSend 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: sb
  name: guid(sb.id, api.id, sbSender)
  properties: { principalId: api.identity.principalId, principalType: 'ServicePrincipal', roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', sbSender) }
}
resource funcSend 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: sb
  name: guid(sb.id, func.id, sbSender)
  properties: { principalId: func.identity.principalId, principalType: 'ServicePrincipal', roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', sbSender) }
}
resource funcReceive 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: sb
  name: guid(sb.id, func.id, sbReceiver)
  properties: { principalId: func.identity.principalId, principalType: 'ServicePrincipal', roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', sbReceiver) }
}
resource funcBlob 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: storage
  name: guid(storage.id, func.id, blobOwner)
  properties: { principalId: func.identity.principalId, principalType: 'ServicePrincipal', roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobOwner) }
}

// Event Grid: BlobCreated in evidence/ → EvidenceUploadedFunction
resource topicEg 'Microsoft.EventGrid/systemTopics@2023-12-15-preview' = {
  name: '${prefix}-storage-events'
  location: location
  properties: { source: storage.id, topicType: 'Microsoft.Storage.StorageAccounts' }
}

resource evidenceSub 'Microsoft.EventGrid/systemTopics/eventSubscriptions@2023-12-15-preview' = {
  parent: topicEg
  name: 'evidence-to-function'
  properties: {
    destination: { endpointType: 'AzureFunction', properties: { resourceId: '${func.id}/functions/EvidenceUploadedFunction' } }
    filter: { includedEventTypes: ['Microsoft.Storage.BlobCreated'], subjectBeginsWith: '/blobServices/default/containers/evidence/' }
  }
}

output apiUrl string = 'https://${api.properties.defaultHostName}'
output serviceBusNamespace string = sbNamespace

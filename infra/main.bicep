// Rutitas Backend - infraestructura como codigo (Azure Container Apps).
// Definida, validada y escaneada; NO desplegada en la evaluacion academica (presupuesto $0, sin despliegue).
// Seguridad: identidad administrada sin secretos en el pipeline, Key Vault con RBAC y purge protection,
// HTTPS obligatorio, observabilidad con Log Analytics + Application Insights y sondas /health.
targetScope = 'resourceGroup'

@description('Prefijo de nombres (minusculas, 3-12).')
@minLength(3)
@maxLength(12)
param prefix string = 'rutitas'

@description('Region de Azure.')
param location string = resourceGroup().location

@description('Imagen del Backend en el ACR, fijada por digest (repo@sha256:...). Vacia en la fase 1.')
param image string = ''

@description('Nombre del Azure Container Registry existente.')
param acrName string

@description('Replicas minimas y maximas (balanceo y escalado del ingress administrado).')
@minValue(1)
param minReplicas int = 1
@maxValue(10)
param maxReplicas int = 3

@description('Base de datos MongoDB (la cadena de conexion va en Key Vault).')
param mongoDatabaseName string = 'rutitas'

@description('Fase 1 (false): crea identidad, Key Vault, observabilidad y entorno para cargar los secretos. Fase 2 (true, por CD): despliega la API.')
param deployApp bool = true

@description('Correo para alertas operativas.')
param alertEmail string

var suffix = uniqueString(resourceGroup().id)
var tags = {
  project: 'rutitas'
  component: 'backend'
  managedBy: 'bicep'
}

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${prefix}-logs-${suffix}'
  location: location
  tags: tags
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    features: { disableLocalAuth: true }
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: '${prefix}-appi-${suffix}'
  location: location
  kind: 'web'
  tags: tags
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logs.id
    DisableLocalAuth: true
    IngestionMode: 'LogAnalytics'
  }
}

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${prefix}-api-id-${suffix}'
  location: location
  tags: tags
}

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: take('${prefix}kv${suffix}', 24)
  location: location
  tags: tags
  properties: {
    tenantId: subscription().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 90
    enablePurgeProtection: true
    publicNetworkAccess: 'Enabled'
    networkAcls: { defaultAction: 'Allow', bypass: 'AzureServices' }
  }
}

// Key Vault Secrets User: la API solo puede LEER secretos.
resource vaultReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, identity.id, '4633458b-17de-408a-b874-0445c86b69e6')
  scope: vault
  properties: {
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
  }
}

resource acr 'Microsoft.ContainerRegistry/registries@2023-07-01' existing = {
  name: acrName
}

// AcrPull: la API descarga su imagen sin usuario/contrasena del registro.
resource acrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(acr.id, identity.id, '7f951dda-4ed3-4680-a7ca-43fe172d538d')
  scope: acr
  properties: {
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
  }
}

resource vaultDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'audit-to-logs'
  scope: vault
  properties: {
    workspaceId: logs.id
    logs: [ { categoryGroup: 'audit', enabled: true } ]
  }
}

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: '${prefix}-env-${suffix}'
  location: location
  tags: tags
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
  }
}

var vaultSecrets = [
  { name: 'jwt-signing-key', env: 'Jwt__SigningKey' }
  { name: 'mongodb-connection-string', env: 'MongoDb__ConnectionString' }
  { name: 'idempotency-key-secret', env: 'Recurring__IdempotencyKeySecret' }
]

resource api 'Microsoft.App/containerApps@2024-03-01' = if (deployApp) {
  name: '${prefix}-api'
  location: location
  tags: tags
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identity.id}': {} }
  }
  dependsOn: [ vaultReader, acrPull ]
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
      registries: [ { server: acr.properties.loginServer, identity: identity.id } ]
      secrets: [for s in vaultSecrets: {
        name: s.name
        keyVaultUrl: '${vault.properties.vaultUri}secrets/${s.name}'
        identity: identity.id
      }]
    }
    template: {
      containers: [
        {
          name: 'api'
          image: image
          resources: { cpu: json('0.5'), memory: '1Gi' }
          env: concat([
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'ForwardedHeaders__Enabled', value: 'true' }
            { name: 'MongoDb__DatabaseName', value: mongoDatabaseName }
            { name: 'Jwt__Issuer', value: 'Rutitas.Api' }
            { name: 'Jwt__Audience', value: 'Rutitas.Mobile' }
            { name: 'AZURE_CLIENT_ID', value: identity.properties.clientId }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsights.properties.ConnectionString }
          ], [for s in vaultSecrets: { name: s.env, secretRef: s.name }])
          probes: [
            {
              type: 'Liveness'
              httpGet: { path: '/health/live', port: 8080 }
              periodSeconds: 10
              failureThreshold: 3
            }
            {
              type: 'Readiness'
              httpGet: { path: '/health/ready', port: 8080 }
              periodSeconds: 10
              failureThreshold: 3
            }
          ]
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
        rules: [ { name: 'http', http: { metadata: { concurrentRequests: '50' } } } ]
      }
    }
  }
}

resource actionGroup 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: '${prefix}-ops'
  location: 'global'
  tags: tags
  properties: {
    groupShortName: 'rutitasops'
    enabled: true
    emailReceivers: [ { name: 'ops', emailAddress: alertEmail, useCommonAlertSchema: true } ]
  }
}

// Alerta: respuestas 5xx sostenidas (OWASP A09: monitoreo y respuesta).
resource alert5xx 'Microsoft.Insights/metricAlerts@2018-03-01' = if (deployApp) {
  name: '${prefix}-api-5xx'
  location: 'global'
  tags: tags
  properties: {
    severity: 2
    enabled: true
    scopes: [ api.id ]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'Requests5xx'
          metricName: 'Requests'
          dimensions: [ { name: 'statusCodeCategory', operator: 'Include', values: [ '5xx' ] } ]
          operator: 'GreaterThan'
          threshold: 10
          timeAggregation: 'Total'
          criterionType: 'StaticThresholdCriterion'
        }
      ]
    }
    actions: [ { actionGroupId: actionGroup.id } ]
  }
}

output apiFqdn string = deployApp ? api!.properties.configuration.ingress.fqdn : ''
output keyVaultName string = vault.name
output identityClientId string = identity.properties.clientId

@description('Name of the Container Apps Environment')
param environmentName string

@description('Store Container Apps platform logs in Log Analytics. When false, platform logs are not stored (live log streaming still works).')
param platformLogsToLogAnalytics bool = true

@description('The Customer ID of the Log Analytics Workspace (required when platformLogsToLogAnalytics is true)')
param logAnalyticsCustomerId string = ''

@description('The Shared Key of the Log Analytics Workspace (required when platformLogsToLogAnalytics is true)')
@secure()
param logAnalyticsSharedKey string = ''


@description('Name of the API Container App')
param apiAppName string

@description('Name of the Blazor UI Container App')
param uiAppName string

@description('Location for all resources.')
param location string = resourceGroup().location

@description('The database provider to configure for the API.')
param databaseProvider string

@description('The URI of the Key Vault (optional)')
param keyVaultUri string = ''

@description('The name of the Storage Account (optional)')
param storageAccountName string = ''

@description('The versionless Key Vault key identifier used to encrypt Data Protection keys.')
param dataProtectionKeyIdentifier string = ''

@description('Creates or repairs the public bootstrap Container Apps. Set to false after the first successful deployment so infrastructure-only runs do not replace deployed application revisions.')
param manageContainerApps bool = true

@description('Subnet that joins the environment to the virtual network, so apps can reach the private KYC scanner.')
param infrastructureSubnetId string = ''

@description('Private address of the ClamAV scanner used for KYC uploads. Empty for isolated stamps, which never process the KYC queue.')
param kycScannerHost string = ''

@description('Port of the ClamAV scanner.')
param kycScannerPort int = 3310

@description('The Grafana Cloud OTLP endpoint.')
param otlpEndpoint string = ''

@description('The Grafana Cloud OTLP headers.')
@secure()
param otlpHeaders string = ''



// Container Apps rejects empty secret values, so the secret and its reference exist only when headers are set.
var otlpHeadersSecretName = 'otlp-headers'
var otlpHeadersSecret = empty(otlpHeaders) ? [] : [
  {
    name: otlpHeadersSecretName
    value: otlpHeaders
  }
]
var otlpHeadersEnv = empty(otlpHeaders) ? [] : [
  {
    name: 'Observability__Otlp__Headers'
    secretRef: otlpHeadersSecretName
  }
]

// Only the platform stamp processes KYC evidence: scanner and evidence storage. Isolated stamps keep the API defaults.
var kycScannerEnv = empty(kycScannerHost) || empty(storageAccountName) ? [] : [
  {
    name: 'FileScanning__Provider'
    value: 'ClamAv'
  }
  {
    name: 'FileScanning__Host'
    value: kycScannerHost
  }
  {
    name: 'FileScanning__Port'
    value: string(kycScannerPort)
  }
  {
    name: 'KycDocuments__Provider'
    value: 'AzureBlob'
  }
  {
    name: 'KycDocuments__ContainerUri'
    value: 'https://${storageAccountName}.blob.${environment().suffixes.storage}/kyc-documents'
  }
]

// Container Apps Environment
resource containerAppEnv 'Microsoft.App/managedEnvironments@2023-05-01' = {
  name: environmentName
  location: location
  properties: {
    // Apps keep public ingress; the VNet only gives them a private route to the scanner.
    // Azure cannot add a VNet to an existing environment: delete and recreate it (see the checklist doc).
    vnetConfiguration: empty(infrastructureSubnetId) ? null : {
      infrastructureSubnetId: infrastructureSubnetId
      internal: false
    }
    // A null destination is Azure's "none": platform logs are not stored.
    appLogsConfiguration: platformLogsToLogAnalytics ? {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logAnalyticsCustomerId
        sharedKey: logAnalyticsSharedKey
      }
    } : {
      destination: null
    }
  }
}

// Public bootstrap image used only for the initial app creation or an explicit repair.
// Normal image and registry changes are owned by the deployment workflow.
resource apiApp 'Microsoft.App/containerApps@2023-05-01' = if (manageContainerApps) {
  name: apiAppName
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    managedEnvironmentId: containerAppEnv.id
    configuration: {
      activeRevisionsMode: 'Single'
      // Credentials are Container Apps secrets, so they are not readable as plain configuration.
      secrets: otlpHeadersSecret
      // Bootstrap with a public image. The deployment workflow configures the
      // selected private registry only when it replaces this revision.
      ingress: {
        external: true
        targetPort: 8080
      }
    }
    template: {
      containers: [
        {
          name: 'api'
          image: 'mcr.microsoft.com/dotnet/samples:aspnetapp'
          env: concat([
            {
              name: 'DatabaseSettings__Provider'
              value: databaseProvider
            }
            {
              name: 'KeyVault__Uri'
              value: keyVaultUri
            }
            {
              name: 'ProfileImageStorage__AzureBlob__ContainerUri'
              value: empty(storageAccountName) ? '' : 'https://${storageAccountName}.blob.${environment().suffixes.storage}/profile-images'
            }
            {
              name: 'ProfileImageStorage__Provider'
              value: 'AzureBlob'
            }
            {
              name: 'DataProtection__BlobKeyUri'
              value: empty(storageAccountName) ? '' : 'https://${storageAccountName}.blob.${environment().suffixes.storage}/dataprotection-keys/keyring.xml'
            }
            {
              name: 'DataProtection__KeyEncryptionMode'
              value: 'KeyVault'
            }
            {
              name: 'DataProtection__KeyVaultKeyIdentifier'
              value: dataProtectionKeyIdentifier
            }
            {
              name: 'CacheSettings__Provider'
              value: 'Auto'
            }
            {
              name: 'AllowedOrigins__0'
              value: 'https://${uiAppName}.${containerAppEnv.properties.defaultDomain}'
            }
            // Passkeys belong to the web app's host. Behind a custom domain, set both to that domain before anyone registers one.
            {
              name: 'Passkeys__ServerDomain'
              value: '${uiAppName}.${containerAppEnv.properties.defaultDomain}'
            }
            {
              name: 'Passkeys__Origins__0'
              value: 'https://${uiAppName}.${containerAppEnv.properties.defaultDomain}'
            }
            {
              name: 'Messaging__Transport'
              value: 'AzureServiceBus'
            }
            {
              name: 'Observability__Otlp__Endpoint'
              value: otlpEndpoint
            }
          ], otlpHeadersEnv, kycScannerEnv)
          resources: {
            cpu: json('0.5')
            memory: '1.0Gi'
          }
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 10
      }
    }
  }
}

// Public bootstrap image used only for the initial app creation or an explicit repair.
// Normal image and registry changes are owned by the deployment workflow.
resource uiApp 'Microsoft.App/containerApps@2023-05-01' = if (manageContainerApps) {
  name: uiAppName
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    managedEnvironmentId: containerAppEnv.id
    configuration: {
      activeRevisionsMode: 'Single'
      // Bootstrap with a public image. The deployment workflow configures the
      // selected private registry only when it replaces this revision.
      ingress: {
        external: true
        targetPort: 8080
        stickySessions: {
          affinity: 'sticky'
        }
      }
    }
    template: {
      containers: [
        {
          name: 'ui'
          image: 'mcr.microsoft.com/dotnet/samples:aspnetapp'
          env: [
            {
              name: 'BackendApi__BaseUrl'
              value: 'https://${apiAppName}.${containerAppEnv.properties.defaultDomain}/'
            }
          ]
          resources: {
            cpu: json('0.5')
            memory: '1.0Gi'
          }
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 10
      }
    }
  }
}

resource existingApiApp 'Microsoft.App/containerApps@2023-05-01' existing = if (!manageContainerApps) {
  name: apiAppName
}

resource existingUiApp 'Microsoft.App/containerApps@2023-05-01' existing = if (!manageContainerApps) {
  name: uiAppName
}

#disable-next-line BCP318
var apiPrincipalId = manageContainerApps ? apiApp.identity.principalId : existingApiApp.identity.principalId
#disable-next-line BCP318
var uiPrincipalId = manageContainerApps ? uiApp.identity.principalId : existingUiApp.identity.principalId
#disable-next-line BCP318
var apiFqdn = manageContainerApps ? apiApp.properties.configuration.ingress.fqdn : existingApiApp.properties.configuration.ingress.fqdn
#disable-next-line BCP318
var uiFqdn = manageContainerApps ? uiApp.properties.configuration.ingress.fqdn : existingUiApp.properties.configuration.ingress.fqdn



output apiFqdn string = apiFqdn
output uiFqdn string = uiFqdn
output apiPrincipalId string = apiPrincipalId
output uiPrincipalId string = uiPrincipalId

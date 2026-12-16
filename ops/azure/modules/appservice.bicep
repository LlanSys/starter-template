@description('Name of the App Service Plan')
param appServicePlanName string

@description('Name of the API Web App')
param apiAppName string

@description('Name of the UI Web App')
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

@description('Delegated subnet for the API regional VNet integration, so it can reach the private KYC scanner.')
param apiSubnetId string = ''

@description('Private address of the ClamAV scanner used for KYC uploads. Empty for isolated stamps, which never process the KYC queue.')
param kycScannerHost string = ''

@description('Port of the ClamAV scanner.')
param kycScannerPort int = 3310

@description('The Grafana Cloud OTLP endpoint.')
param otlpEndpoint string = ''

@description('The Grafana Cloud OTLP headers.')
@secure()
param otlpHeaders string = ''

// Only the platform stamp processes KYC evidence: scanner and evidence storage. Isolated stamps keep the API defaults.
var kycScannerSettings = empty(kycScannerHost) || empty(storageAccountName) ? [] : [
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

resource appServicePlan 'Microsoft.Web/serverfarms@2022-09-01' = {
  name: appServicePlanName
  location: location
  sku: {
    name: 'B1'
    tier: 'Basic'
  }
  kind: 'linux'
  properties: {
    reserved: true // Required for Linux
  }
}

resource apiApp 'Microsoft.Web/sites@2022-09-01' = {
  name: apiAppName
  location: location
  kind: 'app,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: appServicePlan.id
    // Private (RFC 1918) traffic, including the scanner, goes through the VNet; public traffic is unchanged.
    virtualNetworkSubnetId: empty(apiSubnetId) ? null : apiSubnetId
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      alwaysOn: true
      appSettings: concat([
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
          value: 'https://${uiAppName}.azurewebsites.net'
        }
        // Passkeys belong to the web app's host. Behind a custom domain, set both to that domain before anyone registers one.
        {
          name: 'Passkeys__ServerDomain'
          value: '${uiAppName}.azurewebsites.net'
        }
        {
          name: 'Passkeys__Origins__0'
          value: 'https://${uiAppName}.azurewebsites.net'
        }
        {
          name: 'Messaging__Transport'
          value: 'AzureServiceBus'
        }
        {
          name: 'Observability__Otlp__Endpoint'
          value: otlpEndpoint
        }
        {
          name: 'Observability__Otlp__Headers'
          value: otlpHeaders
        }
      ], kycScannerSettings)
    }
  }
}

resource uiApp 'Microsoft.Web/sites@2022-09-01' = {
  name: uiAppName
  location: location
  kind: 'app,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: appServicePlan.id
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      alwaysOn: true
      appSettings: [
        {
          name: 'BackendApi__BaseUrl'
          value: 'https://${apiAppName}.azurewebsites.net/'
        }
      ]
    }
  }
}

output apiDefaultHostName string = apiApp.properties.defaultHostName
output uiDefaultHostName string = uiApp.properties.defaultHostName
output apiPrincipalId string = apiApp.identity.principalId
output uiPrincipalId string = uiApp.identity.principalId

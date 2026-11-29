@description('Name of the ClamAV container group.')
param containerGroupName string

@description('Location for all resources.')
param location string = resourceGroup().location

@description('Delegated subnet that gives the scanner a private IP. The scanner has no public address.')
param subnetId string

@description('Storage account created for the persistent definitions share. It holds no customer data.')
param storageAccountName string

@description('ClamAV image. Keep it in step with ops/local/docker-compose.yml and the integration-test fixture.')
param image string = 'clamav/clamav:1.5.4'

var definitionsShareName = 'clamav-definitions'

resource storageAccount 'Microsoft.Storage/storageAccounts@2023-01-01' = {
  name: storageAccountName
  location: location
  sku: {
    name: 'Standard_LRS'
  }
  kind: 'StorageV2'
  properties: {
    allowBlobPublicAccess: false
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
  }
}

resource fileService 'Microsoft.Storage/storageAccounts/fileServices@2023-01-01' = {
  parent: storageAccount
  name: 'default'
}

// Definitions survive restarts, so a restarted scanner serves the last good set while freshclam updates it.
resource definitionsShare 'Microsoft.Storage/storageAccounts/fileServices/shares@2023-01-01' = {
  parent: fileService
  name: definitionsShareName
  properties: {
    shareQuota: 5
  }
}

resource scanner 'Microsoft.ContainerInstance/containerGroups@2023-05-01' = {
  name: containerGroupName
  location: location
  properties: {
    osType: 'Linux'
    restartPolicy: 'Always'
    subnetIds: [
      {
        id: subnetId
      }
    ]
    ipAddress: {
      type: 'Private'
      ports: [
        {
          protocol: 'TCP'
          port: 3310
        }
      ]
    }
    containers: [
      {
        name: 'clamav'
        properties: {
          image: image
          ports: [
            {
              protocol: 'TCP'
              port: 3310
            }
          ]
          // Mirrors ops/local/clamd.conf: bounded scans, encrypted and over-limit content alerts, fail-closed reloads.
          environmentVariables: [
            { name: 'TZ', value: 'UTC' }
            { name: 'CLAMAV_NO_FRESHCLAMD', value: 'false' }
            { name: 'CLAMD_CONF_StreamMaxLength', value: '11M' }
            { name: 'CLAMD_CONF_MaxFileSize', value: '11M' }
            { name: 'CLAMD_CONF_MaxScanSize', value: '50M' }
            { name: 'CLAMD_CONF_MaxThreads', value: '2' }
            { name: 'CLAMD_CONF_ConcurrentDatabaseReload', value: 'false' }
            { name: 'CLAMD_CONF_AlertEncrypted', value: 'true' }
            { name: 'CLAMD_CONF_AlertExceedsMax', value: 'true' }
          ]
          resources: {
            requests: {
              cpu: 1
              memoryInGB: 3
            }
          }
          volumeMounts: [
            {
              name: 'definitions'
              mountPath: '/var/lib/clamav'
            }
          ]
          readinessProbe: {
            exec: {
              command: [ 'clamdscan', '--ping', '1' ]
            }
            initialDelaySeconds: 60
            periodSeconds: 30
            failureThreshold: 10
          }
        }
      }
    ]
    volumes: [
      {
        name: 'definitions'
        azureFile: {
          shareName: definitionsShare.name
          storageAccountName: storageAccount.name
          storageAccountKey: storageAccount.listKeys().keys[0].value
        }
      }
    ]
  }
}

output host string = scanner.properties.ipAddress.ip
output port int = 3310

@description('Name of the virtual network that keeps the KYC scanner private.')
param virtualNetworkName string

@description('Location for all resources.')
param location string = resourceGroup().location

@description('Address space of the virtual network.')
param addressPrefix string = '10.40.0.0/16'

// Container Apps consumption-only environments need an undelegated /23 or larger.
var containerAppsSubnetName = 'container-apps'
// App Service regional VNet integration needs a subnet delegated to server farms.
var appServiceSubnetName = 'app-service'
// The ClamAV container group gets a private IP from a subnet delegated to Container Instances.
var scannerSubnetName = 'kyc-scanner'

resource virtualNetwork 'Microsoft.Network/virtualNetworks@2023-09-01' = {
  name: virtualNetworkName
  location: location
  properties: {
    addressSpace: {
      addressPrefixes: [
        addressPrefix
      ]
    }
    subnets: [
      {
        name: containerAppsSubnetName
        properties: {
          addressPrefix: cidrSubnet(addressPrefix, 23, 0)
        }
      }
      {
        name: appServiceSubnetName
        properties: {
          addressPrefix: cidrSubnet(addressPrefix, 24, 2)
          delegations: [
            {
              name: 'app-service'
              properties: {
                serviceName: 'Microsoft.Web/serverFarms'
              }
            }
          ]
        }
      }
      {
        name: scannerSubnetName
        properties: {
          addressPrefix: cidrSubnet(addressPrefix, 24, 3)
          delegations: [
            {
              name: 'container-instances'
              properties: {
                serviceName: 'Microsoft.ContainerInstance/containerGroups'
              }
            }
          ]
        }
      }
    ]
  }
}

output containerAppsSubnetId string = resourceId('Microsoft.Network/virtualNetworks/subnets', virtualNetwork.name, containerAppsSubnetName)
output appServiceSubnetId string = resourceId('Microsoft.Network/virtualNetworks/subnets', virtualNetwork.name, appServiceSubnetName)
output scannerSubnetId string = resourceId('Microsoft.Network/virtualNetworks/subnets', virtualNetwork.name, scannerSubnetName)

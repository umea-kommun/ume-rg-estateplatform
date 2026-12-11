targetScope = 'subscription'

// ------------ Imports ------------
import { assignedGroup, appRoleAssignment } from 'br/ume:umea.entra.types:v2.0'

// ------------ Parameters ------------
@allowed([
  'dev'
  'test'
  'prod'
])
@description('The current environment.')
param environment string

@description('The company prefix to use in resource names.')
param companyPrefix string

@description('The purpose of this deployment to use in resource names.')
param purpose string

@description('Entra groups allowed to sign in with the EstatePlatform AuthToken app registration.')
param authTokenAppRegistrationAssignedGroups assignedGroup[]

@description('Entra groups allowed to sign in to the Static Web App in dev.')
param staticWebAppAuthAppRegistrationAssignedGroups assignedGroup[] = []

// ------------ Variables ------------
var resourceGroupName = '${companyPrefix}-rg-${purpose}-${environment}'
var shouldRequireEntraSignIn = environment == 'dev'

// ------------ Resources ------------
// App Registration - EstatePlatform (AuthToken)
module appRegistration_authToken 'br/ume:umea.entra.authtokenclient:v2.0' = {
  name: 'appRegistration_${purpose}_authToken'
  params: {
    environment: environment
    companyPrefix: companyPrefix
    purpose: purpose

    assignedGroups: authTokenAppRegistrationAssignedGroups
  }
}

// App Registration - Static Web App sign-in
module appRegistration_staticWebAppAuth 'br/ume:umea.entra.staticwebappauth:v2.0' = if (shouldRequireEntraSignIn) {
  name: 'appRegistration_${purpose}_staticWebAppAuth'
  params: {
    environment: environment
    companyPrefix: companyPrefix
    purpose: '${purpose}-swaauth'

    resourceGroupName: resourceGroupName
    staticWebAppName: '${companyPrefix}-stapp-${purpose}-${environment}'
    identityName: '${companyPrefix}-id-${purpose}-${environment}'
    assignedGroups: staticWebAppAuthAppRegistrationAssignedGroups
  }
}

// ------------ Outputs ------------
output authTokenAppRegistrationClientId string = appRegistration_authToken.outputs.clientId
output staticWebAppAuthAppRegistrationClientId string = shouldRequireEntraSignIn
  ? appRegistration_staticWebAppAuth!.outputs.clientId
  : ''
output appRoleAssignments appRoleAssignment[] = flatten([
  appRegistration_authToken.outputs.appRoleAssignments
  shouldRequireEntraSignIn ? appRegistration_staticWebAppAuth!.outputs.appRoleAssignments : []
])

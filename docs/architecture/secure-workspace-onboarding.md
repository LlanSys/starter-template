# Secure workspace onboarding

Customer workspaces start pending KYC. A platform operator with `control_plane.manage` and `control_plane.approve_kyc` records the approval and its evidence reference. A pooled workspace can activate after approval. Isolated workspaces wait for the provisioning callback. A failed provisioning retry and reactivation require existing KYC approval. The reserved platform and Demo workspaces follow their own initialization paths.

For an upgraded active customer, record the actual review in the tenant listing before issuing a first-administrator invitation. The additive migrations preserve existing credentials, roles, and tenant states. Existing approvals are represented as awaiting review until evidence is recorded. An operator can reissue a legacy invitation from Workspace setup. The ordinary IAM invitation cannot set the password of the initial administrator associated with an older workspace.

The create-tenant form can record an optional initial administrator. Control Plane saves that invitation intent with the workspace in one transaction. After KYC and provisioning, the delivery worker prepares the tenant-owned role and essential entitlements before sending the welcome link. Operators can also enter the initial administrator in Workspace setup. The durable worker leases delivery in Control Plane, issues a random credential, and stores only its hash. An unsuccessful delivery retries with backoff. Resend invalidates old credentials. Revoke prevents acceptance and unfinished setup. Operators can issue a fresh link for the same invited administrator. Viewing the welcome page only displays information. An explicit acceptance creates a restricted IAM identity or verifies the invited existing account using its established credential. Finishing setup requires a verified application authenticator challenge after enrollment. A signed proof for that session survives refresh. The role is granted through StarterTemplate IAM after the invitation and workspace are checked again.

## External sign-in

A move to one multi-tenant Microsoft app and one Google client, with each workspace bound to its own Microsoft directories and Google Workspace domains, is proposed in [multi-tenant external sign-in](multi-tenant-external-sign-in.md). Until it is implemented, the setup below applies.

Set the API `ExternalSignIn:PublicApiOrigin` to the central API origin visible to the browser and configure each approved Blazor origin in `ExternalSignIn:ClientOrigins`. Configure the Blazor `BackendApi:PublicBaseUrl` to the same public API origin. Keep `BackendApi:BaseUrl` as the server-to-server address. Configure only the providers you intend to expose.

- Microsoft uses `EntraId:Enabled`, `TenantId`, `ClientId`, and `ClientSecret`. Register a single-tenant Entra application with a Web redirect URI at `/signin-oidc` on the public API. Use the Directory (tenant) ID, Application (client) ID, and client secret value.
- Google uses `GoogleSso:Enabled`, `ClientId`, and `ClientSecret`. Create a Web application OAuth client with a redirect URI at `/signin-google` on the public API. Leave Authorized JavaScript origins empty for the server-side flow. StarterTemplate requests only `openid`, `profile`, and `email`, which Google exempts from the Testing audience's test-user list requirement. [Google audience settings](https://support.google.com/cloud/answer/15549945)

With the Visual Studio HTTPS profiles, the API origin is `https://localhost:7229` and the Blazor origin is `https://localhost:7149`. Register `https://localhost:7229/signin-google` for Google and `https://localhost:7229/signin-oidc` for Microsoft.
- Keep provider credentials in user-secrets for local runs and in your environment's secret store for deployments. The callback registrations, enabled provider credentials, and approved origins must match the actual environment.

The app binds validated issuer and subject together and binds the sign-in to the selected workspace. It never links by email. Local accounts can connect a provider from Account security using current-password confirmation and a short-lived one-use ticket. Older Microsoft mappings may contain only the subject. Reconnect those accounts or perform an issuer-verified migration. External sign-in challenges the app authenticator for enrolled accounts. A Google invitation additionally requires a verified email matching the invited address.

Apply the StarterTemplate IAM and Control Plane onboarding migrations and the Shared outbox compatibility migration for your database provider. The Shared migration adds the indexes expected by MassTransit 8 and retains queued state and legacy bus metadata. Use fresh and upgrade databases. Live Microsoft and Google consent require registered provider applications and their actual callbacks.

Private evidence uploads, client submission links, reviewer feedback and provider configuration are described in [KYC documents](../development/kyc-documents.md).

Business journey and automation priorities: [tenant onboarding journey](tenant-onboarding-journey.md). Proposed structured forms and flags: [paperless KYC](kyc-paperless-and-automation.md).

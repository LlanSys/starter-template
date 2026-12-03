# Multi-tenant Microsoft and Google sign-in

Status: **proposed**. Nothing here is implemented yet. When it is, update `AGENTS.md` (IAM and Security), [secure-workspace-onboarding.md](secure-workspace-onboarding.md) and the [environment checklist](../development/environment-configuration-checklist.md).

## Decision

Each deployment uses **one multi-tenant Microsoft Entra app registration** and **one Google OAuth client**. A person from any Microsoft organization or Google Workspace can authenticate with Microsoft or Google. The application then decides whether they may enter a workspace. Each workspace is bound to the Microsoft directories (`tid`) and Google Workspace domains (`hd`) its people come from. A sign-in whose token is from anywhere else is refused, even though Microsoft or Google authenticated it.

Not in scope: an app registration per customer, SAML, SCIM provisioning, personal Microsoft accounts, and creating accounts on first sign-in (just-in-time provisioning). Invitation, seat limits and account admission stay exactly as they are.

## How it works today

- `EntraId:TenantId` fixes the authority to `https://login.microsoftonline.com/{TenantId}` ([EntraIdSettings.cs](../../src/Backend/Infrastructure/ST.Infrastructure/Configuration/EntraIdSettings.cs)). Without `/v2.0` that is Microsoft's **v1** endpoint, so tokens carry the issuer `https://sts.windows.net/{tid}/`. Only people in that one directory can sign in.
- Google uses one client (`GoogleSso`) and accepts any Google account.
- `ConfigureExternalProvider` ([DependencyInjection.cs](../../src/Backend/Infrastructure/ST.Infrastructure/Extensions/DependencyInjection.cs)) records the validated issuer as `st_validated_issuer`. It also requires `sub`.
- [ExternalSignInController](../../src/Backend/Api/ST.Api/Features/IAM/Users/Controllers/ExternalSignInController.cs) resolves the workspace before the challenge and protects it in the OIDC state (`st_tenant`). On the callback it builds the login key `SHA256(issuer + "\n" + sub)`.
- An external identity reaches an account in only two ways. Neither links by email:
  - **Connect:** a signed-in user confirms their password in Account security ([ExternalIdentityConnection](../../src/Backend/Infrastructure/ST.Infrastructure/Features/IAM/Users/Contracts/Implementations/Services/ExternalIdentityConnection.cs)).
  - **Invitation:** a first-administrator invitation is accepted with its secret token, and the provider's email must equal the invited email (`AdministratorInvitationService.AcceptExternalAsync`).
- Sign-in afterwards uses only `FindByLoginAsync` ([ProcessSsoLogin](../../src/Backend/Infrastructure/ST.Infrastructure/Features/IAM/AspNetCoreIdentity/CommandHandlers/ProcessSsoLogin.cs)).
- For the invitation email, Google requires `email_verified=true`. **Microsoft's `email` claim is used unchecked.** Entra doesn't verify that claim, because any directory's administrator can set a user's email to any address.
- `EntraId:AutoLinkByVerifiedEmail` is bound but never read.

## Rules

1. **The workspace is resolved first, then the directory is checked.** Never look up the workspace from `tid` or `hd`. The callback already knows the workspace from the protected state. The token's directory must be one of that workspace's active bindings for that provider. One workspace may have several bindings, and one directory may be bound to several workspaces.
2. **Microsoft issuer is validated per directory, not disabled.** The token's `tid` must be a GUID and its `iss` must equal exactly `https://login.microsoftonline.com/{tid}/v2.0`. This only affects the external OIDC handlers; the API's own bearer tokens keep their single configured issuer.
3. **Google is bound by `hd`, never by email domain.** A Google token without `hd` (consumer Gmail) is refused for any workspace with a Google binding. `email_verified` must be `true` wherever an email is used.
4. **Bindings come from a validated sign-in, never from typed text.** A workspace administrator binds a directory by completing a Microsoft or Google sign-in. The `tid` or `hd` is taken from that validated token. Directory IDs aren't secret, so an administrator must never be able to paste one in.
5. **No binding, no sign-in.** If a workspace has no active binding for a provider, that provider's sign-in and Connect are unavailable for it. The one exception is invitation acceptance (rule 6).
6. **A Microsoft email is trusted only when Microsoft says the domain is verified.** For invitation acceptance, a Microsoft email counts as proven only when the ID token has `xms_edov=true` (email domain owner verified, an optional claim configured on the app registration). Google needs `email_verified=true`. If the workspace has bindings, the token's directory must also match one. A workspace's first administrator accepts before any binding exists, so the verified-email check is what protects that step.
7. **Account links don't change meaning.** Links stay keyed by validated issuer and subject. The v2 issuer contains `tid`, so one key can never match across directories.

## Data model

A new IAM-owned, tenant-scoped entity, `WorkspaceSignInBinding`, in `Features/IAM/ExternalSignIn`:

| Field | Notes |
| --- | --- |
| `Id` | `Guid.CreateVersion7()` |
| `TenantId` | Owning workspace; normal tenant query filter |
| `Provider` | `EntraId` or `Google` |
| `DirectoryKey` | Lower-case `tid` GUID string, or lower-case `hd` domain |
| `DirectoryLabel` | Display text taken from the binding token. Microsoft: the binding user's UPN domain. Google: the `hd` value |
| `BoundByUserId`, `BoundAt` | Stable actor id and captured UTC instant |
| `IsDeleted`, `DeletedAt`, `DeletedBy` | Soft delete for removal (audit actor conventions) |
| Concurrency token | Provider-specific, as for other IAM entities |

- **Index:** a unique filtered index on (`TenantId`, `Provider`, `DirectoryKey`) where not deleted. Explicit EF configuration.
- **Migrations:** one per provider (`IamSqlServerDBContext`, `IamPostgreSqlDBContext`), with explicit output directories.
- **Permissions:** two new keys, `sign_in.view` and `sign_in.manage`, added to the permission catalogue and to the `iam-administrator` template, through ControlPlane migrations for both providers. They are ordinary tenant permissions, not reserved platform permissions.

## Flows

**Bind a directory or domain** (Admin Center → Sign-in):

1. The admin holds `sign_in.manage` and is in a current session verified with MFA (the existing `PlatformAccess.HasMfa` check). The session must not be a support or Demo proxy; those can't bind.
2. They choose "Connect Microsoft directory" or "Connect Google domain". As with Connect, the API issues a one-use ticket (`SsoCodeStore`) and starts the provider challenge with `st_binding` state.
3. On the callback, the validated token supplies `tid` or `hd`. Google also requires `email_verified=true`. The binding is created if it isn't active already, and the change is audited (`SecurityLogDefinitions.LogSecurityEvent`, event `SignInBindingAdded`).
4. For Microsoft, the page also shows the **admin consent link** for the customer's directory administrator. It's needed when the customer's organization blocks user consent. The consent response is not used as proof of the directory: its `tenant` parameter isn't signed.

**Remove a binding:** this requires `sign_in.manage` and a confirmation dialog (Delete styling). It soft-deletes the binding and is audited (`SignInBindingRemoved`). Existing account links remain, but they can't sign in until a matching binding exists again.

**Sign-in and Connect:** the callback checks rule 1 before `ProcessSsoLogin` or `ConnectAsync` runs. A refusal shows the existing generic "identity" error, with no detail about which directories are bound.

**Invitation acceptance:** rule 6. If the workspace has no binding yet, the accepting administrator is offered "Connect this Microsoft directory / Google domain" right after setup. It's an explicit step and never automatic.

**Provider list:** `GET /iam/auth/sso/providers` takes the workspace and returns only providers with an active binding there. This reveals that a workspace uses Microsoft or Google, which the sign-in page shows anyway, but never which directory.

## Configuration

- `EntraId:TenantId` is no longer the authority. The handler uses `https://login.microsoftonline.com/organizations/v2.0`. `TenantId` is removed, and the settings validation then requires only `ClientId` and `ClientSecret`.
- `EntraId:AutoLinkByVerifiedEmail` is removed from settings and every `appsettings*.json`.
- **Entra app registration:**
  - Supported account types: *Accounts in any organizational directory (multitenant)*.
  - ID token optional claim: `xms_edov`.
  - A web redirect URI per public API origin, including each deployment stamp.
  - Publisher verification, which needs a Microsoft partner (MPN) ID. Without it, many organizations can't consent to the app.
- **Google:** the OAuth consent screen user type is *External*, with scopes `openid email profile`. These are non-sensitive scopes, so expect brand verification only.
- **Isolated deployment stamps** may share the app registration (register each stamp's redirect URI) or use their own.

## Existing Microsoft links (v1 to v2)

Moving from the v1 to the v2 endpoint changes the issuer from `https://sts.windows.net/{tid}/` to `https://login.microsoftonline.com/{tid}/v2.0`. Every existing Microsoft login key therefore stops matching.

Plan: on a Microsoft callback where the v2 key finds no account, compute the legacy key from `https://sts.windows.net/{tid}/` and the same `sub`. If that finds an account in the resolved workspace, and the directory is bound there, replace the legacy login with the v2 one in one transaction and audit it (`ExternalLoginUpgraded`).

Whether `sub` is identical between v1 and v2 tokens for the same app and user must be confirmed with a real directory before this ships. If it differs, affected users reconnect once from Account security with their password. See the open questions below.

## Code changes

- **`ConfigureExternalProvider`:**
  - Microsoft authority `organizations/v2.0`.
  - Issuer validator for rule 2.
  - Add claim `st_directory` (`tid` or `hd`) in `OnTokenValidated`.
  - Google: reject `hd`-less tokens when a binding is required. This is checked in the callback, not the handler, because the workspace is only known there.
- **`ExternalSignInController`:**
  - Binding check (rules 1 and 5).
  - Invitation email rule (rule 6).
  - `st_binding` flow.
  - Workspace-aware provider list.
- **New IAM feature `ExternalSignIn`:**
  - Entity, EF configuration and Unit of Work repository.
  - Commands `AddSignInBinding` and `RemoveSignInBinding`, each with a validator. They implement `ICacheInvalidatorRequest` if the bindings or the provider list are served through a cached query; otherwise they implement `INoCacheInvalidation`. The architecture test requires one or the other.
  - Query `GetSignInBindings`.
  - Controller endpoints guarded by `[Authorize]` plus `RequirePermission`.
- **Blazor:** Admin Center → Sign-in page in the IAM feature, with a typed client. It follows the Access Catalog composition, `TableRowActions` and the Delete-styled Remove confirmation. It shows "not configured on this deployment" when the platform has no Microsoft or Google client.

## Tests

Unit tests:
- The issuer validator accepts only `login.microsoftonline.com/{tid}/v2.0` with a GUID `tid` that matches the token.
- The binding check: bound, unbound, other directory, and several bindings.
- The rule 6 email matrix (`xms_edov` and `email_verified` present, absent or false).
- Binding commands refuse support and Demo sessions and missing permissions.

Integration tests (both providers):
- The migrations, unique filtered index, soft delete and tenant isolation of bindings.
- Sign-in refused for an unbound directory and allowed for a bound one, using synthetic validated principals at the callback layer.
- Legacy key upgrade.
- The provider list only shows bound providers.

Manual test before enabling in production:
- Two real Entra directories and one Google Workspace.
- Admin consent from a second directory.
- `xms_edov` presence.
- The v1/v2 `sub` comparison.

## Delivery

1. **Invitation email proof.** Apply rule 6 now, on the current single-tenant setup, and remove `AutoLinkByVerifiedEmail`. Small and independent.
2. **Bindings, off by default.** The entity, migrations, permissions, admin API and UI, and the bind flow. Enforcement sits behind `ExternalSignIn:RequireDirectoryBinding` (default `false`), so workspaces can bind before anything is refused.
3. **Switch to multi-tenant.** The `organizations/v2.0` authority, the issuer validator, the legacy key upgrade, then `RequireDirectoryBinding=true` and removal of `EntraId:TenantId`. Update `AGENTS.md` and the docs listed at the top.
4. **Port to products** (LlanEd, LlanSacco, LlanPharm) with their usual port PRs. Each product needs its own app registration and Google client.

## Open questions

1. Are there real Microsoft account links in any environment that must survive the v1 to v2 change? If not, the legacy key upgrade can be dropped and affected users simply reconnect.
2. Should binding a Microsoft directory require the binding user to hold a directory administrator role (`wids` claim)? Proposed answer: no. Membership of the directory, plus the workspace permission and MFA, is enough. Customer IT controls consent separately.
3. Should a workspace ever allow just-in-time accounts for people from a bound directory? Proposed answer: not now. Accounts still come from invitation and admission.
4. Does the platform workspace bind the vendor's own directory through the same flow? Proposed answer: yes. Platform staff use password and MFA first, then bind.

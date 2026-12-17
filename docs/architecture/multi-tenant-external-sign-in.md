# Multi-tenant Microsoft and Google sign-in

Status: **accepted**; delivery steps 1–4 are implemented (multi-tenant Microsoft sign-in, directory bindings, enforcement on by default, just-in-time accounts per binding). Step 5 (product ports) is not yet. When behaviour changes, update `AGENTS.md` (IAM and Security), [secure-workspace-onboarding.md](secure-workspace-onboarding.md) and the [environment checklist](../development/environment-configuration-checklist.md).

## Decision

Each deployment uses **one multi-tenant Microsoft Entra app registration** and **one Google OAuth client**. Anyone with a work account in any Microsoft organization or Google Workspace can authenticate with Microsoft or Google. The application then decides whether they may enter a workspace.

Each workspace is bound to the Microsoft directories (`tid`) and Google Workspace domains (`hd`) its people come from. A directory or domain can belong to only one workspace. A sign-in whose token comes from anywhere else is refused, even though Microsoft or Google authenticated it.

In short: **bind the directory through the identity provider, authorize the workspace in this application, and control account creation by workspace policy.**

Not in scope: an app registration per customer, SAML, SCIM provisioning, and personal Microsoft accounts. Just-in-time accounts are off by default and turned on per binding (see that section); invitation, seat limits and account admission are unchanged.

## How it worked before this change

- `EntraId:TenantId` fixes the authority to `https://login.microsoftonline.com/{TenantId}` ([EntraIdSettings.cs](../../src/Backend/Infrastructure/ST.Infrastructure/Configuration/EntraIdSettings.cs)). Without `/v2.0` that is Microsoft's **v1** endpoint, so tokens carry the issuer `https://sts.windows.net/{tid}/`. Only people in that one directory can sign in.
- Google uses one client (`GoogleSso`) and accepts any Google account.
- `ConfigureExternalProvider` ([DependencyInjection.cs](../../src/Backend/Infrastructure/ST.Infrastructure/Extensions/DependencyInjection.cs)) records the validated issuer as `st_validated_issuer` and requires `sub`.
- [ExternalSignInController](../../src/Backend/Api/ST.Api/Features/IAM/Users/Controllers/ExternalSignInController.cs) resolves the workspace before the challenge and protects it in the OIDC state (`st_tenant`). On the callback it builds the login key `SHA256(issuer + "\n" + sub)`.
- An external identity reaches an account in only two ways. Neither links by email:
  - **Connect:** a signed-in user confirms their password in Account security ([ExternalIdentityConnection](../../src/Backend/Infrastructure/ST.Infrastructure/Features/IAM/Users/Contracts/Implementations/Services/ExternalIdentityConnection.cs)).
  - **Invitation:** a first-administrator invitation is accepted with its secret token, and the provider's email must equal the invited email (`AdministratorInvitationService.AcceptExternalAsync`).
- Sign-in afterwards uses only `FindByLoginAsync` ([ProcessSsoLogin](../../src/Backend/Infrastructure/ST.Infrastructure/Features/IAM/AspNetCoreIdentity/CommandHandlers/ProcessSsoLogin.cs)).
- For the invitation email, Google requires `email_verified=true`. Microsoft's `email` claim used to be accepted unchecked, although any directory's administrator can set a user's email to any address. Since delivery step 1, it counts only with `xms_edov=true` ([ExternalEmailProof](../../src/Backend/Api/ST.Api/Features/IAM/Users/Controllers/ExternalEmailProof.cs)).
- The unused `EntraId:AutoLinkByVerifiedEmail` setting was removed in step 1.

## Rules

1. **The workspace is resolved first, then the directory is checked.** Never route a sign-in by `tid` or `hd`. The callback already knows the workspace from the protected state, and the token's directory must be one of that workspace's active bindings for that provider.
2. **One directory or domain, one workspace.** An active binding for a given provider and directory is unique across the whole database. A workspace may have several directories.
3. **The Microsoft issuer is validated per directory, not switched off.** The token's `tid` must be a GUID, and its `iss` must equal exactly `https://login.microsoftonline.com/{tid}/v2.0`. This affects only the external OIDC handlers. The API's own bearer tokens keep their single configured issuer.
4. **Google is bound by `hd`, never by email domain.** A Google token without `hd` (consumer Gmail) is refused for any workspace with a Google binding. `email_verified` must be `true` wherever an email is used.
5. **A binding needs two gates, and only signed tokens count.**
   - **Gate 1 (this application):** a workspace administrator asks for the binding.
   - **Gate 2 (the identity provider):** for Microsoft, admin consent is requested first, and a sign-in from that directory then produces a **signed** token. For Google, a verified user of that Google Workspace signs in.
   - **What the gates actually prove** (confirmed against Microsoft's documentation, 2026-12-03): the admin-consent reply is entirely unsigned, including `admin_consent=True`. Someone who starts the flow from their own workspace can skip the real consent page and craft that reply. The effective proof is therefore the **signed sign-in from the directory**. Whether an ordinary member of a customer's directory can complete it depends on that customer's Entra *user consent* setting: if users may consent to apps themselves, a non-admin member could bind their organization's directory. Rule 2 (one directory, one workspace) and platform-staff release limit the damage, as for Google.
   - The directory comes only from the signed token. It is never typed in. It is never taken from the admin-consent redirect, whose `tenant` and `admin_consent` values are unsigned URL parameters that anyone can forge.
6. **Directory roles are not checked.** Don't read Entra `wids` (directory role IDs). Admin consent is still requested, because many organizations need it before anyone can sign in, but it isn't treated as proof (rule 5). Who may change workspace settings is decided by this application's own permissions.
7. **No binding, no sign-in.** If a workspace has no active binding for a provider, that provider's sign-in and Connect are unavailable for it. The only exceptions are invitation acceptance (rule 8) and the binding flow itself.
8. **A Microsoft email is trusted only when Microsoft says the domain is verified.** For invitation acceptance, and for any email used to create an account, a Microsoft email counts as proven only when the ID token has `xms_edov=true`. That is the optional "email domain owner verified" claim, configured on the app registration. Google needs `email_verified=true`. If the workspace has bindings, the token's directory must also match one. A workspace's first administrator accepts before any binding exists, so the verified-email check is what protects that step.
9. **External identities are keyed by stable provider identifiers, never by email.**
   - Microsoft: `SHA256("entra\n" + tid + "\n" + oid)`. `oid` is the user's stable ID within the directory; SCIM would also use it.
   - Google: `SHA256(issuer + "\n" + sub)`, as today.
   - `tid`, `oid` and `sub` must be present and well-formed, or the sign-in is refused.

## Data model

All new data is IAM-owned and tenant-scoped, in `Features/IAM/ExternalSignIn`. Every entity has explicit EF configuration. Migrations come in pairs (`IamSqlServerDBContext`, `IamPostgreSqlDBContext`), with explicit output directories.

**`WorkspaceSignInBinding`**, one per bound directory or domain:

| Field | Notes |
| --- | --- |
| `Id` | `Guid.CreateVersion7()` |
| `TenantId` | Owning workspace; normal tenant query filter |
| `Provider` | `EntraId` or `Google` |
| `DirectoryKey` | Lower-case `tid` GUID string, or lower-case `hd` domain |
| `DirectoryLabel` | Display text from the binding token. Microsoft: the signing-in user's UPN domain. Google: the `hd` value |
| `AccountCreation` | `InviteOnly` (default) or `AutoJoin`. The column exists from day one; `AutoJoin` ships later |
| `AutoJoinRoleId` | Role given to auto-joined accounts. Null unless `AutoJoin` |
| `BoundByUserId`, `BoundAt` | Stable actor id and captured UTC instant |
| `IsDeleted`, `DeletedAt`, `DeletedBy` | Soft delete for removal and release |
| Concurrency token | Provider-specific, as for other IAM entities |

A unique filtered index on (`Provider`, `DirectoryKey`) where not deleted enforces rule 2. The application doesn't read other workspaces to check it. It catches the unique violation and answers "This directory is already connected to another workspace. Contact support.", without saying which workspace. Isolated deployment stamps have their own database, so uniqueness holds per database (an isolated stamp has one workspace anyway).

**`SignInBindingRequest`** (Gate 1), one per binding attempt:

| Field | Notes |
| --- | --- |
| `Id`, `TenantId`, `Provider` | As above |
| `TicketHash` | SHA-256 of a random ticket. The ticket itself is shown once and never stored |
| `RequestedByUserId`, `RequestedAt` | The workspace administrator who asked |
| `ExpiresAt` | 7 days, so the link can be forwarded to the customer's IT administrator |
| `ConsumedAt`, `RevokedAt`, `RevokedBy` | One use; revocable from the Sign-in page |

This follows the existing rules for client submission links: hashed at rest, expiring, revocable, and kept out of logs.

**Permissions:**
- Tenant permissions `sign_in.view` and `sign_in.manage`, added to the permission catalogue and the `iam-administrator` template through ControlPlane migrations on both providers.
- Reserved platform permission `control_plane.release_sign_in_binding`, used to settle disputes (see Flows). Like the other reserved platform permissions, it needs explicit platform-staff identity and MFA.

## Flows

**Bind a Microsoft directory** (Admin Center → Sign-in):

1. A workspace administrator holds `sign_in.manage` and is in a current session verified with MFA (the existing `PlatformAccess.HasMfa` check). The session must not be a support or Demo proxy. They choose "Connect Microsoft directory". The API creates a `SignInBindingRequest` and shows its link once, with a **Copy link** button: `{PublicApiOrigin}/api/v1/iam/auth/sso/bind?workspace={workspaceId}&ticket={ticket}`.
2. The administrator opens the link if they are also their company's Entra administrator. Otherwise they send it to their IT administrator, who doesn't need an account in this application.
3. The link page checks the ticket and redirects to Microsoft's admin consent for this app (`/organizations/v2.0/adminconsent`). The ticket travels in data-protected `state`, never in plain form.
4. On the consent callback, if `admin_consent=True`, the API keeps the reported `tenant` only as an expectation. Then it starts a normal OIDC sign-in with `st_binding` state.
5. On the sign-in callback, the **signed** token's `tid` must equal the expected tenant. Only then is the binding created, the request consumed, and the event audited (`SignInBindingAdded`). If the directory is already bound elsewhere, the request ends with the rule 2 message.
6. The person is sent to `{app origin}/iam/sign-in-binding?result=connected|taken|consent|directory|invalid|failed` on the workspace's own app address (or the first `ExternalSignIn:ClientOrigins` entry). The address never contains directory details. Without any client origin, a plain text message is shown instead.

**Bind a Google domain:** steps 1–2 as above. Then the link starts a Google sign-in directly, because Google has no admin-consent step for basic sign-in. The signed token must have `hd` and `email_verified=true`.

That means any verified user of a Google Workspace domain can claim it. That's weaker than Microsoft, and it's why platform staff can release a binding.

**Remove a binding:** requires `sign_in.manage` and a confirmation dialog (Delete styling). It soft-deletes the binding and is audited (`SignInBindingRemoved`). Existing account links remain, but they can't sign in until a matching binding exists again.

**Release a binding (platform staff):** for disputes, such as a domain claimed by the wrong workspace. It requires `control_plane.release_sign_in_binding`, MFA, a written reason, an explicit tenant predicate on the write, and an audit record (`SignInBindingReleased`) with the vendor actor. The owning workspace's administrators see that the binding was released.

**Sign-in and Connect:** the callback checks rules 1, 3, 4 and 7 before account resolution. Authentication (is this token from a directory bound to this workspace?) and account resolution (which account is this?) are separate steps. A refusal shows the existing generic "identity" error, with no detail about which directories are bound.

**Invitation acceptance:** rule 8. If the workspace has no binding yet, the accepting administrator is offered "Connect your Microsoft directory / Google domain" after setup. That is an explicit step, never automatic.

**Provider list:** `GET /iam/auth/sso/providers` takes the workspace and returns only providers with an active binding there. This reveals that a workspace uses Microsoft or Google, which the sign-in page shows anyway, but never which directory.

**Ordinary account invitations with Microsoft or Google.** Accounts that an administrator creates and invites (`InviteAdminUserCommand`) can also be accepted with a provider. The accept page offers **Continue With Microsoft/Google** next to choosing a password. The form posts to `POST /iam/auth/sso/accept-account` (tenant, user id, invitation token, provider, return URL). The link is checked first (`InspectAccountInvitationQuery`) and travels only inside the data-protected OIDC state. On the callback, `AcceptAccountInvitationWithProviderCommand` repeats the password path's checks (active human account, unconfirmed email, same workspace, not the workspace's first administrator, valid token, not locked out), requires the provider-proven email (rule 8) to equal the invited email, and refuses a provider identity already connected to an account. It then connects the identity, confirms the email, renews the security stamp (which uses up the link), revokes earlier sessions and issues a one-time sign-in code. Without a binding for that provider the invitation exception of rule 7 applies; with one, the directory must match. A failure returns to `/iam/sso-callback?error=invitation`. Customers who want tighter control can also turn on Entra's *User assignment required* for this app, so only people they assign can sign in at all.

## Just-in-time accounts

The default is `InviteOnly`: a person must already have an account in the workspace, through an invitation or Connect. An administrator with `sign_in.manage` and an MFA session turns on `AutoJoin` per binding under Admin Center → Sign-In Directories (*New People*), choosing the role (`PUT /iam/sign-in/bindings/{id}/account-creation`; eligible roles from `GET /iam/sign-in/bindings/auto-join-roles`). The change is audited (`SignInAccountCreationChanged`).

When a binding's `AccountCreation` is `AutoJoin`, a person from that directory or domain who has no account yet gets one on first sign-in:

- **Through the normal admission path.** The account is created through `TenantUserStore` admission, with the per-workspace lock, `MaxUsers` human-seat accounting and the Human account kind, in one transaction with its role, provider link and profile. Nothing creates users directly. If the workspace is out of seats, the sign-in is refused with a clear message.
- **Only with a proven email.** Rule 8 applies: `xms_edov=true` for Microsoft, `email_verified=true` for Google. The email becomes the user name.
- **Never by matching an email.** If an account with that email already exists (including a deleted one), nothing is linked: the person signs in their usual way and connects the provider from account security.
- **With a low-privilege role.** The account gets `AutoJoinRoleId`. The role can't be System Administrator, Tenant Administrator or the `iam-administrator` template, and can't carry an administrative permission: anything under `users.`, `roles.`, `sign_in.`, `tenant-settings.` or `control_plane.`, or ending in `.admin` (`AutoJoinRoleRules`). When it's chosen, it's also checked with the existing delegation rules (`users.manage_roles`, and the administrator must hold every permission in it). At sign-in the role is checked again; one that was deleted or gained an administrative permission stops creating accounts.
- **Linked and audited.** The new account is linked by rule 9's key, and the event is audited (`AccountAutoJoined`; refusals as `AccountAutoJoinRefused`).
- **Names** come from `given_name` and `family_name` (Google), otherwise from `name` (Microsoft, unless its optional name claims are configured), otherwise the email's local part. People can correct them afterwards.

The callback sends back only fixed error words (`ExternalSignInErrors`): `seats`, `email` and `account` explain an auto-join refusal; everything else is `identity`.

Customers who want tighter control can also turn on Entra's *User assignment required* for this app, so only people they assign can sign in at all.

## Configuration

- `EntraId:TenantId` is no longer the authority. The handler uses `https://login.microsoftonline.com/organizations/v2.0`. `TenantId` is removed, and the settings validation then requires only `ClientId` and `ClientSecret`.
- **Entra app registration:**
  - Supported account types: *Accounts in any organizational directory (multitenant)*.
  - ID token optional claim: `xms_edov`.
  - Web redirect URIs for the sign-in callback and the admin-consent callback (`{PublicApiOrigin}/api/v1/iam/auth/sso/bind/consent`), per public API origin, including each deployment stamp.
  - Publisher verification, which needs a Microsoft partner (MPN) ID. Without it, many organizations can't consent to the app.
- **Google:** the OAuth consent screen user type is *External*, with scopes `openid email profile`. These are non-sensitive scopes, so expect brand verification only.
- **Isolated deployment stamps** may share the app registration (register each stamp's redirect URIs) or use their own.

## Existing Microsoft links

Moving to the v2 endpoint changes the issuer, and rule 9 changes the Microsoft key. Every existing Microsoft login key therefore stops matching.

Decided (2026-12-03): there are no Microsoft account links in any environment that need to keep working, so no migration code is written. After the switch, anyone with an old Microsoft link reconnects once from Account security with their password. Old links stay in `AspNetUserLogins` but can never match again. Deleting them is optional cleanup, not part of this work. A clone that has gained real Microsoft links before adopting this change must plan its own upgrade.

## Code changes

- **`ConfigureExternalProvider`:**
  - Microsoft authority `organizations/v2.0`.
  - Issuer validator for rule 3.
  - Add claims `st_directory` (`tid` or `hd`) and `st_external_key` (rule 9) in `OnTokenValidated`.
- **`ExternalSignInController`:**
  - Directory check (rules 1, 4 and 7), kept separate from account resolution.
  - Invitation email rule (rule 8).
  - Binding endpoints: the ticket link, the admin-consent callback and the `st_binding` sign-in.
  - Workspace-aware provider list.
- **New IAM feature `ExternalSignIn`:**
  - Entities, EF configuration and a Unit of Work repository.
  - Commands, each with a validator: `RequestSignInBinding`, `CompleteSignInBinding`, `RevokeSignInBindingRequest`, `RemoveSignInBinding` and, for platform staff, `ReleaseSignInBinding`. They implement `ICacheInvalidatorRequest` if the bindings or the provider list are served through a cached query; otherwise `INoCacheInvalidation`. The architecture test requires one or the other.
  - Query `GetSignInBindings`.
  - Controller endpoints guarded by `[Authorize]` plus `RequirePermission`, except the anonymous ticket link, which is rate limited.
- **Blazor:**
  - An Admin Center → Sign-in page in the IAM feature, with a typed client. It lists bindings and pending requests, and has Connect actions with **Copy link**, plus Remove and Revoke with Delete-styled confirmations. It follows the Access Catalog composition and `TableRowActions`. It shows "not configured on this deployment" when the platform has no Microsoft or Google client.
  - A platform-staff Release action on the Control Panel workspace view.

## Tests

Unit tests:
- The issuer validator accepts only `login.microsoftonline.com/{tid}/v2.0` with a GUID `tid` that matches the token.
- The directory check: bound, unbound, another directory, several bindings, and a Google token without `hd`.
- The rule 8 email matrix: `xms_edov` and `email_verified` present, absent or false.
- Rule 9 keys: built from `tid` + `oid` and from `issuer` + `sub`; malformed or missing values are refused.
- Binding: an unsigned `tenant` alone never creates a binding; a signed `tid` that differs from the consented tenant is refused; tickets are one-use, expiring and revocable.
- Binding commands refuse support and Demo sessions and missing permissions. Release requires the reserved permission and MFA.

Integration tests (both database providers):
- The migrations, the cross-workspace unique filtered index and its message, soft delete, and tenant isolation.
- Sign-in refused for an unbound directory and allowed for a bound one, using synthetic validated principals at the callback layer.
- The provider list only shows bound providers.
- Ticket lifecycle: create, consume once, expire and revoke.

Manual test before enabling in production:
- Two real Entra directories and one Google Workspace.
- Admin consent from a second directory, both by a non-admin (refused by Microsoft) and through a forwarded link.
- `xms_edov` and `oid` present in real tokens.
- A Google user from a secondary domain of a Workspace.

## Delivery

1. **Invitation email proof.** Apply rule 8 now, on the current single-tenant setup, and remove `AutoLinkByVerifiedEmail`. Small and independent. **Done.**
2. **Bindings, off by default.** The entities, migrations, permissions, admin API and UI, the two-gate binding flow and platform release. Enforcement sits behind `ExternalSignIn:RequireDirectoryBinding` (default `false`), so workspaces can bind before anything is refused. Delivered in two parts: **2a** (backend, **done**) and **2b** (**done**: the Admin Center → Sign-In Directories page at `/admin/sign-in`, the `/iam/sign-in-binding` result page, and a Control Panel → Tenants → *Sign-in directories* dialog for platform release). Until step 3, Microsoft sign-in is still locked to the deployment's own directory, so only that directory can be bound.
3. **Switch to multi-tenant.** The `organizations/v2.0` authority, the issuer validator, the rule 9 keys, then `RequireDirectoryBinding=true` and removal of `EntraId:TenantId`. **Done.** `ExternalSignIn:RequireDirectoryBinding` now defaults to `true`; an environment can set it to `false` only while its workspaces bind their directories (locally: `APP_REQUIRE_SIGN_IN_DIRECTORY_BINDING`). Update `AGENTS.md` and the docs listed at the top.
4. **Just-in-time accounts.** Enable `AutoJoin` on bindings through the admission path described above. **Done.**
5. **Port to products** (LlanEd, LlanSacco, LlanPharm) with their usual port PRs. Each product needs its own app registration and Google client.

## Decisions

| Date | Question | Decision |
| --- | --- | --- |
| 2026-12-03 | Must existing Microsoft account links survive the switch? | No; none exist. No upgrade code; affected users reconnect once. |
| 2026-12-03 | Must the binding user hold a directory administrator role (`wids`)? | Don't check `wids`. Request admin consent, but bind only from a signed token after it (rule 5); this application's permissions control who may change workspace settings (rule 6). Corrected 2026-12-03: the consent reply is unsigned, so a member of a directory that allows user consent can bind it too; rule 2 and platform release limit that. |
| 2026-12-03 | Can one directory serve several workspaces? | No. One active binding per directory or domain (rule 2), with platform-staff release for disputes. |
| 2026-12-03 | Just-in-time accounts? | Designed now, delivered after invite-only. Per binding, off by default, through the normal admission path with a low-privilege role. |
| 2026-12-05 | Which roles count as low-privilege for auto-join? | No protected or administrator-template role, and no permission under `users.`, `roles.`, `sign_in.`, `tenant-settings.`, `control_plane.` or ending in `.admin`. Rechecked at every auto-join. |
| 2026-12-03 | How are external identities keyed? | Microsoft by `tid` + `oid`, Google by issuer + `sub` (rule 9). Never by email. |
| 2026-12-03 | Does the platform workspace bind the vendor's directory the same way? | Yes. Platform staff sign in with password and MFA, then bind through the same flow. The migration grants `sign_in.view` and `sign_in.manage` only to provisioning-owned Tenant Administrator roles. Platform-workspace administrators (for example System Administrator) receive them through the existing audited permission grant when needed (decided 2026-12-03). Development seeding grants them automatically. |

To confirm during implementation: the exact parameters Microsoft's v2 admin-consent endpoint needs for a sign-in-only app (its `scope` value), and that `oid` is present in v2 ID tokens with the `profile` scope.

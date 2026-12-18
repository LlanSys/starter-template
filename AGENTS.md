# StarterTemplate Agent Instructions

> Current work: [domain-neutral refactor plan](docs/architecture/domain-neutral-refactor-plan.md). Clone setup and verification limits: [starter-setup.md](docs/development/starter-setup.md). StarterTemplate is self-contained; no separate repository or extraction revision is required.

Work only in this repository and its configured remote. Downstream setup and ongoing implementation do not depend on another repository or an extraction SHA.

This file is the canonical source of truth and working contract for AI coding tools in this repository. If another tool-specific file conflicts with this one, this file wins and the other file should be updated.

## Start Every Coding Or Debugging Task

1. Read this `AGENTS.md` first.
2. Read `PLAN.md` and `PLAN_EXECUTION_STRATEGY.md` before phase or architecture work.
3. Read the closest relevant docs before changing code:
   - `docs/architecture/feature-folder-convention.md`
   - `docs/architecture/persistence-standards.md`
   - `docs/architecture/saas-multitenancy-strategy.md`
   - `docs/architecture/ui-to-backend-flow.md`
   - `docs/development/environment-configuration-checklist.md`
   - `docs/development/local-platform.md`
   - `docs/development/azure-storage-configuration.md`
   - `docs/development/non-azure-deployment.md`
   - `docs/development/configuration-code-conventions.md`
   - `docs/development/file-storage-and-scanning.md`
4. Inspect the existing code before proposing or writing changes.
5. If a convention changes, update this file and the relevant docs in the same PR.

## Project Identity

- Repo: `LlanSys/starter-template`
- Product: StarterTemplate
- Root namespace prefix: `ST`
- Rename a clone with `scripts/rename-template.ps1 -NewName <Name> -NamespacePrefix <XX> -ProductNumber <N> -DatabaseProvider <SqlServer|PostgreSql|Both> -ResetGitHistory` before anything else, including its first run, commit or deployment. The script keeps only the chosen database provider and replaces the template's git history with a fresh repository. See docs/development/renaming-the-template.md.
- After protected data has been issued, `DataProtection:ApplicationName` is immutable without an explicit migration or security reset.
- Target framework: `.NET 10`
- Architecture: modular monolith with Clean Architecture boundaries and bounded-context feature folders.
- Retained platform contexts: `IAM`, `Shared`, and `ControlPlane`. Application business contexts belong in downstream clones.

## Architecture Rules

- Domain and SharedKernel have no solution project dependencies. Persistence references Domain only and implements repository and Unit of Work contracts defined there.
- Application references Domain, SharedKernel, and the server-side SharedKernel.Validation project (which references SharedKernel only; shared enums such as `OtpPurpose` live in SharedKernel). Infrastructure references Application and Persistence for provider, Identity, and configuration integration. API composes Application, Infrastructure, and Persistence.
- Blazor references SharedKernel and reaches backend features through typed HTTP clients. Keep UI contracts in the owning Blazor feature.
- Keep feature-owned code inside `Features/{Context}/{Feature}` in every layer where that code exists. Keep host registration, middleware, app shell and session restoration, logging, generic caching and repositories, JSON helpers, and other application-wide infrastructure outside feature folders.
- A feature workflow uses the context's own persistence. Cross-context calls use an operation, identifier, projection, or event from the owning context. Keep the existing named data access exceptions and the architecture tests in sync with the [feature folder convention](docs/architecture/feature-folder-convention.md).
- IAM is independent of downstream product contexts. Product contexts use IAM through stable platform contracts and identifiers.
- Architecture guardrails run in CI (`backend-architecture.yml`): reflection tests, Roslyn source rules (`DEP001`, `VAL001`, `ERR001`, `TRK001` in `tests/ST.Tests.Architecture/Guardrails`), and the context registry `docs/architecture/bounded-contexts.json`. A product clone registers each new context there (`kind: product`, its `dbContext`), names it in this file, and reaches other contexts only through contracts they own. `docs/architecture/architecture-debt.json` lists known violations with a reason and an owner; it starts empty, never grows (`scripts/check-architecture-debt.ps1`), and entries are removed in the PR that fixes them. Never add an entry to hide a new violation. Name dependencies in boundary rules as whole namespaces without a trailing dot. See [architecture-guardrails.md](docs/architecture/architecture-guardrails.md).

## Source Formatting

- Follow the BT-derived [readability conventions](docs/development/code-readability.md): four spaces, Allman braces, one statement per line, block-bodied procedural methods, logical blank lines and a soft 120-column target.
- Use adjacent partial classes for substantial Razor logic. Apply/check focused scopes with `scripts/Format-Code.ps1 -Include`. The build-only `ST.SourceFormatting` tool protects C# syntax and Razor literals; exclude migrations and generated files. Keep runtime packages free of formatter runtime dependencies.

## Backend Conventions

- Use MediatR request/handler flows already established in the repo.
- Use namespace using directives and short type names in handwritten C# and Razor. Use descriptive aliases for real collisions. Preserve generated migrations and string-based contracts.
- Inject `TimeProvider` for runtime clock reads and timers. Register `TimeProvider.System` at composition roots and replace it in tests. Capture one instant per decision and pass values into domain operations. Preserve timestamp fields, wire contracts, and deterministic seeds.
- Commands/queries and handlers should remain feature-owned.
- Each public top-level type must live in its own file named after that type. This applies to classes, records, structs, interfaces, and enums; do not bundle multiple public DTOs, validators, settings POCOs, entities, or helper types in one file.
- Use `AppResponse<T>` for expected business outcomes.
- Problem responses carry a machine-readable `code` (`ErrorCodes`), use `application/problem+json`, and never echo an exception message in `detail`; 5xx failures are logged with the trace id. The Blazor `BackendApiClient` maps 409 to `ErrorType.Conflict` and 422 to `ErrorType.BusinessRule`, keeping the problem's `code`. Calls that create or move something (payments, accounts, invitations, tenants) pass `allowTransportRetries: false` so a dropped connection cannot post twice. Problem `type` URIs and other wire identifiers name no product (`urn:problem:<code>`, never `urn:<initials>:`), because the rename script does not rewrite them; `ProductNeutralLiteralTests` enforces this. Pass the request `CancellationToken` to `ExecuteInTransactionWithRetryAsync` when the work can be abandoned (sign-in, token rotation, reads), so a cancelled request stops retrying. Security work that must finish once started (sign-out and reuse or expiry revocation) passes `CancellationToken.None`, so a client disconnect cannot leave a user's tokens valid; `SecurityRevocationCancellationTests` covers it.
- Throw exceptions only for unexpected or exceptional failures.
- API responses must go through the established response/problem-details pattern.
- Do not leak exception type names, stack traces, provider errors, connection strings, or internal IDs into user-facing messages.
- All user-facing errors from the UI must be sanitized through the shared messaging pattern.
- Provider-specific integration DTOs belong beside the provider adapter. Shared contracts should stay provider-neutral and should not expose Stripe, M-Pesa, Azure, or other provider wire payloads.
- When a capability supports multiple runtime providers per operation, use a router/factory over isolated provider adapters. Do not make one provider adapter understand another provider's DTOs, credentials, or callbacks.
- Application-layer command/query handlers must use bounded-context Unit of Work interfaces (`ISharedUnitOfWork`, `IIamUnitOfWork`, etc.) for persistence orchestration, not raw `IRepository<T>`. Always call `CompleteAsync` with a `CancellationToken` after write operations. `ExecuteInTransactionWithRetryAsync` takes a `CancellationToken`; pass it.
- Pass `CancellationToken` to all async I/O calls (`ReadAsStringAsync`, `CompleteAsync`, `SaveChangesAsync`, etc.) where the parameter is available.
- Strings: never compare by changing case. No `ToLower()`/`ToUpper()`, and no `ToLowerInvariant()`/`ToUpperInvariant()` just to compare. Pass `StringComparison.Ordinal`/`OrdinalIgnoreCase` to every `Equals`, `Contains`, `StartsWith`, `EndsWith`, `IndexOf` and `Replace`. Give dictionaries, sets and LINQ `Distinct`/`GroupBy`/`Contains` an explicit `StringComparer`. Sort for determinism with `StringComparer.Ordinal`. Use culture-aware comparison only for text a person reads. A C# `switch` on an already-normalized value is fine.
- Machine keys have one stored form, trimmed lowercase invariant: module, permission, feature-flag, catalogue and role-template keys, tenant identifiers, slugs, host names and route segments. Validators keep them ASCII (`[A-Za-z0-9._-]`), so lowercasing loses nothing; that is why lowercase, not the CA1308 uppercase advice, applies. Normalize in one helper or in the entity setter (`ModuleKeys.Normalize` for module keys), never at call sites.
- ASP.NET Identity's uppercase `Normalized*` columns are owned by Identity: go through `UserManager`/`RoleManager`/`ILookupNormalizer` and never hand-roll that normalization.
- Database queries never call `ToLower()`/`ToUpper()` in a predicate (it defeats indexes). SQL Server's default collation ignores case and PostgreSQL's does not, so store the normalized form and compare normalized values, so every provider gives the same answer. Changing a stored form needs a migration for both providers that also merges rows that now collide.
- Format and parse persisted, logged and wire values with `CultureInfo.InvariantCulture`. Only text shown to a person uses the current culture. Show names, not keys.
- Always use `Guid.CreateVersion7()` instead of `Guid.NewGuid()` to ensure time-ordered identifiers.

## Persistence Rules

- Every declared `DbSet<T>` entity must have explicit EF configuration.
- Custom persistence context-related types use the project `DB` acronym, for example `IamDBContext`, `DBContextHelper`, and `ITenantFilteredDBContext`; keep Microsoft framework API names unchanged.
- Respect tenant isolation, soft delete, and audit actor conventions.
- Tenant-scoped writes must match the owning context. Never accept a tenant ID as write authority from a DTO. Include the persisted tenant key in detached write concurrency checks. Bulk operations must use an explicit tenant predicate in addition to the normal query filter.
- `CreatedBy`, `UpdatedBy`, `ActivatedBy`, `DeactivatedBy`, and `DeletedBy` must store stable actor identifiers, not display names or labels such as `DevelopmentSeed`.
- Take database locks with `TransactionLock.AcquireAsync` (`ST.Persistence.Common`, resource text `{ProductIdentity.Prefix}:{Context}:{Thing}`), never with raw `pg_advisory_xact_lock` or `sp_getapplock`; it times out after 10 seconds. A handler that can lose a write race recognises it with `IWriteConflicts.IsConflict` and returns `AppResponses.Conflict<T>` (HTTP 409, code `CONFLICT`); an uncaught `DbUpdateConcurrencyException` also answers 409. See docs/development/platform-behaviour.md.
- Background work (Quartz jobs, message consumers, outbox delivery, per-workspace workers) runs through `BackgroundExecutionContext`, in the workspace and as the actor that queued it, never as the host default. An integration event that belongs to a workspace implements `ITenantIntegrationEvent`. A per-workspace worker gets its workspaces from `IModuleTenantDirectory` and opens one `CreateTenantScope` each; it never lists tenants itself. `BaseUnitOfWork` dispatches domain events inside the transaction on purpose (the outbox row for `AppUserCreatedIntegrationEvent` depends on it); see docs/development/unit-of-work-domain-events.md before changing it.
- Domain event handlers run inside the transaction, so a handler may only change data in the same unit of work or stage outbox messages (`IIntegrationEventPublisher`). Anything irreversible (email, an external call, a queue publish outside the outbox) goes through the outbox or a job, so a request that rolls back leaves no trace. `EmailOtpRequestedEventHandler` stages `EmailOtpRequestedIntegrationEvent` when `HasActiveTransaction` is true and `EmailOtpRequestedConsumer` sends it after the commit.
- Prefer generic repository methods unless a concrete repository method is persistence-specific. Search over text people typed uses `IRepository<T>.WhereAnyContains` (case-insensitive on every provider, wildcards literal), never a plain `Contains`.
- Compose queries before materialization. Do not call `ToListAsync` before filters, tenant scope, paging, projection, or security scope are applied.
- Use `Any` for existence checks, not `Count > 0`.
- Use `CountAsync` only when the count is returned, logged, or used for a decision.
- Avoid N+1 query patterns. Batch identifiers and map results in memory.
- Cursor pagination must fetch `pageSize + 1` before trimming.
- **Database providers.** When adding EF Core migrations, generate one migration per provider present in the repository, using that provider's derived DbContext and an explicit output directory. Do not rely on default output directories. For the IAM bounded context:
<!-- <db:SqlServer> -->
  - `dotnet ef migrations add <Name> -c IamSqlServerDBContext -o Features/IAM/Migrations/SqlServer`
<!-- </db:SqlServer> -->
<!-- <db:PostgreSql> -->
  - `dotnet ef migrations add <Name> -c IamPostgreSqlDBContext -o Features/IAM/Migrations/PostgreSql`
<!-- </db:PostgreSql> -->
- **Provider markers.** Provider-specific code in shared files sits inside whole-line `<db:SqlServer>` / `<db:PostgreSql>` comment markers, written as independent per-provider blocks (no `if/else` across providers). Provider-only files follow the naming globs in `scripts/database-providers.json`; update that manifest when adding one. The template's marker guardrail test and `template-fork-check.yml` enforce this. See docs/architecture/database-provider-selection.md.
- **Database Context Factories:** When creating `IDesignTimeDbContextFactory<T>` implementations, always specify a provider-specific fallback connection string using `DesignTimeConfigurationFactory.GetConnectionString(..., fallbackConnectionName: "DefaultPostgreSqlConnection")` (or `"DefaultSqlConnection"`) to prevent parsing crashes from incompatible connection string parameters.
- **Idempotent Migrations:** EF Core index creations are globally intercepted by custom SQL generators (`IdempotentSqlServerMigrationsSqlGenerator` and `IdempotentNpgsqlMigrationsSqlGenerator`) to inject `IF NOT EXISTS` logic. Do not write manual raw SQL for idempotency on index creationâ€”the generator handles this automatically.

- The six InitialStarter migrations target fresh databases only. Never apply them as upgrades to an existing application database. Shared baselines include the provider-specific Quartz tables.
<!-- <db:PostgreSql> -->
- **Local migrations.** `scripts/refresh-local-stack.ps1` and `scripts/update-local-database.ps1` migrate every context that `ST.DatabaseTools` discovers in the persistence assembly. Name a new context `{Context}{Provider}DBContext` under `Features/{Context}/DataContext`, with history table `__EFMigrationsHistory_{Context}` and connection `{Context}Connection`. Product contexts run by name after ControlPlane, IAM and Shared; keep their migrations independent of each other. Never add a hand-kept context list to the tool. `LocalMigrationCoverageTests` fails when a context is missed. Deployment still names each module by hand in `deploy-azure.yml`, `non-azure-deploy.yml` and `scripts/provision-isolated-stamp.ps1`; `DeploymentMigrationCoverageTests` fails with the module, file and place when one is missing.
- PostgreSQL uses application-stamped byte concurrency tokens.
<!-- </db:PostgreSql> -->
<!-- <db:SqlServer> -->
- SQL Server uses native rowversion.
<!-- </db:SqlServer> -->
- Anonymous sign-in and recovery endpoints must not tell a caller whether an account exists. Passkey sign-in options take no user name and list no passkeys (registration requires a discoverable passkey); the sign-in step looks up the passkey before the typed name and gives one message for every refusal. Password reset proves the token before it compares passwords, and a successful reset ends a lockout. Password sign-in gives one message for an unknown name, a wrong password and a locked account, spends one password hash on each, and names an inactive or unconfirmed account only after the right password. Forgot-password only queues the typed email; `PasswordRecoveryWorker` looks up the account and sends the mail, so do no account work in that request. Code endpoints give one refusal until the sign-in challenge is proved.
- Passkey challenges and external sign-in authorization codes are temporary tenant-scoped records, deliberately hard-deleted on consumption or expiry. Credential ceremonies require user verification and persisted ownership/uniqueness checks. Passkeys record their relying-party domain (`Passkeys:ServerDomain` at registration); users remove only their own, by audited soft delete.
- The passkey domain and origins come only from the `Passkeys` section. Never hard-code them. Every deployment file that configures the API sets both (`PasskeyDeploymentTests`), because the API refuses to start without them. Changing `Passkeys:ServerDomain` stops passkeys registered for the old domain from working.

## Validation, Logging, And Caching

- Add FluentValidation validators for write requests that can accept user input.
- Use source-generated `LoggerMessage` methods; do not add free-form logging in new code paths.
- Every `catch` block must log or deliberately translate the error into an expected result.
- Keep personal data and secrets out of logs. EF Core logs SQL parameter values only when `Persistence:EnableSensitiveDataLogging` is true in Development (default false; never in Staging or Production). `LoggingMiddleware` masks credentials and personal identifiers (email, user name, phone, national/identification numbers, date of birth) at any depth of a JSON request body; add new sensitive field names to its list.
- Keep uploaded files in the shared private `IObjectStorage` (one feature marker interface per store, created through `ObjectStorageFactory`) and scan them with the shared `IFileScanner` (`FileScanning` section). Only `Clean` clears a file; `Unavailable` is retried, never cleared. Do not add product-specific storage or ClamAV clients. See docs/development/file-storage-and-scanning.md.
- Check uploaded file bytes, not only the declared content type. Profile pictures must match the JPEG, PNG or WebP signature (`ProfilePictureSignature`).
- Use `ICachableRequest` for cacheable queries, `IUncachedQuery` (with a mandatory `CacheBypassReason`) for reads that must always be fresh or are security-sensitive (never hand-write `BypassCache`; an architecture test rejects it), and `ICacheInvalidatorRequest` for commands that invalidate cache. Every command implements `ICacheInvalidatorRequest` or `INoCacheInvalidation` (it changes no data behind a cached query, or only data whose cached readers rely on a short expiry); an architecture test enforces this. Switch a command to `ICacheInvalidatorRequest` as soon as it changes data a cached query reads.
- Keep cache keys tenant-aware where data is tenant-scoped. Cache factories must preserve request execution context and finish within the owning request scope, including cancellation cleanup. Commands publish a new generation per declared key in their tenant; generations are read from the shared cache across replicas. A group key without a user retires all of the group's entries; a user-scoped group key retires only that user's. Failed results are never cached. See docs/development/tenant-cache-isolation.md.

## IAM And Security

- IAM is a core platform capability, not an application-specific feature.
- Identity uniqueness is tenant-scoped, including deleted-account reservations. Use Identity through TenantUserStore for account admission/restoration; preserve transaction-owned per-tenant locks, MaxUsers human-seat accounting and explicit trusted proxy kinds. See docs/development/account-admission-and-kyc-safety.md.
- KYC originals remain quarantined until a real safety scan clears their exact checksum. Preserve durable scan leases/retries, definition freshness, clean-only download/acceptance and erasure-ledger gates. Rescanning never grants a manual clean override.
- Customer workspaces require KYC approval with a stable reviewer, a captured UTC instant, and an evidence reference before activation, provisioning retries, or first-administrator onboarding. Use `control_plane.approve_kyc` for approval. Preserve existing accounts during upgrades and obtain real review evidence for existing customer workspaces.
- KYC retention processing is enabled. Use versioned platform policies, explicit relationship-end events, indefinite legal holds with review dates, recoverable expiry, storage deletion receipts and a separate private erasure ledger. Never serve an erased object after restoring an older database; preserve that ledger independently.
- KYC evidence uses a private container and permission-protected API downloads. Client submission links are workspace-scoped, hashed at rest, expiring and revocable; they create no IAM identity. Preserve append-only review history and keep upload bodies and submission tokens out of logs.
- KYC uploads use the server-owned `KycDocuments:DocumentTypes` catalogue and an explicit named Other option. Preserve stable type keys, per-document upload controls on both collection channels, legacy classifications, private storage and classification-scoped deduplication.
- Persist first-administrator invitation intent separately from accounts. Use durable delivery leases, expiring hashed tokens, explicit acceptance and current-session authenticator proof before granting administrator access. Existing accounts authenticate using their established credentials. Ordinary IAM account invitation and recovery stay separate.
- Microsoft sign-in uses one multi-tenant Entra app (`organizations/v2.0`) with each token's issuer validated against its own `tid` (`MicrosoftIssuer`); Microsoft identities are keyed by `tid` + `oid`, Google by validated issuer + subject (`ExternalIdentityKey`), always bound to the resolved workspace. Accounts are never linked or found by email. A provider email can accept an invitation only when proven: Microsoft `xms_edov=true`, Google `email_verified=true` (`ExternalEmailProof`). Validate callback origins and protect workspace and intent in OIDC state. Consume hashed codes once in IAM and keep bearer/refresh tokens out of distributed cache. An ordinary account invitation can be accepted with a provider (`POST /iam/auth/sso/accept-account`, `AcceptAccountInvitationWithProviderCommand`): it needs the valid invitation link and a provider-proven email equal to the invited one, and it uses up the link. Pickers in any module read people through the staff directory (`GET /iam/directory/users`, `POST /iam/directory/users/resolve`, permission `staff-directory.search`): active human accounts of the caller's workspace only, projected to id, display name, email and an invited flag. Modules never query IAM tables for pickers. See docs/development/staff-directory.md.
- Workspaces bind Microsoft directories (`tid`) and Google Workspace domains (`hd`) only from a signed provider token after a single-use, hashed, expiring binding link; never from typed text or the unsigned admin-consent reply. One active binding per directory across all workspaces; platform staff release disputes with a recorded reason. `ExternalSignIn:RequireDirectoryBinding` enforces bindings at sign-in. A binding can create accounts on first sign-in (`AutoJoin`, off by default) only through `TenantUserStore` admission, for a provider-proven email, never by matching an existing email, and with a low-privilege role that passes `AutoJoinRoleRules` and delegation. See docs/architecture/multi-tenant-external-sign-in.md.
- Who counts as an active person has one definition, `ActiveHumanAccount` (human, active, not deleted, not locked out, not a support-grant or demo-workspace account; plus confirmed email, two-factor and finished administrator setup for eligibility). Task assignees, the staff directory and approvers use it; never copy its conditions into another query (`AdministratorInvitationId == null` outside it is a smell). Screens that show a recorded actor id use `IAccountDisplayNames` ("Unknown user" for unknown or other-workspace ids, "Platform support" for support staff, never raw ids or staff names). See docs/development/identity-helpers.md.
- Maker-checker: a command that is the second step of a two-step flow (approve, release, post, close, grant access) and could otherwise be done alone by one person calls `IApprovalIndependence.CheckAsync(actor.ActorId, [earlier actors], ct)` and returns its refusal (`APPROVAL_NOT_INDEPENDENT` or `APPROVER_NOT_ELIGIBLE`). Record every earlier actor on the item; add a test for each refused case. Pending-approval queues belong to products. See docs/development/maker-checker.md.
- Keep MassTransit on the approved shared 8.x pin defined in `Directory.Packages.props` with exact central package ranges.
- Account responses and token claims are domain-neutral. Use AppUserMapping for backend account DTOs and LoginResponseMapping for UI login fallbacks; preserve tenant, session, permission and MFA state.
- Administrative endpoints require permission-based authorization in addition to `[Authorize]`.
- Modules in `DeployedModuleManifest` can be enabled for any workspace. Enabling one grants its available permissions to the setup-owned Tenant Administrator role, through `IWorkspaceAdministratorAccess`; a worker on the owning stamp retries. See docs/architecture/module-rollout.md.
- A role template may list `OptionalPermissionKeys` from any module except `control_plane.*`. Applying it grants the available ones and records the rest in `AppRole.PendingOptionalPermissionKeys`; `IWorkspaceAdministratorAccess` grants each pending key once when its module is enabled. Never top up a role from the template's current list: that would restore permissions an administrator removed. Only a template's optional permissions may be unavailable on an assignable role (`EffectiveModuleAccess.IsDormantOptional`).
- Resolve API authority from the live account, role memberships, direct grants, active permission definitions and module entitlements. Display role names never grant permissions. Tenant delegation is bounded by the actor's active grants, and protected administrator roles are maintained by trusted setup.
- Admin MFA enforcement is intentional; non-admin MFA can be policy-driven.
- `AppUser.RequirePasswordChange` is enforced: tokens carry `pwd_change_required` (`IamClaimTypes`), `LiveAuthorityMiddleware` re-reads it from the live account, and `PasswordChangeEnforcementMiddleware` answers 403 `PASSWORD_CHANGE_REQUIRED` for everything except password change, logout, token refresh and `me`. A successful change clears the flag (`AppUser.CompletePasswordChange`). The UI sends such a user to `/iam/security`. Authenticator setup never trusts the device unless the person ticks "Trust this device". Reset and invitation links are checked up front (`password/reset/validate`, `invitation/validate`; `TwoFactorPolicy`, never `PasswordResetPolicy`). See docs/development/account-security-defaults.md.
- Session lifecycle must expire cleanly, warn before timeout, and avoid stale UI state.
- Account access changes target the IAM account in the resolved tenant. Admin deactivation must atomically rotate the security stamp and revoke sessions/refresh tokens. Activation preserves credentials and email verification; invitation delivery is separate.
- Bearer access requires the signed tenant and session claims. First-factor challenges are accepted by the credential ceremony only: `SignInChallengeFactory` tokens carry their own audience (`<Audience>/sign-in-challenge`) and are read only through `IJwtService.GetPrincipalFromTempToken`. Authenticator and emailed `Login` codes complete a sign-in only with a valid challenge for the same user. The public `email-otp/send` endpoint sends only `Login` codes, and only with the challenge; password-reset codes come from forgot-password (`FromServerFlow`). Forwarded headers are accepted from configured trusted proxies. On tenant-specific hosts, the hostname, any explicit selector and signed tenant must agree.
- Bind production data-plane hosts with Tenant:DeploymentStampId. An isolated stamp has one workspace, enforced through the persisted exclusive reservation. Its runtime has a separate signing key, issuer and audience. Setup and invitation delivery run on the owning stamp. Persist an expiring workspace setup lease, fence stale owners, and finish role initialization before delivering the invitation.
- Provisioning completion must match the persisted attempt, KYC and verified database schema/ownership. Machine callbacks use the dedicated GitHub OIDC policy with exact immutable repository identity, subject, ref, workflow and audience. Keep the operator permission endpoint separate. See docs/architecture/tenant-onboarding-workflow.md.
- Blazor tokens use protected browser storage with a circuit-scoped in-memory fallback; do not mirror bearer or refresh tokens into Redis.
- Profile images are private assets. Use API-mediated access, not direct public blob URLs.
- Local secrets belong in `dotnet user-secrets`; production secrets belong in Azure Key Vault/App Service configuration.
- Never commit secrets, connection strings, app passwords, tokens, private keys, or local temp files.

## Frontend Conventions

- Permission pickers load the whole active catalogue with `PermissionCatalogueLoader`, which follows the search cursor; never read only its first page.
- Menu administration selects registered pages and searchable role/permission collections. Keep generated keys and descriptions out of the form. Select Module from available, implemented modules before selecting a registered Page; a catalog-owned page fixes its module. Preserve existing hidden values on edits. Menu visibility narrows navigation; it never grants route/API access.

- Menu icons use the shared MenuIconPicker for searchable installed MudBlazor Material styles, with result and selection previews. Access Catalog lists the full allowlist plus persisted custom labels; library-only definitions are not database records. Persist icon keys, never user-supplied SVG. Regenerate the shared backend allowlist with scripts/update-material-icon-keys.ps1 when upgrading MudBlazor.

- Authentication pages share AuthLayout and the compact centred auth-card composition, with AuthBrand inside the card. Publish sign-in controls only after workspace/provider initialization; preserve protected prerendering restrictions and avoid same-origin initialization reloads. Keep instructions task-specific; do not expose implementation explanations in product copy.
- Account actions live in the top-right header, with the user name and no role label. Sidebar navigation uses inset spacing and plain branding.

- The supported frontend is ST.UI.Blazor, a Blazor Web App with global Interactive Server rendering with prerendering disabled so protected browser tokens can be restored after the circuit starts. Clicks before the router is ready are held by wwwroot/js/appStartup.js until Routes sets data-app-ready. Keep that script ahead of blazor.web.js (docs/development/ui-conventions.md, Startup click gate).
- UI contracts belong in Features/{Context}/{Feature}/Contracts/Interfaces inside ST.UI.Blazor. Shared API DTOs remain in ST.SharedKernel.
- MAUI and a separate Razor Class Library are not part of this template.

- Blazor UI talks to the backend API boundary for app flows.
- Use MudBlazor components where practical and keep UI compact, responsive, and consistent.
- Dashboard action items require relevant operation authority as well as destination access. Distinguish personal actions, shared team queues and informational readiness; include the reason and next step without implying personal assignment.
- Operational tasks use persisted assignment/history with source occurrence keys and optimistic concurrency. Recheck an assignee's current workspace/account/MFA/effective permissions on every assignment; assignment never grants access. Claiming cannot steal another owner's task. Resolve through the underlying workflow. See docs/architecture/operational-task-assignment.md.
- Use `wwwroot/css` for app CSS.
- Avoid JavaScript unless Blazor cannot access the browser capability directly.
- Tables should support compact layout, horizontal overflow, pagination/search/filter patterns, and consistent actions. Wrap every list table in `st-table-scroll`: only its rows scroll, under a fixed header and above a fixed pager.
- Administration listings follow the Access Catalog composition: one white card, a shared header with a neutral title and right-aligned Add action, optional Title Case tabs, filters below tabs and record counts in the pager. Embedded tab pages omit repeated titles and creation actions; their host owns the action. Keep tables white with subtle neutral header shading, and take action/status colors from MudProviderHost. See docs/development/ui-conventions.md.
- `CustomAuthenticationStateProvider` republishes every `IAuthSession.AuthenticationChanged`, so protected pages see sign-in and sign-out without a reload. Background session checks drop the user only when the API rejects the session, never because it was unreachable or failed (`SessionFailures`). `SessionIdentityTests` guards both.
- Buttons by role: add/create actions that open a form or dialog (Add Role, New ..., Onboard ...) and a page's main action are solid, `Variant.Filled` `Color.Primary`, with an icon; links to another view are `Variant.Outlined`; actions that commit data (Save, Create/Update in a dialog, Submit, Approve, Copy Link) are `Variant.Filled` `Color.Success`; Cancel and Close are always the shared `CancelButton` (outlined with a cross); other secondary actions are `Variant.Text`; destructive actions use `Color.Error`. The session timeout warning and other shared chrome take colours from the theme palette (`--mud-palette-*`), never hard-coded hues, so each product keeps its own colours.
- Keep View, Edit, Delete and More in fixed TableRowActions slots; unavailable actions remain disabled and empty More menus stay grey. Delete actions/confirmations use Error. Form submissions use green Success Save buttons with the Save icon; entry actions use Add. Button labels use Title Case. Dialog headers use neutral shading and status chips use subdued semantic tints with readable text.
- The account menu dismisses on navigation, click-away and Escape. Header context reflects the current account/workspace page, preserving support/Demo notices. Provider connection buttons have brand icons, spacing and responsive wrapping.
- New route guards must use native Blazor authorization: `@attribute [Authorize]`, `@layout` with a policy-protected layout, or `<AuthorizeView>`. Do not add new ad-hoc `HasPermission()` checks for route-level gating; leave existing `HasPermission()` calls for inline UI visibility unchanged.
- Control Plane pages must use `ControlPlaneLayout` and a native `[Authorize]` policy for their specific `PlatformPermissions` operation. The shared shell uses `ControlPlane.Access`; retired `control_plane.manage` grants no authority. AuthorizeRouteView enforces the page policy before page initialization. Layout attributes alone are not route authorization.

## Azure And Configuration

- Every settings POCO must have a matching JSON/config section.
- Parse configurable modes, providers, transports, and strategies once into typed values, then use `switch` branches with fail-fast unsupported-value errors.
- Keep technical configuration enums in the owning layer; reserve Domain enums for business language and invariants.
- Prefer Azure managed identity in deployed Azure environments.
- GitHub Actions authenticates to Azure through OIDC workload identity federation; do not add publish profiles or long-lived Azure client secrets to deployment workflows.
- Use connection strings only for local development or controlled non-managed-identity scenarios.
- Key Vault secret names use double hyphen mapping, for example `Section--Setting`.
- Environment variables use double underscore mapping, for example `Section__Setting`.
- Production email delivery must use approved provider API adapters. Personal mailbox SMTP is not a production path; Mailpit SMTP is local-only capture infrastructure.
- Keep Azure setup notes in `docs/development/azure-storage-configuration.md` and the checklist in `docs/development/environment-configuration-checklist.md`.
- Run application hosts from Visual Studio and local infrastructure through `ops/local/docker-compose.yml`; do not replace or remove Azure production provider configuration when adding local providers.

## Workflow Rules

- Preserve user changes. Do not revert unrelated work.
- Restore from the public-only repository nuget.config; no GitHub NuGet feed or token is required. GHCR container publishing is separate. Keep versions in Directory.Packages.props and project PackageReference items unversioned; per-project VersionOverride is disabled. Keep the SDK, target frameworks, ASP.NET/EF and approved Microsoft package families on stable 10.x. Run scripts/check-package-policy.ps1 for dependency changes and preserve the CI audit failures. Dependabot proposes reviewed patch/minor groups; MassTransit, Quartz and RazorStyle updates remain deliberate. See docs/development/package-management.md.
- Never edit a test just to turn a failing run green: no loosened assertions, changed expected values, skips, deletions or retries. A failing test is evidence. Find out why it fails, then fix the code or the environment it runs in. Change a test only when the behaviour it checks is wrong or has deliberately changed, and say so in the PR.
- Prefer small, focused commits with clear messages.
- When adding or modifying constructor dependencies for core abstractions (like `DbContext`), ensure the dependency injection configurations in the integration tests are also updated to provide those services.
- Before opening or updating a PR, run:
  - `dotnet build src\Backend\Api\ST.Api\ST.Api.csproj --no-restore -p:UseSharedCompilation=false`
  - `dotnet test tests\ST.Tests.Architecture\ST.Tests.Architecture.csproj --no-restore -p:UseSharedCompilation=false`
- Azure migrations/deployments run only when the GitHub repository variable AZURE_DEPLOYMENT_ENABLED is exactly true; false or missing pauses them for both main pushes and manual dispatch. Builds/tests and GHCR publishing remain available; ACR publishing is also paused. Avoid an environment variable of the same name overriding this repository switch.
- deploy-azure.yml triggers on main merges and manual dispatch; select app-service, aca-acr, or aca-ghcr in its manual dispatch input. Pushes use AZURE_DEPLOYMENT_TARGET.
- PRs should explain what changed, why, impact, and checks.
- If a review comment is valid and small, update the same PR branch.
- If a review comment changes scope materially, discuss before expanding the PR.

## Tool-Specific Entry Files

The following files exist only to point other AI tools back to this canonical file:

- `.github/copilot-instructions.md`
- `CLAUDE.md`
- `GEMINI.md`
- `.cursor/rules/starter-template.mdc`
- `.windsurfrules`

Keep these files short and aligned with this file. Do not let them become independent rulebooks.

## Local application isolation

- Each application host must have its own UserSecretsId; clones must regenerate identities and use distinct host ports and Compose project/volume names. The rename script and `scripts/allocate-local-ports.ps1` allocate a clone's ports automatically and record them in the per-user registry; local setup re-checks them. Identical rename reruns retain the generated identities. Infrastructure host ports live in the `*_HOST_PORT` values in the ignored local environment file. The setup scripts derive the SQL database name from the API prefix unless `LOCAL_DATABASE_NAME` is set.
- Each application's local web app runs on its own `<product>.localhost` host (`APP_WEB_HOST`, lowercase product name, for example `startertemplate.localhost` or `llaned.localhost`), so passkeys and cookies stay separate between local applications. The rename script sets the default; the API stays on plain `localhost` for SSO callbacks. Workspace aliases go under that host (`company.<product>.localhost`). See docs/development/local-platform.md.
- Run scripts/check-local-endpoints.ps1 before starting local infrastructure; supply new Compose files explicitly. Use -FocusSupplied to validate the proposed application against discovered reservations while reporting unrelated conflicts. Omit it for a full-workstation audit. See docs/development/workstation-endpoints.md.

- Local platform setup initializes missing optional payment fields through `scripts/initialize-payment-settings.ps1`. Preserve existing API user-secrets; keep provider credentials blank until supplied and record external-provider certification separately from core starter certification.

## Vendor and demo boundaries

- Reserved control_plane permissions require explicit platform_staff identity membership and the permission; tenant role names never grant platform authority.
- Reserved platform operation permissions are direct identity grants; tenant role claims cannot confer them. Keep issued claims, live API authority and current-user responses aligned. MFA enrollment guidance must include platform staff using custom role names.
- DevelopmentSeed:GrantPlatformAccess is opt-in for only the configured bootstrap identity and defaults false. Keep the local opt-in in user-secrets.
- IAM roles and catalogue uniqueness are tenant-scoped. Provider migrations must preserve ownership and reject ambiguous shared-role backfills.
- Module definitions may be admin-created, but activation depends on a deployed implementation registration. Tenant assignment uses the active, implemented catalogue.
- Module keys have one stored form, trimmed lowercase (`ModuleKeys.Normalize` in `ST.Domain.Shared`); every entity that stores one normalizes it in its setter. Compare module keys with `OrdinalIgnoreCase` in memory, and against normalized values in database queries, because PostgreSQL compares text case-sensitively.
- Demo is a reserved vendor-owned tenant. Its scoped proxy sessions carry no platform authority, preserve the vendor audit actor, and recheck vendor access. Keep demo tokens per browser tab, use normal MFA for vendor entry, and block uncertified outbound integrations.
- Support and Demo entry must switch the protected workspace selection together with scoped tokens. Save the platform selection/session and restore both on exit or recovery; never infer platform identity from whichever tenant token is currently available.
- Managed support uses customer-approved grants, explicit scope/duration, live vendor-authority checks and audited proxy sessions. Never substitute an audit-only impersonation record for a support session. Preserve the vendor actor, deny out-of-scope actions, enforce revocation/expiry on API requests and refresh, and retain a path back to the saved platform session.
- Module catalogue defaults are global; customer navigation and access customizations remain tenant-owned. Availability is the intersection of implementation, global lifecycle, dependencies, tenant entitlement and flags. Never copy a vendor catalogue to provision a customer.
- New module assignments with application-generated identifiers must be explicitly added through the ControlPlane Unit of Work repository; do not rely on EF attaching them through an already tracked tenant navigation collection.

- Control Panel is a permission-filtered navigation tile hub; its destination listings keep the shared table-card composition. Preserve former ?tab= bookmarks through redirects. Dashboard metrics come from authorized API data, exclude platform/Demo workspaces from customer counts and never imply unsupported lifecycle states. Sidebar order is Dashboard, workspace modules and Control Panel, with Admin Center at the bottom. Demo is a permission-protected Control Panel tool; retired overview/sample pages stay out of product navigation.
- `Tenant.CustomerReference` is a vendor-owned label that matches one customer across separate products. Every customer workspace has one (`CustomerReferenceFormat`, numbered from the `CustomerNumbers` sequence for new customers); Platform and Demo have none. It is not unique and never resolves a tenant or grants authority; keep it out of tenant-facing and public responses.
- Payments is a distinct module entitlement. Disabling or retiring a module must deny its APIs as well as hide navigation. Retire retains data and is terminal; Core/IAM are essential.

Ordinary people administration and credential entry require Human account kind; internal support/Demo proxies stay in their dedicated workflows. Interactive permission projection must preserve explicit supported platform grants independently of tenant-module unavailability.

Organization settings use OrganizationSettingCatalog: supported keys/defaults/options only, real consumers, audited revision-checked save/reset and tenant-aware cache invalidation. Presentation time zones never change TimeProvider UTC instants or security decisions. Use circuit-scoped PresentationPreferences for display; do not mutate process-wide culture for pooled tenants. See docs/development/organization-settings.md.

Tenant branding uses the existing tenant display name plus OrganizationBranding initials in auth and sidebar brand areas. Keep the initial shell neutral, fence explicit tenant-target branding, and use Organization Code/Change Organization for manual sign-in fallback. Public IsPlatformWorkspace is display metadata, never authorization. See docs/development/tenant-branding-and-sign-in.md.

## Company frontend routing

Company app origins are explicitly registered, canonical, unique and tenant-bound before restoring UI sessions. Shared frontend origins use `Tenant:CentralFrontendOrigins`. Preserve `X-Frontend-Origin` propagation for JSON/uploads/downloads, fail-closed mismatches and JWT tenant enforcement. This header and public branding flags never grant authority. SSO return targets must match the requested active tenant or an approved shared origin; keep the exact callback route. See `docs/development/tenant-branding-and-sign-in.md`.

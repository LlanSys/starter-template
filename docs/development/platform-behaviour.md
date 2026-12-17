# Platform behaviour: write conflicts, background execution, per-workspace workers

Three small shared pieces that every product on this template uses the same way.

## Write conflicts

Two requests can race on the same record. The database settles the race, and the loser must get a clear, retryable answer, not a 500.

| Piece | Where | What it does |
| --- | --- | --- |
| `IWriteConflicts.IsConflict(exception)` | Domain contract, `DatabaseWriteConflicts` in Persistence | True for `DbUpdateConcurrencyException` (row version) and for a unique-index violation (PostgreSQL `23505`, SQL Server `2601`/`2627`). Provider code sits in `<db:...>` markers. |
| `TransactionLock.AcquireAsync(context, resource, ct)` | `ST.Persistence.Common` | A transaction-owned lock on a text resource (`ST:IAM:AccountAdmission:{tenant}`): SQL Server `sp_getapplock` with owner `Transaction`, PostgreSQL `pg_advisory_xact_lock` keyed by a SHA-256 of the text. Waits at most 10 seconds (`TransactionLock.TimeoutSeconds`), then the provider raises an error instead of blocking forever. `AcquireSharedAsync` lets shared holders in together and blocks only the exclusive one. Needs an open transaction (it throws otherwise). |
| `AppError.Conflict` / `AppResponses.Conflict<T>` | SharedKernel | Error type `Conflict`, code `CONFLICT`. `BaseController` answers HTTP 409 with the code in the problem details. |
| `ApiExceptionHandler` | API | A `DbUpdateConcurrencyException` nothing caught answers 409 with code `CONFLICT` and no SQL text. |

Rules:

- Take a lock with `TransactionLock`, never with raw `pg_advisory_xact_lock` or `sp_getapplock`. The resource text is `{ProductIdentity.Prefix}:{Context}:{Thing}[:{tenant}]`. Two callers exclude each other only when the text is identical, so build it in one place.
- A handler that saves and can lose a race catches `Exception when (writeConflicts.IsConflict(exception))` and returns `AppResponses.Conflict<T>("...Refresh and try again.")`. Say what to do, not what failed.
- Existing handlers that translate a conflict into a business failure keep working. `PlatformStaffService` now returns Conflict; move others over as they are touched.
- Lock order matters: take the same locks in the same order everywhere, and keep the locked section short.

Tests: `WriteConflictProviderTests` (both providers) race a row version, a unique value, exclusive and shared locks, and the 10 second timeout.

## Background execution

Background work runs in the workspace, and as the person, that queued it. It never falls back to the host's default workspace.

- `BackgroundExecutionContext` (scoped, set once) holds the tenant id and actor id. `CurrentTenantProvider` and `CurrentActorProvider` read it before the HTTP request, the sign-in workspace override and the host default. A second `Initialize` in the same scope throws.
- **Quartz jobs.** `BackgroundJobService` stores `TenantId` and `ActorId` of the caller with the command. `MediatorSerializedJob` checks the workspace is `Active` in the control plane, opens a scope, initializes the context and sends the command. A job with no recorded actor (queued before this change, still in the Quartz store) runs as the system actor. A job with no verifiable workspace, or for a workspace no longer active, fails.
- **Message consumers.** An event that belongs to one workspace implements `ITenantIntegrationEvent` (`TenantId`). `TenantConsumeFilter<T>`, registered on both transports, initializes the context from it before the consumer runs. An empty id faults the message. An event without the marker still runs as the host's default workspace, so any event a workspace's data depends on must carry its workspace.
- **Outbox delivery.** `RouteEntityFrameworkOutboxDeliveryByTenant()` (called once after MassTransit is registered) wraps each `BusOutboxDeliveryService<TDbContext>` so its scopes run, round robin, as the host default and then each hosted workspace (`TenantOutboxRouting`, refreshed every 30 seconds from `IModuleTenantDirectory.GetHostedTenantsAsync`). A workspace with its own database has its outbox delivered; a failing directory leaves the host route alone. The method throws at startup if no outbox delivery service was registered before it.
- **Workers.** Use `scopes.CreateTenantScope(tenantId)` (internal helper) for each workspace. Do not set `IWorkspaceTenantOverride`: that is for request-time workspace selection during sign-in.

## Module tenant directory

`IModuleTenantDirectory` lists the workspaces a per-workspace worker visits, on this host's deployment stamp only (an unbound host lists every stamp):

- `GetActiveTenantsAsync(moduleKey, ct)`: workspaces with status Active and an active, unexpired entitlement to the module. The key is normalized (`ModuleKeys.Normalize`), so `" Payments "` matches `payments`. Ordered by id, at most 10 000.
- `GetHostedTenantsAsync(ct)`: Active workspaces whose setup has finished (`WorkspaceVersion > 0`), for sweeps that are not tied to a module.

`WorkspaceAdministratorAccess` (module grants), `WorkTaskReconciliationWorker` (task history) and `PaymentReconciliationWorker` (the `payments` module) use it. The task and payment workers used to sweep only the host's default workspace. One failing workspace is logged and never holds back the others. A new per-workspace worker uses the directory; it does not query tenants itself.

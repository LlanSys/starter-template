# Local Platform

StarterTemplate runs application code from Visual Studio and runs replaceable infrastructure dependencies in Docker. This preserves normal .NET debugging while making a new developer machine reproducible.

Docker Desktop groups these services under the Compose project name `cg-startertemplate`. The `cg-` prefix identifies the row as a container group rather than an individual service.

Data volumes retain stable `startertemplate_*` names independently of the group label. The setup script creates missing volumes and reuses existing ones, allowing container-group renames and container recreation without abandoning local data.

## Runtime Boundary

Run from Visual Studio:

- `ST.Api`
- `ST.UI.Blazor`
- [Local database checks and migrations](starter-setup.md#check-and-update-an-existing-local-database) and application debugging

Run in Docker:

- RabbitMQ for local MassTransit messaging
- Redis for distributed cache and HybridCache L2
- Mailpit for safe local email capture
- Seq when a locally installed Seq instance is not already available
- Azurite for local Azure Blob-compatible private profile images and KYC evidence
- ClamAV for mandatory KYC original-file safety checks and other scanned uploads, configured in `FileScanning` (native localhost:13315, private Docker clamav:3310)
- SQL Server when a developer does not want to use an installed SQL Server instance
- API and Blazor app containers when testing local deployability instead of Visual Studio debugging

Azure Service Bus is an Azure-managed service and does not run in Docker. The same MassTransit consumers use RabbitMQ locally and Azure Service Bus in Azure by changing `Messaging:Transport` and its provider settings.

## First-Time Setup

Docker Desktop must be running. From the repository root:

```powershell
./scripts/setup-local-platform.ps1
```

The script:

1. Generates random local-only RabbitMQ, Redis, SQL Server, and Azurite credentials in ignored `ops/local/.env`.
2. Writes matching RabbitMQ, Redis, and Mailpit provider values to API user-secrets, and adds missing payment fields without overwriting existing credentials.
3. Pulls and starts RabbitMQ, Redis, Mailpit, and Azurite.
4. Waits for container health checks.

Run the script from the repository root, the folder containing `StarterTemplate.sln`, `AGENTS.md`, and the `scripts` folder:

```powershell
cd path\to\StarterTemplate
./scripts/setup-local-platform.ps1
```

It is a repository script, not a globally installed PowerShell command. You may invoke it from another folder only by supplying its full path.

Seq starts by default on `SEQ_HOST_PORT` (default 5344), and the API's Development Serilog sink is pointed at it. Sign in as `admin` with `SEQ_PASSWORD` from `ops/local/.env`; Seq asks you to change it on first sign-in.

Optional profiles:

```powershell
# Leave Seq out, for example when another Seq already uses the port.
./scripts/setup-local-platform.ps1 -SkipSeq

# Add SQL Server on localhost,14335 and update the API connection-string secret.
./scripts/setup-local-platform.ps1 -IncludeSqlServer

# Start every local dependency.
./scripts/setup-local-platform.ps1 -IncludeSqlServer
```

<!-- <db:PostgreSql> -->
For PostgreSQL use `./scripts/setup-local-platform.ps1 -IncludePostgreSql`. It starts the `postgres` Compose profile on `POSTGRES_HOST_PORT` (default 15435) with `POSTGRES_PASSWORD` from `ops/local/.env`, and sets the API connection secret.
<!-- </db:PostgreSql> -->

Do not use `-IncludeSqlServer` when retaining an existing SQL Server/SSMS database connection. The script leaves the existing `ConnectionStrings:DefaultConnection` secret unchanged unless that switch is supplied.

The setup script is idempotent and can be run whenever Docker services or local user-secrets need to be aligned. It creates credentials only when the ignored `ops/local/.env` file does not exist; later runs reuse those credentials and safely reconcile containers. It is not required before every Visual Studio launch when the containers are already running and the secrets have not changed.

The standard Visual Studio setup selects `ProfileImageStorage:Provider=Azurite`, uses the separate `ProfileImageStorage:Azurite` section with `UseDevelopmentStorage=true`, and targets the private `profile-images` container. The containerized app profile uses the randomly generated `AZURITE_ACCOUNT_NAME` and `AZURITE_ACCOUNT_KEY` values from ignored `ops/local/.env`; no shared emulator key is committed. Filesystem storage remains available as an explicit fallback by selecting `Provider=Local`. The `ProfileImageStorage:AzureBlob` section remains independent and preserved for Azure production.

## Local App Deployment

Use this when you want the local machine to behave like a small deployment target: Docker builds the API and Blazor images, starts them with the same infrastructure dependencies, and injects configuration through environment variables instead of `dotnet user-secrets`.

From the repository root:

```powershell
./scripts/setup-local-app-deployment.ps1
```

By default, the app containers expect `APP_SQL_CONNECTION_STRING` in ignored `ops/local/.env`. This should point to the SQL Server that containers can reach. For SQL Server installed on the host machine, Docker Desktop exposes the host as `host.docker.internal`, for example:

```text
APP_SQL_CONNECTION_STRING=Server=host.docker.internal;Database=ST;User Id=sa;Password=<your-local-password>;Encrypt=False;TrustServerCertificate=True;MultipleActiveResultSets=True
```

The SQL password in `APP_SQL_CONNECTION_STRING` is not the StarterTemplate sign-in password. The development admin user is seeded from `DevelopmentSeed:AdminEmail` and `DevelopmentSeed:AdminPassword`; both are blank by default and seeding is disabled. Configure DevelopmentSeed values in user-secrets before enabling it.

If you want a fully containerized stack including SQL Server, run:

```powershell
./scripts/setup-local-app-deployment.ps1 -UseContainerSql
```

With `-UseContainerSql` the script prepares the database before it starts the app containers. A missing local database is created from the checkout's migration baseline (ControlPlane, IAM and Shared, then every other module context). An existing one gets only its pending migrations, after the history and model-drift checks in `scripts/update-local-database.ps1`.

### Automatic refresh after a pull, merge, rebase or branch switch

The committed `.husky` hooks `post-merge`, `post-rewrite` (rebase) and `post-checkout` (branch switch) run `scripts/refresh-local-stack.ps1`, as do `git pull` and `git switch`. It only updates what is already running:

- the local database container gets pending migrations for every module context (a missing local database is created);
- existing API and Blazor containers are rebuilt from the new checkout and restarted.

A failed migration stops the refresh before the app containers are rebuilt, and the script fails when run by hand. From a Git hook, a failure is reported but never fails the Git operation. Set `SKIP_LOCAL_STACK_REFRESH=1` to skip it, for example during a long rebase, and run the script by hand afterwards. The first local `dotnet build` or `dotnet restore` installs the hooks (`Directory.Build.targets` runs `dotnet tool restore` and `dotnet husky install` while `.husky/_/husky.sh` is missing). It is skipped when `HUSKY=0` or `CI` is set, and when there is no `.git` (Docker builds). To install them without building:

```powershell
dotnet tool restore
dotnet husky install
```

The app deployment overlay:

- Builds `ST.Api` from `ops/docker/api.Dockerfile`.
- Builds `ST.UI.Blazor` from `ops/docker/blazor.Dockerfile`.
- Uses RabbitMQ, Redis, Mailpit, and Azurite through Docker service names.
- Disables development identity seeding for the app containers. Use an account already configured in the local database.
- Stores ASP.NET Core Data Protection keys in Redis using `DataProtection:KeyEncryptionMode=None` for local-only development.
- Keeps Azure Blob, Key Vault, Service Bus, and provider production settings untouched.

### Sharing the local API key ring

When Visual Studio and Docker use the same application database, configure both APIs to use the same Data Protection key ring and keep `DataProtection:ApplicationName` at `StarterTemplate`. The Windows API defaults to DPAPI-protected files in `%LOCALAPPDATA%\STApi\DataProtection-Keys`. Docker uses the `StarterTemplate-DataProtection-Keys` Redis key. When an authenticator's original key is unavailable, verification fails and the enrollment stays enabled.

For a fresh local database, opt in before enrolling users. Add `-UseSharedLocalKeyRing` to either setup script to configure the Visual Studio API to use the Docker Redis ring. The setting persists in the local API user-secrets. Restart the Windows API to pick up the new ring. Preserve the Redis data volume and the original Windows key directory. This uses unencrypted-at-rest keys in the local Redis service. Restrict access to that service. Production key encryption and Blazor's separate browser-storage key ring follow their own configuration.

#### Preserve an existing Windows enrollment

Check all databases served by the local API before changing its key ring. Tenant and deployment stamp database credentials and sensitive organization settings also use this ring. The command below handles one explicitly selected IAM account. Review other accounts and any other protected data separately before switching the API.

Run the tool as the Windows user who owns the original DPAPI keys. Start the local Docker API first so the destination ring has keys, then pause both API hosts while checking and applying the repair. Keep SQL Server or PostgreSQL and Redis running. Supply these variables in the current shell without printing their values.

| Variable | Value |
| --- | --- |
| `ST_DATABASE_CONNECTION` | Existing IAM database connection string with a loopback host and explicit database name |
| `ST_AUTHENTICATOR_USER_ID` | ID of the existing local IAM account |
| `ST_LOCAL_SOURCE_KEY_DIRECTORY` | Original Windows key directory |
| `ST_LOCAL_REDIS_CONNECTION` | Existing local Docker Redis connection string with a loopback host and the published port |

```powershell
dotnet run --project tools/ST.DatabaseTools -- SqlServer check-local-authenticator
dotnet run --project tools/ST.DatabaseTools -- SqlServer reprotect-local-authenticator
dotnet run --project tools/ST.DatabaseTools -- SqlServer check-local-authenticator
```

Use `PostgreSql` for a PostgreSQL database. The first check validates the conversion without saving. The repair changes ciphertext in one transaction and preserves the same authenticator enrollment. The second check should report zero records requiring reprotection. After checking any other protected records, use `-UseSharedLocalKeyRing`, restart both APIs, and verify a fresh authenticator code through each host. If the original keys are unavailable, use the approved account recovery process.

Local Identity lockout is enabled to match production behavior. Five failed password attempts lock the account for five minutes. The sign-in page gives a locked account the same message as a wrong password, so check the API log (`account is locked out`) when a correct password is refused. During local testing, wait for the lockout window to expire, complete Forgot password (a successful reset unlocks the account), or reset the local user row intentionally in the development database; do not keep retrying because each failed password attempt increments the Identity lockout counter.

Default app endpoints:

| App | Endpoint |
| --- | --- |
| API | `http://localhost:8180` |
| Scalar | `http://localhost:8180/scalar/v1` |
| Blazor UI | `http://startertemplate.localhost:8181` (plain `http://localhost:8181` also works, without passkeys) |

For Docker sign-in, configure the `APP_GOOGLE_SSO_*` and `APP_ENTRA_SSO_*` values in the ignored `ops/local/.env` and enable the providers you configured. Give each local application its own Google client and Entra app registration, as in production. The default API callbacks are `http://localhost:8180/signin-google` and `http://localhost:8180/signin-oidc`; in another port slot use that slot's API port. Register the Entra app as **multitenant** and add `http://localhost:8180/api/v1/iam/auth/sso/bind/consent` as a redirect URI too. Microsoft and Google sign-in then work only from directories bound under Admin Center > Sign-In Directories; set `APP_REQUIRE_SIGN_IN_DIRECTORY_BINDING=false` in `ops/local/.env` only while you bind yours. Rerun the app deployment script to apply changes.

### A web host name per local application

Every application cloned from the template has its own web host name under `.localhost`: its lowercase product name, such as `startertemplate.localhost` here or `llaned.localhost` for LlanEd. `APP_WEB_HOST` in `ops/local/.env` holds it. The app deployment script writes the default when the value is missing, and the rename script sets the default to the new product's name. Open the web app at `http://<product>.localhost:<web port>`. Browsers resolve every `*.localhost` name to this machine and treat it as a secure context, so no hosts-file change is needed. Set `APP_WEB_HOST` yourself only to choose a different name.

- **Passkeys:** a passkey belongs to a domain, not a port. On plain `localhost`, every local application shares one domain, so each one offers the others' passkeys and refuses those it has never seen. With its own host name, the application's passkey domain (`Passkeys:ServerDomain`) is that name, and only its own passkeys appear.
- **Workspace aliases** go under the application's host name, such as `alder.startertemplate.localhost`. They share the application's passkey domain, but passkeys are accepted there only when `Passkeys:Origins` also lists the alias's origin: add it as `Passkeys__Origins__1` in `ops/local/docker-compose.apps.yml`, for example `http://alder.startertemplate.localhost:8181`. A plain `alder.localhost` alias still routes, but it cannot use passkeys.
- **Cookies** are kept separate in the same way.
- **The API stays on `localhost`.** Google and Microsoft accept plain-HTTP sign-in callbacks only on `localhost`, so register the callbacks above with `localhost`.
- **Plain `localhost` still works** for password sign-in, but don't use it for passkeys.
- **Moving an existing checkout to its host name:** rerun `scripts/setup-local-app-deployment.ps1`, which adds `APP_WEB_HOST` and recreates the app containers. Then remove the old `localhost` passkeys from your device (Windows: Settings > Accounts > Passkeys; or the browser's password manager), because browsers offer them to every local application. Sign in at the new address and register a new passkey from the Security page. Your old passkeys stay on your account there, marked as not usable at this address; remove them with Remove (see **Removing old passkeys** below).
- **Outside local development** there is no default: `Passkeys:ServerDomain` (the web app's host name) and `Passkeys:Origins` (its HTTPS origins) must be set, or the API refuses to start.
- **Removing old passkeys:** each new passkey records the domain it was registered for (`Passkeys:ServerDomain` at the time). The Security page shows that domain and marks passkeys registered for another domain, or before the domain was recorded, as not usable at this address. Use Remove on those to delete them from the account. Removing a passkey in the app doesn't remove it from your device; do that in the device or browser settings.

Apply the Shared `Quartz46SchemaCompatibility` migration before starting the scheduler on an older database. It adds the required Quartz 4.6.2 tables and columns for SQL Server and PostgreSQL and keeps existing jobs, triggers and JSON job data. Rolling back the migration history retains the added schema to protect scheduler data. The Docker API enables background jobs by default. `APP_BACKGROUND_JOBS_ENABLED=false` remains available for local troubleshooting.

### Sending Docker telemetry to Grafana Cloud

The Docker API exports nothing by default. To try an OTLP backend such as Grafana Cloud, set these values in the ignored `ops/local/.env`, then rerun the app deployment script:

```text
APP_OBSERVABILITY_ENABLED=true
APP_OTLP_ENDPOINT=https://otlp-gateway-<region>.grafana.net/otlp
APP_OTLP_HEADERS=Authorization=Basic <base64 of instanceId:token>
```

- Use the endpoint exactly as Grafana shows it. The API sends HTTP/protobuf to `/v1/traces`, `/v1/metrics` and `/v1/logs` itself, and accepts `%20` or a plain space after `Basic`.
- Use a token created for local testing, so you can revoke it without affecting production.
- Data is labelled `deployment.environment = Development` and `service.name = StarterTemplate.API`, which keeps it apart from production.
- To stop exporting, set `APP_OBSERVABILITY_ENABLED=false`, clear `APP_OTLP_ENDPOINT`, and rerun the script. Clearing the endpoint is needed to stop logs.

For an API run from Visual Studio, set the same three values in the API user-secrets as `Observability:Enabled`, `Observability:Otlp:Endpoint` and `Observability:Otlp:Headers`.

The full app deployment is for deployability confidence and local smoke tests. For day-to-day breakpoint debugging, continue running API and Blazor from Visual Studio while keeping the infrastructure containers running.

## Local Endpoints

| Service | Endpoint | Purpose |
| --- | --- | --- |
| RabbitMQ | `localhost:5675` | AMQP transport |
| RabbitMQ Management | `http://localhost:15675` | Exchanges, queues, consumers, and message rates |
| Redis | `localhost:6380` | HybridCache distributed layer; avoids common existing port `6379` |
| Mailpit | `http://localhost:8030` | Captured email UI |
| Mailpit SMTP | `localhost:1025` | Local-only capture relay used by `EmailSettings:Provider=LocalMailpit` |
| Seq | `http://localhost:5344` | Structured logs, optional profile |
| Grafana | `http://localhost:3300` | Error-queue alerts, `observability` profile; sign in as `admin` / `GRAFANA_ADMIN_PASSWORD` |
| Prometheus | `http://localhost:9400` | RabbitMQ per-queue metrics, `observability` profile |
| Azurite Blob | `http://localhost:10020` | Storage emulator, optional profile |
| SQL Server | `localhost,14335` | Containerized database, optional profile |
| Containerized API | `http://localhost:8180` | Optional local deployment profile |
| Containerized Blazor | `http://localhost:8181` | Optional local deployment profile |

## Operations

```powershell
# Inspect service state.
docker compose --env-file ops/local/.env -f ops/local/docker-compose.yml ps

# Stop containers while preserving data volumes.
./scripts/stop-local-platform.ps1

# Seq stops too; add -SkipSeq to leave it running.
./scripts/stop-local-platform.ps1 -SkipSeq

# Restart the core platform.
docker compose --env-file ops/local/.env -f ops/local/docker-compose.yml up -d --wait

# Restart the deployable app profile.
docker compose --env-file ops/local/.env -f ops/local/docker-compose.yml -f ops/local/docker-compose.apps.yml --profile apps up -d --wait
```

The repository stop script deliberately exposes no volume-deletion option. It cannot prevent a developer from invoking Docker directly, so do not run `docker compose down -v` unless local RabbitMQ, Redis, SQL, Seq, and Azurite data should be permanently deleted.

## Error-queue alerting

With the `observability` profile (started with Seq), Prometheus collects RabbitMQ per-queue counts (`/metrics/detailed?family=queue_coarse_metrics`) and Grafana evaluates the provisioned rule *RabbitMQ error queue has messages*. A MassTransit `*_error` queue holds a message that failed every retry; once one has held a message for a minute, Grafana emails `GRAFANA_ALERT_EMAIL` (default `ops@startertemplate.local`), which arrives in Mailpit locally. To replay a message, open the RabbitMQ management UI, inspect it (the `MT-Fault-*` headers hold the error), fix the cause, then use *Move messages* (the shovel plugin) to send it back to its source queue. The configuration lives in `ops/local/monitoring/` and `ops/local/rabbitmq/enabled_plugins`.

## RabbitMQ Outbox Certification

Run the real RabbitMQ round-trip test from the repository root:

```powershell
./scripts/test-local-messaging.ps1
```

The script checks the local endpoints, starts RabbitMQ and asks Compose which host port it got. Pass `-SkipStart` when RabbitMQ is already running.

The script reads generated RabbitMQ credentials from the ignored local environment file without printing them, ensures RabbitMQ is healthy, and runs the `ExternalRabbitMq` integration test. The test:

1. Starts MassTransit against the Docker RabbitMQ broker.
2. Publishes a uniquely identified event through the EF Core bus outbox.
3. Commits the SQLite transaction containing the outbox record.
4. Waits for MassTransit's outbox delivery service to publish the event.
5. Verifies a real RabbitMQ consumer receives the same event.
6. Verifies the EF outbox record is drained.

The ordinary integration suite skips this external test when Docker credentials are unavailable. This keeps CI deterministic while the dedicated script certifies the complete local transport path.

## Azure Deployment Dispatch

The Azure deployment workflow remains committed but is manual-only. Normal backend, frontend, mobile, full-solution, and architecture CI remain independent of Azure deployment.

1. Open **Actions > Deploy to Azure > Run workflow**.
2. Select `app-service`, `aca-acr`, or `aca-ghcr` for `deployment_target`.
3. Confirm the selected target's OIDC variables, SQL connection secret, managed identities, and production environment approval are ready before dispatching.

Pushes and pull-request merges must not create migration bundles, run Azure migrations, or deploy resources.

## Provider Mapping

| Concern | Local | Azure production |
| --- | --- | --- |
| Messaging | RabbitMQ | Azure Service Bus |
| Distributed cache | Redis container | Azure Managed Redis using managed identity |
| SQL | Installed SQL Server or SQL container | Azure SQL |
| Email | Mailpit | Approved email API provider, currently `SendGrid` |
| Logs | Seq | Azure Monitor/Application Insights, optionally Seq |
| Profile images | Local filesystem or Azurite | Private Azure Blob Storage |
| Data Protection | Local key ring | Azure Blob key ring encrypted by Key Vault |

The Azure OIDC workflow, migration bundles, App Service deployment jobs, managed-identity configuration, and Key Vault/Blob settings remain in the repository. Local configuration overrides them through `appsettings.Development.json` and user-secrets; it does not replace them.

Development defaults to filesystem Data Protection and selects the local Mailpit email provider. The shared local API ring is an explicit opt-in. Existing Azure Blob/Key Vault URIs and production email provider secrets can remain configured without being contacted by the local runtime.

## Messaging License Decision

StarterTemplate pins MassTransit `8.5.12`, which targets .NET 10 and is published under Apache-2.0. MassTransit v9 is a commercial release and is not used by the reusable template. Revisit this decision deliberately if a future application purchases MassTransit v9 support and features.

Seq first-run administrator credentials use `SEQ_PASSWORD` from the ignored local `.env`. The setup script generates this value when missing. Changing it does not reset credentials in an existing Seq data volume.

## Concurrent applications

The setup script runs scripts/check-local-endpoints.ps1 before Compose startup. The checker resolves all profiles of discovered Compose groups and checks host port allocations, launch profiles, user-secret IDs and stale container bindings. Supply -ComposeFiles for new groups with no containers yet. Resolve reported conflicts before startup; native services still require a separate listener check. See [workstation endpoint allocations](workstation-endpoints.md).

Azurite user-secrets are generated from the account name and key in the ignored local .env; the generic UseDevelopmentStorage shortcut does not match a custom account. Each application has independent user-secret IDs and must provision its own values.

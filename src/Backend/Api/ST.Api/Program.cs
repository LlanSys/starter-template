using Serilog.Sinks.OpenTelemetry;
using ST.Infrastructure.Configuration;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Identity;

using ST.Api.Configuration;
using ST.Api.Common.Authorization;
using ST.Api.Extensions;
using ST.Api.Features.Shared.Realtime;
using ST.Api.Health;
using ST.Persistence.Common.Configuration;
using ST.Domain.Shared;
using ST.Api.Utilities;
using ST.Application.Extensions;
using ST.Infrastructure.Extensions;
using ST.Infrastructure.Features.IAM.Extensions;
using ST.Infrastructure.Features.IAM.Users.Seeding;
using ST.Infrastructure.Middleware;
using ST.Persistence.Features.ControlPlane.Extensions;
using ST.Persistence.Features.Shared.Extensions;

using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;

using Scalar.AspNetCore;

using Serilog;
using Serilog.Events;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ST.Api.Middleware;
using ST.Infrastructure.Logging;

// ── Bootstrap logger ─────────────────────────────────────────────────────────
// Captures startup errors (before the host and appsettings are loaded).
// Replaced by the fully-configured logger once UseSerilog() runs below.
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Override("Microsoft", LogEventLevel.Information)
    .Enrich.FromLogContext()
    .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
    .CreateBootstrapLogger();

try
{
    Log.Information("Starting application");

    var builder = WebApplication.CreateBuilder(args);

    // Validate every service registration when the host starts, in every environment, so a missing
    // dependency stops deployment at boot instead of failing a request later. Scope validation (a singleton
    // holding a scoped service) runs in Development only.
    builder.Host.UseDefaultServiceProvider((context, options) =>
    {
        options.ValidateOnBuild = true;
        options.ValidateScopes = context.HostingEnvironment.IsDevelopment();
    });
    ConfigurePlatformAssignedPort(builder.WebHost);

    // ── Key Vault — production secrets ────────────────────────────────────────
    // Only runs outside Development — User Secrets handle dev.
    // DefaultAzureCredential tries, in order:
    //   1. Environment variables (AZURE_CLIENT_ID etc.) — CI/CD pipelines
    //   2. Workload Identity — AKS pods
    //   3. Managed Identity — Azure App Service / Azure VM (zero config needed)
    //   4. Visual Studio credential
    //   5. Azure CLI credential — works on your machine after `az login`
    // In production on Azure App Service with Managed Identity enabled,
    // option 3 fires automatically — no credentials stored anywhere.
    if (!builder.Environment.IsDevelopment())
    {
        var keyVaultUri = new Uri(
            builder.Configuration["KeyVault:Uri"]
            ?? throw new InvalidOperationException("KeyVault:Uri is not configured."));

        builder.Configuration.AddAzureKeyVault(keyVaultUri, new DefaultAzureCredential());
    }

    // ── Serilog — THE only place it is configured ─────────────────────────────
    // ReadFrom.Configuration reads appsettings.json + appsettings.{Environment}.json.
    // ReadFrom.Services allows enrichers that need DI (e.g. IHttpContextAccessor).
    // Do NOT call services.AddLogging(...AddSerilog) anywhere else — doing so
    // creates a second logger instance and loses enrichers set here.
    builder.Host.UseSerilog((context, services, configuration) =>
    {
        configuration
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Destructure.With<PiiDestructuringPolicy>()
            .Enrich.FromLogContext()
            .Enrich.WithMachineName()
            .Enrich.WithEnvironmentUserName()
            .Enrich.WithProperty("Application", builder.Environment.ApplicationName)
            .Enrich.WithProperty("Environment", context.HostingEnvironment.EnvironmentName);

        var otlpEndpoint = context.Configuration["Observability:Otlp:Endpoint"];

        if (!string.IsNullOrWhiteSpace(otlpEndpoint))
        {
            var headers = OtlpExport.ParseHeaders(context.Configuration["Observability:Otlp:Headers"]);

            // HTTP/protobuf with the full signal paths: hosted OTLP gateways (e.g. Grafana Cloud)
            // do not accept the sink's default gRPC transport.
            configuration.WriteTo.OpenTelemetry(options =>
            {
                options.Protocol = OtlpProtocol.HttpProtobuf;
                options.LogsEndpoint = OtlpExport.SignalEndpoint(otlpEndpoint, OtlpExport.Logs).ToString();
                options.TracesEndpoint = OtlpExport.SignalEndpoint(otlpEndpoint, OtlpExport.Traces).ToString();
                options.Headers = new Dictionary<string, string>(headers);
                // Same resource labels as traces and metrics, so logs filter together with them.
                options.ResourceAttributes = new Dictionary<string, object>
                {
                    ["service.name"] = context.Configuration["Observability:ServiceName"] ?? "StarterTemplate.API",
                    ["service.namespace"] = context.Configuration["Observability:ServiceNamespace"] ?? "StarterTemplate",
                    ["deployment.environment"] = context.HostingEnvironment.EnvironmentName
                };
            });
        }
    });

    // ── Services ─────────────────────────────────────────────────────────────
    builder.Services.AddApiServices(builder.Configuration, builder.Environment);
    builder.Services.AddApplicationServices(builder.Configuration);
    builder.Services.AddSharedInfrastructure(builder.Configuration, builder.Environment);
    builder.Services.AddIamModule(builder.Configuration, builder.Environment);
    builder.Services.AddStampProvisioningAuthentication(builder.Configuration);
    builder.Services.AddSharedPersistence(builder.Configuration, builder.Environment);
    builder.Services.AddControlPlanePersistence(builder.Configuration, builder.Environment);
    builder.Services.ConfigureOutBoxMessagingWithGlobalRetry(builder.Configuration);
    builder.Services.AddApiGraphQL();

    builder.Services.AddControllers()
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
                options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
                options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
                options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                options.JsonSerializerOptions.WriteIndented = builder.Environment.IsDevelopment();
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());

                // Add error handling for problematic types
                options.JsonSerializerOptions.IgnoreReadOnlyProperties = false;
                options.JsonSerializerOptions.IncludeFields = false;

            });

    string corsPolicy = "ApiCorsPolicy";

    builder.Services.AddCors(options =>
    {
        options.AddPolicy(corsPolicy, policy =>
        {
            var allowedOrigins = builder.Configuration.GetSection("AllowedOrigins").Get<string[]>();

            if (allowedOrigins == null || allowedOrigins.Length == 0)
            {
                Log.Warning("No allowed origins configured for CORS policy");
                throw new InvalidOperationException("CORS policy requires at least one allowed origin to be configured.");
            }

            if (builder.Environment.IsDevelopment())
            {
                // More permissive in development
                policy.WithOrigins(allowedOrigins)
                      .AllowAnyMethod()
                      .AllowAnyHeader()
                      .AllowCredentials()
                      .SetIsOriginAllowedToAllowWildcardSubdomains()
                      .SetPreflightMaxAge(TimeSpan.FromMinutes(10));
            }
            else
            {
                // Strict in production
                policy.WithOrigins(allowedOrigins)
                      .WithMethods("GET", "POST", "PUT", "DELETE", "PATCH")
                      .WithHeaders("Content-Type", "Authorization", "X-Requested-With")
                      .AllowCredentials();
            }
        });
    });

    builder.Services.AddOpenApi("v1", options =>  // Note: "v1" to bypass interceptor
    {
        options.AddOperationTransformer((operation, context, cancellationToken) =>
        {
            // Remove parameters with null schema
            foreach (var param in operation.Parameters?.ToList() ?? [])
            {
                if (param.Schema == null)
                {
                    operation.Parameters?.Remove(param);
                }
            }

            // Remove parameter descriptions with null metadata
            for (int i = context.Description.ParameterDescriptions.Count - 1; i >= 0; i--)
            {
                if (context.Description.ParameterDescriptions[i].ModelMetadata == null)
                {
                    context.Description.ParameterDescriptions.RemoveAt(i);
                }
            }

            return Task.CompletedTask;
        });

        options.AddDocumentTransformer((document, context, _) =>
        {
            document.Info = new()
            {
                Title = "StarterTemplate API",
                Version = "v1.0",
                Description = """
                    StarterTemplate API

                    This API provides a production-ready foundation for:
                    - Authentication and authorization
                    - User and profile management
                    - Domain-driven module extension
                    - Documented, versioned REST endpoints
                    - Secure configuration and operational monitoring
                    """,
                Contact = new()
                {
                    Name = "StarterTemplate Support",
                    Email = "support@startertemplate.local",
                }
            };

            // ==========================================
            // GLOBAL AUTHENTICATION REQUIREMENT
            // ==========================================
            var schemeName = "Bearer";

            // Declare the scheme in components.securitySchemes
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes.Add(schemeName, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Enter your valid JWT token to authenticate globally."
            });

            // Reference it from the document-level `security` field => applies to ALL operations
            document.Security ??= [];
            document.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(schemeName, document)] = []
            });

            return Task.CompletedTask;
        });

        options.AddSchemaTransformer<SafeSchemaTransformer>();
    });

    builder.Services.Configure<HealthCheckSettings>(
        builder.Configuration.GetSection(HealthCheckSettings.SectionName));

    var healthCheckSettings = builder.Configuration
        .GetSection(HealthCheckSettings.SectionName)
        .Get<HealthCheckSettings>() ?? new HealthCheckSettings();

    var healthChecks = builder.Services.AddHealthChecks()
        .AddCheck("self-ready", () => HealthCheckResult.Healthy(), tags: ["ready"])
        .AddCheck("self-live", () => HealthCheckResult.Healthy(), tags: ["live"]);

    if (healthCheckSettings.Database)
    {
        var databaseSettings = (builder.Configuration.GetSection(DatabaseSettings.SectionName).Get<DatabaseSettings>()
            ?? new DatabaseSettings()).EnsureSupported();
        // <db:SqlServer>
        if (databaseSettings.Is(DatabaseProviders.SqlServer))
        {
            healthChecks.AddCheck<SqlServerHealthCheck>("database", tags: ["ready", "dependency"]);
        }
        // </db:SqlServer>
        // <db:PostgreSql>
        if (databaseSettings.Is(DatabaseProviders.PostgreSql))
        {
            healthChecks.AddCheck<PostgreSqlHealthCheck>("database", tags: ["ready", "dependency"]);
        }
        // </db:PostgreSql>
    }

    if (healthCheckSettings.Redis)
    {
        healthChecks.AddCheck<RedisHealthCheck>("redis", tags: ["ready", "dependency"]);
    }

    if (healthCheckSettings.ProfileImageStorage)
    {
        healthChecks.AddCheck<ProfileImageStorageHealthCheck>("profile-image-storage", tags: ["ready", "dependency"]);
    }

    if (healthCheckSettings.KeyVault)
    {
        healthChecks.AddCheck<KeyVaultHealthCheck>("key-vault", tags: ["ready", "dependency"]);
    }

    var trustedProxies = builder.Configuration.GetSection(TrustedProxySettings.SectionName).Get<TrustedProxySettings>() ?? new();
    builder.Services.Configure<ForwardedHeadersOptions>(trustedProxies.Apply);

    var app = builder.Build();

    await app.SeedDevelopmentIdentityAsync().ConfigureAwait(false);

    // API clients receive the same sanitized problem contract in every environment.
    // Full diagnostics remain in server-side logs.
    app.UseExceptionHandler();

    if (!app.Environment.IsDevelopment())
    {
        app.UseHsts();
    }

    app.UseForwardedHeaders();

    app.UseInfrastructureLoggingMiddleware(GraphQLExtensions.EndpointPath);

    // OpenAPI/Scalar mappings are configured below within the Development-only block.
    // The earlier unconditional mapping caused duplicate endpoints when the detailed
    // development mappings (with CacheOutput/AllowAnonymous) are also registered.
    // Keep a single MapOpenApi registration (see the Development block further down).

    app.UseSecurityHeaders();

    app.UseHttpsRedirection();

    var responseCompressionSettings = builder.Configuration
        .GetSection(ResponseCompressionSettings.SectionName)
        .Get<ResponseCompressionSettings>() ?? new ResponseCompressionSettings();

    if (responseCompressionSettings.Enabled)
    {
        app.UseResponseCompression();
    }

    app.UseRouting();

    app.UseMiddleware<TenantResolutionMiddleware>();

    app.UseOutputCache();

    app.UseCors(corsPolicy);


    //app.UsePreAuthMiddleware();

    app.UseAuthentication();
    app.UseRateLimiter();
    app.UseMiddleware<TenantClaimBoundaryMiddleware>();
    app.UseMiddleware<LiveAuthorityMiddleware>();
    app.UseMiddleware<DemoWorkspaceMiddleware>();
    app.UseMiddleware<SupportSessionMiddleware>();

    app.UseMiddleware<ModuleAvailabilityMiddleware>();
    app.UsePostAuthMiddleware();

    app.UseAuthorization();

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi()
           .CacheOutput()
           .AllowAnonymous();

        // Preferred way (Scalar.AspNetCore ≥ 1.x / 2.x)
        //app.MapScalarApiReference("/docs", options =>
        app.MapScalarApiReference(options =>
        {
            options
                .WithTitle("StarterTemplate API")
                .WithTheme(ScalarTheme.Kepler)
                .AddPreferredSecuritySchemes("Bearer");   // or WithPreferredScheme for older
        });

        // Optional: redirect root to Scalar
        app.MapGet("/", () => Results.Redirect("/scalar/v1"))
        //app.MapGet("/", () => Results.Redirect("/docs"))
           .ExcludeFromDescription()
           .AllowAnonymous();
    }

    // General health check endpoint
    app.MapHealthChecks("/health", new HealthCheckOptions
    {
        ResponseWriter = async (context, report) =>
        {
            context.Response.ContentType = "application/json";
            var response = new
            {
                status = report.Status.ToString(),
                checks = report.Entries.Select(e => new
                {
                    name = e.Key,
                    status = e.Value.Status.ToString(),
                    description = e.Value.Description,
                    duration = e.Value.Duration.TotalMilliseconds
                }),

                totalDuration = report.TotalDuration.TotalMilliseconds
            };

            await context.Response.WriteAsJsonAsync(response).ConfigureAwait(false);
        }
    });

    // Detailed health check (for monitoring tools)
    app.MapHealthChecks("/health/ready", new HealthCheckOptions
    {
        Predicate = check => check.Tags.Contains("ready")
    });

    app.MapHealthChecks("/health/live", new HealthCheckOptions
    {
        Predicate = check => check.Tags.Contains("live")
    });

    app.MapControllers();
    app.MapApiGraphQL();
    app.MapHub<NotificationHub>("/hubs/notifications", options => options.CloseOnAuthenticationExpiration = true);

    Log.Information("{ProductPrefix} API started successfully", ProductIdentity.Prefix);

    await app.RunAsync().ConfigureAwait(false);
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    // HostAbortedException is thrown intentionally during EF migration tooling runs —
    // do not log it as a fatal crash.
    Log.Fatal(ex, "Application terminated unexpectedly");
    Environment.ExitCode = 1;
    throw;
}
finally
{
    // Flush and close all Serilog sinks before the process exits.
    await Log.CloseAndFlushAsync().ConfigureAwait(false);
}


static void ConfigurePlatformAssignedPort(ConfigureWebHostBuilder webHost)
{
    var port = Environment.GetEnvironmentVariable("PORT");

    if (string.IsNullOrWhiteSpace(port))
    {
        return;
    }

    if (!int.TryParse(port, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPort) ||
        parsedPort <= 0)
    {
        throw new InvalidOperationException("The PORT environment variable must be a positive integer.");
    }

    webHost.UseUrls($"http://+:{parsedPort}");
}

public partial class Program
{
}

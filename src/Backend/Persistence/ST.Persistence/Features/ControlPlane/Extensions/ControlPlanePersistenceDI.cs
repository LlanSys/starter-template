using ST.Domain.Shared;
using ST.Persistence.Common.Configuration;
using ST.Persistence.Features.Shared.Migrations.Generators;
using ST.Domain.Features.ControlPlane.Auditing.Contracts.Repositories;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.Domain.Features.ControlPlane.Tenants.Contracts.Repositories;
using ST.Persistence.Features.ControlPlane.Auditing.Repositories;
using ST.Persistence.Features.ControlPlane.DataContext;
using ST.Persistence.Features.ControlPlane.Tenants.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ST.Persistence.Features.ControlPlane.Extensions;

public static class ControlPlanePersistenceDI
{
    public static IServiceCollection AddControlPlanePersistence(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var connectionString = configuration.GetConnectionString("ControlPlaneConnection")
            ?? configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("ControlPlaneConnection (or DefaultConnection) not found.");

        services.Configure<DatabaseSettings>(configuration.GetSection(DatabaseSettings.SectionName));
        var dbSettings = (configuration.GetSection(DatabaseSettings.SectionName).Get<DatabaseSettings>() ?? new DatabaseSettings()).EnsureSupported();

        void ConfigureDbContextOptions(DbContextOptionsBuilder options)
        {
            // <db:PostgreSql>
            if (dbSettings.Is(DatabaseProviders.PostgreSql))
            {
                options.UseNpgsql(connectionString, pgOptions =>
                {
                    pgOptions.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(30), errorCodesToAdd: null);
                    pgOptions.CommandTimeout(30);
                    pgOptions.MigrationsAssembly(Assembly.GetExecutingAssembly().FullName);
                    pgOptions.MigrationsHistoryTable("__EFMigrationsHistory_ControlPlane");
                }).ReplaceService<IMigrationsSqlGenerator, IdempotentNpgsqlMigrationsSqlGenerator>();
            }
            // </db:PostgreSql>
            // <db:SqlServer>
            if (dbSettings.Is(DatabaseProviders.SqlServer))
            {
                options.UseSqlServer(connectionString, sqlOptions =>
                {
                    sqlOptions.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(30), errorNumbersToAdd: null);
                    sqlOptions.CommandTimeout(30);
                    sqlOptions.MigrationsAssembly(Assembly.GetExecutingAssembly().FullName);
                    sqlOptions.MigrationsHistoryTable("__EFMigrationsHistory_ControlPlane");
                }).ReplaceService<IMigrationsSqlGenerator, IdempotentSqlServerMigrationsSqlGenerator>();
            }
            // </db:SqlServer>

            // SQL parameter values are personal data; log them only on an explicit Development opt-in.
            if (ST.Persistence.Common.SensitiveDataLogging.IsEnabled(configuration, environment))
            {
                options.EnableSensitiveDataLogging();
            }
        }

        // <db:PostgreSql>
        if (dbSettings.Is(DatabaseProviders.PostgreSql))
        {
            services.AddDbContext<ControlPlaneDBContext, ControlPlanePostgreSqlDBContext>(ConfigureDbContextOptions);
        }
        // </db:PostgreSql>
        // <db:SqlServer>
        if (dbSettings.Is(DatabaseProviders.SqlServer))
        {
            services.AddDbContext<ControlPlaneDBContext, ControlPlaneSqlServerDBContext>(ConfigureDbContextOptions);
        }
        // </db:SqlServer>

        services.AddScoped<ITenantRepository, TenantRepository>();
        services.AddScoped<IDeploymentStampRepository, DeploymentStampRepository>();
        services.AddScoped<IImpersonationRecordRepository, ImpersonationRecordRepository>();
        services.AddScoped<IControlPlaneUnitOfWork, ControlPlaneUnitOfWork>();

        return services;
    }
}

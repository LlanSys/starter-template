using FluentAssertions;
using ST.DatabaseTools;
using ST.Domain.Shared;
using ST.Persistence.Features.ControlPlane.DataContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace ST.Tests.Architecture.Database;

/// <summary>
/// The local database refresh reports success only for the contexts it discovers, so a context it misses would leave
/// the app running against missing tables.
/// </summary>
[Trait("Category", "Guardrail")]
public sealed class LocalMigrationCoverageTests
{
    private static readonly Type[] PersistenceTypes = typeof(ControlPlaneDBContext).Assembly.GetTypes();

    private static Type[] DiscoveredContexts => DatabaseProviders.Supported
        .SelectMany(ModuleContext.Discover)
        .Select(module => module.ContextType)
        .ToArray();

    [Fact]
    public void LocalRefresh_Covers_Every_Context_With_A_Migration_Snapshot()
    {
        var migratedContexts = PersistenceTypes
            .Where(type => type.IsSubclassOf(typeof(ModelSnapshot)))
            .Select(type => type.GetCustomAttributes(typeof(DbContextAttribute), inherit: false)
                .Cast<DbContextAttribute>().Single().ContextType)
            .ToArray();

        migratedContexts.Should().NotBeEmpty();
        DiscoveredContexts.Should().BeEquivalentTo(
            migratedContexts,
            because: "scripts/refresh-local-stack.ps1 must migrate every module; name the context {Context}{Provider}DBContext");
    }

    [Fact]
    public void LocalRefresh_Covers_Every_Concrete_Persistence_Context()
    {
        var contexts = PersistenceTypes
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(DbContext).IsAssignableFrom(type))
            .ToArray();

        var providerContexts = contexts
            .Where(type => !contexts.Any(other => other.IsSubclassOf(type)))
            .ToArray();

        providerContexts.Should().NotBeEmpty();
        DiscoveredContexts.Should().BeEquivalentTo(
            providerContexts,
            because: "a context without migrations or a provider name would be skipped by the local refresh");
    }

    [Fact]
    public void Platform_Contexts_Are_Migrated_First_In_The_Documented_Order()
    {
        foreach (var provider in DatabaseProviders.Supported)
        {
            ModuleContext.Discover(provider).Take(3).Select(module => module.Name)
                .Should().Equal("ControlPlane", "IAM", "Shared");
        }
    }
}

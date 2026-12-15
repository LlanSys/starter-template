using Microsoft.EntityFrameworkCore;
using ST.Persistence.Features.ControlPlane.DataContext;

namespace ST.DatabaseTools;

/// <summary>
/// A bounded context whose migrations the local workflow applies. Contexts are discovered from the persistence
/// assembly, so a new module needs no registration here.
/// </summary>
internal sealed record ModuleContext(string Name, Type ContextType)
{
    private const string FeaturesSegment = ".Features.";

    // The platform baseline has a documented order. Other modules own separate schemas and follow by name.
    private static readonly string[] PlatformOrder = ["ControlPlane", "IAM", "Shared"];

    public bool IsPlatform => PlatformOrder.Contains(Name, StringComparer.Ordinal);

    public string HistoryTable => "__EFMigrationsHistory_" + Name;

    public string ConnectionName => Name + "Connection";

    public static IReadOnlyList<ModuleContext> Discover(string provider)
    {
        var suffix = provider + "DBContext";
        var contexts = typeof(ControlPlaneDBContext).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                && typeof(DbContext).IsAssignableFrom(type)
                && type.Name.EndsWith(suffix, StringComparison.Ordinal))
            .Select(type => new ModuleContext(FeatureName(type), type))
            .OrderBy(context => context.IsPlatform ? Array.IndexOf(PlatformOrder, context.Name) : PlatformOrder.Length)
            .ThenBy(context => context.Name, StringComparer.Ordinal)
            .ToArray();

        return contexts.Length > 0
            ? contexts
            : throw new LocalDatabaseOperationException($"No database contexts were found for provider '{provider}'.");
    }

    // ST.Persistence.Features.{Context}.DataContext names the context, its history table and its connection.
    private static string FeatureName(Type type)
    {
        var name = type.Namespace ?? string.Empty;
        var start = name.IndexOf(FeaturesSegment, StringComparison.Ordinal);

        return start >= 0
            ? name[(start + FeaturesSegment.Length)..].Split('.')[0]
            : throw new LocalDatabaseOperationException($"{type.Name} must live under a Features/{{Context}} namespace.");
    }
}

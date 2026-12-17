using System.Text.Json;

namespace ST.Tests.Architecture.Guardrails;

/// <summary>Reads the bounded-context registry that drives the data-ownership rules.</summary>
internal static class BoundedContextRegistry
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    internal static string Path => System.IO.Path.Combine(AssemblyReferences.RepoRoot, "docs", "architecture", "bounded-contexts.json");

    internal static IReadOnlyList<BoundedContext> Read() => Parse(File.ReadAllText(Path));

    internal static IReadOnlyList<BoundedContext> Parse(string json) =>
        JsonSerializer.Deserialize<RegistryFile>(json, Options)?.Contexts ?? [];

    internal static string[] PlatformNames(IEnumerable<BoundedContext> contexts) =>
        [.. contexts.Where(c => c.IsPlatform).Select(c => c.Name)];

    private sealed record RegistryFile(List<BoundedContext> Contexts);
}

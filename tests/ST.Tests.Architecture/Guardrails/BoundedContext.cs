namespace ST.Tests.Architecture.Guardrails;

/// <summary>One bounded context in docs/architecture/bounded-contexts.json.</summary>
/// <param name="Name">The context folder name under Features, such as IAM.</param>
/// <param name="Kind">"platform" (kept by the template) or "product" (added by a clone).</param>
/// <param name="DbContext">The context's DbContext type name; it is the only door to the context's tables.</param>
internal sealed record BoundedContext(string Name, string Kind, string DbContext)
{
    internal bool IsPlatform => string.Equals(Kind, "platform", StringComparison.Ordinal);
}

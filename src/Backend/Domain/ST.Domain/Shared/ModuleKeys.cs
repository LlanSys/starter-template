namespace ST.Domain.Shared;

/// <summary>
/// Module keys have one stored form: trimmed and lowercase, as in the deployed module manifest ("core", "iam", "payments").
/// Every entity that stores a module key normalizes it here, so a role made from a template, the tenant's assigned
/// modules and the module catalogue always hold the same text. Compare keys with <see cref="StringComparison.OrdinalIgnoreCase"/>
/// in memory; in database queries, compare against <see cref="Normalize"/>d values.
/// </summary>
public static class ModuleKeys
{
    public static string Normalize(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.Trim().ToLowerInvariant();
    }

    public static string? NormalizeOptional(string? key) => string.IsNullOrWhiteSpace(key) ? null : Normalize(key);
}

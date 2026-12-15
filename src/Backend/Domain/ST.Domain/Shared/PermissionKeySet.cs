namespace ST.Domain.Shared;

/// <summary>Gives a list of permission keys its one stored form: trimmed, lowercase, without blanks or repeats.</summary>
public static class PermissionKeySet
{
    public static string[] Normalize(IEnumerable<string>? keys)
    {
        return (keys ?? [])
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Select(key => key.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }
}

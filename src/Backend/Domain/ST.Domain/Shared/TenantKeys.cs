namespace ST.Domain.Shared;

/// <summary>
/// A tenant's identifier (URL slug) and host name are machine keys with one stored form: trimmed and lowercase
/// (a host name also loses a trailing root dot). <see cref="Features.ControlPlane.Tenants.Entities.Tenant"/> normalizes
/// them in its setters, so every write is canonical. Database queries compare against values normalized here and never
/// change case in the query: a case change defeats the index, and database providers differ in whether they ignore case.
/// </summary>
public static class TenantKeys
{
    public static string NormalizeIdentifier(string identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        return identifier.Trim().ToLowerInvariant();
    }

    public static string NormalizeHostName(string hostName)
    {
        ArgumentNullException.ThrowIfNull(hostName);
        return hostName.Trim().TrimEnd('.').ToLowerInvariant();
    }

    /// <summary>
    /// True when <paramref name="hostName"/>, once normalized, is an ASCII DNS name (letters, digits, hyphens and dots,
    /// no empty label). Internationalized names must be given in their ASCII (punycode) form.
    /// </summary>
    public static bool IsValidHostName(string? hostName)
    {
        if (string.IsNullOrWhiteSpace(hostName))
        {
            return false;
        }

        var normalized = NormalizeHostName(hostName);

        if (normalized.Length is 0 or > 253)
        {
            return false;
        }

        foreach (var label in normalized.Split('.'))
        {
            if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-')
            {
                return false;
            }

            foreach (var character in label)
            {
                if (character is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
                {
                    return false;
                }
            }
        }

        return true;
    }
}

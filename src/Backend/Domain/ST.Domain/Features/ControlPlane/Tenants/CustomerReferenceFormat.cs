using System.Globalization;
using System.Text.RegularExpressions;
using ST.Domain.Shared;

namespace ST.Domain.Features.ControlPlane.Tenants;

/// <summary>
/// Customer references read as product-year-number-check, for example ST00-26-00042-50: the product the customer first
/// joined, the year they joined, their number in that product and two check digits that catch typing mistakes.
/// The product code keeps numbers from different products apart; the number comes from a database sequence.
/// </summary>
public static partial class CustomerReferenceFormat
{
    public const int MaxNumber = 99999;

    public static string Create(DateTimeOffset joined, long number)
    {
        return Create(ProductIdentity.ProductCode, joined, number);
    }

    public static string Create(string productCode, DateTimeOffset joined, long number)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productCode);
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(number, MaxNumber);

        var year = joined.UtcDateTime.Year % 100;

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{productCode}-{year:00}-{number:00000}-{CheckDigits(productCode, year, number):00}");
    }

    public static bool IsValid(string? reference)
    {
        var match = Pattern().Match(reference ?? string.Empty);

        return match.Success
            && CheckDigits(match.Groups["code"].Value, Number(match, "year"), Number(match, "number")) == Number(match, "check");
    }

    /// <summary>True when this product issued the reference, rather than another product.</summary>
    public static bool IsIssuedHere(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return reference.StartsWith(ProductIdentity.ProductCode + "-", StringComparison.Ordinal);
    }

    /// <summary>The product code as a number modulo 97, letters counting from A = 10. Migrations use it to build references in SQL.</summary>
    public static int ProductCodeRemainder(string productCode)
    {
        ArgumentNullException.ThrowIfNull(productCode);
        var remainder = 0;

        foreach (var character in productCode)
        {
            remainder = char.IsAsciiDigit(character)
                ? ((remainder * 10) + (character - '0')) % 97
                : ((remainder * 100) + (character - 'A' + 10)) % 97;
        }

        return remainder;
    }

    // ISO 7064 MOD 97-10, the check used by IBANs.
    private static long CheckDigits(string productCode, long year, long number)
    {
        var value = (ProductCodeRemainder(productCode) * 10_000_000L) + (year * 100_000L) + number;

        return 98 - (value * 100 % 97);
    }

    private static long Number(Match match, string group)
    {
        return long.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex("^(?<code>[A-Z][A-Z0-9]{0,7}[0-9]{2})-(?<year>[0-9]{2})-(?<number>[0-9]{5})-(?<check>[0-9]{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}

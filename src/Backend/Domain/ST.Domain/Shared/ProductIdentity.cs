using System.Globalization;

namespace ST.Domain.Shared;

/// <summary>
/// The product's short technical prefix (for example <c>ST</c>), read from this assembly's root namespace.
/// rename-template.ps1 renames namespaces, so values built from this follow a rename automatically;
/// a hard-coded prefix string would not.
/// </summary>
public static class ProductIdentity
{
    public static readonly string Prefix = typeof(ProductIdentity).Namespace!.Split('.')[0];

    /// <summary>This product's number in the vendor's product list, set by rename-template.ps1. It is never reused; 0 is the template.</summary>
    public const int ProductNumber = 0;

    /// <summary>The prefix and product number, for example LS02. Products that share initials still have different codes.</summary>
    public static readonly string ProductCode = string.Create(CultureInfo.InvariantCulture, $"{Prefix}{ProductNumber:00}");
}

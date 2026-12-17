using ST.Tests.Architecture.Features.ProductProbe;

namespace ST.Tests.Architecture.Features.BoundaryProbe;

/// <summary>Uses a stand-in product feature, used to prove the IAM independence rule detects one.</summary>
internal static class ProductFeatureUseProbe
{
    internal static string Name(ProductThing thing)
    {
        return thing.Name;
    }
}

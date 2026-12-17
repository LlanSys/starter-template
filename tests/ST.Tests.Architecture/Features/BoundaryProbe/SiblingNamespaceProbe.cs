namespace ST.Tests.Architecture.Features.BoundaryProbe
{
    /// <summary>
    /// Uses namespaces that only share a prefix with IAM (IAMX). The boundary rules match whole namespaces, so they
    /// must not report it.
    /// </summary>
    internal static class SiblingNamespaceProbe
    {
        internal static object[] Create()
        {
            return [new ST.Domain.Features.IAMX.Users.Entities.SiblingEntity(), new ST.Persistence.Features.IAMX.SiblingStore()];
        }
    }
}

namespace ST.Domain.Features.IAMX.Users.Entities
{
    internal sealed class SiblingEntity;
}

namespace ST.Persistence.Features.IAMX
{
    internal sealed class SiblingStore;
}

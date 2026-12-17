using ST.Domain.Features.IAM.Users.Entities;
using ST.Persistence.Features.IAM.DataContext;

namespace ST.Tests.Architecture.Features.BoundaryProbe;

/// <summary>Deliberate uses of IAM internals, used to prove the IAM ownership rule detects them.</summary>
internal static class IamEntityProbe
{
    internal static string? UserName(AppUser user)
    {
        return user.UserName;
    }
}

/// <summary>Uses IAM persistence: another context's DbContext.</summary>
internal static class IamPersistenceProbe
{
    internal static object? Resolve(IServiceProvider services)
    {
        return services.GetService(typeof(IamDBContext));
    }
}

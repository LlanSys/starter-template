namespace ST.Infrastructure.Features.IAM.ExternalSignIn.Services;

/// <summary>Directory keys are stored lower-case: a Microsoft <c>tid</c> GUID or a Google <c>hd</c> domain.</summary>
internal static class SignInDirectoryKey
{
    internal static string Normalize(string directoryKey)
    {
        return directoryKey.Trim().ToLowerInvariant();
    }
}

namespace ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;

/// <summary>The binding link, shown once. Only its hash is stored.</summary>
public sealed record SignInBindingLinkResponse(Guid RequestId, string Link, DateTimeOffset ExpiresAt);

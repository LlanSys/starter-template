namespace ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;

/// <summary>A binding link that has been created but not used, revoked or expired yet.</summary>
public sealed record SignInBindingRequestResponse(Guid Id, string Provider, DateTimeOffset RequestedAt, DateTimeOffset ExpiresAt);

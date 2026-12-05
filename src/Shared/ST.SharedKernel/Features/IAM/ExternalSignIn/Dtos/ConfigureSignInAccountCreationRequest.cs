namespace ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;

/// <summary>
/// Whether people from a bound directory who have no account get one on first sign-in. <see cref="RoleId"/> is
/// required when <see cref="AutoJoin"/> is true and ignored otherwise.
/// </summary>
public sealed record ConfigureSignInAccountCreationRequest(bool AutoJoin, string? RoleId);

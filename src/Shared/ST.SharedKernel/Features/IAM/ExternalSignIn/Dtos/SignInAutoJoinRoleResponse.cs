namespace ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;

/// <summary>A role that may be given to accounts created on first sign-in.</summary>
public sealed record SignInAutoJoinRoleResponse(string Id, string Name);

namespace ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;

/// <summary>
/// A bound Microsoft directory or Google domain. The directory key itself is not shown. When <see cref="AutoJoin"/>
/// is true, people from it who have no account get one with <see cref="AutoJoinRoleName"/> on first sign-in.
/// </summary>
public sealed record SignInBindingResponse(Guid Id, string Provider, string DirectoryLabel, DateTimeOffset BoundAt,
    bool AutoJoin = false, string? AutoJoinRoleId = null, string? AutoJoinRoleName = null);

namespace ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;

/// <summary>A bound Microsoft directory or Google domain. The directory key itself is not shown.</summary>
public sealed record SignInBindingResponse(Guid Id, string Provider, string DirectoryLabel, DateTimeOffset BoundAt);

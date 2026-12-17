namespace ST.SharedKernel.Features.IAM.Users.Dtos;

public sealed record ValidatePasswordResetLinkRequest(string Email, string Token);

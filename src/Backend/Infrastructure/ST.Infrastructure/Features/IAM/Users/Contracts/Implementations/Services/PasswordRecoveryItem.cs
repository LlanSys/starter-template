namespace ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;

/// <summary>A recovery request waiting for delivery. It holds a typed email, so never log it.</summary>
internal sealed record PasswordRecoveryItem(Guid TenantId, string Email);

using System;

namespace ST.SharedKernel.Features.IAM.Users.Dtos;

/// <summary>
/// One of the signed-in user's passkeys. <see cref="Domain"/> is the relying-party domain it was registered for, or
/// null when it predates recording. <see cref="IsUsableHere"/> is false when it was registered for another domain or
/// has none recorded, so it cannot sign in at this address and can be removed.
/// </summary>
public record PasskeyResponse(
    Guid Id,
    string DisplayName,
    DateTimeOffset CreatedAt,
    string? Domain,
    bool IsUsableHere);

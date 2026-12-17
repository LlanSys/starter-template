namespace ST.SharedKernel.Features.IAM.Users.Dtos;

/// <summary>
/// Minimal staff directory entry: an active workspace account's identifier, name and email only. <see cref="Invited"/>
/// is true while the person has not accepted their invitation yet.
/// </summary>
public sealed record DirectoryUserResponse(string Id, string DisplayName, string? Email, bool Invited = false);

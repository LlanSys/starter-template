using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Features.IAM.Users.Enums;

namespace ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;

/// <summary>
/// The one lookup for what a person types in "Username or email", shared by password and passkey sign-in so both
/// always resolve the same account.
/// </summary>
internal static class HumanAccountLookup
{
    /// <summary>
    /// Finds the human account for the typed text: an exact user name first (ignoring case), otherwise an email
    /// (ignoring case). The workspace query filter still applies. If the text matches more than one visible account,
    /// no account is returned, so the sign-in fails rather than reach the wrong account.
    /// </summary>
    public static async Task<AppUser?> FindHumanAccountAsync(
        this UserManager<AppUser> userManager,
        string? typed,
        CancellationToken cancellationToken,
        bool includePasskeys = false)
    {
        if (string.IsNullOrWhiteSpace(typed))
        {
            return null;
        }

        var accounts = userManager.Users.Where(u => u.Kind == AccountKind.Human);

        if (includePasskeys)
        {
            accounts = accounts.Include(u => u.Fido2Credentials);
        }

        var normalizedName = userManager.NormalizeName(typed.Trim());
        var byUserName = await accounts
            .Where(u => u.NormalizedUserName == normalizedName)
            .Take(2)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (byUserName.Count > 0)
        {
            return byUserName.Count == 1 ? byUserName[0] : null;
        }

        var normalizedEmail = userManager.NormalizeEmail(typed.Trim());
        var byEmail = await accounts
            .Where(u => u.NormalizedEmail == normalizedEmail)
            .Take(2)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return byEmail.Count == 1 ? byEmail[0] : null;
    }
}

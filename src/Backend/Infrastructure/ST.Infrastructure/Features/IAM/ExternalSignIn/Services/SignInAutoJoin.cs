using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ST.Application.Features.IAM.Users.Commands;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.ExternalSignIn.Enums;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Logging;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn;
using ST.SharedKernel.Features.Shared.Common.Enums;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.Services;

/// <summary>
/// Creates an account on first sign-in for a person from a directory whose binding allows it. The account goes
/// through normal admission (<c>TenantUserStore</c>: per-workspace lock, seat limit, Human kind), gets the binding's
/// low-privilege role and is linked by the provider identity key. Accounts are never found or linked by email: an
/// existing account with the same email has to connect the provider itself.
/// </summary>
internal sealed class SignInAutoJoin(
    IIamUnitOfWork iam,
    UserManager<AppUser> users,
    AutoJoinRoles roles,
    ICurrentTenantProvider tenant,
    TimeProvider clock,
    ILogger<SignInAutoJoin> logger)
{
    internal const string Actor = "sign-in:auto-join";
    private const int NameLength = 100;

    /// <summary>Returns null when the directory doesn't allow auto-join, so the caller keeps its usual refusal.</summary>
    internal async Task<AppResponse<AppUser>?> JoinAsync(ProcessSsoLoginCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.DirectoryKey) || tenant.TenantId == Guid.Empty)
        {
            return null;
        }

        var key = SignInDirectoryKey.Normalize(command.DirectoryKey);
        var binding = await iam.SignInBindingRepository.FirstOrDefaultAsync(item => item.Provider == command.Provider
            && item.DirectoryKey == key && item.AccountCreation == SignInAccountCreation.AutoJoin, cancellationToken)
            .ConfigureAwait(false);

        if (binding is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(command.VerifiedEmail))
        {
            return Refused(ExternalSignInErrors.UnprovenEmail,
                "Your account provider doesn't confirm your email address, so an account can't be created for you. Ask your administrator for an invitation.",
                binding.Id, "email not proven");
        }

        if (await roles.FindEligibleAsync(binding.AutoJoinRoleId, cancellationToken).ConfigureAwait(false) is not { } role)
        {
            // The role was deleted or gained an administrative permission after it was chosen.
            return Refused(ExternalSignInErrors.Identity, "Accounts can't be created automatically right now. Ask your administrator.",
                binding.Id, "auto-join role no longer eligible");
        }

        var email = command.VerifiedEmail.Trim();
        if (await users.FindByEmailAsync(email).ConfigureAwait(false) is not null)
        {
            return ExistingAccount(binding.Id);
        }

        var now = clock.GetUtcNow();
        var (firstName, lastName) = Names(command, email);
        var account = AppUser.CreateAccount(now, tenant.TenantId, email, firstName, lastName, email, null, Actor);
        account.IsActive = true;
        account.EmailConfirmed = true;
        account.ActivatedAt = now;
        account.ActivatedBy = Actor;

        try
        {
            await iam.ExecuteInTransactionAsync(async () =>
            {
                var created = await users.CreateAsync(account).ConfigureAwait(false);
                if (!created.Succeeded)
                {
                    throw new AutoJoinRefusedException(created.Errors.Any(error => error.Code == "TenantAccountLimitReached")
                        ? ExternalSignInErrors.Seats : ExternalSignInErrors.ExistingAccount);
                }

                Ensure(await users.AddToRoleAsync(account, role.Name).ConfigureAwait(false));
                Ensure(await users.AddLoginAsync(account, new UserLoginInfo(command.Provider, command.ProviderKey, command.Provider))
                    .ConfigureAwait(false));

                var profile = AppUserProfile.Create(now, account.Id, null, null, email, Actor);
                await iam.AppUserProfileRepository.CreateAsync(profile, cancellationToken).ConfigureAwait(false);
                await iam.CompleteAsync(cancellationToken).ConfigureAwait(false);
                account.RaiseAppUserCreatedEvent(now);
                return true;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (AutoJoinRefusedException refused) when (refused.Code == ExternalSignInErrors.Seats)
        {
            return Refused(ExternalSignInErrors.Seats, "This workspace has reached its user limit. Ask your administrator to free a seat.",
                binding.Id, "no free seats");
        }
        catch (AutoJoinRefusedException)
        {
            return ExistingAccount(binding.Id);
        }
        catch (DbUpdateException exception) when (SignInBindingPersistence.IsUniqueViolation(exception))
        {
            // Two first sign-ins raced; the other one created the account or link.
            return ExistingAccount(binding.Id);
        }

        SecurityLogDefinitions.LogSecurityEvent(logger, "AccountAutoJoined", account.Id,
            $"{command.Provider} sign-in created account {account.Id} in workspace {account.TenantId} through binding {binding.Id} with role {role.Id}");

        return AppResponses.Success(account);
    }

    private AppResponse<AppUser> ExistingAccount(Guid bindingId)
    {
        return Refused(ExternalSignInErrors.ExistingAccount,
            "An account with your email address already exists. Sign in with your usual method, then connect this provider in account security.",
            bindingId, "an account with this email exists");
    }

    private AppResponse<AppUser> Refused(string code, string message, Guid bindingId, string reason)
    {
        SecurityLogDefinitions.LogSecurityEvent(logger, "AccountAutoJoinRefused", Actor,
            $"Binding {bindingId} in workspace {tenant.TenantId}: {reason}");
        return AppResponses.Failure<AppUser>(new AppError(ErrorType.BusinessRule, code, message));
    }

    /// <summary>
    /// Google sends given and family names. Microsoft sends a display name unless the optional name claims are
    /// configured. The email's local part fills anything missing; people can correct their name afterwards.
    /// </summary>
    internal static (string FirstName, string LastName) Names(ProcessSsoLoginCommand command, string email)
    {
        var first = Clean(command.GivenName);
        var last = Clean(command.FamilyName);
        var display = Clean(command.DisplayName)?.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        first ??= display?.Length > 0 ? display[0] : null;
        last ??= display?.Length > 1 ? display[1] : null;
        first ??= email[..Math.Max(email.IndexOf('@', StringComparison.Ordinal), 1)];
        last ??= "-";

        return (Limit(first), Limit(last));
    }

    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static string Limit(string value)
    {
        return value.Length <= NameLength ? value : value[..NameLength];
    }

    private static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("The new account's role or provider link could not be saved.");
        }
    }

    private sealed class AutoJoinRefusedException(string code) : Exception(code)
    {
        public string Code { get; } = code;
    }
}

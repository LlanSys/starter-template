namespace ST.Application.Features.IAM.Users.Contracts.Interfaces;

/// <summary>
/// Single-actor form of the one definition of "an active person" (see <c>ActiveHumanAccount</c> in Infrastructure). A person
/// counts when, in the current workspace, the account is a human account that is active, not deleted, has a confirmed email,
/// has two-factor enabled, has finished administrator setup if it was invited as an administrator, is not locked out and is
/// not a support-grant or demo-workspace account.
/// </summary>
public interface IActiveHumanAccount
{
    Task<bool> IsEligibleAsync(string actorId, CancellationToken cancellationToken);
}

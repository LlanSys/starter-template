using ST.SharedKernel.Dtos.Common;

namespace ST.Application.Features.IAM.Users.Contracts.Interfaces;

/// <summary>
/// Maker-checker guard for one command: the person who approves, releases or posts must be someone other than every person who
/// prepared or earlier approved the same item, and must still be an active person (<see cref="IActiveHumanAccount"/>).
/// See docs/development/maker-checker.md for when a command needs it.
/// </summary>
public interface IApprovalIndependence
{
    /// <summary>
    /// Returns null when <paramref name="approverId"/> may approve, otherwise the error to return from the handler:
    /// <c>APPROVAL_NOT_INDEPENDENT</c> when the approver equals any listed prior actor, or <c>APPROVER_NOT_ELIGIBLE</c> when the
    /// approver is not an active person of the current workspace. Null, blank and system prior actors are ignored.
    /// </summary>
    Task<AppError?> CheckAsync(string approverId, IEnumerable<string?> priorActors, CancellationToken cancellationToken);
}

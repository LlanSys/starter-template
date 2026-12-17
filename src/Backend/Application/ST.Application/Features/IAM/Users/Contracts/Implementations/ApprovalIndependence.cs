using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Domain.Shared.Contracts.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.Shared.Common.Enums;
using ST.SharedKernel.Dtos.Utilities;

namespace ST.Application.Features.IAM.Users.Contracts.Implementations;

internal sealed class ApprovalIndependence(IActiveHumanAccount accounts) : IApprovalIndependence
{
    public async Task<AppError?> CheckAsync(string approverId, IEnumerable<string?> priorActors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(priorActors);

        if (string.IsNullOrWhiteSpace(approverId))
        {
            return NotEligible();
        }

        // Independence is checked first: it needs no query and is the more useful answer for someone who did the earlier step.
        var sameAsPrior = priorActors.Any(prior => !string.IsNullOrWhiteSpace(prior)
            && !string.Equals(prior, ICurrentActorProvider.SystemActor, StringComparison.Ordinal)
            && string.Equals(prior, approverId, StringComparison.OrdinalIgnoreCase));

        if (sameAsPrior)
        {
            return new AppError(ErrorType.Forbidden, ErrorCodes.ApprovalNotIndependent,
                "This needs a different person from the one who prepared or earlier approved it.");
        }

        return await accounts.IsEligibleAsync(approverId, cancellationToken).ConfigureAwait(false) ? null : NotEligible();
    }

    private static AppError NotEligible()
    {
        return new AppError(ErrorType.Forbidden, ErrorCodes.ApproverNotEligible,
            "Only an active person with a confirmed email and two-factor sign-in can approve this.");
    }
}

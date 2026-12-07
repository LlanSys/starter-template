using ST.Domain.Features.ControlPlane.Contracts;
using ST.Domain.Features.ControlPlane.Tenants;

namespace ST.Infrastructure.Features.ControlPlane.Tenants.CommandHandlers;

internal static class CustomerReferenceCheck
{
    /// <summary>Explains why a typed reference cannot be used, or returns null when it can.</summary>
    public static async Task<string?> FindProblemAsync(IControlPlaneUnitOfWork unitOfWork, string reference, CancellationToken cancellationToken)
    {
        var normalized = reference.Trim().ToUpperInvariant();

        if (!CustomerReferenceFormat.IsValid(normalized))
        {
            return "This customer reference is not valid. Check it for typing mistakes.";
        }

        // Accepting a number this product has not issued yet would let a later customer receive the same one.
        if (CustomerReferenceFormat.IsIssuedHere(normalized)
            && !await unitOfWork.Tenants.AnyAsync(tenant => tenant.CustomerReference == normalized, cancellationToken).ConfigureAwait(false))
        {
            return "No customer has this reference.";
        }

        return null;
    }
}

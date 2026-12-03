using ST.Domain.Features.IAM.Contracts;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.QueryHandlers;

/// <summary>Reads the active bindings and pending links of the workspace the unit of work is scoped to.</summary>
internal static class SignInBindingListing
{
    internal static async Task<SignInBindingsResponse> ReadAsync(IIamUnitOfWork unitOfWork, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var bindings = await unitOfWork.SignInBindingRepository.ListAsync(query => query
            .OrderBy(binding => binding.BoundAt)
            .Select(binding => new SignInBindingResponse(binding.Id, binding.Provider, binding.DirectoryLabel, binding.BoundAt)),
            cancellationToken).ConfigureAwait(false);

        var pending = await unitOfWork.SignInBindingRequestRepository.ListAsync(query => query
            .Where(request => request.ConsumedAt == null && request.ExpiresAt > now)
            .OrderByDescending(request => request.RequestedAt)
            .Select(request => new SignInBindingRequestResponse(request.Id, request.Provider, request.RequestedAt, request.ExpiresAt)),
            cancellationToken).ConfigureAwait(false);

        return new SignInBindingsResponse(bindings, pending);
    }
}

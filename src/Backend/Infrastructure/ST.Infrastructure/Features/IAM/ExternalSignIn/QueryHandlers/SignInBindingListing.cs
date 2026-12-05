using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.ExternalSignIn.Enums;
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
            .Select(binding => new SignInBindingResponse(binding.Id, binding.Provider, binding.DirectoryLabel, binding.BoundAt,
                binding.AccountCreation == SignInAccountCreation.AutoJoin, binding.AutoJoinRoleId, null)),
            cancellationToken).ConfigureAwait(false);

        var roleIds = bindings.Where(binding => binding.AutoJoinRoleId is not null).Select(binding => binding.AutoJoinRoleId!)
            .Distinct().ToArray();
        var roles = roleIds.Length == 0 ? [] : await unitOfWork.RoleRepository.ListAsync(query => query
            .Where(role => roleIds.Contains(role.Id)).Select(role => new { role.Id, role.Name }), cancellationToken).ConfigureAwait(false);
        var roleNames = roles.ToDictionary(role => role.Id, role => role.Name);
        bindings = bindings.Select(binding => binding with
        {
            AutoJoinRoleName = binding.AutoJoinRoleId is null ? null : roleNames.GetValueOrDefault(binding.AutoJoinRoleId)
        }).ToList();

        var pending = await unitOfWork.SignInBindingRequestRepository.ListAsync(query => query
            .Where(request => request.ConsumedAt == null && request.ExpiresAt > now)
            .OrderByDescending(request => request.RequestedAt)
            .Select(request => new SignInBindingRequestResponse(request.Id, request.Provider, request.RequestedAt, request.ExpiresAt)),
            cancellationToken).ConfigureAwait(false);

        return new SignInBindingsResponse(bindings, pending);
    }
}

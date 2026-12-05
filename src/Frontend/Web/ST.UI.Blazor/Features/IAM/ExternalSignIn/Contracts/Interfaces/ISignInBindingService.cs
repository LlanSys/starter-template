using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;
using ST.SharedKernel.Features.IAM.Users.Dtos;

namespace ST.UI.Blazor.Features.IAM.ExternalSignIn.Contracts.Interfaces;

/// <summary>Microsoft directories and Google domains bound to a workspace for sign-in.</summary>
public interface ISignInBindingService
{
    Task<AppResponse<SignInBindingsResponse>> GetBindingsAsync(CancellationToken cancellationToken = default);

    Task<AppResponse<SsoProviderResponse[]>> GetProvidersAsync(CancellationToken cancellationToken = default);

    Task<AppResponse<SignInBindingLinkResponse>> CreateLinkAsync(string provider, CancellationToken cancellationToken = default);

    Task<AppResponse<bool>> RevokeLinkAsync(Guid requestId, CancellationToken cancellationToken = default);

    Task<AppResponse<bool>> RemoveAsync(Guid bindingId, CancellationToken cancellationToken = default);

    Task<AppResponse<IReadOnlyList<SignInAutoJoinRoleResponse>>> GetAutoJoinRolesAsync(CancellationToken cancellationToken = default);

    Task<AppResponse<bool>> ConfigureAccountCreationAsync(Guid bindingId, bool autoJoin, string? roleId,
        CancellationToken cancellationToken = default);

    Task<AppResponse<SignInBindingsResponse>> GetWorkspaceBindingsAsync(Guid tenantId, CancellationToken cancellationToken = default);

    Task<AppResponse<bool>> ReleaseAsync(Guid tenantId, Guid bindingId, string reason, CancellationToken cancellationToken = default);
}

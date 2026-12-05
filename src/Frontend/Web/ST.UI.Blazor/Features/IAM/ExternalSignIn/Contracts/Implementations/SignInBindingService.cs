using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using ST.UI.Blazor.Features.IAM.ExternalSignIn.Contracts.Interfaces;
using ST.UI.Blazor.Features.Shared.BackendApi.Contracts.Interfaces;

namespace ST.UI.Blazor.Features.IAM.ExternalSignIn.Contracts.Implementations;

internal sealed class SignInBindingService(IBackendApiClient client) : ISignInBindingService
{
    private const string BindingsPath = "api/v1/iam/sign-in/bindings";
    private const string Unavailable = "The sign-in directory service is unavailable. Please try again.";

    public Task<AppResponse<SignInBindingsResponse>> GetBindingsAsync(CancellationToken cancellationToken = default)
    {
        return client.SendAsync<SignInBindingsResponse>(HttpMethod.Get, BindingsPath,
            unavailableMessage: Unavailable, cancellationToken: cancellationToken);
    }

    public Task<AppResponse<SsoProviderResponse[]>> GetProvidersAsync(CancellationToken cancellationToken = default)
    {
        return client.SendAsync<SsoProviderResponse[]>(HttpMethod.Get, "api/v1/iam/auth/sso/providers",
            requiresAuthentication: false, unavailableMessage: Unavailable, cancellationToken: cancellationToken);
    }

    public Task<AppResponse<SignInBindingLinkResponse>> CreateLinkAsync(string provider, CancellationToken cancellationToken = default)
    {
        return client.SendAsync<SignInBindingLinkResponse>(HttpMethod.Post, $"{BindingsPath}/requests",
            new CreateSignInBindingRequest(provider), unavailableMessage: Unavailable, cancellationToken: cancellationToken);
    }

    public Task<AppResponse<bool>> RevokeLinkAsync(Guid requestId, CancellationToken cancellationToken = default)
    {
        return client.SendAsync<bool>(HttpMethod.Delete, $"{BindingsPath}/requests/{requestId:D}",
            unavailableMessage: Unavailable, cancellationToken: cancellationToken);
    }

    public Task<AppResponse<bool>> RemoveAsync(Guid bindingId, CancellationToken cancellationToken = default)
    {
        return client.SendAsync<bool>(HttpMethod.Delete, $"{BindingsPath}/{bindingId:D}",
            unavailableMessage: Unavailable, cancellationToken: cancellationToken);
    }

    public Task<AppResponse<IReadOnlyList<SignInAutoJoinRoleResponse>>> GetAutoJoinRolesAsync(CancellationToken cancellationToken = default)
    {
        return client.SendAsync<IReadOnlyList<SignInAutoJoinRoleResponse>>(HttpMethod.Get, $"{BindingsPath}/auto-join-roles",
            unavailableMessage: Unavailable, cancellationToken: cancellationToken);
    }

    public Task<AppResponse<bool>> ConfigureAccountCreationAsync(Guid bindingId, bool autoJoin, string? roleId,
        CancellationToken cancellationToken = default)
    {
        return client.SendAsync<bool>(HttpMethod.Put, $"{BindingsPath}/{bindingId:D}/account-creation",
            new ConfigureSignInAccountCreationRequest(autoJoin, roleId), unavailableMessage: Unavailable,
            cancellationToken: cancellationToken);
    }

    public Task<AppResponse<SignInBindingsResponse>> GetWorkspaceBindingsAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        return client.SendAsync<SignInBindingsResponse>(HttpMethod.Get, PlatformPath(tenantId),
            unavailableMessage: Unavailable, cancellationToken: cancellationToken);
    }

    public Task<AppResponse<bool>> ReleaseAsync(Guid tenantId, Guid bindingId, string reason, CancellationToken cancellationToken = default)
    {
        return client.SendAsync<bool>(HttpMethod.Post, $"{PlatformPath(tenantId)}/{bindingId:D}/release",
            new ReleaseSignInBindingRequest(reason), unavailableMessage: Unavailable, cancellationToken: cancellationToken);
    }

    private static string PlatformPath(Guid tenantId)
    {
        return $"api/v1/control-plane/tenants/{tenantId:D}/sign-in-bindings";
    }
}

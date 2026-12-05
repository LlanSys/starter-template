using Microsoft.JSInterop;
using MudBlazor;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;
using ST.UI.Blazor.Components.Common;
using ST.UI.Blazor.Features.Shared.Messaging;

namespace ST.UI.Blazor.Features.IAM.ExternalSignIn.Pages;

/// <summary>
/// Admin Center page for the Microsoft directories and Google domains a workspace's people may sign in from. Creating a
/// link is the first binding gate; the directory itself comes from a signed sign-in when the link is used.
/// </summary>
public partial class AdminSignIn
{
    private readonly List<SignInBindingResponse> _bindings = [];
    private readonly List<SignInBindingRequestResponse> _pending = [];
    private readonly HashSet<string> _providers = new(StringComparer.Ordinal);
    private bool _loaded;
    private bool _providersLoaded;
    private bool _busy;
    private bool _isError;
    private string? _message;
    private SignInBindingLinkResponse? _newLink;
    private string _newLinkProvider = string.Empty;
    private SignInBindingResponse? _editing;
    private bool _autoJoin;
    private string? _roleId;
    private IReadOnlyList<SignInAutoJoinRoleResponse> _roles = [];

    private bool CanManage => AuthSession.HasPermission(SignInPermissions.Manage);

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        await LoadProvidersAsync();
        await LoadAsync();
        StateHasChanged();
    }

    private bool IsConfigured(string provider)
    {
        return _providers.Contains(provider);
    }

    private static string ProviderName(string provider)
    {
        return provider == ExternalSignInProviders.Google ? "Google" : "Microsoft";
    }

    private async Task LoadProvidersAsync()
    {
        var response = await Bindings.GetProvidersAsync();
        _providers.Clear();

        foreach (var provider in response.Data ?? [])
        {
            _providers.Add(provider.Scheme);
        }

        _providersLoaded = true;
    }

    private async Task LoadAsync()
    {
        var response = await Bindings.GetBindingsAsync();
        _bindings.Clear();
        _pending.Clear();

        if (response.IsSuccess && response.Data is { } data)
        {
            _bindings.AddRange(data.Bindings);
            _pending.AddRange(data.PendingRequests);
        }
        else
        {
            Show(response, "Could not load sign-in directories.");
        }

        _loaded = true;
    }

    private async Task CreateLinkAsync(string provider)
    {
        _busy = true;
        _message = null;

        try
        {
            var response = await Bindings.CreateLinkAsync(provider);

            if (!response.IsSuccess || response.Data is null)
            {
                Show(response, "Could not create a directory link.");
                return;
            }

            _newLink = response.Data;
            _newLinkProvider = provider;
            await LoadAsync();
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task CopyLinkAsync()
    {
        if (_newLink is null)
        {
            return;
        }

        try
        {
            await JS.InvokeVoidAsync("navigator.clipboard.writeText", _newLink.Link);
            SetMessage("Link copied.", isError: false);
        }
        catch (JSException)
        {
            // The browser refused clipboard access; the link stays visible in the read-only field to copy by hand.
            SetMessage("Your browser blocked copying. Select the link and copy it instead.", isError: true);
        }
    }

    internal static string AccountCreationText(SignInBindingResponse binding)
    {
        return binding.AutoJoin
            ? $"Account on first sign-in ({binding.AutoJoinRoleName ?? "role unavailable"})"
            : "Invitation only";
    }

    private async Task EditAccountCreationAsync(SignInBindingResponse binding)
    {
        _busy = true;
        _message = null;

        try
        {
            var roles = await Bindings.GetAutoJoinRolesAsync();

            if (!roles.IsSuccess)
            {
                Show(roles, "Could not load the roles for new accounts.");
                return;
            }

            _roles = roles.Data ?? [];
            _editing = binding;
            _autoJoin = binding.AutoJoin;
            _roleId = _roles.Any(role => role.Id == binding.AutoJoinRoleId) ? binding.AutoJoinRoleId : null;
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task SaveAccountCreationAsync()
    {
        if (_editing is not { } binding)
        {
            return;
        }

        if (_autoJoin)
        {
            var role = _roles.FirstOrDefault(item => item.Id == _roleId)?.Name ?? "the chosen role";
            var confirmed = await ConfirmAsync("Create Accounts On First Sign-In", "Turn On",
                $"Anyone from {binding.DirectoryLabel} who signs in will get an account with the {role} role. Each account uses a seat. This is logged for audit.");

            if (!confirmed)
            {
                return;
            }
        }

        _editing = null;
        await RunAsync(() => Bindings.ConfigureAccountCreationAsync(binding.Id, _autoJoin, _autoJoin ? _roleId : null),
            "New people setting saved.", "Could not save the new people setting.");
    }

    private async Task RemoveAsync(SignInBindingResponse binding)
    {
        var confirmed = await ConfirmAsync("Remove Directory", "Remove",
            $"Remove {binding.DirectoryLabel}? Once sign-in directories are enforced, people from it can no longer use {ProviderName(binding.Provider)} to sign in here. This is logged for audit.");

        if (!confirmed)
        {
            return;
        }

        await RunAsync(() => Bindings.RemoveAsync(binding.Id), "Directory removed.", "Could not remove the directory.");
    }

    private async Task RevokeAsync(SignInBindingRequestResponse request)
    {
        var confirmed = await ConfirmAsync("Revoke Link", "Revoke",
            $"Revoke this {ProviderName(request.Provider)} directory link? It can't be used afterwards. This is logged for audit.");

        if (!confirmed)
        {
            return;
        }

        await RunAsync(() => Bindings.RevokeLinkAsync(request.Id), "Link revoked.", "Could not revoke the link.");

        if (_newLink?.RequestId == request.Id)
        {
            _newLink = null;
        }
    }

    private async Task RunAsync(Func<Task<AppResponse<bool>>> action, string success, string failure)
    {
        _busy = true;
        _message = null;

        try
        {
            var response = await action();

            if (response.IsSuccess)
            {
                SetMessage(success, isError: false);
            }
            else
            {
                Show(response, failure);
            }

            await LoadAsync();
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task<bool> ConfirmAsync(string title, string confirmText, string message)
    {
        var parameters = new DialogParameters
        {
            { nameof(ConfirmDialog.Message), message },
            { nameof(ConfirmDialog.ConfirmText), confirmText }
        };

        var dialog = await Dialogs.ShowAsync<ConfirmDialog>(title, parameters,
            new DialogOptions { MaxWidth = MaxWidth.ExtraSmall, FullWidth = true, CloseOnEscapeKey = true });
        var result = await dialog.Result;
        return result is { Canceled: false };
    }

    private void Show<T>(AppResponse<T> response, string fallback)
    {
        SetMessage(UserMessageSanitizer.Normalize(response.Message, fallback), isError: true);
    }

    private void SetMessage(string message, bool isError)
    {
        _message = message;
        _isError = isError;
    }
}

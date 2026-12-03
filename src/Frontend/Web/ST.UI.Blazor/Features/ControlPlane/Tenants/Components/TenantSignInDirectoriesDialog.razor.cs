using Microsoft.AspNetCore.Components;
using MudBlazor;
using ST.SharedKernel.Features.ControlPlane;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;
using ST.UI.Blazor.Components.Common;
using ST.UI.Blazor.Features.Shared.Messaging;

namespace ST.UI.Blazor.Features.ControlPlane.Tenants.Components;

/// <summary>Platform staff view of a workspace's sign-in directories, with an audited release for disputes.</summary>
public partial class TenantSignInDirectoriesDialog
{
    private readonly List<SignInBindingResponse> _bindings = [];
    private SignInBindingResponse? _selected;
    private string _reason = string.Empty;
    private bool _loading = true;
    private bool _busy;
    private bool _isError;
    private string? _message;

    [CascadingParameter]
    public IMudDialogInstance MudDialog { get; set; } = default!;

    [Parameter]
    public Guid TenantId
    {
        get; set;
    }

    private bool CanRelease => AuthSession.HasPermission(PlatformPermissions.ReleaseSignInBinding);

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading = true;
        var response = await Bindings.GetWorkspaceBindingsAsync(TenantId);
        _bindings.Clear();

        if (response.IsSuccess && response.Data is { } data)
        {
            _bindings.AddRange(data.Bindings);
        }
        else
        {
            SetMessage(UserMessageSanitizer.Normalize(response.Message, "Could not load sign-in directories."), isError: true);
        }

        _loading = false;
    }

    private async Task ReleaseAsync()
    {
        if (_selected is null)
        {
            return;
        }

        var binding = _selected;
        var parameters = new DialogParameters
        {
            { nameof(ConfirmDialog.Message), $"Release {binding.DirectoryLabel} from this workspace? Its people can no longer sign in from it here once directories are enforced. Your reason is recorded." },
            { nameof(ConfirmDialog.ConfirmText), "Remove" }
        };

        var dialog = await Dialogs.ShowAsync<ConfirmDialog>("Release Directory", parameters,
            new DialogOptions { MaxWidth = MaxWidth.ExtraSmall, FullWidth = true, CloseOnEscapeKey = true });

        if (await dialog.Result is not { Canceled: false })
        {
            return;
        }

        _busy = true;

        try
        {
            var response = await Bindings.ReleaseAsync(TenantId, binding.Id, _reason.Trim());

            if (response.IsSuccess)
            {
                SetMessage("Directory released.", isError: false);
                _selected = null;
                _reason = string.Empty;
            }
            else
            {
                SetMessage(UserMessageSanitizer.Normalize(response.Message, "Could not release the directory."), isError: true);
            }

            await LoadAsync();
        }
        finally
        {
            _busy = false;
        }
    }

    private void SetMessage(string message, bool isError)
    {
        _message = message;
        _isError = isError;
    }
}

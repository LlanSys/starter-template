using ST.SharedKernel.Features.IAM.Users.Authorization;
using ST.SharedKernel.Features.IAM.Users.Mappings;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using ST.UI.Blazor.Features.Shared.Messaging;
using ST.UI.Blazor.Logging;
using ST.UI.Blazor.Features.IAM.Users.Contracts.Interfaces;

namespace ST.UI.Blazor.Features.IAM.Users.Contracts.Implementations;

internal sealed class AuthSession(IAuthService authService, ITokenStorage storage, ILogger<AuthSession> logger) : IAuthSession, IDisposable
{
    private readonly SemaphoreSlim _initializationLock = new(1, 1);

    public bool IsInitialized
    {
        get; private set;
    }

    public bool IsAuthenticated => CurrentUser?.IsAuthenticated != false && CurrentUser is not null;

    public event Action? AuthenticationChanged;
    private CurrentUserResponse? _currentUser;
    public CurrentUserResponse? CurrentUser
    {
        get => _currentUser;
        private set
        {
            _currentUser = value;
            AuthenticationChanged?.Invoke();
        }
    }

    public string? ProfilePictureDataUri
    {
        get; private set;
    }

    public string? PendingTwoFactorUserId
    {
        get; private set;
    }
    private string? _pendingTwoFactorToken;

    public bool HasPendingTwoFactorChallenge => !string.IsNullOrEmpty(PendingTwoFactorUserId) && !string.IsNullOrEmpty(_pendingTwoFactorToken);

    public string? LastError
    {
        get; private set;
    }


    public bool MfaEnrollmentRequired => CurrentUser?.MfaEnrollmentRequired == true;

    public bool PasswordChangeRequired => CurrentUser?.PasswordChangeRequired == true;

    public async Task InitializeAsync()
    {
        if (IsInitialized)
        {
            return;
        }

        await _initializationLock.WaitAsync().ConfigureAwait(false);

        try
        {
            if (IsInitialized)
            {
                return;
            }

            try
            {
                var (accessToken, _, _) = await storage.GetAsync().ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(accessToken))
                {
                    var currentUser = await authService.GetCurrentUserAsync().ConfigureAwait(false);

                    if (currentUser.IsSuccess)
                    {
                        CurrentUser = currentUser.Data;
                        LastError = null;

                        if (CurrentUser?.ProfilePictureUrl is not null)
                        {
                            var picture = await authService.GetProfilePictureAsync().ConfigureAwait(false);

                            if (picture.IsSuccess && picture.Data is not null)
                            {
                                ProfilePictureDataUri = $"data:{picture.Data.ContentType};base64,{Convert.ToBase64String(picture.Data.Content)}";
                            }
                        }
                    }
                    else
                    {
                        LastError = GetMeaningfulMessage(currentUser.Message, "Your saved session is no longer valid. Please sign in again.");

                        if (!currentUser.Error.IsServiceFailure())
                        {
                            await TryClearStorageAsync().ConfigureAwait(false);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                AuthSessionLogDefinitions.LogSessionInitializationFailed(logger, ex);
                CurrentUser = null;
                PendingTwoFactorUserId = null;
                _pendingTwoFactorToken = null;
                LastError = "We could not restore your previous session. Please sign in again.";
                await TryClearStorageAsync().ConfigureAwait(false);
            }

            IsInitialized = true;
        }
        finally
        {
            _initializationLock.Release();
        }
    }

    public async Task RefreshAsync()
    {
        await RefreshCurrentUserAsync(keepUserOnServiceFailure: true).ConfigureAwait(false);
        IsInitialized = true;
    }

    public async Task<AppResponse<LoginResponse>> SignInAsync(LoginRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var response = await authService.LoginAsync(request).ConfigureAwait(false);

        if (!response.IsSuccess || response.Data is null)
        {
            LastError = response.Message;
            return response;
        }

        if (response.Data.Requires2FA)
        {
            PendingTwoFactorUserId = response.Data.UserId;
            _pendingTwoFactorToken = response.Data.Token;
            CurrentUser = null;
            return response;
        }

        PendingTwoFactorUserId = null;
        _pendingTwoFactorToken = null;
        await RefreshCurrentUserAsync().ConfigureAwait(false);

        if (CurrentUser is null && response.Data.UserInfo is not null)
        {
            CurrentUser = response.Data.ToCurrentUserResponse();

            LastError = null;
        }

        return response;
    }

    public async Task<AppResponse<LoginResponse>> SignInWithPasskeyAsync(LoginWithPasskeyRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var response = await authService.LoginWithPasskeyAsync(request).ConfigureAwait(false);

        if (!response.IsSuccess || response.Data is null)
        {
            LastError = response.Message;
            return response;
        }

        if (response.Data.Requires2FA)
        {
            PendingTwoFactorUserId = response.Data.UserId;
            _pendingTwoFactorToken = response.Data.Token;
            CurrentUser = null;
            return response;
        }

        PendingTwoFactorUserId = null;
        _pendingTwoFactorToken = null;
        await RefreshCurrentUserAsync().ConfigureAwait(false);

        if (CurrentUser is null && response.Data.UserInfo is not null)
        {
            CurrentUser = response.Data.ToCurrentUserResponse();

            LastError = null;
        }

        return response;
    }

    public async Task<AppResponse<LoginResponse>> ExchangeSsoCodeAsync(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        var response = await authService.ExchangeSsoCodeAsync(code).ConfigureAwait(false);

        if (!response.IsSuccess || response.Data is null)
        {
            LastError = response.Message;
            return response;
        }

        if (response.Data.Requires2FA)
        {
            PendingTwoFactorUserId = response.Data.UserId;
            _pendingTwoFactorToken = response.Data.Token;
            CurrentUser = null;
            return response;
        }

        PendingTwoFactorUserId = null;
        _pendingTwoFactorToken = null;
        await RefreshCurrentUserAsync().ConfigureAwait(false);

        if (CurrentUser is null && response.Data.UserInfo is not null)
        {
            CurrentUser = response.Data.ToCurrentUserResponse();

            LastError = null;
        }

        return response;
    }

    public async Task<AppResponse<VerifyOtpResponse>> CompleteTwoFactorAsync(VerifyOtpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var response = await authService.VerifyTotpAsync(request with
        {
            ChallengeToken = _pendingTwoFactorToken
        }).ConfigureAwait(false);

        if (!response.IsSuccess || response.Data is null)
        {
            LastError = response.Message;
            return response;
        }

        await storage.SaveAsync(response.Data.Token, response.Data.RefreshToken, response.Data.SessionId).ConfigureAwait(false);
        PendingTwoFactorUserId = null;
        _pendingTwoFactorToken = null;
        await RefreshCurrentUserAsync().ConfigureAwait(false);

        return response;
    }

    public async Task<AppResponse<bool>> SignOutAsync()
    {
        var response = await authService.LogoutAsync().ConfigureAwait(false);
        CurrentUser = null;
        PendingTwoFactorUserId = null;
        _pendingTwoFactorToken = null;
        ProfilePictureDataUri = null;
        LastError = null;
        IsInitialized = true;
        return response;
    }

    public bool HasPermission(string permission)
    {
        if (string.IsNullOrWhiteSpace(permission))
        {
            return true;
        }

        return CurrentUser is not null && CurrentUserPermissions.HasPermission(CurrentUser, permission);
    }

    public bool HasAnyPermission(params string[] permissions)
    {
        return permissions.Length == 0 || permissions.Any(HasPermission);
    }

    public bool IsInRole(string role)
    {
        return !string.IsNullOrWhiteSpace(role)
            && CurrentUser?.Roles?.Contains(role, StringComparer.OrdinalIgnoreCase) == true;
    }

    private async Task RefreshCurrentUserAsync(bool keepUserOnServiceFailure = false)
    {
        var currentUser = await authService.GetCurrentUserAsync().ConfigureAwait(false);

        if (keepUserOnServiceFailure && CurrentUser is not null && !currentUser.IsSuccess && currentUser.Error.IsServiceFailure())
        {
            LastError = GetMeaningfulMessage(currentUser.Message, "The identity service is unavailable. Please try again.");
            return;
        }

        CurrentUser = currentUser.IsSuccess ? currentUser.Data : null;
        LastError = currentUser.IsSuccess ? null : GetMeaningfulMessage(currentUser.Message, "The API did not return a current user profile.");
        ProfilePictureDataUri = null;

        if (CurrentUser?.ProfilePictureUrl is not null)
        {
            var picture = await authService.GetProfilePictureAsync().ConfigureAwait(false);

            if (picture.IsSuccess && picture.Data is not null)
            {
                ProfilePictureDataUri = $"data:{picture.Data.ContentType};base64,{Convert.ToBase64String(picture.Data.Content)}";
            }
        }
    }

    private async Task TryClearStorageAsync()
    {
        try
        {
            await storage.ClearAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AuthSessionLogDefinitions.LogSessionStorageClearFailed(logger, ex);
        }
    }

    private static string GetMeaningfulMessage(string? message, string fallback)
    {
        return UserMessageSanitizer.Normalize(message, fallback);
    }

    public void Dispose()
    {
        _initializationLock.Dispose();
    }
}

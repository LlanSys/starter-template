using ST.SharedKernel.Features.IAM.Users.Dtos;
using ST.SharedKernel.Dtos.Common;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace ST.UI.Blazor.Features.IAM.Users.Contracts.Interfaces;

public interface IAuthService
{
    Task<AppResponse<LoginResponse>> LoginAsync(LoginRequest loginRequest);
    Task<AppResponse<LoginResponse>> ExchangeSsoCodeAsync(string code);
    Task<AppResponse<RefreshTokenResponse>> RefreshTokenAsync(RefreshTokenRequest request);
    Task<AppResponse<ForgotPasswordResponse>> ForgotPasswordAsync(ForgotPasswordRequest request);
    Task<AppResponse<PasswordResetOtpVerificationResponse>> VerifyPasswordResetOtpAsync(VerifyPasswordResetOtpRequest request);
    Task<AppResponse<bool>> ResetPasswordAsync(ResetPasswordRequest request);
    Task<AppResponse<bool>> ValidatePasswordResetLinkAsync(ValidatePasswordResetLinkRequest request);
    Task<AppResponse<bool>> ValidateInvitationAsync(InspectAccountInvitationRequest request);
    Task<AppResponse<bool>> ChangePasswordAsync(ChangePasswordRequest request);
    Task<AppResponse<CurrentUserResponse>> GetCurrentUserAsync();
    Task<AppResponse<FileContentResponse>> GetProfilePictureAsync();
    Task<AppResponse<ProfilePictureResponse>> UpdateProfilePictureAsync(byte[] content, string fileName, string contentType);
    Task<AppResponse<TwoFactorSetupInfo>> InitiateTotpSetupAsync();
    Task<AppResponse<VerifyOtpResponse>> VerifyTotpAsync(VerifyOtpRequest request);
    Task<AppResponse<bool>> DisableTotpAsync();
    Task<AppResponse<OtpStatusResponse>> GetTotpStatusAsync(string userId);
    Task<AppResponse<JsonElement>> RequestPasskeyRegistrationOptionsAsync();
    Task<AppResponse<bool>> RegisterPasskeyAsync(RegisterPasskeyRequest request);
    Task<AppResponse<PasskeyLoginOptionsResponse>> RequestPasskeyLoginOptionsAsync();
    Task<AppResponse<LoginResponse>> LoginWithPasskeyAsync(LoginWithPasskeyRequest request);
    Task<AppResponse<IReadOnlyList<PasskeyResponse>>> GetPasskeysAsync();
    Task<AppResponse<bool>> RemovePasskeyAsync(Guid passkeyId);
    Task<AppResponse<bool>> LogoutAsync();
}

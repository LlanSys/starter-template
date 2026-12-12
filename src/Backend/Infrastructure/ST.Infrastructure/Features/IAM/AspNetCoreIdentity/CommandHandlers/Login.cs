using ST.Domain.Features.IAM.Users.Enums;
using ST.SharedKernel.Features.ControlPlane;
using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Application.Features.Shared.Notifications.Contracts.Interfaces;
using ST.SharedKernel.Extensions;
using ST.Application.Features.IAM.Users.Commands;
using ST.Application.Features.IAM.Users.Mappings;
using ST.Application.Features.Shared.EmailTemplates.Mappings;
using ST.Application.Utilities;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.Users.Entities;
using StoredRefreshToken = ST.Domain.Features.IAM.Users.Entities.RefreshToken;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;
using ST.Infrastructure.Logging;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using ST.SharedKernel.Dtos.Common;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.Collections.ObjectModel;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;

internal sealed class Login(
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    IHttpContextAccessor httpContextAccessor,
    IJwtService jwtService,
    IClaimsService claimsService,
    IServiceManager serviceManager,
    IIamUnitOfWork iamUnitOfWork,
    IOptions<JwtSettings> jwtSettings,
    IOptions<MfaSettings> mfaSettings,
    ILogger<Login> logger,
    SignInChallengeFactory challengeFactory,
    TimeProvider timeProvider) : IRequestHandler<LoginCommand, AppResponse<LoginResponse>>
{
    // Logged in place of an account id when a fault happens before any account was found. The typed user name or
    // email is personal data and is never logged.
    private const string NoAccount = "none";

    // One answer for an unknown account and a wrong password, so the response does not tell which one it was.
    private const string InvalidCredentials = "Invalid user name, email or password.";

    private readonly JwtSettings _jwtSettings = jwtSettings.Value;
    private readonly MfaSettings _mfaSettings = mfaSettings.Value;

    public async Task<AppResponse<LoginResponse>> Handle(LoginCommand command, CancellationToken cancellationToken)
    {
        var loginRequest = command.LoginRequest;

        AppUser? user = null;

        try
        {
            user = await FindHumanAccountAsync(loginRequest.UserName, cancellationToken).ConfigureAwait(false);

            if (user == null)
            {
                ServiceLogDefinitions.LogSignInUnknownAccount(logger);
                return AppResponses.Failure<LoginResponse>(InvalidCredentials);
            }

            if (!user.IsActive || user.IsDeleted)
            {
                ServiceLogDefinitions.LogSignInRefused(logger, user.Id, "account is inactive");
                return AppResponses.Failure<LoginResponse>("This account is inactive. Please contact support.");
            }

            var emailConfirmed = await userManager.IsEmailConfirmedAsync(user).ConfigureAwait(false);

            if (!emailConfirmed)
            {
                ServiceLogDefinitions.LogSignInRefused(logger, user.Id, "email is not confirmed");
                return AppResponses.Failure<LoginResponse>("Please confirm your email before logging in.");
            }

            // Sign in the account found above, not the typed text, so the password check, lockout and failed-attempt
            // count apply to that account whether a user name or an email was typed. It is the same tracked instance.
            var signInResult = await signInManager
                .PasswordSignInAsync(user, loginRequest.Password, loginRequest.RememberMe, true)
                .ConfigureAwait(false);

            if (signInResult.IsLockedOut)
            {
                ServiceLogDefinitions.LogSignInRefused(logger, user.Id, "account is locked out");
                return AppResponses.Failure<LoginResponse>("Your account is locked due to multiple failed login attempts. Please reset your password or contact support.");
            }

            if (signInResult.IsNotAllowed)
            {
                ServiceLogDefinitions.LogSignInRefused(logger, user.Id, "sign-in is not allowed");
                return AppResponses.Failure<LoginResponse>("Sign in not allowed. Please contact support.");
            }

            if (!signInResult.Succeeded && !signInResult.RequiresTwoFactor)
            {
                ServiceLogDefinitions.LogSignInRefused(logger, user.Id, "wrong password");
                return AppResponses.Failure<LoginResponse>(InvalidCredentials);
            }

            var twoFactorEnabled = await userManager.GetTwoFactorEnabledAsync(user).ConfigureAwait(false);

            if (!twoFactorEnabled)
            {
                ServiceLogDefinitions.LogUsingTempSecret(logger, user.Id);
            }

            var appUserResponse = user.ToAppUserResponse();

            var rememberedTwoFactorClient = twoFactorEnabled
                && await signInManager.IsTwoFactorClientRememberedAsync(user).ConfigureAwait(false);

            var requiresTwoFactorChallenge = signInResult.RequiresTwoFactor || (twoFactorEnabled && (!rememberedTwoFactorClient || user.RequiresAdministratorSetup));

            if (requiresTwoFactorChallenge)
            {
                return await challengeFactory.CreateAsync(user).ConfigureAwait(false);
            }

            var sessionId = Guid.CreateVersion7();
            var sessionCreationResult = await serviceManager.SessionService.CreateSessionAsync(
                user.Id,
                sessionId,
                httpContextAccessor.HttpContext?.Connection?.RemoteIpAddress?.ToString() ?? "unknown",
                httpContextAccessor.HttpContext?.Request.Headers["User-Agent"].ToString() ?? "unknown",
                loginRequest.DeviceFingerprint ?? "unknown",
                cancellationToken).ConfigureAwait(false);

            if (!sessionCreationResult.IsSuccess)
            {
                ServiceLogDefinitions.LogFailedToCreateUserSession(logger, user.Id);
                return AppResponses.Failure<LoginResponse>("Could not establish a user session.");
            }

            var activeSessionId = sessionCreationResult.Data;

            if (activeSessionId == Guid.Empty)
            {
                ServiceLogDefinitions.LogFailedToCreateUserSession(logger, user.Id);
                return AppResponses.Failure<LoginResponse>("Could not establish a user session.");
            }

            var userClaims = await claimsService.GetUserClaimsAsync(user, activeSessionId).ConfigureAwait(false);

            if (!userClaims.Any())
            {
                ServiceLogDefinitions.LogFailedToGetUserClaims(logger, user.Id);
                return AppResponses.Failure<LoginResponse>("Could not retrieve user claims");
            }

            if (twoFactorEnabled && rememberedTwoFactorClient)
            {
                userClaims.Add(new Claim("amr", "mfa"));
            }

            var tokenResponse = await jwtService.CreateTokenAsync(userClaims).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(tokenResponse))
            {
                ServiceLogDefinitions.LogFailedToGenerateAccessToken(logger, user.Id);
                return AppResponses.Failure<LoginResponse>("Could not generate authentication token");
            }

            var refreshToken = jwtService.CreateRefreshToken();

            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                ServiceLogDefinitions.LogFailedToGenerateRefreshToken(logger, user.Id);
                return AppResponses.Failure<LoginResponse>("Could not generate refresh token");
            }

            var now = timeProvider.GetUtcNow();
            var refreshTokenEntity = StoredRefreshToken.Create(
                now,
                user.Id,
                refreshToken,
                now.AddHours(_jwtSettings.RefreshTokenExpiryHours),
                user.Id,
                httpContextAccessor.HttpContext?.Connection?.RemoteIpAddress?.ToString());

            var jwtHandler = new JwtSecurityTokenHandler();
            var jwt = jwtHandler.ReadJwtToken(tokenResponse);
            var tokenExpiry = jwt.ValidTo;

            if (!jwtService.IsTokenValid(tokenResponse))
            {
                var tokenException = new SecurityTokenException("Token validation failed");
                ServiceLogDefinitions.LogInvalidTokenWithException(logger, tokenException);
                return AppResponses.Failure<LoginResponse>("Invalid authentication token");
            }

            var rolesResponse = await userManager.GetRolesAsync(user).ConfigureAwait(false);
            var userRoles = new Collection<string>(rolesResponse.ToList());
            var platformStaff = PlatformAccess.IsStaff(new ClaimsPrincipal(new ClaimsIdentity(userClaims, "Password")));
            var mfaEnrollmentRequired = (!twoFactorEnabled && (user.RequiresAdministratorSetup || platformStaff))
                || IsMfaEnrollmentRequired(twoFactorEnabled, rolesResponse);
            // Reload the user via UserManager to ensure we operate on the EF-tracked instance
            var trackedUser = await userManager.FindByIdAsync(user.Id).ConfigureAwait(false);

            if (trackedUser == null)
            {
                ServiceLogDefinitions.LogLoginError(logger, user.Id, new InvalidOperationException("User disappeared from store before update"));
                return AppResponses.Failure<LoginResponse>("Could not complete login.");
            }

            trackedUser.RecordSuccessfulLogin(now);
            var finalAppUserResponse = appUserResponse with
            {
                Roles = userRoles,
                LastLoginAt = trackedUser.LastLoginAt
            };

            var userUpdateResult = await userManager.UpdateAsync(trackedUser).ConfigureAwait(false);

            if (!userUpdateResult.Succeeded)
            {
                // Identity error descriptions can quote the user name or email, so log only the error codes.
                var updateError = string.Join("; ", userUpdateResult.Errors.Select(e => e.Code));
                ServiceLogDefinitions.LogLoginError(logger, user.Id, new InvalidOperationException(updateError));
                return AppResponses.Failure<LoginResponse>("Could not complete login.");
            }


            await iamUnitOfWork.ExecuteInTransactionWithRetryAsync(async () =>
            {
                await iamUnitOfWork.TokenRepository.AddRefreshTokenAsync(refreshTokenEntity).ConfigureAwait(false);
                await iamUnitOfWork.TokenRepository.CleanupExpiredTokensAsync(user.Id).ConfigureAwait(false);
                await iamUnitOfWork.CompleteAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);

            return AppResponses.Success("Login successful", new LoginResponse(
                user.Id,
                user.FirstName ?? string.Empty,
                user.LastName ?? string.Empty,
                user.Email ?? string.Empty,
                false,
                false,
                true,
                tokenResponse,
                refreshToken,
                activeSessionId.ToString(),
                tokenExpiry,
                finalAppUserResponse,
                userClaims.ToClaimResponses(),
                mfaEnrollmentRequired));
        }
        catch (InvalidOperationException ex) when (ex.Message != null && (ex.Message.Contains("already being tracked") || ex.Message.Contains("cannot be tracked")))
        {
            // Detailed telemetry for duplicate-tracking EF Core errors
            var remoteIp = httpContextAccessor.HttpContext?.Connection?.RemoteIpAddress?.ToString() ?? "unknown";
            var userAgent = httpContextAccessor.HttpContext?.Request.Headers["User-Agent"].ToString() ?? "unknown";
            ServiceLogDefinitions.LogDuplicateAppUserTracking(logger, ex, user?.Id ?? NoAccount, remoteIp, userAgent);
            ServiceLogDefinitions.LogLoginError(logger, user?.Id ?? NoAccount, ex);
            throw;
        }
        catch (Exception ex)
        {
            ServiceLogDefinitions.LogLoginError(logger, user?.Id ?? NoAccount, ex);
            throw;
        }
    }

    /// <summary>
    /// Finds the human account for what was typed in "Username or email": an exact user name first (ignoring case),
    /// otherwise an email (ignoring case). The workspace query filter still applies. If the email belongs to more
    /// than one visible account, no account is returned, so the sign-in fails rather than reach the wrong account.
    /// </summary>
    private async Task<AppUser?> FindHumanAccountAsync(string? typed, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(typed))
        {
            return null;
        }

        var normalizedName = userManager.NormalizeName(typed.Trim());
        var byUserName = await userManager.Users
            .Where(u => u.Kind == AccountKind.Human && u.NormalizedUserName == normalizedName)
            .Take(2)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (byUserName.Count > 0)
        {
            return byUserName.Count == 1 ? byUserName[0] : null;
        }

        var normalizedEmail = userManager.NormalizeEmail(typed.Trim());
        var byEmail = await userManager.Users
            .Where(u => u.Kind == AccountKind.Human && u.NormalizedEmail == normalizedEmail)
            .Take(2)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return byEmail.Count == 1 ? byEmail[0] : null;
    }

    private bool IsMfaEnrollmentRequired(bool twoFactorEnabled, IEnumerable<string> roles)
    {
        return !twoFactorEnabled && roles.Any(role =>
            string.Equals(role, "Tenant Administrator", StringComparison.OrdinalIgnoreCase)
            || (_mfaSettings.Enabled && _mfaSettings.EnforceEnrollment
                && _mfaSettings.RequiredRoles.Contains(role, StringComparer.OrdinalIgnoreCase)));
    }
}

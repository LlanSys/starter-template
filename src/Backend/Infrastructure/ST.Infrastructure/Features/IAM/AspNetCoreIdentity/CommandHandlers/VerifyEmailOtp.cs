using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.SharedKernel.Extensions;
using ST.Application.Features.IAM.Users.Commands;
using ST.Application.Features.IAM.Users.Mappings;
using ST.Application.Utilities;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;
using ST.Infrastructure.Logging;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using ST.SharedKernel.Dtos.Common;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using System.Text;
using StoredRefreshToken = ST.Domain.Features.IAM.Users.Entities.RefreshToken;
using System.Globalization;

namespace ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;

/// <summary>
/// Checks an emailed code. A login code is a second factor only: it completes a sign-in only together with the
/// challenge token the password or external sign-in step issued for the same user. Until that challenge is proved, and
/// always for other codes, every refusal gets one answer, so it does not tell whether the account exists.
/// </summary>
internal sealed class VerifyEmailOtp(
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    IClaimsService claimsService,
    IJwtService jwtService,
    IDistributedCache cache,
    IIamUnitOfWork iamUnitOfWork,
    ISessionService sessionService,
    IHttpContextAccessor httpContextAccessor,
    IOptions<JwtSettings> jwtSettings,
    ILogger<VerifyEmailOtp> logger,
    SignInChallengeFactory challengeFactory,
    TimeProvider timeProvider) : IRequestHandler<VerifyEmailOtpCommand, AppResponse<VerifyEmailOtpResponse>>
{
    private const string InvalidCode = "The code is invalid or expired. Request a new code.";

    private readonly JwtSettings _jwtSettings = jwtSettings.Value;

    public async Task<AppResponse<VerifyEmailOtpResponse>> Handle(VerifyEmailOtpCommand command, CancellationToken ct)
    {
        var req = command.Request;
        var isLogin = string.Equals(req.Purpose, "Login", StringComparison.OrdinalIgnoreCase);
        var user = await userManager.FindByIdAsync(req.UserId).ConfigureAwait(false);

        if (isLogin && (user is null || !IsFirstFactorChallenge(user, req.ChallengeToken)))
        {
            if (user is not null)
            {
                ServiceLogDefinitions.LogTwoFactorChallengeRejected(logger, user.Id);
            }

            return AppResponses.Failure<VerifyEmailOtpResponse>(AppError.Unauthorized("Sign in again before entering your login code."));
        }

        if (user is null || !user.IsActive || user.IsDeleted)
        {
            return AppResponses.Failure<VerifyEmailOtpResponse>(isLogin ? "Account unavailable." : InvalidCode);
        }

        if (isLogin && !user.EmailConfirmed)
        {
            return AppResponses.Failure<VerifyEmailOtpResponse>("Confirm your email before signing in.");
        }

        var attemptKey = CacheKeys.EmailOtpAttempts(user.Id);
        var attemptsStr = await cache.GetStringAsync(attemptKey, ct).ConfigureAwait(false);
        var attempts = int.TryParse(attemptsStr, out var a) ? a : 0;

        if (attempts >= 3)
        {
            return AppResponses.Failure<VerifyEmailOtpResponse>(isLogin ? "Too many attempts. Request a new code." : InvalidCode);
        }

        var otpKey = CacheKeys.EmailOtp(user.Id);
        var storedHash = await cache.GetStringAsync(otpKey, ct).ConfigureAwait(false);

        if (storedHash == null)
        {
            return AppResponses.Failure<VerifyEmailOtpResponse>(isLogin ? "Code expired. Request a new code." : InvalidCode);
        }

        var providedHash = HashCode(user.Id, req.Code, req.Purpose);
        var isValid = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(storedHash),
            Encoding.UTF8.GetBytes(providedHash));

        if (!isValid)
        {
            await cache.SetStringAsync(attemptKey, (attempts + 1).ToString(CultureInfo.InvariantCulture), new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10) }, ct).ConfigureAwait(false);
            ServiceLogDefinitions.LogInvalidEmailOtp(logger, user.Id);
            return AppResponses.Failure<VerifyEmailOtpResponse>(isLogin ? "Invalid code" : InvalidCode);
        }

        await cache.RemoveAsync(otpKey, ct).ConfigureAwait(false);
        await cache.RemoveAsync(attemptKey, ct).ConfigureAwait(false);

        if (string.Equals(req.Purpose, "EmailConfirmation", StringComparison.OrdinalIgnoreCase))
        {
            if (!user.EmailConfirmed)
            {
                user.EmailConfirmed = true;
                var confirmation = await userManager.UpdateAsync(user).ConfigureAwait(false);

                if (!confirmation.Succeeded)
                {
                    return AppResponses.Failure<VerifyEmailOtpResponse>("Email confirmation could not be completed.");
                }

                ServiceLogDefinitions.LogEmailConfirmedViaOtp(logger, user.Id);
            }
            return AppResponses.Success("Email confirmed",
                new VerifyEmailOtpResponse(string.Empty, string.Empty, user.Id, null, true, timeProvider.GetUtcNow(), null!, []));
        }

        if (string.Equals(req.Purpose, "PasswordReset", StringComparison.OrdinalIgnoreCase))
        {
            return AppResponses.Success("Code verified",
                new VerifyEmailOtpResponse(string.Empty, string.Empty, user.Id, null, true, timeProvider.GetUtcNow(), null!, []));
        }

        if (!isLogin)
        {
            return AppResponses.Success("Code verified",
                new VerifyEmailOtpResponse(string.Empty, string.Empty, user.Id, null, true, timeProvider.GetUtcNow(), null!, []));
        }

        var requestedSessionId = Guid.CreateVersion7();
        var sessionCreation = await sessionService.CreateSessionAsync(
            user.Id,
            requestedSessionId,
            httpContextAccessor.HttpContext?.Connection?.RemoteIpAddress?.ToString() ?? "unknown",
            httpContextAccessor.HttpContext?.Request.Headers["User-Agent"].ToString() ?? "unknown",
            string.IsNullOrWhiteSpace(req.DeviceFingerprint) ? "unknown" : req.DeviceFingerprint,
            ct).ConfigureAwait(false);

        if (!sessionCreation.IsSuccess || sessionCreation.Data == Guid.Empty)
        {
            ServiceLogDefinitions.LogFailedToCreateUserSession(logger, user.Id);
            return AppResponses.Failure<VerifyEmailOtpResponse>("Could not establish a user session.");
        }

        var activeSessionId = sessionCreation.Data;
        var claims = await claimsService.GetUserClaimsAsync(user, activeSessionId).ConfigureAwait(false);
        var token = await jwtService.CreateTokenAsync(claims).ConfigureAwait(false);
        var refreshToken = jwtService.CreateRefreshToken();
        var expiry = jwtService.GetTokenExpiry(token);
        var now = timeProvider.GetUtcNow();
        var refreshTokenEntity = StoredRefreshToken.Create(
            now,
            user.Id,
            refreshToken,
            now.AddHours(_jwtSettings.RefreshTokenExpiryHours),
            user.Id,
            httpContextAccessor.HttpContext?.Connection?.RemoteIpAddress?.ToString());

        user.RecordSuccessfulLogin(now);
        await userManager.UpdateAsync(user).ConfigureAwait(false);
        await iamUnitOfWork.ExecuteInTransactionWithRetryAsync(async () =>
        {
            await iamUnitOfWork.TokenRepository.AddRefreshTokenAsync(refreshTokenEntity).ConfigureAwait(false);
            await iamUnitOfWork.TokenRepository.CleanupExpiredTokensAsync(user.Id).ConfigureAwait(false);
            await iamUnitOfWork.CompleteAsync(ct).ConfigureAwait(false);
            return true;
        }, cancellationToken: ct).ConfigureAwait(false);

        if (req.RememberDevice)
        {
            await signInManager.RememberTwoFactorClientAsync(user).ConfigureAwait(false);
        }

        await signInManager.SignInAsync(user, req.RememberMe).ConfigureAwait(false);

        var roles = await userManager.GetRolesAsync(user).ConfigureAwait(false);

        var appUser = user.ToAppUserResponse(roles);

        var claimsResp = claims.Select(c => new UserClaimsResponse
        {
            Type = c.Type,
            Value = c.Value,
            ValueType = c.ValueType,
            Issuer = c.Issuer,
            OriginalIssuer = c.OriginalIssuer,
            Properties = c.Properties.ToDictionary(k => k.Key, v => v.Value)

        }).ToList();

        return AppResponses.Success("Email OTP verified", new VerifyEmailOtpResponse(
            token,
            refreshToken ?? "",
            user.Id,
            activeSessionId.ToString(),
            true,
            expiry,
            appUser,
            claimsResp));
    }

    private bool IsFirstFactorChallenge(AppUser user, string? token)
    {
        var proof = challengeFactory.Validate(user, token);
        return proof is not null && SignInChallengeFactory.IsFirstFactorChallenge(proof, user);
    }

    private static string HashCode(string userId, string code, string purpose)
    {
        var input = $"{userId}:{purpose}:{code}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToBase64String(hash);
    }
}

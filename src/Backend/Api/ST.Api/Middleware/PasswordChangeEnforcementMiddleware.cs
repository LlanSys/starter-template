using ST.Api.Logging;
using ST.SharedKernel.Features.IAM.Users.Authorization;
using System.Security.Claims;
using System.Text.Json;

namespace ST.Api.Middleware;

/// <summary>
/// Blocks an authenticated user whose account still requires a password change (an invited or granted account that has not
/// chosen its own password) from everything except the endpoints that complete the change or leave the session.
/// The flag comes from the <see cref="IamClaimTypes.PasswordChangeRequired"/> claim, which sign-in and refresh issue from
/// <c>AppUser.RequirePasswordChange</c> and <see cref="LiveAuthorityMiddleware"/> re-reads from the live account on every
/// request, so the gate lifts on the first request after a successful change.
/// </summary>
internal sealed class PasswordChangeEnforcementMiddleware(
    RequestDelegate next,
    ILogger<PasswordChangeEnforcementMiddleware> logger)
{
    public const string ErrorCode = "PASSWORD_CHANGE_REQUIRED";

    private static readonly string[] AllowedPaths =
    [
        "/iam/auth/password/change",
        "/iam/auth/logout",
        "/iam/auth/refresh-token",
        "/iam/auth/me"
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!RequiresGate(context))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
        MiddlewareLogDefinitions.LogPasswordChangeRequired(logger, userId, context.Request.Path.Value ?? string.Empty);

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "application/json";

        var response = new
        {
            successful = false,
            message = "You must change your password before you can continue.",
            code = ErrorCode,
            redirectUrl = "/iam/security"
        };

        await context.Response.WriteAsync(JsonSerializer.Serialize(response)).ConfigureAwait(false);
    }

    private static bool RequiresGate(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true || IsAllowed(context.Request.Path))
        {
            return false;
        }

        return context.User.HasClaim(
            static claim => string.Equals(claim.Type, IamClaimTypes.PasswordChangeRequired, StringComparison.Ordinal)
                && string.Equals(claim.Value, "true", StringComparison.Ordinal));
    }

    private static bool IsAllowed(PathString path)
    {
        if (path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/scalar", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/openapi", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var value = (path.Value ?? string.Empty).TrimEnd('/');

        return AllowedPaths.Any(allowed => value.EndsWith(allowed, StringComparison.OrdinalIgnoreCase));
    }
}

using System.Net;
using ST.SharedKernel.Extensions;
using ST.SharedKernel.Features.IAM.Users.Enums;

namespace ST.Application.Features.IAM.Users.Mappings;

/// <summary>The subject and body of the email that carries a one-time code.</summary>
public static class OtpEmailMessage
{
    public static (string Subject, string Body) Compose(string purpose, string firstName, string code, DateTimeOffset expiresAt)
    {
        ArgumentNullException.ThrowIfNull(purpose);
        var name = WebUtility.HtmlEncode(firstName);
        var digits = WebUtility.HtmlEncode(code);

        return purpose.ToEnum<OtpPurpose>() switch
        {
            OtpPurpose.Login => ("Your login code",
                $"<p>Hi {name},</p><p>Your code is: <strong>{digits}</strong></p><p>Expires at {expiresAt:HH:mm} UTC. Do not share it.</p>"),
            OtpPurpose.EmailConfirmation => ("Confirm your email",
                $"<p>Hi {name},</p><p>Your confirmation code is: <strong>{digits}</strong></p><p>Expires in 5 minutes.</p>"),
            OtpPurpose.PasswordReset => ("Password reset code",
                $"<p>Hi {name},</p><p>Your password reset code is: <strong>{digits}</strong></p><p>Expires in 5 minutes.</p>"),
            _ => ("Your verification code", $"<p>Your code is: <strong>{digits}</strong></p>")
        };
    }
}

using ST.Infrastructure.Middleware;

namespace ST.Tests.Unit.Infrastructure;

public class RequestBodyRedactionTests
{
    [Fact]
    public void Sign_in_body_keeps_no_credentials_or_identity()
    {
        var logged = LoggingMiddleware.RedactRequestBody(
            """{"userName":"amani@jamii.example","password":"S3cret!","deviceFingerprint":"browser-1"}""");

        Assert.DoesNotContain("amani@jamii.example", logged, StringComparison.Ordinal);
        Assert.DoesNotContain("S3cret!", logged, StringComparison.Ordinal);
        Assert.Contains("browser-1", logged, StringComparison.Ordinal);
    }

    [Fact]
    public void Totp_code_is_redacted()
    {
        var logged = LoggingMiddleware.RedactRequestBody("""{"userId":"u-1","code":"945445"}""");

        Assert.DoesNotContain("945445", logged, StringComparison.Ordinal);
        Assert.Contains("u-1", logged, StringComparison.Ordinal);
    }

    [Fact]
    public void Member_onboarding_body_masks_personal_identifiers_including_nested_ones()
    {
        var logged = LoggingMiddleware.RedactRequestBody(
            """
            {"firstName":"Amani","email":"amani@jamii.example","phoneNumber":"+254700900001",
             "identificationNumber":"90000001","dateOfBirth":"1985-03-14",
             "nextOfKin":{"nationalId":"80000001","mobile":"+254711000000"}}
            """);

        foreach (var value in new[] { "amani@jamii.example", "+254700900001", "90000001", "1985-03-14", "80000001", "+254711000000" })
        {
            Assert.DoesNotContain(value, logged, StringComparison.Ordinal);
        }

        Assert.Contains("Amani", logged, StringComparison.Ordinal);
    }

    [Fact]
    public void Field_names_match_case_insensitively()
    {
        var logged = LoggingMiddleware.RedactRequestBody("""{"Email":"x@y.example","PHONENUMBER":"+254700000000"}""");

        Assert.DoesNotContain("x@y.example", logged, StringComparison.Ordinal);
        Assert.DoesNotContain("+254700000000", logged, StringComparison.Ordinal);
    }
}

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ST.Application.Exceptions;
using ST.Domain.Exceptions;
using ST.Api.Middleware;
using ST.Domain.Shared.Exceptions;

namespace ST.Tests.Unit.Api.Middleware;

public sealed class ApiExceptionHandlerTests
{
    [Theory]
    [InlineData(true, 404)]
    [InlineData(false, 500)]
    public async Task ClientProblemsNeverExposeInternalExceptionDetails(bool unavailableWorkspace, int expectedStatus)
    {
        using var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        using var body = new MemoryStream();
        context.Response.Body = body;
        const string privateDiagnostic = "Private diagnostic connection password=fixture-only";
        Exception error = unavailableWorkspace ? new TenantNotResolvedException(privateDiagnostic) : new InvalidOperationException(privateDiagnostic);
        var handler = new ApiExceptionHandler(NullLogger<ApiExceptionHandler>.Instance);
        Assert.True(await handler.TryHandleAsync(context, error, CancellationToken.None));
        Assert.Equal(expectedStatus, context.Response.StatusCode);
        body.Position = 0;
        using var reader = new StreamReader(body);
        var text = await reader.ReadToEndAsync();
        Assert.DoesNotContain(privateDiagnostic, text, StringComparison.Ordinal);
        Assert.DoesNotContain("stackTrace", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ALostRowVersionRaceAnswers409WithTheConflictCode()
    {
        using var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        using var body = new MemoryStream();
        context.Response.Body = body;
        const string privateDiagnostic = "UPDATE secret_table SET fixture = 1";
        var handler = new ApiExceptionHandler(NullLogger<ApiExceptionHandler>.Instance);

        Assert.True(await handler.TryHandleAsync(context, new DbUpdateConcurrencyException(privateDiagnostic), CancellationToken.None));

        Assert.Equal(409, context.Response.StatusCode);
        body.Position = 0;
        using var reader = new StreamReader(body);
        var text = await reader.ReadToEndAsync();
        Assert.Contains("\"code\":\"CONFLICT\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain(privateDiagnostic, text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("domain", 400, "VALIDATION_ERROR")]
    [InlineData("argument", 400, "VALIDATION_ERROR")]
    [InlineData("missing", 404, "NOT_FOUND")]
    [InlineData("duplicate", 409, "CONFLICT")]
    [InlineData("unavailable", 503, "DEPENDENCY_UNAVAILABLE")]
    [InlineData("custom", 409, "CONFLICT")]
    [InlineData("unexpected", 500, "UNEXPECTED_ERROR")]
    public async Task EveryProblemCarriesACodeAndAGenericDetailInsteadOfTheExceptionMessage(string kind, int status, string code)
    {
        const string privateDiagnostic = "Table secret_ledger column fixture_only is wrong";
        Exception error = kind switch
        {
            "domain" => new DomainException(privateDiagnostic),
            "argument" => new ArgumentException(privateDiagnostic),
            "missing" => new KeyNotFoundException(privateDiagnostic),
            "duplicate" => new CreatingDuplicateException(privateDiagnostic),
            "unavailable" => new ServiceUnavailableException(privateDiagnostic),
            "custom" => new CustomException(privateDiagnostic, statusCode: System.Net.HttpStatusCode.Conflict),
            _ => new InvalidOperationException(privateDiagnostic)
        };

        var (context, text) = await HandleAsync(error, NullLogger<ApiExceptionHandler>.Instance);

        Assert.Equal(status, context.Response.StatusCode);
        Assert.Equal("application/problem+json", context.Response.ContentType?.Split(';')[0]);
        Assert.Contains($"\"code\":\"{code}\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain(privateDiagnostic, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AServerFailureIsLoggedWithTheTraceIdentifierAndAClientFailureIsNot()
    {
        var logger = new CapturingLogger();

        var (context, _) = await HandleAsync(new InvalidOperationException("boom"), logger);
        await HandleAsync(new KeyNotFoundException("missing"), logger);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains(context.TraceIdentifier, entry.Message, StringComparison.Ordinal);
        Assert.IsType<InvalidOperationException>(entry.Exception);
    }

    private static async Task<(DefaultHttpContext Context, string Text)> HandleAsync(Exception error, ILogger<ApiExceptionHandler> logger)
    {
        using var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services, TraceIdentifier = Guid.CreateVersion7().ToString("N") };
        using var body = new MemoryStream();
        context.Response.Body = body;

        Assert.True(await new ApiExceptionHandler(logger).TryHandleAsync(context, error, CancellationToken.None));

        body.Position = 0;
        using var reader = new StreamReader(body);
        return (context, await reader.ReadToEndAsync());
    }

    private sealed class CapturingLogger : ILogger<ApiExceptionHandler>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception), exception));
    }
}

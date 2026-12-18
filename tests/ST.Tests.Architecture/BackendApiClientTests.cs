// Test doubles live for the whole test; nothing to dispose early.
#pragma warning disable CA2000

using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.Shared.Common.Enums;
using ST.UI.Blazor.Configuration;
using ST.UI.Blazor.Features.IAM.Users.Contracts.Interfaces;
using ST.UI.Blazor.Features.IAM.Users.Implementations;
using ST.UI.Blazor.Features.Shared.BackendApi.Contracts.Implementations;

namespace ST.Tests.Architecture;

/// <summary>
/// The API client keeps a conflict and a refused business rule apart from a plain failure, with the server's code, and a
/// caller can switch off the transport retry for a write that must not be sent twice.
/// </summary>
public sealed class BackendApiClientTests
{
    [Theory]
    [InlineData(409, ErrorType.Conflict, "STALE_REVISION")]
    [InlineData(422, ErrorType.BusinessRule, "PERIOD_CLOSED")]
    public async Task Conflict_and_business_rule_responses_keep_their_type_and_code(int status, ErrorType type, string code)
    {
        var handler = new StubHandler(_ => Problem((HttpStatusCode)status, code, "That did not work."));
        var client = CreateClient(handler);

        var response = await client.SendAsync<bool>(HttpMethod.Post, "api/v1/things", includeWorkspaceSelector: false);

        Assert.False(response.IsSuccess);
        Assert.Equal(type, response.Error!.Type);
        Assert.Equal(code, response.Error.Code);
        Assert.Equal("That did not work.", response.Message);
    }

    [Theory]
    [InlineData(409, ErrorType.Conflict, "CONFLICT")]
    [InlineData(422, ErrorType.BusinessRule, "BUSINESS_RULE")]
    public async Task Missing_problem_code_falls_back_to_the_standard_code(int status, ErrorType type, string code)
    {
        var handler = new StubHandler(_ => new HttpResponseMessage((HttpStatusCode)status));
        var client = CreateClient(handler);

        var response = await client.SendAsync<bool>(HttpMethod.Put, "api/v1/things", includeWorkspaceSelector: false);

        Assert.Equal(type, response.Error!.Type);
        Assert.Equal(code, response.Error.Code);
    }

    [Fact]
    public async Task Server_failures_stay_dependency_failures()
    {
        var client = CreateClient(new StubHandler(_ => Problem(HttpStatusCode.ServiceUnavailable, "UNAVAILABLE", "Down.")));

        var response = await client.SendAsync<bool>(HttpMethod.Get, "api/v1/things", includeWorkspaceSelector: false);

        Assert.Equal(ErrorType.DependencyUnavailable, response.Error!.Type);
    }

    [Fact]
    public async Task Dropped_connection_is_retried_by_default()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection dropped"));
        var client = CreateClient(handler, retryCount: 2);

        var response = await client.SendAsync<bool>(HttpMethod.Get, "api/v1/things", includeWorkspaceSelector: false);

        Assert.Equal(3, handler.Calls);
        Assert.Equal(ErrorType.DependencyUnavailable, response.Error!.Type);
    }

    [Fact]
    public async Task Write_that_opts_out_is_sent_once_when_the_connection_drops()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection dropped"));
        var client = CreateClient(handler, retryCount: 2);

        var response = await client.SendAsync<bool>(
            HttpMethod.Post,
            "api/v1/payments/checkout",
            includeWorkspaceSelector: false,
            allowTransportRetries: false);

        Assert.Equal(1, handler.Calls);
        Assert.Equal(ErrorType.DependencyUnavailable, response.Error!.Type);
    }

    private static BackendApiClient CreateClient(StubHandler handler, int retryCount = 0)
    {
        var tokens = new FixedTokens();
        var frontend = new FrontendTenantContext();
        Assert.True(frontend.Initialize("https://acme.example.test/"));
        var settings = Options.Create(new BackendApiSettings
        {
            BaseUrl = "https://api.example.test/",
            TransientRetryCount = retryCount,
            TransientRetryDelayMilliseconds = 0
        });

        return new BackendApiClient(
            new HttpClient(handler) { BaseAddress = new Uri("https://api.example.test/") },
            tokens,
            null!,
            frontend,
            settings,
            NullLogger<BackendApiClient>.Instance,
            TimeProvider.System);
    }

    private static HttpResponseMessage Problem(HttpStatusCode status, string code, string detail) => new(status)
    {
        Content = new StringContent($$"""{"title":"Problem","detail":"{{detail}}","code":"{{code}}"}""", Encoding.UTF8, "application/problem+json")
    };

    private sealed class FixedTokens : ITokenStorage
    {
        public Task<bool> ClearAsync() => Task.FromResult(true);

        public Task<(string? AccessToken, string? RefreshToken, string? SessionId)> GetAsync() =>
            Task.FromResult<(string?, string?, string?)>(("access-token", null, "session-1"));

        public Task<bool> SaveAsync(string? accessToken, string? refreshToken, string? sessionId) => Task.FromResult(true);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(respond(request));
        }
    }
}

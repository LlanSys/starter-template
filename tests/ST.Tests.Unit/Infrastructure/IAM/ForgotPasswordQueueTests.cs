using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using ST.Application.Features.IAM.Users.Commands;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;
using ST.SharedKernel.Features.IAM.Users.Dtos;

namespace ST.Tests.Unit.Infrastructure.IAM;

/// <summary>
/// Forgot password answers before anything looks the email up: the handler has no access to accounts or to email, so
/// its answer and timing cannot depend on whether the account exists.
/// </summary>
public sealed class ForgotPasswordQueueTests
{
    private static readonly Guid TenantId = Guid.CreateVersion7();

    [Fact]
    public async Task The_request_is_queued_for_the_workspace_it_was_made_in()
    {
        var queue = new PasswordRecoveryQueue();

        var response = await Handler(queue).Handle(
            new ForgotPasswordCommand(new ForgotPasswordRequest("amani@jamii.example")), CancellationToken.None);

        Assert.True(response.IsSuccess);
        await using var items = queue.ReadAllAsync(CancellationToken.None).GetAsyncEnumerator();
        Assert.True(await items.MoveNextAsync());
        Assert.Equal(new PasswordRecoveryItem(TenantId, "amani@jamii.example"), items.Current);
    }

    [Fact]
    public async Task A_full_queue_gives_the_same_answer()
    {
        var queue = new PasswordRecoveryQueue();
        var handler = Handler(queue);
        var command = new ForgotPasswordCommand(new ForgotPasswordRequest("amani@jamii.example"));
        var accepted = await handler.Handle(command, CancellationToken.None);

        while (queue.TryAdd(new PasswordRecoveryItem(TenantId, "filler@jamii.example")))
        {
        }

        var refused = await handler.Handle(command, CancellationToken.None);

        Assert.True(refused.IsSuccess);
        Assert.Equal(accepted.Message, refused.Message);
        Assert.Equal(accepted.Data, refused.Data);
    }

    private static ForgotPassword Handler(PasswordRecoveryQueue queue)
    {
        var tenant = Substitute.For<ICurrentTenantProvider>();
        tenant.TenantId.Returns(TenantId);
        return new ForgotPassword(queue, tenant, Options.Create(new PasswordRecoverySettings()), NullLogger<ForgotPassword>.Instance);
    }
}

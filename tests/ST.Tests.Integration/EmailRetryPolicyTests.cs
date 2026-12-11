using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using ST.Application.Features.Shared.Notifications.Contracts.Interfaces;
using ST.Domain.Features.Shared.Contracts;
using ST.Domain.Features.Shared.FailedMessages.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Messaging;
using ST.Infrastructure.Messaging.Consumers;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.Shared.Notifications.Dtos;

namespace ST.Tests.Integration;

/// <summary>
/// An integration-event email that keeps failing is retried as often as <see cref="MessageRetryPolicy"/> allows,
/// then recorded once as a failed message. The bus retries in memory, so the attempt comes from the retry context;
/// a redelivery header is never set and must not be relied on.
/// </summary>
public sealed class EmailRetryPolicyTests
{
    private static readonly TestEmailEvent Event = new(DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task Consumer_publishes_the_composed_email()
    {
        var composer = Substitute.For<IEmailComposer<TestEmailEvent>>();
        composer.ComposeAsync(Event, Arg.Any<CancellationToken>()).Returns(AppResponses.Success("ok",
            new ComposeEmailResponse("Standard Welcome", "Ada", "ada@example.test", "Hi", "Body")));
        var shared = Substitute.For<ISharedUnitOfWork>();
        var context = Context(retryAttempt: 0);

        await new TestEmailConsumer(composer, shared, Logger, TimeProvider.System).Consume(context);

        await context.Received(1).Publish(
            Arg.Is<SendEmailRequest>(x => x.To == "ada@example.test" && x.Subject == "Hi" && x.Body == "Body"),
            Arg.Any<CancellationToken>());
        await shared.FailedMessageRepository.DidNotReceiveWithAnyArgs().CreateAsync(default!, default);
    }

    [Fact]
    public async Task Consumer_rethrows_for_retry_before_the_last_attempt()
    {
        var shared = Substitute.For<ISharedUnitOfWork>();
        var context = Context(retryAttempt: MessageRetryPolicy.RetryLimit - 1);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new TestEmailConsumer(FailingComposer(), shared, Logger, TimeProvider.System).Consume(context));

        await shared.FailedMessageRepository.DidNotReceiveWithAnyArgs().CreateAsync(default!, default);
    }

    [Fact]
    public async Task Consumer_records_the_failed_message_on_the_last_attempt()
    {
        var shared = Substitute.For<ISharedUnitOfWork>();
        var context = Context(retryAttempt: MessageRetryPolicy.RetryLimit);

        await new TestEmailConsumer(FailingComposer(), shared, Logger, TimeProvider.System).Consume(context);

        await shared.FailedMessageRepository.Received(1).CreateAsync(
            Arg.Is<FailedMessage>(x => x.MessageType == typeof(TestEmailEvent).FullName && x.RetryCount == MessageRetryPolicy.RetryLimit),
            Arg.Any<CancellationToken>());
        await shared.Received(1).CompleteAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Bus_retries_every_attempt_then_records_the_failure_once_on_the_final_one()
    {
        var calls = 0;
        var composer = Substitute.For<IEmailComposer<TestEmailEvent>>();
        composer.ComposeAsync(Arg.Any<TestEmailEvent>(), Arg.Any<CancellationToken>())
            .Returns<Task<AppResponse<ComposeEmailResponse>>>(_ =>
            {
                Interlocked.Increment(ref calls);
                throw new TimeoutException("mail store unavailable");
            });
        var shared = Substitute.For<ISharedUnitOfWork>();
        var callsWhenRecorded = -1;
        shared.FailedMessageRepository.CreateAsync(Arg.Any<FailedMessage>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                callsWhenRecorded = Volatile.Read(ref calls);
                return Task.FromResult(call.Arg<FailedMessage>());
            });

        await using var provider = new ServiceCollection()
            .AddSingleton(composer)
            .AddSingleton(shared)
            .AddSingleton(TimeProvider.System)
            .AddLogging()
            .AddMassTransitTestHarness(bus =>
            {
                bus.AddConsumer<TestEmailConsumer>();
                bus.UsingInMemory((context, cfg) =>
                {
                    // The production policy's attempts and exception rules, without its back-off delays.
                    cfg.UseMessageRetry(retry =>
                    {
                        retry.Immediate(MessageRetryPolicy.RetryLimit);
                        MessageRetryPolicy.ConfigureExceptions(retry);
                    });
                    cfg.ConfigureEndpoints(context);
                });
            })
            .BuildServiceProvider(true);

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();

        try
        {
            await harness.Bus.Publish(Event);

            Assert.True(await harness.GetConsumerHarness<TestEmailConsumer>().Consumed.Any<TestEmailEvent>());
            await harness.InactivityTask;

            // Every retry the policy allows is used, the failure is recorded on the last one,
            // and the message is then settled instead of faulting to the error queue.
            Assert.Equal(MessageRetryPolicy.RetryLimit + 1, calls);
            Assert.Equal(calls, callsWhenRecorded);
            await shared.FailedMessageRepository.Received(1).CreateAsync(
                Arg.Is<FailedMessage>(x => x.RetryCount == MessageRetryPolicy.RetryLimit), Arg.Any<CancellationToken>());
            Assert.False(await harness.Published.Any<Fault<TestEmailEvent>>());
        }
        finally
        {
            await harness.Stop();
        }
    }

    private static ILogger<IntegrationEventEmailConsumer<TestEmailEvent>> Logger =>
        NullLogger<IntegrationEventEmailConsumer<TestEmailEvent>>.Instance;

    private static IEmailComposer<TestEmailEvent> FailingComposer()
    {
        var composer = Substitute.For<IEmailComposer<TestEmailEvent>>();
        composer.ComposeAsync(Event, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("template store down"));
        return composer;
    }

    private static ConsumeContext<TestEmailEvent> Context(int retryAttempt)
    {
        var context = Substitute.For<ConsumeContext<TestEmailEvent>>();
        context.Message.Returns(Event);
        context.MessageId.Returns(Guid.CreateVersion7());
        context.CancellationToken.Returns(CancellationToken.None);
        // MassTransit reads the retry attempt from the ConsumeRetryContext payload.
        var retry = Substitute.For<ConsumeRetryContext>();
        retry.RetryAttempt.Returns(retryAttempt);
        retry.RetryCount.Returns(Math.Max(0, retryAttempt - 1));
        context.TryGetPayload(out Arg.Any<ConsumeRetryContext>()!)
            .Returns(call =>
            {
                call[0] = retry;
                return true;
            });
        Assert.Equal(retryAttempt, context.GetRetryAttempt());
        return context;
    }

    public sealed record TestEmailEvent(DateTimeOffset OccurredAt) : IIntegrationEvent;

    public sealed class TestEmailConsumer(
        IEmailComposer<TestEmailEvent> composer,
        ISharedUnitOfWork sharedUnitOfWork,
        ILogger<IntegrationEventEmailConsumer<TestEmailEvent>> logger,
        TimeProvider timeProvider)
        : IntegrationEventEmailConsumer<TestEmailEvent>(composer, sharedUnitOfWork, logger, timeProvider);
}

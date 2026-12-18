using MassTransit;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Features.IAM.Users.EventHandlers;
using ST.Application.Features.IAM.Users.IntegrationEvents;
using ST.Application.Features.Shared.Notifications.Contracts.Interfaces;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.Users.Events;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Messaging.Consumers;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.Shared.Notifications.Dtos;

namespace ST.Tests.Unit.Infrastructure.IAM;

/// <summary>
/// A one-time code is mailed only for a request that commits: inside a transaction the mail is staged in the outbox and
/// a consumer sends it afterwards, so a rolled-back request never sends its code.
/// </summary>
public sealed class EmailOtpDeliveryTests
{
    private static readonly Guid TenantId = Guid.Parse("0194f700-0000-7000-8000-0000000000c1");
    private static readonly EmailOtpRequestedEvent Requested = new(
        "user-1", "ada@example.test", "Ada", "123456", "Login", DateTimeOffset.Parse("2026-12-17T10:30:00Z", System.Globalization.CultureInfo.InvariantCulture));

    private readonly IEmailService _email = Substitute.For<IEmailService>();
    private readonly IIntegrationEventPublisher _outbox = Substitute.For<IIntegrationEventPublisher>();
    private readonly IIamUnitOfWork _unit = Substitute.For<IIamUnitOfWork>();

    public EmailOtpDeliveryTests()
    {
        _outbox.IsDurable.Returns(true);
        _email.SendEmailAsync(Arg.Any<SendEmailRequest>(), Arg.Any<CancellationToken>())
            .Returns(AppResponses.Success("sent", new SendEmailResponse("id-1", DateTimeOffset.UnixEpoch, "ada@example.test", "subject")));
    }

    [Fact]
    public async Task Without_an_open_transaction_the_code_is_mailed_straight_away()
    {
        _unit.HasActiveTransaction.Returns(false);

        await Handler().Handle(Requested, CancellationToken.None);

        await _email.Received(1).SendEmailAsync(
            Arg.Is<SendEmailRequest>(request => request.To == "ada@example.test" && request.Body.Contains("123456", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
        await _outbox.DidNotReceiveWithAnyArgs().PublishAsync<EmailOtpRequestedIntegrationEvent>(default!, default);
    }

    [Fact]
    public async Task Inside_a_transaction_the_code_is_staged_and_not_mailed()
    {
        _unit.HasActiveTransaction.Returns(true);

        await Handler().Handle(Requested, CancellationToken.None);

        await _email.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default);
        await _outbox.Received(1).PublishAsync(
            Arg.Is<EmailOtpRequestedIntegrationEvent>(staged =>
                staged.TenantId == TenantId && staged.UserId == "user-1" && staged.Code == "123456" && staged.Purpose == "Login"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Inside_a_transaction_with_messaging_off_nothing_is_mailed()
    {
        _unit.HasActiveTransaction.Returns(true);
        _outbox.IsDurable.Returns(false);

        await Handler().Handle(Requested, CancellationToken.None);

        await _email.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default);
        await _outbox.DidNotReceiveWithAnyArgs().PublishAsync<EmailOtpRequestedIntegrationEvent>(default!, default);
    }

    [Fact]
    public async Task The_consumer_mails_a_staged_code()
    {
        var context = Substitute.For<ConsumeContext<EmailOtpRequestedIntegrationEvent>>();
        context.Message.Returns(new EmailOtpRequestedIntegrationEvent(
            "user-1", TenantId, "ada@example.test", "Ada", "654321", "PasswordReset", Requested.ExpiresAt, Requested.ExpiresAt));
        context.CancellationToken.Returns(CancellationToken.None);

        await new EmailOtpRequestedConsumer(_email).Consume(context);

        await _email.Received(1).SendEmailAsync(
            Arg.Is<SendEmailRequest>(request => request.Subject == "Password reset code" && request.Body.Contains("654321", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_consumer_fails_the_message_when_the_mail_server_refuses_so_it_is_retried()
    {
        _email.SendEmailAsync(Arg.Any<SendEmailRequest>(), Arg.Any<CancellationToken>())
            .Returns(AppResponses.Failure<SendEmailResponse>("refused"));
        var context = Substitute.For<ConsumeContext<EmailOtpRequestedIntegrationEvent>>();
        context.Message.Returns(new EmailOtpRequestedIntegrationEvent(
            "user-1", TenantId, "ada@example.test", "Ada", "654321", "Login", Requested.ExpiresAt, Requested.ExpiresAt));

        await Assert.ThrowsAsync<InvalidOperationException>(() => new EmailOtpRequestedConsumer(_email).Consume(context));
    }

    private EmailOtpRequestedEventHandler Handler()
    {
        var tenant = Substitute.For<ICurrentTenantProvider>();
        tenant.TenantId.Returns(TenantId);
        return new EmailOtpRequestedEventHandler(
            _email, _outbox, _unit, tenant, TimeProvider.System, NullLogger<EmailOtpRequestedEventHandler>.Instance);
    }
}

using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Features.IAM.Users.IntegrationEvents;
using ST.Application.Features.IAM.Users.Mappings;
using ST.Application.Features.Shared.Notifications.Contracts.Interfaces;
using ST.Application.Utilities;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.Users.Events;
using ST.Domain.Shared.Contracts.Common;
using ST.SharedKernel.Features.Shared.Notifications.Dtos;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ST.Application.Features.IAM.Users.EventHandlers;

/// <summary>
/// Emails a one-time code. A domain event handler may run inside the request's transaction, which can still roll back, so
/// inside one the mail is staged in the outbox and sent after the commit. Where no transaction is open nothing can roll
/// back, and the mail goes straight out.
/// </summary>
internal sealed class EmailOtpRequestedEventHandler(
    IEmailService emailService,
    IIntegrationEventPublisher integrationEvents,
    IIamUnitOfWork iamUnitOfWork,
    ICurrentTenantProvider tenantProvider,
    TimeProvider timeProvider,
    ILogger<EmailOtpRequestedEventHandler> logger) : INotificationHandler<EmailOtpRequestedEvent>
{
    public async Task Handle(EmailOtpRequestedEvent e, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (iamUnitOfWork.HasActiveTransaction)
        {
            await StageAfterCommitAsync(e, ct).ConfigureAwait(false);
            return;
        }

        var (subject, body) = OtpEmailMessage.Compose(e.Purpose, e.FirstName, e.Code, e.ExpiresAt);
        var result = await emailService.SendEmailAsync(new SendEmailRequest
        {
            To = e.Email,
            Subject = subject,
            Body = body
        }, ct).ConfigureAwait(false);

        if (result.IsSuccess)
        {
            LogDefinitions.LogEmailOtpDelivered(logger, e.Purpose, e.UserId);
        }
        else
        {
            LogDefinitions.LogEmailOtpFailedToDeliver(logger, e.Purpose, e.UserId, result.Message ?? "Unknown error");
        }
    }

    private async Task StageAfterCommitAsync(EmailOtpRequestedEvent e, CancellationToken ct)
    {
        if (!integrationEvents.IsDurable)
        {
            // Messaging is off, so nothing would send the staged mail; sending now could mail a code for a request that rolls back.
            LogDefinitions.LogEmailOtpNotStaged(logger, e.Purpose, e.UserId);
            return;
        }

        await integrationEvents.PublishAsync(
            new EmailOtpRequestedIntegrationEvent(
                e.UserId,
                tenantProvider.TenantId,
                e.Email,
                e.FirstName,
                e.Code,
                e.Purpose,
                e.ExpiresAt,
                timeProvider.GetUtcNow()),
            ct).ConfigureAwait(false);

        LogDefinitions.LogEmailOtpStaged(logger, e.Purpose, e.UserId);
    }
}

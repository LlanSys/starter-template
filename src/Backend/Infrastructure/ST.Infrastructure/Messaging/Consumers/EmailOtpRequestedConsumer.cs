using ST.Application.Features.IAM.Users.IntegrationEvents;
using ST.Application.Features.IAM.Users.Mappings;
using ST.Application.Features.Shared.Notifications.Contracts.Interfaces;
using ST.SharedKernel.Features.Shared.Notifications.Dtos;
using MassTransit;

namespace ST.Infrastructure.Messaging.Consumers;

/// <summary>
/// Sends a one-time code staged by a request that has since committed. A failed send is thrown so MassTransit retries it
/// and, after the last retry, leaves it in the error queue for a person.
/// </summary>
public sealed class EmailOtpRequestedConsumer(IEmailService emailService) : IConsumer<EmailOtpRequestedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<EmailOtpRequestedIntegrationEvent> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var message = context.Message;
        var (subject, body) = OtpEmailMessage.Compose(message.Purpose, message.FirstName, message.Code, message.ExpiresAt);
        var result = await emailService.SendEmailAsync(new SendEmailRequest
        {
            To = message.Email,
            Subject = subject,
            Body = body
        }, context.CancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            throw new InvalidOperationException("The one-time code email could not be delivered.");
        }
    }
}

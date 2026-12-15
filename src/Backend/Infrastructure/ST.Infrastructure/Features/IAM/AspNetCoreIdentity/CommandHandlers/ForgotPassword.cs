using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ST.Application.Features.IAM.Users.Commands;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;
using ST.Infrastructure.Logging;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;

namespace ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;

/// <summary>
/// Accepts a recovery request for any typed email without looking it up. <see cref="PasswordRecoveryWorker"/> finds the
/// account and sends the email later, so neither the answer nor its timing tells whether the account exists.
/// </summary>
internal sealed class ForgotPassword(
    PasswordRecoveryQueue queue,
    ICurrentTenantProvider tenantProvider,
    IOptions<PasswordRecoverySettings> recoveryOptions,
    ILogger<ForgotPassword> logger)
    : IRequestHandler<ForgotPasswordCommand, AppResponse<ForgotPasswordResponse>>
{
    private const string GenericMessage = "If an active account matches that email, recovery instructions have been sent.";
    private readonly PasswordRecoverySettings _recoverySettings = recoveryOptions.Value;

    public Task<AppResponse<ForgotPasswordResponse>> Handle(ForgotPasswordCommand command, CancellationToken cancellationToken)
    {
        if (!queue.TryAdd(new PasswordRecoveryItem(tenantProvider.TenantId, command.Request.Email)))
        {
            ServiceLogDefinitions.LogPasswordRecoveryQueueFull(logger);
        }

        return Task.FromResult(AppResponses.Success(GenericMessage, new ForgotPasswordResponse(
            _recoverySettings.Mode.ToString(),
            _recoverySettings.Mode == PasswordRecoveryMode.EmailOtp)));
    }
}

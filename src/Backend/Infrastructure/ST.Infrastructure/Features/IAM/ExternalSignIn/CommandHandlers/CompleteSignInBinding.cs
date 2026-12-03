using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ST.Application.Features.IAM.ExternalSignIn.Commands;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.ExternalSignIn.Entities;
using ST.Infrastructure.Features.IAM.ExternalSignIn.Services;
using ST.Infrastructure.Logging;
using ST.Infrastructure.Security;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn;
using ST.SharedKernel.Features.Shared.Common.Enums;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.CommandHandlers;

/// <summary>
/// Gate 2: binds the directory from a validated, signed provider token to the workspace that issued the link. The
/// workspace comes from the link (set by the caller as the current tenant); the directory comes only from the token.
/// </summary>
internal sealed partial class CompleteSignInBinding(
    IIamUnitOfWork unitOfWork,
    TimeProvider clock,
    ILogger<CompleteSignInBinding> logger) : IRequestHandler<CompleteSignInBindingCommand, AppResponse<bool>>
{
    public async Task<AppResponse<bool>> Handle(CompleteSignInBindingCommand request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var hash = SingleUseCredential.Hash(request.Ticket);
        var bindingRequest = await unitOfWork.SignInBindingRequestRepository
            .FirstOrDefaultAsync(item => item.TicketHash == hash, cancellationToken)
            .ConfigureAwait(false);

        if (bindingRequest is null || bindingRequest.Provider != request.Provider)
        {
            return AppResponses.Failure<bool>("This directory link isn't valid.");
        }

        if (!bindingRequest.IsUsable(now))
        {
            return AppResponses.Failure<bool>("This directory link has expired or was already used. Ask for a new one.");
        }

        var directoryKey = SignInDirectoryKey.Normalize(request.DirectoryKey);

        // Admin consent reports its directory in unsigned URL parameters. Only the signed token decides; the reported
        // value must merely agree with it.
        if (request.Provider == ExternalSignInProviders.Microsoft
            && (string.IsNullOrWhiteSpace(request.ExpectedDirectoryKey)
                || SignInDirectoryKey.Normalize(request.ExpectedDirectoryKey) != directoryKey))
        {
            return AppResponses.Failure<bool>("Sign in with an account from the Microsoft organization that granted consent.");
        }

        bindingRequest.TryConsume(now);
        await unitOfWork.SignInBindingRequestRepository.UpdateAsync(bindingRequest, cancellationToken).ConfigureAwait(false);

        var alreadyBound = await unitOfWork.SignInBindingRepository
            .AnyAsync(item => item.Provider == request.Provider && item.DirectoryKey == directoryKey, cancellationToken)
            .ConfigureAwait(false);

        if (!alreadyBound)
        {
            var binding = new WorkspaceSignInBinding(bindingRequest.TenantId, request.Provider, directoryKey,
                request.DirectoryLabel, bindingRequest.RequestedByUserId, now);
            await unitOfWork.SignInBindingRepository.CreateAsync(binding, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await unitOfWork.CompleteAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (SignInBindingPersistence.IsUniqueViolation(exception))
        {
            LogDirectoryTaken(logger, request.Provider, bindingRequest.TenantId, exception);
            return AppResponses.Failure<bool>(new AppError(ErrorType.Conflict, "SIGN_IN_DIRECTORY_TAKEN",
                "This directory is already connected to another workspace. Contact support."));
        }
        catch (DbUpdateConcurrencyException exception)
        {
            LogLinkRace(logger, bindingRequest.Id, exception);
            return AppResponses.Failure<bool>("This directory link was already used.");
        }

        SecurityLogDefinitions.LogSecurityEvent(logger, "SignInBindingAdded", bindingRequest.RequestedByUserId,
            $"{request.Provider} directory bound to workspace {bindingRequest.TenantId} through link {bindingRequest.Id}");

        return AppResponses.Success(alreadyBound ? "This directory was already connected." : "Directory connected.", true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A {Provider} directory already bound to another workspace was offered for workspace {TenantId}.")]
    private static partial void LogDirectoryTaken(ILogger logger, string provider, Guid tenantId, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Directory link {RequestId} was used concurrently.")]
    private static partial void LogLinkRace(ILogger logger, Guid requestId, Exception exception);
}

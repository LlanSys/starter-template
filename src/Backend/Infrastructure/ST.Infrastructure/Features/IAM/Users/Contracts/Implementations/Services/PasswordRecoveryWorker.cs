using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Logging;

namespace ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;

/// <summary>Delivers queued password recovery requests, each in its own scope for the workspace it was made in.</summary>
internal sealed class PasswordRecoveryWorker(
    PasswordRecoveryQueue queue, IServiceScopeFactory scopes, ILogger<PasswordRecoveryWorker> logger) : BackgroundService
{
    // A slow mail server must not hold every other person's recovery behind one message.
    private const int MaxParallelDeliveries = 4;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Parallel.ForEachAsync(queue.ReadAllAsync(stoppingToken), new ParallelOptions
            {
                MaxDegreeOfParallelism = MaxParallelDeliveries,
                CancellationToken = stoppingToken
            }, DeliverAsync).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown. Requests still waiting are lost and can be made again.
        }
    }

    private async ValueTask DeliverAsync(PasswordRecoveryItem item, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<IWorkspaceTenantOverride>().TenantId = item.TenantId;
            var delivery = scope.ServiceProvider.GetRequiredService<PasswordRecoveryDelivery>();
            await delivery.DeliverAsync(item.Email, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // A mail server's error text can quote the recipient, so log only the kind of failure.
            ServiceLogDefinitions.LogPasswordRecoveryFailed(logger, exception.GetType().Name);
        }
    }
}

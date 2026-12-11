using ST.Application.Features.ControlPlane.Tenants.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ST.Infrastructure.Features.ControlPlane.Provisioning;

/// <summary>
/// Grants module permissions that the enabling request could not: the workspace lives on this stamp and the Control
/// Panel on another, or the IAM write failed after the ControlPlane commit.
/// </summary>
internal sealed partial class WorkspaceAdministratorAccessWorker(
    IServiceScopeFactory scopes,
    TimeProvider timeProvider,
    ILogger<WorkspaceAdministratorAccessWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5), timeProvider);
        // Disposing the timer ends an idle wait without throwing during shutdown.
        using var stopTimer = stoppingToken.Register(timer.Dispose);

        while (await timer.WaitForNextTickAsync(CancellationToken.None).ConfigureAwait(false)
            && !stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IWorkspaceAdministratorAccess>()
                    .ReconcileAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogSweepFailed(logger, exception.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The workspace administrator access sweep failed ({FailureType}).")]
    private static partial void LogSweepFailed(ILogger logger, string failureType);
}

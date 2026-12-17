using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ST.Application.Features.Shared.WorkTasks;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Contracts.Implementations.Common;
using ST.SharedKernel.Features.Shared.Dashboard;

namespace ST.Infrastructure.Features.Shared.WorkTasks;

/// <summary>
/// Closes task assignments whose source work has gone, in every workspace this host serves: each pass visits the
/// hosted workspaces in turn and keeps one cursor per workspace and kind.
/// </summary>
internal sealed partial class WorkTaskReconciliationWorker(IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<WorkTaskReconciliationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var cursors = new Dictionary<(Guid Tenant, string Kind), Guid?>();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15), clock);
        using var stopTimer = stoppingToken.Register(timer.Dispose);

        while (await timer.WaitForNextTickAsync().ConfigureAwait(false) && !stoppingToken.IsCancellationRequested)
        {
            IReadOnlyList<Guid> tenantIds;
            try
            {
                await using var directoryScope = scopes.CreateAsyncScope();
                tenantIds = await directoryScope.ServiceProvider.GetRequiredService<IModuleTenantDirectory>()
                    .GetHostedTenantsAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception)
            {
                LogRetry(logger, exception);
                continue;
            }

            foreach (var tenantId in tenantIds)
            {
                foreach (var kind in DashboardTaskCatalog.Definitions.Keys)
                {
                    try
                    {
                        await using var scope = scopes.CreateTenantScope(tenantId);
                        var service = scope.ServiceProvider.GetRequiredService<IWorkTaskService>();
                        cursors[(tenantId, kind)] = await service
                            .ReconcileAsync(kind, cursors.GetValueOrDefault((tenantId, kind)), stoppingToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
                    catch (Exception exception) { LogRetry(logger, exception); }
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Task completion history reconciliation will be retried.")]
    private static partial void LogRetry(ILogger logger, Exception exception);
}

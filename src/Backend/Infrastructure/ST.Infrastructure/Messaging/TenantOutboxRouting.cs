using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ST.Domain.Shared.Contracts.Common;

namespace ST.Infrastructure.Messaging;

/// <summary>
/// Keeps the list of workspaces whose outbox the delivery workers visit, refreshed every 30 seconds. The first
/// route is always the host's own default workspace (<c>null</c>), so the host's database is polled even when no
/// customer workspace exists or the directory cannot be read.
/// </summary>
internal sealed partial class TenantOutboxRouting(IServiceScopeFactory scopeFactory, ILogger<TenantOutboxRouting> logger)
    : BackgroundService
{
    private Guid[] _tenantIds = [];

    /// <summary>The next workspace to deliver for, round robin; <c>null</c> means the host's default workspace.</summary>
    public Guid? NextTenant(ref int cursor)
    {
        var tenants = Volatile.Read(ref _tenantIds);
        var slot = (int)((uint)Interlocked.Increment(ref cursor) % (uint)(tenants.Length + 1));
        return slot == 0 ? null : tenants[slot - 1];
    }

    internal void SetTenants(IEnumerable<Guid> tenantIds)
    {
        Volatile.Write(ref _tenantIds, tenantIds.ToArray());
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var directory = scope.ServiceProvider.GetRequiredService<IModuleTenantDirectory>();
                SetTenants(await directory.GetHostedTenantsAsync(stoppingToken).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Stop using stale routes until the control plane is reachable again.
                SetTenants([]);
                LogDirectoryUnavailable(logger, ex);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not refresh the workspaces the outbox delivery visits.")]
    private static partial void LogDirectoryUnavailable(ILogger logger, Exception exception);
}

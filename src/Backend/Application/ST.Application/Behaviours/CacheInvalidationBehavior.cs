using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Utilities;
using ST.Domain.Shared.Contracts.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ST.Application.Behaviours;

/// <summary>
/// MediatR pipeline behavior that invalidates cache entries after a mutation command succeeds.
/// Runs for any command implementing <see cref="ICacheInvalidatorRequest"/>.
///
/// Invalidation publishes a new generation for each declared group or entity key of the current tenant.
/// It runs after the handler, only on success. Once the command has committed, a cache failure is logged
/// and the result is kept: entry expiration then bounds how long a stale read can last.
/// </summary>
public sealed class CacheInvalidationBehavior<TRequest, TResponse>(
    ICacheService cache,
    ICurrentTenantProvider tenantProvider,
    ILogger<CacheInvalidationBehavior<TRequest, TResponse>> logger,
    TimeProvider timeProvider)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : IRequest<TResponse>, ICacheInvalidatorRequest
{
    private static readonly TimeSpan InvalidationBudget = TimeSpan.FromSeconds(3);

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(next);

        var tenant = tenantProvider.TenantId;
        var keys = tenant == Guid.Empty
            ? []
            : request.GroupVersionKeysToInvalidate.Concat(request.DirectInvalidationKeys)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

        var response = await next(cancellationToken).ConfigureAwait(false);

        if (keys.Length == 0 || response is IAppResponse { IsSuccess: false })
        {
            return response;
        }

        // The command may already have committed when the client disconnects.
        // Give invalidation a bounded budget independent of the request's lifetime.
        using var timeout = new CancellationTokenSource(InvalidationBudget, timeProvider);

        foreach (var logicalKey in keys)
        {
            var key = CacheKeys.RequestGeneration(tenant, logicalKey);

            try
            {
                var generation = Guid.CreateVersion7().ToString("N");
                await cache.SetGenerationAsync(key, generation, CacheKeys.GenerationLifetime, timeout.Token).ConfigureAwait(false);
                CacheLogDefinitions.LogCacheBumped(logger, key, generation);
            }
            catch (Exception ex)
            {
                CacheLogDefinitions.LogPostCommitInvalidationFailed(logger, typeof(TRequest).Name, key, ex);
            }
        }

        return response;
    }
}

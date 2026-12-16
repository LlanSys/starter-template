using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Utilities;
using ST.Domain.Shared.Contracts.Common;
using MediatR;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Text;
using ST.SharedKernel.Dtos.Common;

namespace ST.Application.Behaviours;

/// <summary>
/// MediatR pipeline behavior that provides transparent read-through caching
/// for any query implementing <see cref="ICachableRequest"/>.
///
/// Registration order matters — register this AFTER validation behaviors
/// so invalid requests are rejected before a cache lookup.
///
/// Every entry key includes the tenant and the current generation of its group, its user scope and,
/// for non-versioned queries, its entity. Generations are read from the shared store, so a bump by
/// <see cref="CacheInvalidationBehavior{TRequest,TResponse}"/> on any replica retires older entries
/// without key scanning. A request without a tenant is never cached.
/// </summary>
public sealed class CachingBehavior<TRequest, TResponse>(
    ICacheService cache,
    ICurrentTenantProvider tenantProvider,
    ILogger<CachingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : IRequest<TResponse>, ICachableRequest
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(next);

        var tenant = tenantProvider.TenantId;

        if (request.BypassCache || tenant == Guid.Empty)
        {
            return await next(cancellationToken).ConfigureAwait(false);
        }

        string key;

        try
        {
            var groupGeneration = await ResolveGenerationAsync(tenant, CacheKeys.GroupVersion(request.CacheGroup), cancellationToken)
                .ConfigureAwait(false);

            var userGeneration = string.IsNullOrWhiteSpace(request.CacheUserId)
                ? null
                : await ResolveGenerationAsync(tenant, CacheKeys.GroupVersion(request.CacheGroup, request.CacheUserId), cancellationToken)
                    .ConfigureAwait(false);

            var entityGeneration = request.IsVersioned
                ? null
                : await ResolveGenerationAsync(tenant, CacheKeys.Entity(request.CacheGroup, request.Discriminator), cancellationToken)
                    .ConfigureAwait(false);

            key = CacheKeys.RequestEntry(tenant, request, groupGeneration, userGeneration, entityGeneration);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Without the shared generation we cannot know whether a cached value is current.
            CacheLogDefinitions.LogCacheGenerationReadFailed(logger, typeof(TRequest).Name, ex);
            return await next(cancellationToken).ConfigureAwait(false);
        }

        return await cache.GetOrCreateAsync(
            key,
            async ct =>
            {
                CacheLogDefinitions.LogCacheMiss(logger, key);
                return await next(ct).ConfigureAwait(false);
            },
            request.Expiration ?? TimeSpan.FromMinutes(30),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> ResolveGenerationAsync(Guid tenant, string logicalKey, CancellationToken cancellationToken)
    {
        var key = CacheKeys.RequestGeneration(tenant, logicalKey);
        var generation = await cache.GetGenerationAsync(key, cancellationToken).ConfigureAwait(false);

        if (generation is not null)
        {
            return generation;
        }

        // This generation is unique. A concurrent initializer can discard it, but
        // can never revive cached data from an earlier generation.
        generation = Guid.CreateVersion7().ToString("N");
        await cache.SetGenerationAsync(key, generation, CacheKeys.GenerationLifetime, cancellationToken).ConfigureAwait(false);
        return generation;
    }
}

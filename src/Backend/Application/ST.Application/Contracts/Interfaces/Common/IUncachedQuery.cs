namespace ST.Application.Contracts.Interfaces.Common;

/// <summary>
/// Declares a deliberately fresh read: the query always bypasses the query cache, and says why.
/// Use it for operator configuration, security-sensitive reads (permissions, roles, sessions, credentials)
/// and any read that must reflect writes made by background jobs or other writers immediately.
/// A query that is safe to cache implements <see cref="ICachableRequest"/> directly instead.
/// An architecture test rejects a query that sets <see cref="ICachableRequest.BypassCache"/> by hand.
/// </summary>
public interface IUncachedQuery : ICachableRequest
{
    /// <summary>Why this read must never be served from the cache. Required, and must be a real reason.</summary>
    string CacheBypassReason { get; }

    bool ICachableRequest.BypassCache => true;
    string ICachableRequest.CacheGroup => throw new InvalidOperationException("This query bypasses the cache.");
    string ICachableRequest.Discriminator => throw new InvalidOperationException("This query bypasses the cache.");
    string? ICachableRequest.CacheUserId => null;
    bool ICachableRequest.IsVersioned => false;
}

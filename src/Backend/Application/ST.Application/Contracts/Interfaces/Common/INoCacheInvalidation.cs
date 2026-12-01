namespace ST.Application.Contracts.Interfaces.Common;

/// <summary>
/// Declares that a command needs no cache invalidation: it changes no data that a cached query
/// (<see cref="ICachableRequest"/> without <c>BypassCache</c>) reads, or only data whose cached readers
/// deliberately rely on a short expiry (the dashboard summary's user counts).
/// Every command implements either this or <see cref="ICacheInvalidatorRequest"/>; an architecture test
/// enforces it, so a new command that changes cached data cannot silently leave stale results.
/// When a command starts changing data behind a cached query, switch it to <see cref="ICacheInvalidatorRequest"/>.
/// </summary>
public interface INoCacheInvalidation;

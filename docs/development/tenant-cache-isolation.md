# Tenant cache execution and invalidation

The local two-customer acceptance run exposed a cache-miss scope failure: a customer setting was written under the correct tenant, but a queued HybridCache factory lost the request ExecutionContext and resolved the reserved platform workspace. The same risk applies to other ambient actor/request context used by a factory. This was a release-blocking defect, not a passed isolation check.

HybridCacheService now captures and restores the caller's execution context around factory invocation. It awaits the owning scoped factory through cleanup instead of detaching it when the request is cancelled. The original cancellation token still reaches factory I/O. A live coalesced waiter retries if the previous factory owner was cancelled. Never capture a request service in a fire-and-forget cache operation.

GetAsync performs a real lookup without caching a missing value.

## Generations

A cached query result is keyed by a hash of the tenant, request type, user scope, filter and the current generation of its group, its user scope and (for non-versioned queries) its entity. Generations are read from the shared distributed store, never from a replica's local tier. A successful command publishes a new generation for each key it declares in `GroupVersionKeysToInvalidate` and `DirectInvalidationKeys`, within its own tenant. Nothing is deleted: older entries become unreachable and expire. A new generation is unique, so a lost or expired one can never revive an earlier result.

- A request without a tenant is never cached and invalidates nothing.
- A failed `AppResponse` is neither cached nor a reason to invalidate.
- If a generation cannot be read, the query reads from the database.
- If a generation cannot be published after a command has committed, the result is kept and an error is logged. Entry expiration bounds the staleness. Alert on event 2005.
- Invalidation has its own 3 second budget, so a disconnected client cannot skip it.
- Something that writes cached data outside a MediatR command must publish the generation itself.

## Upgrading

Cache keys use the `request-v3` namespace. Deploy all API replicas together; drain old instances before accepting traffic, because old and new replicas do not see each other's invalidations. Do not flush Redis or delete the Data Protection key ring. Old entries expire under their existing TTL. Redis is required for cross-replica generations; a process-local memory provider only coordinates its own process.

Regression coverage uses the real HybridCache implementation for invalidation across two nodes, in-flight reads, expired generations, failed results, execution context across awaits, parallel tenant misses/hits, direct reads and cancellation cleanup/coalescing. A real password-and-authenticator HTTP test creates the same key in the platform workspace and two customer workspaces, warms list/single reads, updates A, rejects a cross-tenant write and deletes A while B remains unchanged. The platform decoy must never appear in either customer's results.

Reference: [.NET 10 HybridCache factory dispatch](https://github.com/dotnet/extensions/blob/release/10.0/src/Libraries/Microsoft.Extensions.Caching.Hybrid/Internal/DefaultHybridCache.StampedeStateT.cs).

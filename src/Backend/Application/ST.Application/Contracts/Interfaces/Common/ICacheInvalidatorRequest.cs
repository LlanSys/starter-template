using System;
using System.Collections.Generic;
using System.Text;

namespace ST.Application.Contracts.Interfaces.Common;

/// <summary>
/// Marks a MediatR command that changes data a cached query reads.
/// After the command succeeds, <see cref="CacheInvalidationBehavior{TRequest,TResponse}"/> publishes a new
/// generation for every declared key within the current tenant, which retires the entries built on it.
///
/// Implement this on write commands: Create*, Update*, Delete*, Approve*, etc.
/// For read queries, implement <see cref="ICachableRequest"/> instead.
/// </summary>
public interface ICacheInvalidatorRequest
{
    /// <summary>
    /// Entity keys, for non-versioned queries of the same group and discriminator.
    /// Example: CacheKeys.Entity("iam-admin-users", command.UserId)
    /// </summary>
    IReadOnlyList<string> DirectInvalidationKeys => [];

    /// <summary>
    /// Group keys. <c>CacheKeys.GroupVersion("customers")</c> retires every entry of the group in the tenant.
    /// <c>CacheKeys.GroupVersion("customers", userId)</c> retires only entries of queries whose
    /// <see cref="ICachableRequest.CacheUserId"/> is that user; shared entries are kept.
    /// </summary>
    IReadOnlyList<string> GroupVersionKeysToInvalidate => [];
}

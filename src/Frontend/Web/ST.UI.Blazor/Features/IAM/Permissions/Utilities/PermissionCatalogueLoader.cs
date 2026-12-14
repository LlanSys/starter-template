using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Permissions.Dtos;

namespace ST.UI.Blazor.Features.IAM.Permissions.Utilities;

/// <summary>
/// Loads every active permission the workspace can grant. The permission search is cursor-paged and serves at most
/// <see cref="PageSize"/> rows a page, so a picker that read only the first page could not offer the rest.
/// </summary>
public static class PermissionCatalogueLoader
{
    /// <summary>The largest page the permission search serves.</summary>
    public const int PageSize = 100;

    public static async Task<AppResponse<IReadOnlyList<PermissionResponse>>> LoadActiveAsync(
        Func<PermissionSearchRequest, Task<AppResponse<PagedResponse<PermissionResponse, Guid>>>> search)
    {
        ArgumentNullException.ThrowIfNull(search);
        var permissions = new List<PermissionResponse>();
        Guid? cursor = null;
        while (true)
        {
            var response = await search(new PermissionSearchRequest(IsActive: true, Cursor: cursor, PageSize: PageSize)).ConfigureAwait(false);
            if (!response.IsSuccess || response.Data is null)
            {
                return AppResponses.Failure<IReadOnlyList<PermissionResponse>>(response.Message ?? "We could not load permissions.");
            }

            permissions.AddRange(response.Data.Items);
            Guid? next = response.Data.HasNextPage ? response.Data.NextCursor : null;
            if (next is null || next == cursor) break;
            cursor = next;
        }

        return AppResponses.Success<IReadOnlyList<PermissionResponse>>(permissions.DistinctBy(permission => permission.Key, StringComparer.OrdinalIgnoreCase).ToArray());
    }
}

using System.Collections.ObjectModel;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Permissions.Dtos;
using ST.UI.Blazor.Features.IAM.Permissions.Utilities;

namespace ST.Tests.Unit.Frontend;

/// <summary>
/// The role and user permission pickers list every active permission. The search serves at most 100 rows a page, so
/// the pickers follow the cursor to the last page instead of showing only the first one.
/// </summary>
public sealed class PermissionCatalogueLoaderTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(83)]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(250)]
    public async Task Loads_every_permission_across_pages(int total)
    {
        var catalogue = Enumerable.Range(1, total)
            .Select(number => new PermissionResponse(Guid.CreateVersion7(), $"journals.action{number:000}", "accounting", "journals", $"action{number:000}", "Fictional permission.", true))
            .ToArray();
        var requests = new List<PermissionSearchRequest>();

        var loaded = await PermissionCatalogueLoader.LoadActiveAsync(request =>
        {
            requests.Add(request);
            return Task.FromResult(Page(catalogue, request));
        });

        Assert.True(loaded.IsSuccess);
        Assert.Equal(catalogue.Select(permission => permission.Key).Order(StringComparer.Ordinal), loaded.Data!.Select(permission => permission.Key).Order(StringComparer.Ordinal));
        Assert.All(requests, request => Assert.True(request.IsActive));
        Assert.Equal(Math.Max(1, (total + 99) / 100), requests.Count);
    }

    [Fact]
    public async Task A_failed_page_reports_the_failure_instead_of_a_partial_list()
    {
        var catalogue = Enumerable.Range(1, 150)
            .Select(number => new PermissionResponse(Guid.CreateVersion7(), $"journals.action{number:000}", "accounting", "journals", $"action{number:000}", "Fictional permission.", true))
            .ToArray();

        var loaded = await PermissionCatalogueLoader.LoadActiveAsync(request => Task.FromResult(request.Cursor is null
            ? Page(catalogue, request)
            : AppResponses.Failure<PagedResponse<PermissionResponse, Guid>>("The IAM administration service timed out. Please try again.")));

        Assert.False(loaded.IsSuccess);
        Assert.Equal("The IAM administration service timed out. Please try again.", loaded.Message);
    }

    /// <summary>Serves a page the way the API does: ordered by id, at most 100 rows, the last id as the next cursor.</summary>
    private static AppResponse<PagedResponse<PermissionResponse, Guid>> Page(IReadOnlyList<PermissionResponse> catalogue, PermissionSearchRequest request)
    {
        var size = Math.Clamp(request.PageSize, 1, 100);
        var page = catalogue.OrderBy(permission => permission.Id)
            .Where(permission => request.Cursor is null || permission.Id.CompareTo(request.Cursor.Value) > 0)
            .Take(size + 1).ToList();
        var next = page.Count > size;
        if (next) page.RemoveAt(size);
        return AppResponses.Success(new PagedResponse<PermissionResponse, Guid>
        {
            Items = new Collection<PermissionResponse>(page),
            HasNextPage = next,
            NextCursor = next ? page[^1].Id : Guid.Empty
        });
    }
}

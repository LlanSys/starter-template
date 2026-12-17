using Asp.Versioning;
using ST.Api.Common.Authorization;
using ST.Api.Common.Controllers;
using ST.Application.Features.IAM.Users.Queries;
using ST.SharedKernel.Features.IAM.Users;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ST.Api.Features.IAM.Users.Controllers;

/// <summary>Read-only staff lookup for pickers in other modules: active users of the caller's workspace only.</summary>
[RequireModule("iam")]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/iam/directory/users")]
[ApiController]
[Authorize]
public sealed class StaffDirectoryController(ISender sender) : BaseController
{
    [HttpGet]
    [RequirePermission(StaffDirectory.SearchPermission)]
    public async Task<IActionResult> Search(CancellationToken ct, [FromQuery] string? search = null,
        [FromQuery] int take = StaffDirectory.MaxSearchResults)
    {
        return HandleResponse(await sender.Send(new SearchStaffDirectoryQuery(search, take), ct).ConfigureAwait(false));
    }

    [HttpPost("resolve")]
    [RequirePermission(StaffDirectory.SearchPermission)]
    public async Task<IActionResult> Resolve([FromBody] ResolveDirectoryUsersRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return HandleResponse(await sender.Send(new ResolveStaffDirectoryQuery(request.Ids ?? []), ct).ConfigureAwait(false));
    }
}

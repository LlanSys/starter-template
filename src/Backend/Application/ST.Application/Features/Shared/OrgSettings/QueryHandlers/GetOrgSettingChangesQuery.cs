using MediatR;
using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Domain.Features.Shared.Contracts;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.Shared.OrgSettings.Dtos;
namespace ST.Application.Features.Shared.OrgSettings.QueryHandlers;
public sealed record GetOrgSettingChangesQuery : IRequest<AppResponse<IReadOnlyList<OrgSettingChangeResponse>>>, ICachableRequest
{
    public string CacheGroup => "tenant-settings";
    public string Discriminator => "catalogue-history-v1";
    public string? CacheUserId => null;
    public bool IsVersioned => true;
}
internal sealed class GetOrgSettingChangesHandler(ISharedUnitOfWork unit, IAccountDisplayNames displayNames) : IRequestHandler<GetOrgSettingChangesQuery, AppResponse<IReadOnlyList<OrgSettingChangeResponse>>>
{
    public async Task<AppResponse<IReadOnlyList<OrgSettingChangeResponse>>> Handle(GetOrgSettingChangesQuery request, CancellationToken cancellationToken)
    {
        var rows = await unit.OrgSettingRepository.GetChangesAsync(cancellationToken).ConfigureAwait(false);
        // The history shows who changed a setting by name; the stored actor id never reaches the screen.
        var names = await displayNames.FindAsync(rows.Select(row => row.CreatedBy), cancellationToken).ConfigureAwait(false);
        return AppResponses.Success<IReadOnlyList<OrgSettingChangeResponse>>(rows.Select(row => new OrgSettingChangeResponse(row.Key,
            row.PreviousValue, row.Value, row.Reset, names.GetValueOrDefault(row.CreatedBy, IAccountDisplayNames.UnknownUser), row.CreatedAt)).ToArray());
    }
}

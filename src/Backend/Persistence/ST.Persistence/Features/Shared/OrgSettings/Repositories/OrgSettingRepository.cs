using ST.Domain.Features.Shared.OrgSettings.Contracts.Repositories;
using ST.Domain.Features.Shared.OrgSettings.Entities;
using ST.Domain.Shared;
using ST.Persistence.Common;
using ST.Persistence.Common.Repositories;
using ST.Persistence.Features.Shared.DataContext;
using Microsoft.EntityFrameworkCore;

namespace ST.Persistence.Features.Shared.OrgSettings.Repositories;

public class OrgSettingRepository(SharedDBContext dbContext)
    : Repository<OrgSetting>(dbContext), IOrgSettingRepository
{
    public Task LockSettingAsync(string key, CancellationToken cancellationToken)
    {
        return TransactionLock.AcquireAsync(
            dbContext,
            $"{ProductIdentity.Prefix}:OrgSetting:{dbContext.CurrentTenantId:D}:{key}",
            cancellationToken);
    }

    public async Task RecordChangeAsync(OrgSettingChange change, CancellationToken cancellationToken)
    {
        await dbContext.OrgSettingChanges.AddAsync(change, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OrgSettingChange>> GetChangesAsync(CancellationToken cancellationToken)
    {
        return await dbContext.OrgSettingChanges.AsNoTracking().OrderByDescending(change => change.CreatedAt)
            .ThenByDescending(change => change.Id).Take(100).ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}

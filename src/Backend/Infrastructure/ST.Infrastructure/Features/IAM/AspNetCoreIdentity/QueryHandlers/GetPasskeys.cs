using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Application.Features.IAM.Users.Queries;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Settings;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ST.Infrastructure.Features.IAM.AspNetCoreIdentity.QueryHandlers;

internal sealed class GetPasskeys(
    IUserContextService userContext,
    UserManager<AppUser> userManager,
    IOptions<PasskeySettings> passkeySettings) : IRequestHandler<GetPasskeysQuery, AppResponse<IReadOnlyList<PasskeyResponse>>>
{
    public async Task<AppResponse<IReadOnlyList<PasskeyResponse>>> Handle(GetPasskeysQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(userContext.GetCurrentContext().AppUserId))
        {
            return AppResponses.Failure<IReadOnlyList<PasskeyResponse>>("User must be authenticated.");
        }

        var user = await userManager.Users
            .Include(u => u.Fido2Credentials)
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userContext.GetCurrentContext().AppUserId, cancellationToken)
            .ConfigureAwait(false);

        if (user == null)
        {
            return AppResponses.Failure<IReadOnlyList<PasskeyResponse>>("User not found.");
        }

        var serverDomain = passkeySettings.Value.ServerDomain;
        var passkeys = user.Fido2Credentials
            .OrderBy(c => c.RegDate)
            .Select(c => new PasskeyResponse(
                c.Id,
                "Passkey - " + c.RegDate.ToString("MMM dd, yyyy", CultureInfo.InvariantCulture),
                c.RegDate,
                PasskeyRelyingParty.Normalize(c.RelyingPartyDomain),
                PasskeyRelyingParty.IsUsableAt(c.RelyingPartyDomain, serverDomain)))
            .ToList();

        return AppResponses.Success<IReadOnlyList<PasskeyResponse>>(passkeys);
    }
}

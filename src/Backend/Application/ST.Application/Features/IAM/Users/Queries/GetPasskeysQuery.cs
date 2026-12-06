using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using MediatR;
using System.Collections.Generic;

namespace ST.Application.Features.IAM.Users.Queries;

public record GetPasskeysQuery : IRequest<AppResponse<IReadOnlyList<PasskeyResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Passkey list is security-sensitive; a removed credential must not appear.";
}

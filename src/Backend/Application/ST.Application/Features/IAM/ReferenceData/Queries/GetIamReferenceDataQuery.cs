using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Utilities;
using ST.Domain.Features.IAM.Contracts;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ReferenceData.Dtos;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ST.Application.Features.IAM.ReferenceData.Queries;

public sealed record GetIamReferenceDataQuery : IRequest<AppResponse<IamReferenceDataResponse>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Administration forms must offer the current reference values.";
}

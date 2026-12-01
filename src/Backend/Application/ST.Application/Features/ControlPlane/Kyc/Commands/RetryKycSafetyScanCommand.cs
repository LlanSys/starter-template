using ST.Application.Contracts.Interfaces.Common;
using MediatR;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane.Kyc.Dtos;
namespace ST.Application.Features.ControlPlane.Kyc.Commands;
public sealed record RetryKycSafetyScanCommand(Guid TenantId, Guid DocumentId, RetryKycSafetyScanRequest Request) : IRequest<AppResponse<bool>>, INoCacheInvalidation;

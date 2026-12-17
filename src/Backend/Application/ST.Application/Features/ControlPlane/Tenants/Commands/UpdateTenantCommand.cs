using ST.Application.Utilities;
using ST.Application.Contracts.Interfaces.Common;
using System.Collections.Generic;
using System; using ST.SharedKernel.Dtos.Common; using ST.SharedKernel.Features.ControlPlane.Tenants.Dtos; using MediatR;  using ST.Application.Contracts.Interfaces.Common; using System.Collections.Generic;  namespace ST.Application.Features.ControlPlane.Tenants.Commands;  public record UpdateTenantCommand(Guid Id, UpdateTenantRequest Request) : IRequest<AppResponse<TenantResponse>>, ICacheInvalidatorRequest {     public IReadOnlyList<string> GroupVersionKeysToInvalidate => [CacheKeys.GroupVersion("tenants")];     }

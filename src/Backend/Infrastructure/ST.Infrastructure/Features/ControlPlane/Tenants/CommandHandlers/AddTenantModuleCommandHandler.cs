using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ST.Application.Features.ControlPlane.Modules;
using ST.Application.Features.ControlPlane.Tenants.Commands;
using ST.Application.Features.ControlPlane.Tenants.Contracts;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.SharedKernel.Dtos.Common;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;
using ST.SharedKernel.Extensions;
using ST.Infrastructure.Logging;
using ST.Domain.Shared.Contracts.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ST.Infrastructure.Features.ControlPlane.Tenants.CommandHandlers;

public partial class AddTenantModuleCommandHandler : IRequestHandler<AddTenantModuleCommand, AppResponse<TenantResponse>>
{
    private readonly TimeProvider _timeProvider;
    private readonly IControlPlaneUnitOfWork _unitOfWork;
    private readonly ILogger<AddTenantModuleCommandHandler> _logger;
    private readonly ICurrentActorProvider _actorProvider;
    private readonly IWorkspaceAdministratorAccess _administratorAccess;

    public AddTenantModuleCommandHandler(
        IControlPlaneUnitOfWork unitOfWork,
        ILogger<AddTenantModuleCommandHandler> logger,
        ICurrentActorProvider actorProvider,
        TimeProvider timeProvider,
        IWorkspaceAdministratorAccess administratorAccess)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
        _timeProvider = timeProvider;
        _actorProvider = actorProvider;
        _administratorAccess = administratorAccess;
    }

    public async Task<AppResponse<TenantResponse>> Handle(AddTenantModuleCommand request, CancellationToken cancellationToken)
    {
        var tenant = await _unitOfWork.Tenants.FindAll().AsTracking()
            .Include(t => t.Modules)
            .FirstOrDefaultAsync(t => t.Id == request.TenantId, cancellationToken)
            .ConfigureAwait(false);

        if (tenant == null)
        {
            return AppResponses.Failure<TenantResponse>("Tenant not found.");
        }

        var moduleKey = request.Request.ModuleKey.Trim();
        var definitions = await _unitOfWork.Modules.ListAsync(ct: cancellationToken).ConfigureAwait(false);
        var definition = definitions.FirstOrDefault(module => module.IsActive && !module.IsRetired
            && string.Equals(module.Key, moduleKey, StringComparison.OrdinalIgnoreCase));

        if (definition is null || !ModuleImplementations.Contains(definition.Key))
        {
            return AppResponses.Failure<TenantResponse>("Select an active, implemented module from the catalogue.");
        }

        // Workspace setup assigns the essential modules, so they are never a missing dependency.
        var missing = definition.DependencyKeys
            .Select(key => definitions.FirstOrDefault(module => string.Equals(module.Key, key, StringComparison.OrdinalIgnoreCase)))
            .Where(dependency => dependency is { IsEssential: false } && !tenant.Modules.Any(module => IsAvailable(module)
                && string.Equals(module.ModuleKey, dependency.Key, StringComparison.OrdinalIgnoreCase)))
            .Select(dependency => dependency!.Name)
            .ToArray();

        if (missing.Length > 0)
        {
            return AppResponses.Failure<TenantResponse>($"Enable these modules first: {string.Join(", ", missing)}.");
        }

        moduleKey = definition.Key;
        var existingModule = tenant.Modules.FirstOrDefault(m => string.Equals(m.ModuleKey, moduleKey, StringComparison.OrdinalIgnoreCase));

        if (existingModule != null)
        {
            if (!IsAvailable(existingModule))
            {
                existingModule.IsActive = true;
                existingModule.ExpiresAt = request.Request.ExpiresAt;
                existingModule.UpdatedAt = _timeProvider.GetUtcNow();
                existingModule.UpdatedBy = _actorProvider.ActorId;
            }
            else
            {
                return AppResponses.Failure<TenantResponse>($"Module '{moduleKey}' is already active for this tenant.");
            }
        }
        else
        {
            await _unitOfWork.TenantModules.CreateAsync(new TenantModule
            {
                TenantId = tenant.Id,
                ModuleKey = moduleKey,
                IsActive = true,
                ExpiresAt = request.Request.ExpiresAt,
                CreatedBy = _actorProvider.ActorId
            }, cancellationToken).ConfigureAwait(false);
        }

        await _unitOfWork.CompleteAsync(cancellationToken).ConfigureAwait(false);
        await GrantAdministratorAccessAsync(tenant.Id, moduleKey, cancellationToken).ConfigureAwait(false);

        ControlPlaneLogDefinitions.LogTenantModuleAdded(_logger, moduleKey, tenant.Id);

        var dto = new TenantResponse
        {
            Id = tenant.Id,
            Identifier = tenant.Identifier,
            DisplayName = tenant.DisplayName,
            HostName = tenant.HostName,
            ContactEmail = tenant.ContactEmail,
            CustomerReference = tenant.CustomerReference,
            MaxUsers = tenant.MaxUsers,
            SubscriptionTier = tenant.SubscriptionTier.ToDisplayString(),
            Status = tenant.Status.ToDisplayString(),
            DeploymentStampId = tenant.DeploymentStampId,
            DatabaseProvider = tenant.DatabaseProvider,
            DatabaseConnectionString = tenant.DatabaseConnectionString != null ? "********" : null,
            EnabledModules = tenant.Modules.Where(m => m.IsActive).Select(m => m.ModuleKey).ToList(),
            CreatedAt = tenant.CreatedAt,
            UpdatedAt = tenant.UpdatedAt
        };

        return AppResponses.Success(dto);
    }

    private bool IsAvailable(TenantModule module)
    {
        return module.IsActive && (module.ExpiresAt is null || module.ExpiresAt > _timeProvider.GetUtcNow());
    }

    private async Task GrantAdministratorAccessAsync(Guid tenantId, string moduleKey, CancellationToken cancellationToken)
    {
        try
        {
            await _administratorAccess.GrantAvailableAsync(tenantId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The module is already committed in ControlPlane. WorkspaceAdministratorAccessWorker retries the IAM grant.
            LogAdministratorGrantDeferred(_logger, tenantId, moduleKey, exception.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Module {ModuleKey} is enabled for workspace {TenantId}; its administrator grant will be retried ({FailureType}).")]
    private static partial void LogAdministratorGrantDeferred(ILogger logger, Guid tenantId, string moduleKey, string failureType);
}

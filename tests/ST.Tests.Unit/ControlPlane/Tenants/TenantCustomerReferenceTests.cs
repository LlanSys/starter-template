using System.Linq.Expressions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Features.ControlPlane.Tenants.Commands;
using ST.Application.Features.ControlPlane.Tenants.Contracts;
using ST.Application.Features.ControlPlane.Tenants.Validators;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.Domain.Features.ControlPlane.Tenants;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Domain.Shared;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Features.ControlPlane.Tenants.CommandHandlers;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;

namespace ST.Tests.Unit.ControlPlane.Tenants;

public sealed class TenantCustomerReferenceTests
{
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task CustomerWorkspaceCannotClearItsReference(string requested)
    {
        var tenant = CreateTenant();
        tenant.SetCustomerReference("CUST-1");

        var result = await UpdateAsync(tenant, requested);

        Assert.False(result.IsSuccess);
        Assert.Equal("CUST-1", tenant.CustomerReference);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task EveryNewCustomerGetsAReference(string? requested)
    {
        var stamp = new DeploymentStamp { Name = "Stamp", TargetResourceGroup = "test-rg", CreatedBy = "test" };
        var unit = Substitute.For<IControlPlaneUnitOfWork>();
        unit.Tenants.NextCustomerNumberAsync(Arg.Any<CancellationToken>()).Returns(42);
        unit.DeploymentStamps.FirstOrDefaultAsync(Arg.Any<Expression<Func<DeploymentStamp, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(stamp);
        var actor = Substitute.For<ICurrentActorProvider>();
        actor.ActorId.Returns("operator-id");
        var handler = new CreateTenantCommandHandler(unit, Substitute.For<ILogger<CreateTenantCommandHandler>>(),
            Substitute.For<IEncryptionService>(), Substitute.For<IStampProvisioner>(), actor, TimeProvider.System);

        var result = await handler.Handle(new CreateTenantCommand(new CreateTenantRequest
        {
            Identifier = "acme",
            DisplayName = "Acme",
            HostName = "acme.example.com",
            SubscriptionTier = "Basic",
            DeploymentStampId = stamp.Id,
            CustomerReference = requested
        }), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Matches($"^{ProductIdentity.ProductCode}-[0-9]{{2}}-00042-[0-9]{{2}}$", result.Data!.CustomerReference);
        Assert.True(CustomerReferenceFormat.IsValid(result.Data.CustomerReference));
    }

    [Fact]
    public void FormatShowsProductYearAndNumber()
    {
        var reference = CustomerReferenceFormat.Create("LP03", new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero), 42);

        Assert.Equal("LP03-26-00042-73", reference);
    }

    [Fact]
    public void ProductsSharingInitialsIssueDifferentReferences()
    {
        var joined = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);

        Assert.NotEqual(CustomerReferenceFormat.Create("LS02", joined, 42), CustomerReferenceFormat.Create("LS04", joined, 42));
    }

    [Fact]
    public void CheckDigitsCatchEverySingleCharacterMistakeAndSwap()
    {
        var reference = CustomerReferenceFormat.Create("LP03", new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero), 42);

        for (var i = 0; i < reference.Length; i++)
        {
            foreach (var replacement in "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ".Where(character => character != reference[i]))
            {
                Assert.False(CustomerReferenceFormat.IsValid(reference[..i] + replacement + reference[(i + 1)..]));
            }

            if (i > 0 && reference[i] != reference[i - 1])
            {
                Assert.False(CustomerReferenceFormat.IsValid(reference[..(i - 1)] + reference[i] + reference[i - 1] + reference[(i + 1)..]));
            }
        }
    }

    [Theory]
    [InlineData("CUST-2")]
    [InlineData("N/A")]
    public async Task InvalidReferenceIsRejected(string requested)
    {
        var tenant = CreateTenant();
        tenant.SetCustomerReference("CUST-1");

        Assert.False((await UpdateAsync(tenant, requested)).IsSuccess);
        Assert.Equal("CUST-1", tenant.CustomerReference);
    }

    [Fact]
    public async Task ReferenceThisProductHasNotIssuedIsRejected()
    {
        var tenant = CreateTenant();
        tenant.SetCustomerReference("CUST-1");

        Assert.False((await UpdateAsync(tenant, CustomerReferenceFormat.Create(DateTimeOffset.UnixEpoch, 7))).IsSuccess);
        Assert.Equal("CUST-1", tenant.CustomerReference);
    }

    [Theory]
    [InlineData(null, "CUST-1")]
    [InlineData(" zz99-26-00002-64 ", "ZZ99-26-00002-64")]
    public async Task UpdateKeepsOrReplacesTheReference(string? requested, string expected)
    {
        var tenant = CreateTenant();
        tenant.SetCustomerReference("CUST-1");

        var result = await UpdateAsync(tenant, requested);

        Assert.True(result.IsSuccess);
        Assert.Equal(expected, tenant.CustomerReference);
        Assert.Equal(expected, result.Data!.CustomerReference);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VendorWorkspacesCannotHaveAReference(bool demo)
    {
        var tenant = CreateTenant();
        if (demo)
        {
            tenant.IsDemo = true;
        }
        else
        {
            tenant.Id = Tenant.PlatformTenantId;
        }

        var result = await UpdateAsync(tenant, "CUST-1");

        Assert.False(result.IsSuccess);
        Assert.Null(tenant.CustomerReference);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("CUST-0042", true)]
    [InlineData("cust 42", false)]
    [InlineData("-cust", false)]
    [InlineData("cust/42", false)]
    public void ValidatorsCheckTheFormat(string? reference, bool valid)
    {
        var create = new CreateTenantCommandValidator().Validate(new CreateTenantCommand(new CreateTenantRequest
        {
            Identifier = "acme",
            DisplayName = "Acme",
            HostName = "acme.example.com",
            SubscriptionTier = "Basic",
            DeploymentStampId = Guid.CreateVersion7(),
            CustomerReference = reference
        }));
        var update = new UpdateTenantCommandValidator().Validate(
            new UpdateTenantCommand(Guid.CreateVersion7(), CreateUpdate(reference)));

        Assert.Equal(valid, create.IsValid);
        Assert.Equal(valid, update.IsValid);
    }

    private static async Task<AppResponse<TenantResponse>> UpdateAsync(Tenant tenant, string? reference)
    {
        var unit = Substitute.For<IControlPlaneUnitOfWork>();
        unit.Tenants.FindByIdAsync(tenant.Id, Arg.Any<CancellationToken>()).Returns(tenant);
        var actor = Substitute.For<ICurrentActorProvider>();
        actor.ActorId.Returns("operator-id");
        var handler = new UpdateTenantCommandHandler(unit, Substitute.For<ILogger<UpdateTenantCommandHandler>>(),
            Substitute.For<IEncryptionService>(), actor, TimeProvider.System);

        return await handler.Handle(new UpdateTenantCommand(tenant.Id, CreateUpdate(reference)), CancellationToken.None);
    }

    private static UpdateTenantRequest CreateUpdate(string? reference)
    {
        return new UpdateTenantRequest
        {
            DisplayName = "Acme",
            HostName = "acme.example.com",
            SubscriptionTier = "Basic",
            CustomerReference = reference
        };
    }

    private static Tenant CreateTenant()
    {
        return new Tenant
        {
            Identifier = "acme",
            DisplayName = "Acme",
            HostName = "acme.example.com",
            CreatedBy = "operator-id"
        };
    }
}

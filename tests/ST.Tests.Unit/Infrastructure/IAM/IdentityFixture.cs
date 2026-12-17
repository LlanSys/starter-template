using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;
using ST.SharedKernel.Features.ControlPlane;

namespace ST.Tests.Unit.Infrastructure.IAM;

/// <summary>An in-memory IAM database with one workspace and a platform workspace, for the identity helper tests.</summary>
internal sealed class IdentityFixture : IDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);
    private readonly SqliteConnection _connection;

    public IdentityFixture(Guid? tenantId = null)
    {
        TenantId = tenantId ?? Guid.CreateVersion7();
        Tenant = Substitute.For<ICurrentTenantProvider>();
        Tenant.TenantId.Returns(TenantId);
        var actor = Substitute.For<ICurrentActorProvider>();
        actor.ActorId.Returns("test-actor");
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        Iam = new AdminUserSearchTests.TestIamDBContext(
            new DbContextOptionsBuilder<AdminUserSearchTests.TestIamDBContext>().UseSqlite(_connection).Options, Tenant, actor);
        Iam.Database.EnsureCreated();
    }

    public Guid TenantId { get; }

    public ICurrentTenantProvider Tenant { get; }

    public AdminUserSearchTests.TestIamDBContext Iam { get; }

    /// <summary>A person who passes every condition, unless <paramref name="change"/> breaks one.</summary>
    public async Task<AppUser> AddAsync(string userName, string firstName, string lastName,
        Action<AppUser, AdminUserSearchTests.TestIamDBContext>? change = null, Guid? tenantId = null)
    {
        var user = AppUser.CreateAccount(Now, tenantId ?? TenantId, userName, firstName, lastName, userName + "@kilima.example", null, "test-actor");
        user.IsActive = true;
        user.EmailConfirmed = true;
        user.TwoFactorEnabled = true;
        change?.Invoke(user, Iam);
        Iam.Users.Add(user);

        // A write must target the current workspace, so seed another workspace's account while it is current.
        Tenant.TenantId.Returns(user.TenantId);
        await Iam.SaveChangesAsync();
        Tenant.TenantId.Returns(TenantId);
        Iam.ChangeTracker.Clear();
        return user;
    }

    public void AddClaim(AppUser user, string type, string value)
    {
        Iam.UserClaims.Add(new IdentityUserClaim<string> { UserId = user.Id, ClaimType = type, ClaimValue = value });
    }

    public Task<AppUser> AddPlatformStaffAsync(string userName, string firstName, string lastName)
    {
        return AddAsync(userName, firstName, lastName, (user, iam) => iam.UserClaims.Add(new IdentityUserClaim<string>
        {
            UserId = user.Id, ClaimType = PlatformAccess.StaffClaim, ClaimValue = "true"
        }), PlatformTenant);
    }

    public static Guid PlatformTenant => ST.Domain.Features.ControlPlane.Tenants.Entities.Tenant.PlatformTenantId;

    public TimeProvider Clock { get; } = new FixedClock();

    public async Task<bool> IsEligibleAsync(AppUser user)
    {
        return await new ActiveHumanAccount(Iam, Tenant, Clock).IsEligibleAsync(user.Id, CancellationToken.None);
    }

    public async Task AssertNotEligibleAsync(AppUser user)
    {
        Assert.False(await IsEligibleAsync(user));
        Assert.DoesNotContain(user.Id, await EligibleIdsAsync());
    }

    public async Task<string[]> EligibleIdsAsync()
    {
        return await ActiveHumanAccount.WhereEligible(Iam.Users.IgnoreQueryFilters().Where(user => user.TenantId == TenantId), Iam, Now)
            .Select(user => user.Id).ToArrayAsync();
    }

    public async Task<string[]> PersonIdsAsync()
    {
        return await ActiveHumanAccount.WherePerson(Iam.Users.IgnoreQueryFilters().Where(user => user.TenantId == TenantId), Iam, Now)
            .Select(user => user.Id).ToArrayAsync();
    }

    public Task<IReadOnlyDictionary<string, string>> NamesAsync(params string[] ids)
    {
        return new AccountDisplayNames(Iam, Tenant).FindAsync(ids, CancellationToken.None);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public void Dispose()
    {
        Iam.Dispose();
        _connection.Dispose();
    }
}

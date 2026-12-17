using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using NSubstitute;
using ST.Api.Middleware;
using ST.Application.Features.ControlPlane.Modules;
using ST.Domain.Features.ControlPlane.Modules.Entities;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Features.Shared.WorkTasks;
using ST.Persistence.Features.IAM.DataContext;
using ST.SharedKernel.Features.Shared.Dashboard;

namespace ST.Tests.Unit.Infrastructure.IAM;

/// <summary>
/// A role made from a module's role template stores the template's module key. The tenant's enabled modules come from
/// the module catalogue. When the two differ only in case (for example "accounting" and "Accounting"), the role must
/// keep its permissions. SQLite compares text case-sensitively, like a case-sensitive database collation, so these tests run the real queries.
/// </summary>
public sealed class ModuleKeyCaseTests
{
    private const string Permission = "journals.post";

    public static TheoryData<string, string> KeysThatDifferOnlyInCase => new()
    {
        { "accounting", "Accounting" },
        { "Accounting", "accounting" },
        { "ACCOUNTING", "Accounting" },
        { " accounting ", "ACCOUNTING" }
    };

    [Theory]
    [MemberData(nameof(KeysThatDifferOnlyInCase))]
    public async Task Live_authority_keeps_the_permissions_of_a_role_whose_module_key_differs_only_in_case(string roleModule, string enabledModule)
    {
        using var fixture = new Fixture();
        var user = await fixture.AddAccountantAsync(roleModule);
        var context = fixture.SignedInRequest(user);
        ClaimsPrincipal? seen = null;
        var middleware = new LiveAuthorityMiddleware(next =>
        {
            seen = next.User;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, fixture.Iam, fixture.Policy(enabledModule));

        Assert.NotNull(seen);
        Assert.True(seen.IsInRole("Accountant"));
        Assert.Contains(seen.Claims, claim => claim.Type == "permission" && claim.Value == Permission);
    }

    [Theory]
    [MemberData(nameof(KeysThatDifferOnlyInCase))]
    public async Task Task_assignee_eligibility_keeps_a_role_whose_module_key_differs_only_in_case(string roleModule, string enabledModule)
    {
        using var fixture = new Fixture();
        var user = await fixture.AddAccountantAsync(roleModule);
        var eligibility = new TaskAssigneeEligibility(fixture.Iam, fixture.Tenant, fixture.Policy(enabledModule), TimeProvider.System);
        var definition = new DashboardTaskDefinition("journal-review", "Journal review", "A journal is waiting to be posted.",
            "Review journal", false, [Permission]);

        var assignees = await eligibility.FindAsync(definition, null, null, CancellationToken.None);

        Assert.Equal(user.Id, Assert.Single(assignees).UserId);
    }

    [Fact]
    public async Task A_role_of_a_module_the_tenant_has_not_enabled_still_loses_its_permissions()
    {
        using var fixture = new Fixture();
        var user = await fixture.AddAccountantAsync("accounting");
        var context = fixture.SignedInRequest(user);
        ClaimsPrincipal? seen = null;
        var middleware = new LiveAuthorityMiddleware(next =>
        {
            seen = next.User;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, fixture.Iam, fixture.Policy("payments"));

        Assert.NotNull(seen);
        Assert.False(seen.IsInRole("Accountant"));
        Assert.DoesNotContain(seen.Claims, claim => claim.Type == "permission" && claim.Value == Permission);
        var eligibility = new TaskAssigneeEligibility(fixture.Iam, fixture.Tenant, fixture.Policy("payments"), TimeProvider.System);
        var definition = new DashboardTaskDefinition("journal-review", "Journal review", "A journal is waiting to be posted.",
            "Review journal", false, [Permission]);
        Assert.Empty(await eligibility.FindAsync(definition, null, null, CancellationToken.None));
    }

    [Theory]
    [InlineData("Accounting", "accounting")]
    [InlineData(" IAM ", "iam")]
    public void Stored_module_keys_have_one_form(string written, string stored)
    {
        Assert.Equal(stored, new AppRole { ModuleKey = written }.ModuleKey);
        Assert.Equal(stored, new TenantModule { ModuleKey = written, CreatedBy = "test" }.ModuleKey);
        Assert.Equal(stored, new ModuleDefinition { Key = written, Name = "Module", CreatedBy = "test" }.Key);
        Assert.Equal(stored, new ModuleCatalogueEntry { ModuleKey = written, Key = "k", Title = "t", CreatedBy = "test" }.ModuleKey);
        Assert.Equal(stored, new ModuleFeatureFlag { ModuleKey = written, Key = "k", Name = "n", CreatedBy = "test" }.ModuleKey);
        Assert.Equal(stored, ModuleKeys.Normalize(written));
        Assert.Null(new AppRole { ModuleKey = "  " }.ModuleKey);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly SqliteConnection _connection;

        public Fixture()
        {
            Tenant = Substitute.For<ICurrentTenantProvider>();
            Tenant.TenantId.Returns(TenantId);
            var actor = Substitute.For<ICurrentActorProvider>();
            actor.ActorId.Returns("test-actor");
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
            Iam = new TestIamDBContext(new DbContextOptionsBuilder<TestIamDBContext>().UseSqlite(_connection).Options, Tenant, actor);
            Iam.Database.EnsureCreated();
        }

        public Guid TenantId { get; } = Guid.CreateVersion7();

        public ICurrentTenantProvider Tenant { get; }

        public TestIamDBContext Iam { get; }

        public async Task<AppUser> AddAccountantAsync(string roleModule)
        {
            var user = AppUser.CreateAccount(DateTimeOffset.UnixEpoch, TenantId, "wanjiku.kamau", "Wanjiku", "Kamau",
                "wanjiku@kilima.example", null, "test-actor");
            user.EmailConfirmed = true;
            user.TwoFactorEnabled = true;
            user.GrantAccess(DateTimeOffset.UnixEpoch, "test-actor");
            var role = new AppRole
            {
                Id = Guid.CreateVersion7().ToString(), TenantId = TenantId, Name = "Accountant", NormalizedName = "ACCOUNTANT",
                ModuleKey = roleModule, TemplateKey = "accountant"
            };
            Iam.Users.Add(user);
            Iam.Roles.Add(role);
            Iam.UserRoles.Add(new IdentityUserRole<string> { UserId = user.Id, RoleId = role.Id });
            Iam.RoleClaims.Add(new IdentityRoleClaim<string> { RoleId = role.Id, ClaimType = "permission", ClaimValue = Permission });
            await Iam.SaveChangesAsync();
            Iam.ChangeTracker.Clear();
            return user;
        }

        public HttpContext SignedInRequest(AppUser user)
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, user.Id), new Claim("tenant_id", TenantId.ToString())],
                JwtBearerDefaults.AuthenticationScheme));
            var context = new DefaultHttpContext { User = principal };
            context.Features.Set<IAuthenticateResultFeature>(new AuthenticateResultFeature
            {
                AuthenticateResult = AuthenticateResult.Success(new AuthenticationTicket(principal, JwtBearerDefaults.AuthenticationScheme))
            });
            return context;
        }

        /// <summary>The tenant's effective modules, with the "accounting" catalogue owning the journal permission.</summary>
        public IEffectiveModulePolicy Policy(string enabledModule)
        {
            var access = new EffectiveModuleAccess
            {
                Modules = new HashSet<string>(["core", "iam", enabledModule], StringComparer.OrdinalIgnoreCase),
                Catalogue =
                [
                    new ModuleCatalogueEntry { ModuleKey = "accounting", Key = Permission, Title = "Post journals", Kind = ModuleCatalogueKind.Permission, CreatedBy = "test" }
                ],
                EnabledFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            };
            var policy = Substitute.For<IEffectiveModulePolicy>();
            policy.GetAsync(Arg.Any<CancellationToken>()).Returns(access);
            return policy;
        }

        public void Dispose()
        {
            Iam.Dispose();
            _connection.Dispose();
        }
    }

    private sealed class AuthenticateResultFeature : IAuthenticateResultFeature
    {
        public AuthenticateResult? AuthenticateResult { get; set; }
    }

    private sealed class TestIamDBContext(DbContextOptions<TestIamDBContext> options, ICurrentTenantProvider tenant, ICurrentActorProvider actor)
        : IamDBContext(options, TimeProvider.System, tenant, actor)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            base.ConfigureConventions(configurationBuilder);
            // SQLite cannot compare DateTimeOffset text; the server providers can. Store the instant as a number in tests.
            configurationBuilder.Properties<DateTimeOffset>().HaveConversion<Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter>();
            configurationBuilder.Properties<DateTimeOffset?>().HaveConversion<Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter>();
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            // SQLite has no generated rowversion; keep the concurrency token with supplied test values.
            foreach (var entity in builder.Model.GetEntityTypes())
            {
                var rowVersion = entity.FindProperty("RowVersion");

                if (rowVersion is not null)
                {
                    rowVersion.ValueGenerated = ValueGenerated.Never;
                }
            }
        }
    }
}

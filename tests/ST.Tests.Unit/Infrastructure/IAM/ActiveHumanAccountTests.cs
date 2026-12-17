using Microsoft.EntityFrameworkCore;
using NSubstitute;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;

namespace ST.Tests.Unit.Infrastructure.IAM;

/// <summary>Every condition of the one "active person" definition, through both the query form and the single-actor check.</summary>
public sealed class ActiveHumanAccountTests
{
    [Fact]
    public async Task A_person_who_meets_every_condition_is_eligible()
    {
        using var fixture = new IdentityFixture();
        var user = await fixture.AddAsync("wanjiku.kamau", "Wanjiku", "Kamau");

        Assert.True(await fixture.IsEligibleAsync(user));
        Assert.Equal([user.Id], await fixture.EligibleIdsAsync());
    }

    [Fact]
    public async Task An_account_that_is_not_active_is_not_eligible()
    {
        using var fixture = new IdentityFixture();
        var user = await fixture.AddAsync("a", "A", "A", (u, _) => u.IsActive = false);

        await fixture.AssertNotEligibleAsync(user);
    }

    [Fact]
    public async Task A_deleted_account_is_not_eligible()
    {
        using var fixture = new IdentityFixture();
        var user = await fixture.AddAsync("a", "A", "A", (u, _) => u.MarkAsDeleted("test-actor", IdentityFixture.Now));

        await fixture.AssertNotEligibleAsync(user);
    }

    [Fact]
    public async Task An_account_with_an_unconfirmed_email_is_not_eligible_but_still_a_person()
    {
        using var fixture = new IdentityFixture();
        var user = await fixture.AddAsync("a", "A", "A", (u, _) => u.EmailConfirmed = false);

        await fixture.AssertNotEligibleAsync(user);
        Assert.Equal([user.Id], await fixture.PersonIdsAsync());
    }

    [Fact]
    public async Task An_account_without_two_factor_is_not_eligible()
    {
        using var fixture = new IdentityFixture();
        var user = await fixture.AddAsync("a", "A", "A", (u, _) => u.TwoFactorEnabled = false);

        await fixture.AssertNotEligibleAsync(user);
    }

    [Fact]
    public async Task An_administrator_who_has_not_finished_setup_is_not_eligible_until_they_do()
    {
        using var fixture = new IdentityFixture();
        var pending = await fixture.AddAsync("pending", "P", "P", (u, _) => u.BeginAdministratorSetup(Guid.CreateVersion7()));
        var done = await fixture.AddAsync("done", "D", "D", (u, _) =>
        {
            u.BeginAdministratorSetup(Guid.CreateVersion7());
            u.CompleteAdministratorSetup(IdentityFixture.Now);
        });

        Assert.False(await fixture.IsEligibleAsync(pending));
        Assert.True(await fixture.IsEligibleAsync(done));
    }

    [Fact]
    public async Task A_locked_out_account_is_not_eligible_and_becomes_eligible_when_the_lockout_ends()
    {
        using var fixture = new IdentityFixture();
        var locked = await fixture.AddAsync("locked", "L", "L", (u, _) =>
        {
            u.LockoutEnabled = true;
            u.LockoutEnd = IdentityFixture.Now.AddMinutes(10);
        });
        var expired = await fixture.AddAsync("expired", "E", "E", (u, _) =>
        {
            u.LockoutEnabled = true;
            u.LockoutEnd = IdentityFixture.Now.AddMinutes(-10);
        });

        Assert.False(await fixture.IsEligibleAsync(locked));
        Assert.True(await fixture.IsEligibleAsync(expired));
        Assert.DoesNotContain(locked.Id, await fixture.PersonIdsAsync());
    }

    [Fact]
    public async Task A_support_proxy_or_demo_proxy_account_is_not_eligible()
    {
        using var fixture = new IdentityFixture();
        var support = await fixture.AddAsync("support", "S", "S", (u, _) => u.MarkAsSupportProxy());
        var demo = await fixture.AddAsync("demo", "D", "D", (u, _) => u.MarkAsDemoProxy());

        await fixture.AssertNotEligibleAsync(support);
        await fixture.AssertNotEligibleAsync(demo);
    }

    [Theory]
    [InlineData("support_grant_id", "0194f700-0000-7000-8000-000000000042")]
    [InlineData("demo_workspace", "true")]
    public async Task A_human_account_carrying_a_support_grant_or_demo_claim_is_not_eligible(string claimType, string claimValue)
    {
        using var fixture = new IdentityFixture();
        var user = await fixture.AddAsync("proxy", "P", "P", (u, iam) => iam.UserClaims.Add(
            new Microsoft.AspNetCore.Identity.IdentityUserClaim<string> { UserId = u.Id, ClaimType = claimType, ClaimValue = claimValue }));

        await fixture.AssertNotEligibleAsync(user);
    }

    [Fact]
    public async Task A_demo_claim_that_is_not_true_does_not_disqualify()
    {
        using var fixture = new IdentityFixture();
        var user = await fixture.AddAsync("ordinary", "O", "O", (u, iam) => iam.UserClaims.Add(
            new Microsoft.AspNetCore.Identity.IdentityUserClaim<string> { UserId = u.Id, ClaimType = "demo_workspace", ClaimValue = "false" }));

        Assert.True(await fixture.IsEligibleAsync(user));
    }

    [Fact]
    public async Task An_account_of_another_workspace_is_not_eligible_here()
    {
        using var fixture = new IdentityFixture();
        var other = await fixture.AddAsync("other", "O", "O", tenantId: Guid.CreateVersion7());

        Assert.False(await fixture.IsEligibleAsync(other));
        Assert.Empty(await fixture.EligibleIdsAsync());
    }

    [Fact]
    public async Task An_unknown_actor_is_not_eligible()
    {
        using var fixture = new IdentityFixture();

        Assert.False(await new ActiveHumanAccount(fixture.Iam, fixture.Tenant, fixture.Clock).IsEligibleAsync("nobody", CancellationToken.None));
    }
}

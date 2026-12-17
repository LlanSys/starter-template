using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;

namespace ST.Tests.Unit.Infrastructure.IAM;

public sealed class AccountDisplayNamesTests
{
    [Fact]
    public async Task An_account_of_the_workspace_shows_its_name()
    {
        using var fixture = new IdentityFixture();
        var user = await fixture.AddAsync("wanjiku.kamau", "Wanjiku", "Kamau");

        var names = await fixture.NamesAsync(user.Id);

        Assert.Equal("Wanjiku Kamau", names[user.Id]);
    }

    [Fact]
    public async Task A_deleted_account_keeps_its_name()
    {
        using var fixture = new IdentityFixture();
        var user = await fixture.AddAsync("former", "Otieno", "Odhiambo", (u, _) => u.MarkAsDeleted("test-actor", IdentityFixture.Now));

        Assert.Equal("Otieno Odhiambo", (await fixture.NamesAsync(user.Id))[user.Id]);
    }

    [Fact]
    public async Task An_unknown_id_and_an_id_of_another_workspace_show_a_neutral_label_never_the_id()
    {
        using var fixture = new IdentityFixture();
        var other = await fixture.AddAsync("other", "Other", "Workspace", tenantId: Guid.CreateVersion7());

        var names = await fixture.NamesAsync(other.Id, "not-an-account");

        Assert.Equal("Unknown user", names[other.Id]);
        Assert.Equal("Unknown user", names["not-an-account"]);
        Assert.DoesNotContain(names.Values, value => value.Contains(other.Id, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_system_actor_shows_as_itself()
    {
        using var fixture = new IdentityFixture();

        Assert.Equal(ICurrentActorProvider.SystemActor, (await fixture.NamesAsync(ICurrentActorProvider.SystemActor))["System"]);
    }

    [Fact]
    public async Task Platform_support_staff_show_as_platform_support_and_their_names_stay_hidden()
    {
        using var fixture = new IdentityFixture();
        var staff = await fixture.AddPlatformStaffAsync("vendor.agent", "Amina", "Hassan");

        var names = await fixture.NamesAsync(staff.Id);

        Assert.Equal(IAccountDisplayNames.PlatformSupport, names[staff.Id]);
        Assert.DoesNotContain(names.Values, value => value.Contains("Amina", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_platform_account_without_the_staff_claim_is_not_called_support()
    {
        using var fixture = new IdentityFixture();
        var account = await fixture.AddAsync("platform.other", "Not", "Staff", tenantId: IdentityFixture.PlatformTenant);

        Assert.Equal("Unknown user", (await fixture.NamesAsync(account.Id))[account.Id]);
    }

    [Fact]
    public async Task Inside_the_platform_workspace_staff_show_their_names()
    {
        using var fixture = new IdentityFixture(IdentityFixture.PlatformTenant);
        var staff = await fixture.AddPlatformStaffAsync("vendor.agent", "Amina", "Hassan");

        Assert.Equal("Amina Hassan", (await fixture.NamesAsync(staff.Id))[staff.Id]);
    }

    [Fact]
    public async Task Every_requested_id_gets_an_entry_and_duplicates_collapse()
    {
        using var fixture = new IdentityFixture();
        var user = await fixture.AddAsync("a", "A", "B");

        var names = await new AccountDisplayNames(fixture.Iam, fixture.Tenant)
            .FindAsync([user.Id, user.Id, "ghost"], CancellationToken.None);

        Assert.Equal(2, names.Count);
    }
}

using ST.Application.Features.IAM.ExternalSignIn;
using ST.Application.Features.IAM.Users.Commands;
using ST.Domain.Features.IAM.ExternalSignIn.Entities;
using ST.Domain.Features.IAM.ExternalSignIn.Enums;
using ST.Infrastructure.Features.IAM.ExternalSignIn.Services;
using ST.SharedKernel.Features.IAM.ExternalSignIn;

namespace ST.Tests.Unit.Features.IAM;

/// <summary>Rules for accounts created on first sign-in (multi-tenant sign-in, delivery step 4).</summary>
public sealed class SignInAutoJoinRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("users.view")]
    [InlineData("users.manage_roles")]
    [InlineData("roles.edit")]
    [InlineData("sign_in.manage")]
    [InlineData("tenant-settings.update")]
    [InlineData("control_plane.view_tenants")]
    [InlineData("payments.admin")]
    [InlineData(" USERS.CREATE ")]
    public void AdministrativePermissionsAreRecognised(string permission)
    {
        Assert.True(AutoJoinRoleRules.IsAdministrativePermission(permission));
    }

    [Theory]
    [InlineData("payments.view")]
    [InlineData("tasks.assign")]
    [InlineData("menus.view")]
    public void OrdinaryPermissionsAreAllowed(string permission)
    {
        Assert.False(AutoJoinRoleRules.IsAdministrativePermission(permission));
    }

    [Fact]
    public void OnlyLowPrivilegeRolesAreEligible()
    {
        Assert.True(AutoJoinRoleRules.IsEligible("Member", null, []));
        Assert.True(AutoJoinRoleRules.IsEligible("Cashier", "cashier", ["payments.view", "payments.create"]));
        Assert.False(AutoJoinRoleRules.IsEligible("Cashier", null, ["payments.view", "payments.admin"]));
        Assert.False(AutoJoinRoleRules.IsEligible("System Administrator", null, []));
        Assert.False(AutoJoinRoleRules.IsEligible(" tenant administrator ", null, []));
        Assert.False(AutoJoinRoleRules.IsEligible("Renamed Admins", AutoJoinRoleRules.AdministratorTemplateKey, []));
        Assert.False(AutoJoinRoleRules.IsEligible(null, null, []));
    }

    [Fact]
    public void AutoJoinNeedsARoleAndInviteOnlyClearsIt()
    {
        var binding = new WorkspaceSignInBinding(Guid.CreateVersion7(), "Google", "example.com", "example.com", "admin", Now);
        Assert.Equal(SignInAccountCreation.InviteOnly, binding.AccountCreation);

        Assert.Throws<ArgumentException>(() => binding.ConfigureAccountCreation(SignInAccountCreation.AutoJoin, " ", "admin", Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => binding.ConfigureAccountCreation((SignInAccountCreation)7, "role", "admin", Now));

        binding.ConfigureAccountCreation(SignInAccountCreation.AutoJoin, " role-1 ", "admin-2", Now.AddMinutes(1));
        Assert.Equal(SignInAccountCreation.AutoJoin, binding.AccountCreation);
        Assert.Equal("role-1", binding.AutoJoinRoleId);
        Assert.Equal("admin-2", binding.UpdatedBy);
        Assert.Equal(Now.AddMinutes(1), binding.UpdatedAt);

        binding.ConfigureAccountCreation(SignInAccountCreation.InviteOnly, "role-1", "admin", Now);
        Assert.Equal(SignInAccountCreation.InviteOnly, binding.AccountCreation);
        Assert.Null(binding.AutoJoinRoleId);
    }

    [Theory]
    [InlineData("Ada", "Lovelace", "Someone Else", "Ada", "Lovelace")]
    [InlineData(null, null, "Ada King Lovelace", "Ada", "King Lovelace")]
    [InlineData(null, null, "Ada", "Ada", "-")]
    [InlineData(" ", null, null, "ada.l", "-")]
    public void NamesComeFromTheTokenWithTheEmailAsFallback(string? given, string? family, string? display,
        string first, string last)
    {
        var command = new ProcessSsoLoginCommand("EntraId", "key", GivenName: given, FamilyName: family, DisplayName: display);
        Assert.Equal((first, last), SignInAutoJoin.Names(command, "ada.l@example.com"));
    }

    [Fact]
    public void LongNamesAreCutToTheStoredLength()
    {
        var command = new ProcessSsoLoginCommand("Google", "key", GivenName: new string('a', 150), FamilyName: "B");
        Assert.Equal(100, SignInAutoJoin.Names(command, "a@example.com").FirstName.Length);
    }

    [Fact]
    public void OnlyAutoJoinRefusalsAreSentBackByName()
    {
        Assert.True(ExternalSignInErrors.IsAutoJoinError(ExternalSignInErrors.Seats));
        Assert.True(ExternalSignInErrors.IsAutoJoinError(ExternalSignInErrors.UnprovenEmail));
        Assert.True(ExternalSignInErrors.IsAutoJoinError(ExternalSignInErrors.ExistingAccount));
        Assert.False(ExternalSignInErrors.IsAutoJoinError(ExternalSignInErrors.Identity));
        Assert.False(ExternalSignInErrors.IsAutoJoinError("SIGN_IN_DIRECTORY_TAKEN"));
        Assert.False(ExternalSignInErrors.IsAutoJoinError(null));
    }
}

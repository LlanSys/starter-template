using ST.Domain.Features.IAM.ExternalSignIn.Entities;
using ST.Domain.Features.IAM.ExternalSignIn.Enums;

namespace ST.Tests.Unit.Features.IAM;

public sealed class SignInBindingEntityTests
{
    private static readonly Guid Workspace = Guid.CreateVersion7();
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BindingLinkIsSingleUseAndExpiresAfterSevenDays()
    {
        var request = new SignInBindingRequest(Workspace, "EntraId", new string('A', 64), "admin", Now);

        Assert.Equal(Now.AddDays(7), request.ExpiresAt);
        Assert.True(request.IsUsable(Now.AddDays(7).AddTicks(-1)));
        Assert.False(request.IsUsable(Now.AddDays(7)));
        Assert.True(request.TryConsume(Now.AddMinutes(1)));
        Assert.False(request.TryConsume(Now.AddMinutes(2)));
        Assert.False(request.IsUsable(Now.AddMinutes(2)));
    }

    [Fact]
    public void RevokedBindingLinkCanNotBeUsed()
    {
        var request = new SignInBindingRequest(Workspace, "Google", new string('B', 64), "admin", Now);
        request.MarkAsDeleted("admin", Now.AddMinutes(1));

        Assert.False(request.IsUsable(Now.AddMinutes(2)));
        Assert.False(request.TryConsume(Now.AddMinutes(2)));
        Assert.Equal("admin", request.DeletedBy);
    }

    [Fact]
    public void NewBindingIsInviteOnlyAndRecordsWhoAskedForIt()
    {
        var binding = new WorkspaceSignInBinding(Workspace, "EntraId", "tid-key", "contoso.com", "admin", Now);

        Assert.Equal(SignInAccountCreation.InviteOnly, binding.AccountCreation);
        Assert.Null(binding.AutoJoinRoleId);
        Assert.Equal(("admin", Now, Workspace), (binding.BoundByUserId, binding.BoundAt, binding.TenantId));
    }

    [Fact]
    public void BindingLabelFallsBackToTheDirectoryKey()
    {
        Assert.Equal("example.org", new WorkspaceSignInBinding(Workspace, "Google", "example.org", " ", "admin", Now).DirectoryLabel);
    }

    [Fact]
    public void ReleaseIsASoftDeleteWithTheOperatorsReason()
    {
        var binding = new WorkspaceSignInBinding(Workspace, "Google", "example.org", "example.org", "admin", Now);

        Assert.Throws<ArgumentException>(() => binding.Release("vendor", Now, " "));
        binding.Release("vendor", Now.AddHours(1), "  Domain claimed by the wrong workspace  ");

        Assert.True(binding.IsDeleted);
        Assert.Equal(("vendor", Now.AddHours(1)), (binding.DeletedBy, binding.DeletedAt!.Value));
        Assert.Equal("Domain claimed by the wrong workspace", binding.ReleaseReason);
    }

    [Fact]
    public void EntitiesRequireAWorkspace()
    {
        Assert.Throws<ArgumentException>(() => new SignInBindingRequest(Guid.Empty, "Google", "hash", "admin", Now));
        Assert.Throws<ArgumentException>(() => new WorkspaceSignInBinding(Guid.Empty, "Google", "example.org", "", "admin", Now));
    }
}

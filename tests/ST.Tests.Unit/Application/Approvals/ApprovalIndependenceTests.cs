using NSubstitute;
using ST.Application.Features.IAM.Users.Contracts.Implementations;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.SharedKernel.Dtos.Utilities;

namespace ST.Tests.Unit.Application.Approvals;

public sealed class ApprovalIndependenceTests
{
    private static ApprovalIndependence Guard(bool eligible, out IActiveHumanAccount accounts)
    {
        accounts = Substitute.For<IActiveHumanAccount>();
        accounts.IsEligibleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(eligible);
        return new ApprovalIndependence(accounts);
    }

    [Fact]
    public async Task A_different_active_person_may_approve()
    {
        var refusal = await Guard(true, out _).CheckAsync("checker", ["maker", "first-approver"], CancellationToken.None);

        Assert.Null(refusal);
    }

    [Theory]
    [InlineData("maker")]
    [InlineData("first-approver")]
    public async Task An_approver_who_equals_any_prior_actor_is_refused_with_the_standard_code(string approver)
    {
        var guard = Guard(true, out var accounts);

        var refusal = await guard.CheckAsync(approver, ["maker", "first-approver"], CancellationToken.None);

        Assert.Equal(ErrorCodes.ApprovalNotIndependent, refusal!.Code);
        await accounts.DidNotReceiveWithAnyArgs().IsEligibleAsync(default!, default);
    }

    [Fact]
    public async Task Prior_actor_ids_compare_ignoring_case()
    {
        var refusal = await Guard(true, out _).CheckAsync("ABC-123", ["abc-123"], CancellationToken.None);

        Assert.Equal(ErrorCodes.ApprovalNotIndependent, refusal!.Code);
    }

    [Fact]
    public async Task An_approver_who_is_not_an_active_person_is_refused_with_the_eligibility_code()
    {
        var refusal = await Guard(false, out _).CheckAsync("checker", ["maker"], CancellationToken.None);

        Assert.Equal(ErrorCodes.ApproverNotEligible, refusal!.Code);
    }

    [Fact]
    public async Task A_blank_approver_is_refused_without_a_lookup()
    {
        var guard = Guard(true, out var accounts);

        Assert.Equal(ErrorCodes.ApproverNotEligible, (await guard.CheckAsync(" ", ["maker"], CancellationToken.None))!.Code);
        await accounts.DidNotReceiveWithAnyArgs().IsEligibleAsync(default!, default);
    }

    [Fact]
    public async Task Null_blank_and_system_prior_actors_are_ignored()
    {
        var refusal = await Guard(true, out _).CheckAsync("checker", [null, "", "  ", "System"], CancellationToken.None);

        Assert.Null(refusal);
    }

    [Fact]
    public async Task Independence_with_no_prior_actors_still_requires_an_active_person()
    {
        Assert.Null(await Guard(true, out _).CheckAsync("checker", [], CancellationToken.None));
        Assert.NotNull(await Guard(false, out _).CheckAsync("checker", [], CancellationToken.None));
    }
}

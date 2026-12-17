# Maker-checker: independent approval

Some commands move money, release something that cannot be taken back, or let a person give themselves access. For these the person who approves must not be the person who prepared the item, and must still be someone who is allowed to sign off. The shared guard `IApprovalIndependence` (Application layer) enforces both in one call.

## The guard

```csharp
if (await independence.CheckAsync(actor.ActorId, [item.CreatedBy, item.FirstApprovedBy], cancellationToken).ConfigureAwait(false) is { } refusal)
{
    return AppResponses.Failure<bool>(refusal);
}
```

`CheckAsync(approverId, priorActors, ct)` returns `null` when the approver may go ahead, or an `AppError` (type `Forbidden`) otherwise:

| Code (`ErrorCodes`) | When |
| --- | --- |
| `APPROVAL_NOT_INDEPENDENT` | The approver equals any listed prior actor. Ids compare ignoring case. Null, blank and `System` prior actors are skipped, so legacy rows without a recorded actor do not block anyone. |
| `APPROVER_NOT_ELIGIBLE` | The approver is not an active person of the current workspace, by the one shared definition `ActiveHumanAccount`: human account, active, not deleted, email confirmed, two-factor enabled, administrator setup finished, not locked out, and not a support-grant or demo-workspace account. |

Independence is checked first, so the person who prepared the item is told so rather than that they are ineligible.

## When a command needs it

Use the guard when all of these hold:

1. The command is the second step of a two-step flow (prepare, then approve, release, post or close).
2. The first step's actor is recorded on the item (`CreatedBy`, `SubmittedBy`, `ApprovedBy`, ...). If it is not recorded yet, record it in the same change. Do not infer it from audit history.
3. Doing both steps alone would let one person take the whole action (pay out, post, grant themselves access) without a second pair of eyes.

List every earlier actor that matters, not only the last one: a disbursement needs both the person who applied and the person who approved the credit.

Do not use it for:

- Steps with no prior actor (a first approval of an item the system created).
- Status changes anyone with the permission may make and reverse (suspend, resume, rename).
- Pending-approval workflows, where an item sits in a queue until a second person approves it (manual journals, for example). Those are product features with their own states, queue and screens; a product builds them on top of this guard. The template does not include one.
- Workspaces with one operator by design (a local developer environment, a first administrator before the team exists). Such flows rely on role separation, not on this guard.

## Worked example

A product has a payout. A clerk prepares it (`CreatedBy`), a supervisor approves it (`ApprovedBy`), and a cashier releases the money. Releasing needs a cashier who is neither of the first two:

```csharp
public sealed record ReleasePayoutCommand(Guid PayoutId) : IRequest<AppResponse<bool>>, ICacheInvalidatorRequest
{
    public IReadOnlyList<string> GroupVersionKeysToInvalidate => [CacheKeys.GroupVersion("payouts")];
}

internal sealed class ReleasePayoutHandler(IPayoutUnitOfWork unit, ICurrentActorProvider actor, IApprovalIndependence independence)
    : IRequestHandler<ReleasePayoutCommand, AppResponse<bool>>
{
    public async Task<AppResponse<bool>> Handle(ReleasePayoutCommand request, CancellationToken cancellationToken)
    {
        var payout = await unit.Payouts.FindByIdAsync(request.PayoutId, cancellationToken).ConfigureAwait(false);

        if (payout is null || payout.Status != PayoutStatus.Approved)
        {
            return AppResponses.NotFound<bool>("Only an approved payout can be released.");
        }

        if (await independence.CheckAsync(actor.ActorId, [payout.CreatedBy, payout.ApprovedBy], cancellationToken).ConfigureAwait(false) is { } refusal)
        {
            return AppResponses.Failure<bool>(refusal);
        }

        payout.Release(actor.ActorId, timeProvider.GetUtcNow());
        await unit.CompleteAsync(cancellationToken).ConfigureAwait(false);
        return AppResponses.Success(true);
    }
}
```

Tests to write with the command: the preparer is refused, the first approver is refused, an ineligible third person (no two-factor) is refused, and an independent active person succeeds. See `ApprovalIndependenceTests` for the guard's own cases.

Show the refusal as an ordinary message. The UI may also hide the approve action for the preparer, but the handler is the control.

## Where the template applies it

- **Support grant approval** (`SupportHandler`, action `approve`): the customer administrator who approves is never the vendor who asked for access, and must be an active person of the customer workspace. The previous inline "vendor is not the approver" check is replaced by the guard.
- **Tenant KYC approval** (`ApproveTenantCommand`): not applied. Collection and approval are separated by roles (KYC Collector and KYC Reviewer, see [operator acceptance](operator-acceptance-two-tenants.md)), and a one-operator platform must still be able to onboard its first workspace. A product that needs a different person for the reviewer than the workspace creator can add the guard with `Tenant.CreatedBy` as the prior actor.

No other template command is a second step of a two-step flow.

## Related

- The shared definition of an active person, and how names are shown for recorded actors: [identity helpers](identity-helpers.md).

# Unit of work and domain events: comparison with LlanSacco, and a recommendation

Written for the pre-freeze batch 3 decision. **Status (batch 5):** step 1 below is done: the retry path of `BaseUnitOfWork` disposes the failed attempt's transaction before the delay, passes the cancellation token through, logs a failed rollback and keeps the original error, clears the context's event buffer (`IDomainEventBuffer`) and validates its arguments (`BaseUnitOfWorkRetryTests`). Dispatch stays inside the transaction. `EmailOtpRequestedEventHandler` no longer mails inside a transaction: it stages `EmailOtpRequestedIntegrationEvent` for `EmailOtpRequestedConsumer` (`HasActiveTransaction`).

## What differs

| | Template | LlanSacco |
| --- | --- | --- |
| When events are published | Inside the transaction, before `SaveChanges` (`DispatchDomainEventsAsync`, from the tracked aggregates) | After the outermost commit, from the events the context collected during `SaveChanges` (`DispatchCommittedDomainEventsAsync`); `CompleteAsync` dispatches only when it is the owner (no open transaction) |
| Handler failure | Rolls the whole transaction back | The data is already committed; the exception reaches the caller |
| Handler sees | Uncommitted state, in the same transaction when it shares the context | Committed state |
| Retry path (`ExecuteInTransactionWithRetryAsync`) | Dispatches nothing. No cancellation token on begin, save, commit or delay. The failed attempt's transaction is rolled back but disposed only after the back-off delay, so a connection stays held while waiting. A failing rollback replaces the original error | Disposes the transaction before the delay, delay honours the token, rollback failures are logged and the original error is kept, optional `shouldCommit` predicate rolls back without error, validates arguments |
| Discarding an attempt | `ChangeTracker.Clear()` only; events already collected by the context stay buffered | `ChangeTracker.Clear()` plus clearing the context's event buffer |
| Events from plain `CompleteAsync` | Collected in the context buffer, never published (only `SharedUnitOfWork.CompleteWithEventsAsync` publishes them) | Published after the save when no transaction is open |

## Which template handlers depend on in-transaction dispatch

- `AppUserCreatedEventHandler` stages `AppUserCreatedIntegrationEvent` in the MassTransit EF outbox through `IIntegrationEventPublisher`. The outbox row is written by the next `SaveChanges`. Today the dispatch comes before the save, so the row commits with the user. Published after the commit, nothing saves it: the message would be lost. This is the one handler that makes a straight port unsafe.
- `TenantInfrastructureChangedEventHandlers` (stamp changed, module revoked) revokes IAM sessions through `IIamUnitOfWork`, a different context from the ControlPlane save that raised the event. In-transaction, sessions are revoked first, so a failed commit over-revokes (safe). After commit, a crash between commit and dispatch leaves sessions alive; module access is also enforced live (`LiveAuthorityMiddleware`), so the exposure is bounded but real.
- `EmailOtpRequestedEventHandler` sends mail directly. In-transaction, a rolled-back request has already sent the code. After commit is more correct.
- `PaymentEventHandler` only logs: neutral.

## Recommendation: port in part

Port the retry path, leave the dispatch point.

1. Port now (no behaviour change for handlers): dispose the failed attempt's transaction before the back-off delay; pass the cancellation token to begin, save, commit and delay; log a failed rollback and rethrow the original error; clear the context's collected-event buffer when an attempt is discarded; validate `maxRetries` and `baseDelayMs`. Add `shouldCommit` only when a product needs it.
2. Do not move dispatch to after the outermost commit yet. First give `AppUserCreatedEventHandler` a durable path (write the outbox row with the user, for example by raising the integration event from the aggregate's own save, or by having the dispatcher call `SaveChanges` and commit the outbox after handlers). Then decide per handler: session revocation wants a retry (Quartz job or outbox), the OTP mail wants after-commit.
3. If dispatch later moves, publish only events collected by the outermost transaction, once, and clear the buffer on rollback.

## Risks and tests

- Moving dispatch changes failure semantics: a failing handler no longer rolls the data back. State that in the PR and in `AGENTS.md`.
- Tests for step 1: a rollback that throws keeps the original exception; the transaction is disposed before the delay (a second context cannot see a held connection); cancelling during the delay stops retrying; the buffer is empty after a discarded attempt; `maxRetries` of 0 is refused.
- Tests for a later dispatch move: events published once after commit, not on rollback; nested transactions publish only at the outermost commit; the integration-event outbox row is committed with the user; each handler above keeps its guarantee (session revocation after a module revoke, no OTP mail on rollback).

# Template Roadmap: Target Architecture After The 1.x Freeze

Status: **planned, not started.** The 1.x template is frozen with its current layout so products can ship. Nothing here
is enforced today, and no product should migrate ahead of the template. This page records the intended direction and the
guardrails that will enforce it, so the work can be scheduled later as separate, reviewed batches.

## Versions

| Version | Goal | Notes |
| --- | --- | --- |
| 1.x (frozen baseline) | Ship the products | Current layout. Only bug fixes and security fixes. |
| 2.0 | Vertical slices with Clean Architecture boundaries | Mechanical, behaviour-neutral move plus the slice guardrails below. |
| 2.2 or 3.0 | GraphQL where it suits | Added beside EF and REST, not instead of them. |

A version is a tag with a short migration guide. Products move one at a time, after the template, and only when they
choose to.

## 2.0: Vertical slices

### Target layout

- The unit of organization is the operation, not the technical type. Inside `Features/{Context}/{Feature}`, each
  operation is `{Operation}.cs` (or a folder named after it when it has more parts), holding the public
  `{Operation}Command` or `{Operation}Query` and its `internal` matching handler.
- No `CommandHandlers/` and `QueryHandlers/` folders. The folder names say what the system does (`ApproveLoan`), not
  which pattern implements it.
- A handler lives in the same layer as its request. Where a handler must stay in Infrastructure (identity framework or
  provider adapters), the request names it in a reviewed exceptions register with a reason.
- Validators stay in `ST.SharedKernel.Validation` because the Blazor client shares them, and keep their own type-named
  file (`VAL001`).
- Persistence, domain and UI projects keep their Clean Architecture dependency direction. Only the Application and
  Infrastructure handler layout changes.

### Guardrails that will enforce it

Descriptions only for now; each becomes a source rule with violating and compliant unit tests, as in
[architecture-guardrails.md](architecture-guardrails.md).

| Rule | Requirement |
| --- | --- |
| LAY001 | An operation file is named after the operation and contains only the command or query and its matching internal handler. The handler must implement `IRequestHandler` for exactly that request. |
| LAY002 | Any other public type has its own matching file. The only exception is the exact command-and-handler pair. An unrelated handler cannot use the exception. |
| LAY003 | No `CommandHandlers` or `QueryHandlers` folders under `Features`. |
| LAY004 | A handler outside its request's layer needs an entry in `command-layout-exceptions.json` with the request, the handler, both file paths and a reason; an entry whose request moved is stale and fails. |
| SLICE001 | A slice reaches other slices only through contracts, identifiers or events, not through their handlers or internal types. |

Architecture tests to add or change in the same batch:

- Reflection tests for handler internality and naming keep working; update their namespace expectations.
- A test that every request has exactly one matching handler.
- A test that the exceptions register matches the live layout in both directions.
- `ApplicationLayerTests.Handlers_Should_Reside_In_Features_Namespace` is updated for the new folders.

### How the move is done

1. Count the handlers that do not match the pair layout and publish the number, so the size is known first.
2. Move files mechanically, one context per commit, with no behaviour change. Namespaces, public contracts, MediatR
   registration and DI keep working; the build and the full test suite must be unchanged.
3. Turn the rules on in the same batch that finishes the move. Do not register moved files as debt: the debt register is
   for rare, reviewed leftovers, not a migration list.
4. Publish the migration guide: file moves, exceptions register, rule ids, and the order products should follow.
5. Tag 2.0. Products adopt it later, and each product runs the same mechanical move.

### Cost and risk

- Large file churn; downstream products will see large diffs when they merge the template. This is why it waits for
  the freeze and why it ships as its own version.
- Mitigations: a script that performs the move, `git mv` so history follows, and no logic change in the same commit.

## 2.2 or 3.0: GraphQL where it fits

- Keep EF Core and the repository and Unit of Work pattern. GraphQL is an API style, not a persistence change.
- Use it where clients need flexible reads (dashboards, composed views), keep REST for commands, webhooks and simple
  resources. Do not rebuild every endpoint.
- The template already has GraphQL helper code for `AppResponse` in the API project; review its scope and tests before
  extending it.
- Open questions for that design: authorization per field and per tenant, query cost limits, caching with the existing
  cache markers, tenant isolation of data loaders, and how it fits the slice layout.

## Decisions to revisit before starting

- Whether `{Operation}.cs` or one folder per operation is the default.
- Whether the Infrastructure-hosted handlers (IAM, ControlPlane) can move into Application behind contracts.
- Whether the 2.0 migration is one pass or one context at a time across the template.

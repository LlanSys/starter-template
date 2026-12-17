# Architecture Guardrails

AGENTS.md is canonical. This page describes how the guardrails are enforced and how a product clone extends them.
They run in CI on every pull request in `.github/workflows/backend-architecture.yml` (job "Build and architecture
tests") and locally with:

```powershell
dotnet test tests/ST.Tests.Architecture/ST.Tests.Architecture.csproj
./scripts/check-architecture-debt.ps1 -BaseRef origin/main
```

## Three kinds of check

| Kind | Where | What it reads |
| --- | --- | --- |
| Reflection and NetArchTest | `tests/ST.Tests.Architecture/*Tests.cs` | Compiled assemblies: layer and context dependencies, naming, cache markers, persistence, authorization |
| Source rules | `tests/ST.Tests.Architecture/Guardrails/SourceArchitectureRules.cs` | C# source through Roslyn, with symbols resolved (aliases, inherited interfaces, file layout) |
| Context registry | `docs/architecture/bounded-contexts.json` | Which contexts exist and which DbContext each owns |

## Source rules

Each finding is `rule|path|symbol|detail`. Rule ids live in `SourceArchitectureRules.RuleIds`; every rule has unit tests
in `SourceArchitectureTests` where a violating snippet fails and a compliant one passes.

| Rule | Requirement |
| --- | --- |
| DEP001 | An Application handler takes no raw `IRepository<T>` or EF `DbContext`; it uses the context's Unit of Work |
| VAL001 | Every FluentValidation validator, public or internal, occupies its own type-named file |
| ERR001 | A failed `AppResponse` initializer (`IsSuccess = false`) sets a typed `Error` |
| TRK001 | An entity read through an untracked repository method (`ListAsync`, `FirstOrDefaultAsync`, `SearchAsync`, `FindAll`, `FindByCondition`) and then changed is staged with `UpdateAsync`/`UpdateRangeAsync` or read tracked. It follows locals inside one member and does not see a change made by another method that receives the entity |

Cache markers (`ICachableRequest`, `IUncachedQuery`, `INoCacheInvalidation`, `ICacheInvalidatorRequest`), one public type
per file, naming and Application layering stay in the reflection tests; do not repeat them as source rules.

## Data ownership between contexts

`docs/architecture/bounded-contexts.json` lists every context under `Features` with its `kind` (`platform` or `product`)
and its `dbContext` type name. `ContextDependencyTests` reads it and enforces:

- A context uses only its own Unit of Work, repository contracts, persistence namespace and DbContext. To read or change
  another context's data, call a contract the owner publishes under its `Contracts/Interfaces`, or an integration
  event. `ForeignUnitOfWorkCallers` and `ForeignPersistenceCallers` in that test name the reviewed platform workflows
  that may cross; never add a product feature to them.
- Product contexts do not use IAM entities, infrastructure or persistence; IAM does not depend on product contexts.
- The registry matches the context folders in Domain and Persistence, names an existing DbContext for each context, and
  every context is named in AGENTS.md.

Name dependencies as whole namespaces without a trailing dot: NetArchTest 1.3.2 matches a dotted prefix to nothing, so
a rule given one would always pass. `FindViolations` rejects it. Each rule has a probe in
`tests/ST.Tests.Architecture/Features/BoundaryProbe` that proves it catches a violation and ignores a sibling namespace
such as `IAMX`.

## The debt register

`docs/architecture/architecture-debt.json` lists known violations that exist today. It starts empty and the template
has no entries. Entry fields: `rule`, `path`, `symbol`, `detail` (together the identity; line numbers are not part of
it), `reason` and `owner`.

- A new violation fails the source test. Fix the code; do not add an entry to hide it.
- An entry that no longer occurs is stale and fails until it is removed, so the register only shrinks.
- `scripts/check-architecture-debt.ps1 -BaseRef <base>` fails a pull request that adds an identity compared with its
  base. It runs in CI on pull requests.
- Entries need an exact path under `src/` or `tests/`, a reason and an owner; wildcards and unknown rules are rejected.
- The test writes each rule's current occurrences to `artifacts/architecture-inventory/<rule>.json` for diagnosis. It
  never edits the register.

## Extending the guardrails in a product clone

1. **Add a context.** Create `Features/{Context}` in Domain, Application, Infrastructure, Persistence and Api as needed,
   with a `{Context}{Provider}DBContext` per AGENTS.md. Add it to `bounded-contexts.json` with `"kind": "product"` and
   its `dbContext`, and name it in AGENTS.md between backticks (`ContextDependencyTests.Registry_Matches_The_Contexts_In_Every_Layer_And_The_Contract` fails otherwise). Reach other
   contexts only through contracts they own. Add `Persistence.Features.{Context}` callers to the allowlists only for a
   reviewed platform workflow.
2. **Add a source rule.** Add its id to `SourceArchitectureRules.RuleIds`, emit `ArchitectureFinding` from `Analyze`
   (or a helper such as `UntrackedChangeRule`), and add unit tests with a violating and a compliant snippet to
   `SourceArchitectureTests`. Check the rule in the template first; do not duplicate a reflection test.
3. **Register existing violations.** When a new rule finds violations you cannot fix in the same PR, add entries to
   `architecture-debt.json` with a concrete reason and an owner, and say so in the PR. Remove entries in the PR that
   fixes them. Never regenerate the file.
4. **Document it** in AGENTS.md and here when the convention changes, and say in the PR what the rule impact is.

## Rules the template does not carry

These LlanSacco source rules were left out on purpose; a product that wants them adds them as above:

- Unit of Work shape (UOW001 to UOW004: feature-specific repository interfaces, `...Repository` property names, no
  `new Repository<T>` in a Unit of Work): the template's Units of Work expose `IRepository<T>` properties and build
  them over the context, so these would reject the baseline.
- Command and handler in one operation-named file (LAY001, LAY002): not enforced in 1.x, because the template groups
  handlers by type. It is the planned target for 2.0, see [template-v2-roadmap.md](template-v2-roadmap.md). One public
  type per file is already enforced by `NamingConventionTests.Public_Top_Level_Types_Should_Have_One_Type_Per_File`.
- Retained records that may not be deleted (RET001): needs a product's reviewed record lifecycles.
- Cache markers (CACHE001, CACHE002): enforced by the reflection tests in `ApplicationLayerTests`.

# Identity helpers: active people and actor names

Three small shared pieces keep every module saying the same thing about people. Use them instead of writing your own queries over IAM tables.

## ActiveHumanAccount: who counts as an active person

`ActiveHumanAccount` (Infrastructure, `Features/IAM/Users/Contracts/Implementations/Services`) is the one definition. It has two parts so a screen can choose how strict to be:

| Part | Conditions |
| --- | --- |
| `Person` | Human account kind, active, not deleted, not locked out, and not a support-grant (`support_grant_id` claim) or demo-workspace (`demo_workspace` = `true` claim) account. |
| `Ready` | Email confirmed, two-factor enabled, and administrator setup finished (an account invited as an administrator counts only once `AdministratorSetupCompletedAt` is set). |

Eligible = `Person` and `Ready`.

- Queries: `ActiveHumanAccount.WhereEligible(users, iam, now)` and `WherePerson(users, iam, now)` return composable `IQueryable<AppUser>`; `Person(iam, now)` and `Ready` expose the expressions. Add the workspace predicate yourself (and `IgnoreQueryFilters()` where you need explicit tenant matching).
- One actor: `IActiveHumanAccount.IsEligibleAsync(actorId, ct)` answers for the current workspace.
- Used by: task assignee eligibility (`WherePerson` + `Ready`, so a locked-out person can no longer be assigned), the staff directory (`Person` only, so invited people whose email is not confirmed still show with `Invited = true`), and the maker-checker guard (eligible).

Never copy these conditions into another query. `ActiveHumanAccountTests` covers each one.

## IAccountDisplayNames: names for recorded actor ids

Audit, history and "changed by" screens must show people, not ids. `IAccountDisplayNames.FindAsync(ids, ct)` returns an entry for every requested id, for the current workspace only, and needs no user-administration permission:

| Id | Shown as |
| --- | --- |
| An account of this workspace, including a deleted one | "First Last" |
| The system actor | `System` |
| Platform support staff who acted through a support grant (their accounts belong to the platform workspace) | `Platform support` (never their name) |
| Anything else: unknown, or another workspace's account | `Unknown user` (never the id) |

Inside the platform workspace itself, staff are ordinary accounts and show their names.

Now used by the work-task queue and history (replacing "Unavailable account") and the organization settings change history, whose response carries `ActorName` instead of the raw `ActorId`. Use it for any new screen that would otherwise print an actor id. Cached queries that call it keep the name until the cache group is next invalidated.

## Maker-checker

See [maker-checker](maker-checker.md).

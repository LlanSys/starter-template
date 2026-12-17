# Staff directory

Pickers in any module (assign a task, choose an owner, invite someone) need to find people in the current workspace without reading IAM tables. The staff directory is the one read-only route for that.

## Endpoints

| Route | Purpose |
| --- | --- |
| `GET /api/v1/iam/directory/users?search=&take=` | Search by name, username or email. `take` is capped at `StaffDirectory.MaxSearchResults` (20). |
| `POST /api/v1/iam/directory/users/resolve` | Turn up to `ResolveDirectoryUsersRequest.MaxIds` (100) ids back into entries, for showing saved selections. Ids from other workspaces and unknown ids are dropped. |

Both need the `staff-directory.search` permission and the `iam` module. The Tenant Administrator role template includes it; grant it to other roles that need to pick people.

## What it returns

`DirectoryUserResponse(Id, DisplayName, Email, Invited)`: active people of the caller's workspace only (the shared `Person` definition in [identity helpers](identity-helpers.md): human, active, not deleted, not locked out, not a support or demo account). `Invited` is true until the person has confirmed their email, that is, accepted their invitation. Nothing else about an account is exposed: no roles, permissions, phone numbers or sign-in state.

## Search behaviour

Search uses `TextSearch.WhereAnyContains` over email, username and "first last", so capitals never matter and `%`, `_` and `[` in the search text match literally on both database providers. Results are ordered by first name, last name, then id. Both queries are `IUncachedQuery` with a reason: the directory is access-controlled and must show account and role changes immediately.

## Using it from a module

- Backend: send `SearchStaffDirectoryQuery` / `ResolveStaffDirectoryQuery` through MediatR, or call the endpoints from a UI service. Do not query `AppUser` directly from another module.
- UI: check `session.HasPermission(StaffDirectory.SearchPermission)` before showing a picker, search with a debounce, and resolve saved ids in batches of `ResolveDirectoryUsersRequest.MaxIds`.
- Inviting from a picker: an invited person who has not accepted yet still appears (`Invited = true`), so a module can assign work to them before they sign in.

## Accepting invitations with a provider

See [multi-tenant external sign-in](../architecture/multi-tenant-external-sign-in.md#flows) for how invited people can accept with Microsoft or Google instead of choosing a password.

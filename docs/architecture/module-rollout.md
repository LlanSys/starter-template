# Module rollout to workspaces

How a customer workspace receives a module, and how its administrator gains the module's permissions.

## Enabling a module

A platform operator with the manage-modules permission uses Control Panel → Tenants → Manage modules
(`POST api/v1/control-plane/tenants/{id}/modules`). A module can be enabled when:

- `DeployedModuleManifest.Modules` lists it, so this build contains its code. A module a product adds there becomes
  assignable without changing the handler. (Before, the handler accepted only Core, IAM, Showcase and Payments.)
- Its `ModuleDefinitions` row is active and not retired.
- Every module in the row's `DependencyKeys` is already available to the workspace. Core and IAM are exempt because
  workspace setup assigns them.

An expired assignment can be enabled again, like a removed one.

Before anything changes, the dialog lists the roles that will gain permissions, with the permissions by name
(`GET api/v1/control-plane/tenants/{id}/modules/{moduleKey}/access-preview`), and the operator confirms. The preview and
the grant use the same plan (`WorkspaceAdministratorAccess.PlanAsync`). A host that does not serve the workspace's stamp
cannot read its roles; the dialog then says so instead of showing an empty list.

## Administrator permissions

Workspace setup creates the **Tenant Administrator** role with the permissions available at that moment. Because
`IamDelegation` lets people grant only what they hold, `IWorkspaceAdministratorAccess` adds the missing permissions when
a module is enabled or re-enabled, and when setup is repeated:

- Only the role named `Tenant Administrator` with template key `iam-administrator` changes. Roles copied from that
  template, other roles and other workspaces do not.
- Only catalogue permissions of modules the workspace can use now are added. `IamDelegation.CanChangeRolesAsync` refuses
  to assign a role that holds unavailable permissions, except the optional ones described below.
- It only adds. Disabling a module leaves its permissions on the role, where they have no effect, so re-enabling adds
  nothing twice. While they are there, the administrator role cannot be assigned to another person or removed from one
  until the module is enabled again.

Live sessions pick up the permissions on their next request.

## Role templates that span modules

Some jobs cross modules. A cashier may take both deposits and loan repayments, and must keep working in a workspace that
has only one of the two modules. A catalogue entry of kind `RoleTemplate` therefore has two lists:

- `PermissionKeys` are required. They come from the template's module and its dependencies. The template cannot be
  applied while one is unavailable.
- `OptionalPermissionKeys` may come from any module, but never `control_plane.*`. The role holds each one only once its
  module is available. A key in both lists counts as required.

Applying a template grants the required permissions and the optional ones available now. The person applying it must hold
all of those. The other optional keys are saved on the role as `AppRole.PendingOptionalPermissionKeys`. When a module is
enabled, `IWorkspaceAdministratorAccess` grants the pending keys that became available and takes them off the list, on
the same path as the administrator role (at once on the owning stamp, otherwise from the worker).

- It only adds, and adds each key once. If an administrator removes an optional permission from the role, neither the
  worker nor re-enabling the module brings it back. Applying the template again does.
- Changing a template changes no existing role. A newly listed optional key reaches a role when its administrator applies
  the new version. A key withdrawn from the template is no longer granted, even where it is pending.
- Disabling a module leaves its permissions on the role, where they have no effect. The role can still be assigned,
  removed and edited, because its template lists them as optional. Saving the role keeps them. Any other unavailable
  permission is still refused, and so is adding an optional one while its module is off.
- A role's permission editor accepts the role's own module and whatever its template lists.

The person who assigns such a role may not hold its dormant or pending permissions, because nobody can while the module
is off. The operator's confirmation when enabling the module is the check on who gains them.

## Isolated stamps and failures

The assignment is in ControlPlane and the role is in the workspace's IAM database, so they cannot share a transaction.
ControlPlane commits first. The role is then updated immediately if this host serves the workspace's stamp. If it does
not, or the IAM write fails, the module stays enabled and the request succeeds.

`WorkspaceAdministratorAccessWorker` runs on every API host. Every five minutes it repeats the grant for the active,
initialized workspaces on its own stamp (all workspaces when `Tenant:DeploymentStampId` is unset). Therefore:

- An administrator on an isolated stamp can wait up to five minutes after an operator enables a module centrally.
- A failed grant is retried without operator action. One unreachable workspace does not block the others.
- Workspaces that were enabled before this behaviour existed, and permissions later added to an enabled module, are
  also caught up.

Concurrent grants update the role's concurrency stamp in the same transaction, so only one succeeds.

## Demo workspace

Entering the demo still enables only Core, IAM, Showcase and Payments. A product's own modules may have no demo
fixture, so a demo reset would leave their data behind, and some call paid providers. An operator can add a product
module to the demo workspace explicitly; demo entry leaves that choice alone.

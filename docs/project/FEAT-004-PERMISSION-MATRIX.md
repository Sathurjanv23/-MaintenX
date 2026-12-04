# MaintenX — FEAT-004 Permission Catalog & Role Mapping Matrix

**Feature:** FEAT-004 — Role-Based Access Control (RBAC) & Platform Administration  
**Task:** 4.1.2 / 4.10 — Permission Catalog & Role Mappings (Updated at FEAT-004 Completion)
**Source of Truth:** `services/api/Domain/Authorization/PermissionCatalog.cs`, `PlatformRolePermissionMap.cs`, `TenantRolePermissionMap.cs`

> [!NOTE]
> All platform and tenant permissions listed below are enforced at runtime by `PlatformGrantResolver`, `ITenantPermissionEvaluator` (`TenantPermissionEvaluator`), `TenantPermissionHandler`, `PlatformAdminModule`, and `TenantMembershipModule`.

---

## 1. Platform-Scoped Permissions (`AuthorizationScopeKind.Platform`)

Platform permissions are strictly separated from `TenantMembershipRole` (`Owner`, `Administrator`, `Member`). No tenant role ever receives platform permissions.

| Permission Identifier | Scope | Purpose | Tenant Roles | Implementation Status |
|---|---|---|---|---|
| `platform.tenants.read` | `Platform` | View platform-wide tenant catalog and pending onboarding reviews | None | **Implemented** (`PlatformTenantReviewService`, `GET /api/v1/platform/tenants*`) |
| `platform.tenants.activate` | `Platform` | Approve `PendingOnboarding` tenants and reactivate `Suspended` tenants (`PlatformTenantLifecycleService`) | None | **Implemented** (`POST /api/v1/platform/tenants/{id}/activate`) |
| `platform.tenants.suspend` | `Platform` | Temporarily suspend an `Active` tenant (`PlatformTenantLifecycleService`) | None | **Implemented** (`POST /api/v1/platform/tenants/{id}/suspend`) |
| `platform.tenants.deactivate` | `Platform` | Permanently deactivate a tenant (`PlatformTenantLifecycleService`) | None | **Implemented** (`POST /api/v1/platform/tenants/{id}/deactivate`) |
| `platform.grants.revoke` | `Platform` | Revoke an active `PlatformRoleGrant` (`PlatformGrantService`, `SEC-003`) | None | **Implemented** (`PlatformGrantService`, `POST /api/v1/platform/grants/{id}/revoke`) |

*Design Note: `platform.tenants.activate` is the single canonical permission for both initial onboarding approval (`PendingOnboarding -> Active`) and reactivation (`Suspended -> Active`), avoiding a redundant `platform.tenants.approve` permission.*

---

## 2. Tenant-Scoped Permissions (`AuthorizationScopeKind.Tenant`)

| Permission Identifier | Scope | Purpose | Owner | Administrator | Member | Deferred Resource Restrictions / Status |
|---|---|---|---|---|---|---|
| `tenant.metadata.read` | `Tenant` | Read tenant organization metadata and active context | Yes | Yes | Yes | Enforced at runtime (`GET /api/v1/tenants/{id}`, `/api/v1/tenancy/current`) |
| `tenant.settings.update` | `Tenant` | Update permitted tenant organization settings | Yes | Yes | No | Enforced at runtime (`PATCH /api/v1/tenants/{id}`, requires Active tenant & `ExpectedVersion`) |
| `tenant.members.read` | `Tenant` | List and inspect memberships within the target tenant | Yes | Yes | No | **Implemented** (`GET /api/v1/tenants/memberships`) |
| `tenant.members.invite` | `Tenant` | Create and issue membership invitations | Yes | Yes | No | **Implemented** (`POST /api/v1/tenants/invitations`, `POST /api/v1/tenants/invitations/{id}/revoke`) |
| `tenant.members.roles.assign` | `Tenant` | Assign or change organizational roles | Yes | No | No | **Implemented** (`PATCH /api/v1/tenants/memberships/{id}/role`; hierarchy & last-owner guarded) |
| `tenant.members.suspend` | `Tenant` | Suspend an active membership | Yes | Yes | No | **Implemented** (`POST /api/v1/tenants/memberships/{id}/suspend`; Owner/last-owner protected) |
| `tenant.members.restore` | `Tenant` | Restore a suspended membership to active status | Yes | Yes | No | **Implemented** (`POST /api/v1/tenants/memberships/{id}/restore`) |
| `tenant.members.revoke` | `Tenant` | Permanently revoke a membership | Yes | Yes | No | **Implemented** (`POST /api/v1/tenants/memberships/{id}/revoke`; Owner/last-owner protected) |
| `tenant.ownership.transfer` | `Tenant` | Transfer primary organization ownership | Yes | No | No | **Implemented** (`POST /api/v1/tenants/ownership/transfer`; atomic + advisory-locked) |
| `tenant.audit.read` | `Tenant` | View tenant-scoped audit events (`TD-04`) | Yes | Yes | No | **Implemented** (`GET /api/v1/tenants/audit`) |

---

## 3. Privilege Assignment Domain Invariants (Task 4.1.3)

> [!NOTE]
> The rules below are enforced at the **Domain layer** (`PlatformRoleGrant`, `PlatformRolePermissionMap`, `TenantPrivilegeRules`, `PlatformPrivilegeRules`). Runtime actor verification, EF Core persistence, and multi-record transactional serialization belong to Steps `4.2`–`4.8`.

### 3.1 Platform Grant Model
- **Roles**: `PlatformRole.PlatformAdministrator` (strictly global; zero `TenantId`).
- **States**: `Active` -> `Revoked` (terminal; repeated revocation is idempotent; re-granting requires a new `PlatformRoleGrant`).
- **Concurrency**: Entity `Version` starts at `1` and increments once on revocation; rejected mutations preserve state.
- **Last Platform Admin Protection**: `PlatformPrivilegeRules.CanRevokeGrant` requires at least 1 other distinct active `PlatformAdministrator` user.

### 3.2 Tenant Role Hierarchy & Invitation Boundaries
- **Role Assignment (`tenant.members.roles.assign`)**: Only `Owner` may assign roles (`Administrator`/`Member` denied). Cannot assign `Owner` via ordinary role assignment (must use ownership transfer), cannot self-mutate, and cannot demote the last active `Owner`.
- **Invitations (`tenant.members.invite`)**: `Owner` may invite `Administrator` or `Member`; `Administrator` may invite `Member` only; neither may invite `Owner`.
- **Membership Suspension / Restoration / Revocation**: `Administrator` cannot suspend, restore, or revoke `Owner` or another `Administrator` (only `Member`).
- **Last Active Owner Protection**: `TenantPrivilegeRules.CountRemainingActiveOwnersExcluding` counts distinct `UserId`s with `Role == Owner && Status == Active` in the exact `TenantId`. `Pending`, `Suspended`, `Revoked`, duplicate, or cross-tenant records do not satisfy the invariant.
- **Ownership Transfer (`tenant.ownership.transfer`)**: Requires `Active` tenant, `Active` source `Owner`, `Active` non-`Owner` recipient in the same tenant, and distinct `UserId`.
- **Future Concurrency Requirement**: Entity-level `Version` tokens alone do not prevent concurrent multi-row last-owner / last-platform-admin removals; Steps `4.3`–`4.7` must enforce tenant-wide/global serialization locks (`SELECT ... FOR UPDATE` or serializable transactions).

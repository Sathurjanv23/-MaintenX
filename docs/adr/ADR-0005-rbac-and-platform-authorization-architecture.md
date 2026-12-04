# ADR-0005: RBAC, Platform Administration, and Authorization Architecture

- **Status:** Accepted
- **Date:** 2026-12-04
- **Feature:** FEAT-004 — Enterprise RBAC, Authorization, Platform Administration, and Tenant Membership Management
- **Supersedes / Extends:** [ADR-0003](ADR-0003-authentication-security-architecture.md), [ADR-0004](ADR-0004-multi-tenancy-architecture.md)

---

## 1. Context

MaintenX is a multi-tenant SaaS platform requiring strict isolation between tenant organizations alongside controlled platform-wide administration for tenant onboarding, lifecycle governance, and security auditing. Prior to FEAT-004, MaintenX established JWT authentication (ADR-0003) and tenant context resolution (ADR-0004), but lacked:

1. A formal separation between **Platform-scoped** authority (`PlatformAdministrator`) and **Tenant-scoped** organizational roles (`Owner`, `Administrator`, `Member`).
2. A secure, operator-controlled mechanism to provision the initial Platform Administrator without public self-promotion or hardcoded credentials.
3. Transactional concurrency serialization for multi-row privilege invariants (last active `PlatformAdministrator`, last active tenant `Owner`, single-use invitations).
4. Complete tenant membership lifecycle workflows (invitations, acceptance, suspension, restoration, revocation, role assignment, atomic ownership transfer) and RBAC HTTP endpoints.

---

## 2. Decision

### 2.1 Strict Scope Separation (`AuthorizationScopeKind.Platform` vs. `AuthorizationScopeKind.Tenant`)
- **Platform Permissions** (`platform.tenants.read`, `platform.tenants.activate`, `platform.tenants.suspend`, `platform.tenants.deactivate`, `platform.grants.revoke`) belong exclusively to `PlatformRole.PlatformAdministrator` via `PlatformRolePermissionMap`.
- **Tenant Permissions** (`tenant.metadata.read`, `tenant.settings.update`, `tenant.members.read`, `tenant.members.invite`, `tenant.members.roles.assign`, `tenant.members.suspend`, `tenant.members.restore`, `tenant.members.revoke`, `tenant.ownership.transfer`, `tenant.audit.read`) belong exclusively to `TenantMembershipRole` (`Owner`, `Administrator`, `Member`) via `TenantRolePermissionMap`.
- No tenant role ever receives platform permissions, and `PlatformAdministrator` grants carry no `TenantId` and no implicit tenant membership bypass.

### 2.2 Authentication Provenance & Live Database Revalidation
- `PlatformGrantResolver` accepts only authenticated identities with `JwtBearerDefaults.AuthenticationScheme` (`IsAuthenticated == true`) and revalidates `UserStatus.Active` and an active, unrevoked `PlatformRoleGrant` from PostgreSQL.
- `TenantPermissionEvaluator` evaluates tenant permissions against live `TenantMembership` and `Tenant` state, wired into ASP.NET Core authorization via `TenantPermissionHandler` and declarative policy attributes.
- Synthetic `AdministrativeBypassMembershipId` / `CreateAdministrativeBypass` paths were eliminated (`FEAT-004-SEC-003`). `MaintenXDbContext.EnforceTenantOwnershipOnWrite()` enforces tenant ownership on all `ITenantEntity` writes (`TenantMembership`, `TenantInvitation`), permitting tenant-neutral operations (such as invitation acceptance before tenant context binding) only inside explicit `CreatePrivilegedTenantBypassScope(...)` scopes.

### 2.3 Operator-Controlled Platform Administrator Bootstrap (`SEC-002`)
- Initial Platform Administrator provisioning (`PlatformAdminBootstrapCommand` / `PlatformAdminBootstrapService`) is disabled by default (`AllowExecution = false`), gated by `IBootstrapOperatorAuthorizationProvider`, never exposed over HTTP, and never triggered during normal API startup, development, or CI.

### 2.4 PostgreSQL Advisory Locking for Multi-Row Invariants
- Optimistic concurrency (`Version`) on single entities cannot prevent concurrent multi-row races (e.g., two admins simultaneously revoking each other, or two owners demoting each other simultaneously).
- Critical multi-row mutations acquire PostgreSQL transaction-scoped advisory locks (`pg_advisory_xact_lock` via `ExecuteSqlAsync`):
  - Global platform grant lock (`748291034`) in `PlatformGrantService` (revalidating caller `UserStatus.Active` and active grant inside the lock).
  - Per-tenant lifecycle, invitation acceptance, membership administration, role assignment, and ownership transfer locks derived deterministically from `TenantId` / `InvitationId`.

### 2.5 Durable Security Auditing
- All authorization-sensitive operations (platform grant creation/revocation, tenant lifecycle transitions, invitation creation/acceptance/revocation, membership state changes, role assignments, ownership transfers) emit `SecurityAuditEvent` records with allow-listed `SecurityAuditMetadata` schemas, including dedicated `SecurityAuditEventType.PlatformAdministratorRevoked` (`14`).

---

## 3. Consequences

- **Positive:** Zero cross-tenant privilege leakage, deterministic prevention of last-admin and last-owner lockout under concurrency, complete auditability, and clean separation between platform operators and tenant organization members.
- **Trade-offs:** Write paths on `PlatformRoleGrant`, `Tenant`, `TenantMembership`, and `TenantInvitation` serialize per-tenant (or globally for platform grants) during the transaction via `pg_advisory_xact_lock`, which is negligible at SaaS control-plane volumes and guarantees invariant safety.

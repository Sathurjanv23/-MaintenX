# FEAT-009: Security Verification Report

**Scope:** Per-Site Authorization Remediation (Tasks 9.1–9.2), Preventive Maintenance RBAC, Multi-Tenant Isolation, and Worker Identity Isolation  
**Verified Baseline:** PR #157 merged into `main` (`729e6cdc2d4e501ac9a0f3a8d95015713c6a1992`) + Audit Remediation (`fix/009-15-final-acceptance-audit`)

---

## 1. Per-Site Authorization Remediation (Tasks 9.1 – 9.2)

- **Facilities (`FacilityService`)**: All reads, list queries, hierarchy queries, and mutations enforce `ISiteAccessEvaluator`. Owners and Admins retain tenant-wide access; Members and Viewers are deny-by-default unless holding an active `TenantSiteAssignment` for the target `SiteId`.
- **Assets (`AssetService`)**: All asset reads, searches, tag lookups (`/api/v1/assets/by-tag/{assetTag}`), lifecycle mutations, and location moves enforce `ISiteAccessEvaluator` while preserving tenant-wide read access to `AssetCategory` metadata.
- **Preventive Maintenance (`MaintenanceScheduleService`, `MeterReadingService`, `TechnicianTeamService`, `MaintenanceWorkOrderGenerator`)**:
  - `MaintenanceSchedules` and `EquipmentMeterReadings` enforce `ISiteAccessEvaluator` on every read and write.
  - Revoking a user's `TenantSiteAssignment` immediately blocks schedule/meter access and causes `TechnicianTeamService.ResolveEligibleDefaultAssigneeAsync` to exclude that user from new automated work order assignments.

---

## 2. Worker Identity & RBAC Boundary Verification

- **System Actor Identifier:** `MaintenanceSystemActors.PreventiveMaintenanceWorkerId` = `00000000-0000-0000-0000-000000000910`.
- **No Fabricated Human Authorization / No RBAC Bypass:**
  - `TenantPermissionEvaluator.EvaluateAsync` strictly requires an active `HttpContext`, a verified `JwtBearerDefaults.AuthenticationScheme` authentication ticket, an active DB `Users` row with matching `SecurityStamp`, a non-revoked `UserSessions` row, and an active DB `TenantMemberships` row.
  - Because `PreventiveMaintenanceWorkerId` has no `Users`, `UserSessions`, or `TenantMemberships` database record, any attempt to use it as a user/membership in HTTP requests or `TenantPermissionEvaluator` is unconditionally denied (`UnauthenticatedBearerContext` / `IneligibleAccountOrSecurityStampMismatch`).
  - `PreventiveMaintenancePollingDispatcher` operates solely inside `MaintenX.Worker` (no HTTP endpoints) using isolated per-(tenant, schedule) DI scopes (`_scopeFactory.CreateAsyncScope()`) strictly scoped to `tenantId` for EF Core global query filters.
  - `WorkOrderService.CreateFromMaintenanceScheduleAsync` is not exposed via HTTP and enforces `command.SystemActorUserId == MaintenanceSystemActors.PreventiveMaintenanceWorkerId` (`INVALID_SYSTEM_ACTOR` otherwise), preventing human user ID spoofing.
- **Audit Provenance:** Generated `WorkOrder.RequesterUserId`, `WorkOrderHistory.ActorUserId`, and `TenantAuditEvent.ActorUserId` (`PreventiveWorkOrderGenerated`) record `MaintenanceSystemActors.PreventiveMaintenanceWorkerId`, clearly distinguishing automated worker actions from human actors.

---

## 3. Regression Evidence

- `tests/integration/FacilitiesServiceIntegrationTests.cs`: Cross-site denial and immediate revocation on facilities.
- `tests/integration/AssetsServiceIntegrationTests.cs`: Cross-site denial and immediate revocation on assets.
- `tests/integration/PreventiveMaintenanceSecurityAndConcurrencyTests.cs`:
  - Cross-tenant isolation across schedules, checklists, and meter readings.
  - Cross-site denial and immediate revocation on schedules and meter readings.
  - Negative test proving `TenantPermissionEvaluator` denies `PreventiveMaintenanceWorkerId` and `WorkOrderService.CreateFromMaintenanceScheduleAsync` rejects spoofed human `SystemActorUserId` values.

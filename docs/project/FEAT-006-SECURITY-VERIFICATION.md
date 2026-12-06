# MaintenX — FEAT-006 Security Verification Report

**Feature:** FEAT-006 — Facilities & Spatial Hierarchy Management  
**Date:** 2026-12-06

---

## Security Controls Verified

1. **Tenant Isolation & Composite Foreign Keys**
   - `Site`, `Building`, `Floor`, and `FacilityUnit` implement `ITenantEntity`, enforcing `MaintenXDbContext` global query filters and `EnforceTenantOwnershipOnWrite()`.
   - PostgreSQL composite foreign keys `(tenant_id, site_id)`, `(tenant_id, site_id, building_id)`, and `(tenant_id, site_id, building_id, floor_id)` block cross-tenant parent references at the database layer.
   - Cross-tenant resource lookups return `404 NotFound` to prevent resource existence disclosure.
2. **RBAC Enforcement**
   - All endpoints require JWT Bearer authentication, active user/session, active tenant context (`X-Tenant-Id`), and `ITenantPermissionEvaluator` authorization (`tenant.facilities.read` / `tenant.facilities.manage`).
   - `Member` role is permitted to read (`200 OK`) and denied mutations (`403 Forbidden`).
   - Platform Administrators without active tenant membership receive no implicit tenant facility bypass.
3. **Concurrency & Lifecycle Integrity**
   - Per-tenant `pg_advisory_xact_lock` serializes concurrent `ArchiveSite` vs `CreateBuilding` races so active children cannot exist under an archived parent.
   - Optimistic concurrency (`ExpectedVersion`) prevents lost updates (`409 CONCURRENCY_CONFLICT`).
4. **Frontend Tenant Cache Isolation (`apps/web/src/app/facilities/page.tsx`)**
   - Clearing `sites`, `hierarchy`, and inline forms immediately when `selectedWorkspace?.tenantId` changes prevents cross-tenant UI state leakage.

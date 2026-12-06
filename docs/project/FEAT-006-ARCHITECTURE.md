# MaintenX — FEAT-006 Facilities & Spatial Hierarchy Architecture

**Feature:** FEAT-006 — Facilities & Spatial Hierarchy Management  
**Status:** Implemented (Awaiting Manual Cumulative Merge)  
**Date:** 2026-12-06

---

## 1. Spatial Hierarchy Model

```
Tenant Organization (platform.tenants)
  └── Site / Campus (platform.sites)
        └── Building (platform.buildings)
              └── Floor (platform.floors) — supports negative basement (-20..200)
                    └── FacilityUnit / Room / Zone (platform.facility_units)
```

---

## 2. Database Schema & Tenant-Scoped Composite Relationships

All four tables reside in schema `platform` and implement `ITenantEntity` (covered by `MaintenXDbContext` global query filters and `EnforceTenantOwnershipOnWrite()`):

- **`platform.sites`**: PK `id`; alternate key `(tenant_id, id)`; unique `(tenant_id, code)`; FK `tenant_id -> platform.tenants(id)` (`ON DELETE RESTRICT`).
- **`platform.buildings`**: PK `id`; alternate key `(tenant_id, site_id, id)`; unique `(tenant_id, site_id, code)`; composite FK `(tenant_id, site_id) -> platform.sites(tenant_id, id)` (`ON DELETE RESTRICT`).
- **`platform.floors`**: PK `id`; alternate key `(tenant_id, site_id, building_id, id)`; unique `(tenant_id, building_id, code)` and `(tenant_id, building_id, floor_number)`; composite FK `(tenant_id, site_id, building_id) -> platform.buildings(tenant_id, site_id, id)` (`ON DELETE RESTRICT`).
- **`platform.facility_units`**: PK `id`; unique `(tenant_id, floor_id, code)`; composite FK `(tenant_id, site_id, building_id, floor_id) -> platform.floors(tenant_id, site_id, building_id, id)` (`ON DELETE RESTRICT`).

Composite foreign keys guarantee at the PostgreSQL level that cross-tenant parent assignments and mismatched `site_id`/`building_id` hierarchies are rejected independently of application validation.

---

## 3. Lifecycle, Concurrency & Audit Strategy

- **Soft-Archive Only:** Hard deletion is prohibited (`Active` ↔ `Archived`). Archiving a parent with active children is rejected (`409 ACTIVE_CHILDREN_EXIST`); creating or restoring a child under an archived parent is rejected (`409 PARENT_ARCHIVED`).
- **Concurrency:** Optimistic `Version` tokens (`ExpectedVersion` required on update/archive/restore) combined with per-tenant `pg_advisory_xact_lock` inside `READ COMMITTED` transactions to serialize concurrent archive-vs-create races.
- **Atomic Auditing:** Every create, update, archive, and restore emits a `TenantAuditEvent` inside the same database transaction. No-op updates return `200 OK` without incrementing `Version` or emitting spurious audit records.

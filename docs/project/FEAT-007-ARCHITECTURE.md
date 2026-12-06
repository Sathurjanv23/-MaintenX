# MaintenX — FEAT-007 Equipment Asset Catalog & Lifecycle Architecture

**Feature:** FEAT-007 — Equipment Asset Catalog & Lifecycle Tracking  
**Status:** Implemented (Awaiting Manual Cumulative Merge into `main`)  
**Date:** 2026-12-06

---

## 1. Domain & Lifecycle Model

```
Tenant Organization (platform.tenants)
  ├── AssetCategory (platform.asset_categories) — Active ↔ Archived
  └── Asset (platform.assets) — linked to Site [-> Building -> Floor -> FacilityUnit]
        └── AssetLifecycleHistory (platform.asset_lifecycle_histories) — append-only
```

### Lifecycle State Machine (`AssetStatus`)
- Active/operational states: `Operational`, `UnderMaintenance`, `OutOfService`, `Retired`.
- `Operational ↔ UnderMaintenance ↔ OutOfService` and any active state → `Retired`.
- `Retired → OutOfService` is permitted for inspection before returning to `Operational` (direct `Retired → Operational` is rejected).
- `Archive()` transitions any non-archived asset to `Archived`; `Restore()` transitions `Archived → OutOfService`.

---

## 2. Database Schema & Composite Foreign Keys
Migration: `20261206170000_AddEquipmentAssetCatalog`
- **`platform.asset_categories`**: PK `id`, AK `(tenant_id, id)`, unique `(tenant_id, code)`, FK `tenant_id -> platform.tenants(id)`.
- **`platform.assets`**: PK `id`, AK `(tenant_id, id)`, unique `(tenant_id, asset_tag)`, check constraints for hierarchy consistency (`floor_id => building_id`, `facility_unit_id => floor_id && building_id`), date ordering (`installation_date >= purchase_date`, `warranty_end_date >= warranty_start_date`), and composite FKs:
  - `(tenant_id, category_id) -> platform.asset_categories(tenant_id, id)`
  - `(tenant_id, site_id) -> platform.sites(tenant_id, id)`
  - `(tenant_id, site_id, building_id) -> platform.buildings(tenant_id, site_id, id)` (nullable)
  - `(tenant_id, site_id, building_id, floor_id) -> platform.floors(tenant_id, site_id, building_id, id)` (nullable)
  - `(tenant_id, site_id, building_id, floor_id, facility_unit_id) -> platform.facility_units(tenant_id, site_id, building_id, floor_id, id)` (nullable)
- **`platform.asset_lifecycle_histories`**: append-only table with FK `(tenant_id, asset_id) -> platform.assets(tenant_id, id)`.

---

## 3. Concurrency, Facility Coordination & Audit Strategy
- `AssetService` and `FacilityService` share the same per-tenant PostgreSQL transaction-scoped advisory lock (`pg_advisory_xact_lock`, key derived from `tenantId ^ 0x5A4B3C2D1E0FL`) inside `READ COMMITTED` transactions.
- `FacilityService.Archive*Async` rejects archiving a `Site`, `Building`, `Floor`, or `FacilityUnit` with `409 ACTIVE_ASSETS_EXIST` when non-archived assets reference that location.
- `AssetService.ArchiveCategoryAsync` rejects archiving with `409 ACTIVE_ASSETS_EXIST` when non-archived assets reference that category.
- Every asset mutation records both `AssetLifecycleHistory` and `TenantAuditEvent` atomically inside the same transaction.
- **Deferred Boundaries:** Work orders / service history (`FEAT-008`) and secure object storage attachments remain explicitly deferred; no unsafe filesystem paths or unauthenticated attachment URLs are exposed.

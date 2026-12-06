# MaintenX — FEAT-008 Reactive Work Order Management Architecture

**Feature:** FEAT-008 — Reactive Work Order Management (FR-012, FR-013, FR-014, FR-016)  
**Status:** Implemented (Awaiting Manual Cumulative Merge into `main`)  
**Date:** 2026-12-06

---

## 1. Domain & Lifecycle Model

- **`WorkOrder` (`ITenantEntity`)**: Tenant-scoped reactive maintenance work order anchored to a facility `Site` (with optional `Building`, `Floor`, `FacilityUnit`) and optional `Asset`.
- **Lifecycle State Machine (`WorkOrderStatus`)**:
  - `Open` → `Triaged` | `Assigned` | `Cancelled`
  - `Triaged` → `Assigned` | `Cancelled`
  - `Assigned` → `InProgress` | `OnHold` | `Assigned` (reassigned) | `Cancelled`
  - `InProgress` → `OnHold` | `PendingVerification` | `Cancelled`
  - `OnHold` → `InProgress` | `Assigned` | `Cancelled`
  - `PendingVerification` → `Closed` (via `VerifyAndClose`, enforcing separation of duties: verifier ≠ assignee) | `Reopened` | `Cancelled`
  - `Closed` → `Reopened`
  - `Reopened` → `Triaged` | `Assigned` | `InProgress` | `Cancelled`
  - `Cancelled` → Terminal state.
- **`TenantSiteAssignment` (`ITenantEntity`)**: Explicit active membership-to-site assignment (`RevokedAtUtc IS NULL`).

---

## 2. Database Schema & Migration (`20261206180000_AddWorkOrderManagement`)
- **`platform.tenant_site_assignments`**: PK `id`, partial unique `(tenant_id, membership_id, site_id)` where `revoked_at_utc IS NULL`, FKs to `tenant_memberships(id)` and `sites(tenant_id, id)`.
- **`platform.work_orders`**: PK `id`, AK `(tenant_id, id)`, unique `(tenant_id, reference_number)`, partial unique `(tenant_id, idempotency_key)` where `idempotency_key IS NOT NULL`, composite FKs to `sites`, `buildings`, `floors`, `facility_units`, and `assets`, plus check constraints for hierarchy consistency, labor/cost non-negativity, category, priority, and status.
- **`platform.work_order_histories`**: Append-only audit history with FK `(tenant_id, work_order_id) -> work_orders(tenant_id, id)`.

---

## 3. Concurrency, Facility/Asset Integration & Deferred Boundaries
- **Concurrency:** `WorkOrderService` wraps mutations in `_dbContext.Database.CreateExecutionStrategy().ExecuteAsync(...)` with `READ COMMITTED` transactions and per-tenant `pg_advisory_xact_lock` (`0x5A4B3C2D1E0FL`), shared with `FacilityService` and `AssetService`.
- **Archive Protection:** `FacilityService.Archive*Async` and `AssetService.ArchiveAssetAsync` reject archiving with `409 ACTIVE_WORK_ORDERS_EXIST` when non-terminal work orders (`Status != Closed && Status != Cancelled`) exist.
- **Deferred Boundaries:** Preventive maintenance schedules (`FEAT-009`), mobile offline execution (`FEAT-010`), notifications (`FEAT-011`), secure object-storage attachments, and executive analytics (`FEAT-012`) remain explicitly deferred.

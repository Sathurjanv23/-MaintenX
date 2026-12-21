# P2-32: Scoped Vendor Management Portal (FR-021) — Completion Report

**Package ID:** `P2-32`
**Canonical Requirement:** `FR-021` — Vendor & Contractor Collaboration Portal
**Cumulative Branch:** `docs/p2-32-004-final-acceptance` (targeting `main`)
**Execution Policy:** Strict Sequential CI Gate (`GREEN CI FIRST — NEXT IMPLEMENTATION PR SECOND`)

---

## 1. Delivered Scope

1. **Domain & PostgreSQL Persistence (`p2-32-001`, PR #218, CI Run `50585089144`)**
   - `VendorOrganization` (tenant-scoped `Code`, `Name`, `TradeSpecialty`, `ContactEmail`, `Active`/`Suspended`/`Archived` lifecycle).
   - `VendorContactGrant` (explicitly links an existing verified `UserId` to a `VendorOrganization` within `TenantId` with optional `ExpiresAtUtc` and immediate `Revoke`).
   - `VendorWorkOrderAssignment` (explicitly assigns a `WorkOrderId` to a `VendorOrganizationId` with `QuoteAmount`, `InvoiceReference`, `InvoiceAmount`, `VendorNotes`, and `Assigned` -> `Acknowledged` -> `InProgress` -> `Completed` / `Revoked` lifecycle).
   - EF Core configurations with composite tenant foreign keys and migration `20261220110000_AddVendorPortalFoundation` (`HasPendingModelChanges() == false`).
   - Unit & persistence tests: `tests/unit/VendorDomainTests.cs`, `tests/integration/VendorPersistenceIntegrationTests.cs`.

2. **RBAC, Scoped Portal Service & Minimal API (`p2-32-002`, PR #219, CI Run `50588049961`)**
   - Added `tenant.vendors.read` and `tenant.vendors.manage` to `PermissionCatalog` and `TenantRolePermissionMap` (`Owner` and `Administrator` only; `Member` denied).
   - `VendorService` & `VendorsModule` exposing:
     - Manager endpoints (`/api/v1/vendors/*`) requiring `VendorsRead`/`VendorsManage` and `ISiteAccessEvaluator` for work orders.
     - Scoped external vendor portal endpoints (`/api/v1/vendor-portal/assignments*`) requiring **no** `TenantMembership`, authorized strictly via live `VendorContactGrant.IsCurrentlyActive(now)` + `VendorOrganization.Status == Active` + `VendorWorkOrderAssignment.VendorOrganizationId`.
   - Security & isolation integration tests: `tests/integration/VendorHttpApiIntegrationTests.cs` (verifies external vendor without `TenantMembership` is denied internal `/api/v1/work-orders` and `/api/v1/vendors` with `404` anti-enumeration, Vendor B cannot access Vendor A's assignment, and revoking a `VendorContactGrant` immediately revokes portal access).

3. **Next.js Vendor Directory & Portal UI (`p2-32-003`, PR #220, CI Run `50754963397`)**
   - Added `apps/web/src/lib/vendors-types.ts`, `apiClient` vendor & portal methods, `Vendors` navigation link in `AuthNavBar.tsx`, and `apps/web/src/app/vendors/page.tsx`.
   - Vitest UI tests: `apps/web/src/__tests__/vendors-ui.test.tsx`.

---

## 2. Sequential CI Verification Ledger

| Task | PR | Head SHA | CI Run ID | Outcome |
| :--- | :--- | :--- | :--- | :--- |
| `p2-32-001` | `#218` | `a136e9d8df0665bcfdd1d71e81b9b3c229dda702` | `50585089144` | 4/4 PASS (`2026-12-20T05:23:00Z`) |
| `p2-32-002` | `#219` | `84091cd7966319095413941fcecc37d159de40aa` | `50588049961` | 4/4 PASS (`2026-12-20T05:57:52Z`) |
| `p2-32-003` | `#220` | `66f0d21da8325a230a3d0ca4d8c11945130d1170` | `50754963397` | 4/4 PASS (`2026-12-21T07:57:15Z`) |

---

## 3. Manual Merge Readiness

- All core CI jobs (`Backend Build & Tests (.NET 10)`, `Frontend Lint & Build (Next.js)`, `Flutter Lint & Tests (Mobile)`, `Validate Docker Compose`) passed on every increment.
- Ready for manual cumulative merge to `main`, after which `P2-33` (`FR-022` PDF and Excel Report Exports) can begin.

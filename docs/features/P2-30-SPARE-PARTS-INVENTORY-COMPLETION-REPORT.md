# P2-30: Spare Parts & Inventory Management (FR-016) — Completion Report

**Package ID:** `P2-30`
**Canonical Requirement:** `FR-016` — Spare Parts & Inventory Ledger
**Cumulative Branch:** `docs/p2-30-006-final-acceptance` (targeting `main`)
**Execution Policy:** Strict Sequential CI Gate (`GREEN CI FIRST — NEXT IMPLEMENTATION PR SECOND`)

---

## 1. Delivered Scope

1. **Domain Model (`p2-30-001`, PR #201, CI Run `49214297246`)**
   - `SparePart` (tenant-scoped SKU catalog, unit cost, reorder point, `Active`/`Archived` lifecycle)
   - `InventoryStore` (site-scoped parts stores with `Active`/`Archived` lifecycle)
   - `InventoryStockBalance` (`OnHandQuantity`, `ReservedQuantity`, computed `AvailableQuantity`, optimistic `Version` concurrency token)
   - `InventoryMovement` (append-only ledger for `Receipt`, `Issue`, `TransferOut`, `TransferIn`, `AdjustmentIncrease`, `AdjustmentDecrease`, `Reversal` with `IdempotencyKey` and `WorkOrderId`/`TransferPairId` linkage)
   - `WorkOrderPartReservation` (`Active`, `PartiallyConsumed`, `Consumed`, `Released`)
   - Unit test suite: `tests/unit/InventoryDomainTests.cs`

2. **EF Core Persistence & PostgreSQL Migration (`p2-30-002`, PR #203, CI Run `49215442069`)**
   - Entity configurations in `services/api/Infrastructure/Persistence/Configurations/` with composite foreign keys to `Site(TenantId, Id)` and `WorkOrder(TenantId, Id)` plus database check constraints (`on_hand_quantity >= 0`, `reserved_quantity >= 0`, `reserved_quantity <= on_hand_quantity`).
   - Migration `20261214110000_AddSparePartsInventoryFoundation` + `MaintenXDbContextModelSnapshot.cs` verified with `HasPendingModelChanges() == false`.
   - Persistence integration tests: `tests/integration/InventoryPersistenceIntegrationTests.cs`.

3. **RBAC & Transactional Inventory Service (`p2-30-003`, PR #204, CI Run `49217570473`)**
   - Added permissions `tenant.inventory.read`, `tenant.inventory.manage`, and `tenant.inventory.adjust` to `PermissionCatalog` and `TenantRolePermissionMap` (`Member` gets `InventoryRead`; `Owner`/`Administrator` get all three).
   - `InventoryService` using `READ COMMITTED` transactions, `_dbContext.ChangeTracker.Clear()` before PostgreSQL `FOR UPDATE` locking, deterministic `StoreId` lock ordering for deadlock-free transfers, idempotency replay protection, and `ISiteAccessEvaluator` enforcement.
   - Integration tests: `tests/integration/InventoryServiceIntegrationTests.cs`.

4. **Work Order Inventory Linkage (`p2-30-004`, PR #205, CI Run `49222602581`)**
   - `WorkOrderInventoryService` (`ReservePartForWorkOrderAsync`, `ConsumeReservedPartAsync`, `ReleaseWorkOrderReservationAsync`, `ReleaseAllActiveReservationsInCurrentTransactionAsync`, `ListWorkOrderReservationsAsync`).
   - Atomic `WorkOrder.AddPartsCost` reconciliation on consumption without clobbering parts cost in `SubmitResolution`.
   - Atomic auto-release of active/partially-consumed reservations inside `WorkOrderService.CancelWorkOrderAsync`.
   - Integration tests covering competing concurrent reservations, idempotent consumption, and cancel auto-release: `tests/integration/InventoryWorkOrderLinkageIntegrationTests.cs`.

5. **HTTP API Endpoints & Next.js Web UI (`p2-30-005`, PR #207, CI Run `49225494005`)**
   - `InventoryModule` exposing `/api/v1/inventory/*` and `/api/v1/work-orders/{workOrderId}/parts/*`, registered via `AddInventoryModule()` in `Program.cs`.
   - HTTP API integration tests: `tests/integration/InventoryHttpApiIntegrationTests.cs`.
   - Next.js `/inventory` workspace (`apps/web/src/app/inventory/page.tsx`, `inventory-types.ts`, `api-client.ts`, `AuthNavBar.tsx` link) with low-stock indicators and workspace-switch state isolation (`apps/web/src/__tests__/inventory-ui.test.tsx`).

---

## 2. Sequential CI Verification Ledger

| Task | PR | Head SHA | CI Run ID | Outcome |
| :--- | :--- | :--- | :--- | :--- |
| `p2-30-001` | `#201` | `efabc33d442915985aff8ba13c9c22c8e2eb497a` | `49214297246` | 4/4 PASS (`2026-12-14T04:47:25Z`) |
| `p2-30-002` | `#203` | `843b9614dc7fbcab82e5a9c50b46e4d29d8a3f1f` | `49215442069` | 4/4 PASS (`2026-12-14T04:59:45Z`) |
| `p2-30-003` | `#204` | `a2365d0d69764d5eb8bc8023f0b3e1c8af69c93b` | `49217570473` | 4/4 PASS (`2026-12-14T05:17:48Z`) |
| `p2-30-004` | `#205` | `5e71a6eb010ad1b2b92b901aa01601729d792d2f` | `49222602581` | 4/4 PASS (`2026-12-14T05:56:13Z`) |
| `p2-30-005` | `#207` | `50fca4b6260dbf8ebb1770096e48201c0eea95a6` | `49225494005` | 4/4 PASS (`2026-12-14T06:19:00Z`) |

---

## 3. Manual Merge Readiness

- All core CI jobs (`Backend Build & Tests (.NET 10)`, `Frontend Lint & Build (Next.js)`, `Flutter Lint & Tests (Mobile)`, `Validate Docker Compose`) passed on every increment.
- Ready for manual cumulative merge to `main`, after which `P2-31` (`FR-020` Budget Management) can begin.

# P2-31: Maintenance Budget Management (FR-020) — Completion Report

**Package ID:** `P2-31`
**Canonical Requirement:** `FR-020` — Maintenance Budgeting & Cost Tracking
**Cumulative Branch:** `docs/p2-31-006-final-acceptance` (targeting `main`)
**Execution Policy:** Strict Sequential CI Gate (`GREEN CI FIRST — NEXT IMPLEMENTATION PR SECOND`)

---

## 1. Delivered Scope

1. **Domain Model & Variance Calculator (`p2-31-001`, PR #211, CI Run `49245522542`)**
   - `MaintenanceBudget` (tenant-scoped and optional site/category/cost-center scoped budgets, ISO-4217 3-letter currency, period validation, non-negative 4-decimal `TargetAmount`, `Draft` -> `Active` -> `Closed` -> `Archived` lifecycle, optimistic `Version` concurrency token).
   - `MaintenanceBudgetRevision` (immutable audit history capturing target changes, lifecycle transitions, actor user, and reason).
   - `BudgetVarianceCalculator` (computes actual vs committed vs remaining vs variance; returns `null` `UtilizationPercent` and `ZeroTarget` direction when `TargetAmount == 0` instead of dividing by zero).
   - Unit test suite: `tests/unit/BudgetDomainTests.cs`.

2. **EF Core Persistence & PostgreSQL Migration (`p2-31-002`, PR #212, CI Run `49349125044`)**
   - `MaintenanceBudgetConfiguration` and `MaintenanceBudgetRevisionConfiguration` with composite foreign keys to `Site(TenantId, Id)` and `MaintenanceBudget(TenantId, Id)` plus check constraints (`target_amount >= 0`, `period_end_utc > period_start_utc`).
   - Migration `20261214140000_AddBudgetManagementFoundation` + `MaintenXDbContextModelSnapshot.cs` verified with `HasPendingModelChanges() == false`.
   - Persistence integration tests: `tests/integration/BudgetPersistenceIntegrationTests.cs`.

3. **RBAC, Variance Aggregation Service & Minimal API (`p2-31-003` & `p2-31-004`, PR #213 & PR #214)**
   - Added permissions `tenant.budgets.read`, `tenant.budgets.manage`, and `tenant.budgets.approve` to `PermissionCatalog` and `TenantRolePermissionMap` (`Owner` and `Administrator` hold budget permissions; `Member` / technicians remain denied by default).
   - `BudgetService` enforcing `ISiteAccessEvaluator` site-level scoping, tenant-wide budget restriction to `Owner`/`Administrator`, duplicate code conflict detection, optimistic concurrency checks, and `TenantAuditEvent` logging.
   - Authoritative cost aggregation from non-cancelled `WorkOrders` (`LaborCost + PartsCost`) within `[PeriodStartUtc, PeriodEndUtc)` and committed unconsumed `WorkOrderPartReservations` (`(ReservedQuantity - ConsumedQuantity) * UnitCostSnapshot`).
   - `BudgetsModule` exposing `/api/v1/budgets` (`GET`, `POST`, `GET /{id}`, `PUT /{id}`, `POST /{id}/activate`, `POST /{id}/close`, `GET /{id}/revisions`).
   - HTTP API integration tests: `tests/integration/BudgetHttpApiIntegrationTests.cs`.

4. **Next.js Budgets Workspace (`p2-31-005`, PR #215, CI Run `50581785997`)**
   - Added `apps/web/src/lib/budgets-types.ts`, `apiClient` budget endpoints, `Budgets` navigation link in `AuthNavBar.tsx`, and `apps/web/src/app/budgets/page.tsx` (site filtering, KPI cards, actual/committed/utilization table, Draft creation & activation controls, workspace-switch state isolation).
   - Vitest UI tests: `apps/web/src/__tests__/budgets-ui.test.tsx`.

---

## 2. Sequential CI Verification Ledger

| Task | PR | Head SHA | CI Run ID | Outcome |
| :--- | :--- | :--- | :--- | :--- |
| `p2-31-001` | `#211` *(merged)* | `9760be6412b08a216479450d0684538615ec6d7e` | `49245522542` | 4/4 PASS (`2026-12-14T08:41:31Z`) |
| `p2-31-002` | `#212` *(merged)* | `1681413d732d930f2de5f2a4fea1b9593d08bed3` | `49349125044` | 4/4 PASS (`2026-12-14T17:39:41Z`) |
| `p2-31-003` | `#213` *(merged)* | `9fafa69acfe027fc30bcdc605aca98434eb812f1` | `49353167131` | 4/4 PASS (`2026-12-14T17:56:53Z`) |
| `p2-31-004` | `#214` *(merged)* | `86bfea563021ef9685fa83d6c5b95d3eed465597` | `50475789215` | 4/4 PASS (`2026-12-19T10:27:52Z`) |
| `p2-31-005` | `#215` | `8182c5fc35fb2bbc32eff0677d65bedafa1e8c32` | `50581785997` | 4/4 PASS (`2026-12-20T04:42:40Z`) |

---

## 3. Manual Merge Readiness

- All core CI jobs (`Backend Build & Tests (.NET 10)`, `Frontend Lint & Build (Next.js)`, `Flutter Lint & Tests (Mobile)`, `Validate Docker Compose`) passed on every increment.
- Ready for manual cumulative merge to `main`, after which `P2-32` (`FR-021` Vendor Management Portal) can begin.

# FEAT-009: Preventive Maintenance Scheduling & Automated Work Order Generation

**Status:** Implemented (Pending Cumulative PR Merge into `main`)  
**Canonical Requirements:** `FR-010` (Preventive Maintenance Scheduling), `FR-011` (Automated Work Order Generation)  
**Target Branch:** `main`  

---

## 1. Security Remediation Prerequisites (Tasks 9.1 – 9.2)

Before introducing preventive maintenance scheduling, resource-level per-site authorization (`ISiteAccessEvaluator`) was enforced uniformly across existing facility and asset boundaries:

- **Task 9.1 (`fix/009-01-facility-site-authorization`)**: Enforced `ISiteAccessEvaluator` across all `FacilityService` read, list-filtering, hierarchy, and mutation operations. Tenant Owners and Admins retain tenant-wide access; Members and Viewers are deny-by-default unless holding an active `TenantSiteAssignment` for the target `SiteId`.
- **Task 9.2 (`fix/009-02-asset-site-authorization`)**: Enforced `ISiteAccessEvaluator` across all `AssetService` read, search, tag lookup, lifecycle, and location-move operations (preserving tenant-wide read access for `AssetCategory` metadata).

---

## 2. Domain & Recurrence Architecture (Tasks 9.3 – 9.7)

- **Domain Aggregates (`services/api/Domain/MaintenanceSchedules/`)**:
  - `MaintenanceSchedule`: Owned `CalendarRecurrenceRule` and `RuntimeRecurrenceRule` value objects, lifecycle state machine (`Draft -> Active <-> Paused -> Archived`), optimistic concurrency `Version`, failure tracking (`ConsecutiveFailureCount`, `LastFailureAtUtc`), and runtime threshold tracking (`NextRuntimeThreshold`, `RuntimeEpoch`).
  - `MaintenanceScheduleOccurrence`: Idempotency record keyed by `(TenantId, ScheduleId, OccurrenceKey)` with lifecycle (`Pending -> Generated | Skipped | Failed`) and `GeneratedWorkOrderId`.
  - `EquipmentMeterReading`: Append-only meter history (`Cumulative`, `Incremental`, `Reset`) with monotonic epoch tracking and idempotency key deduplication.
  - `MaintenanceChecklist` & `MaintenanceChecklistItem`: Reusable safety guidelines and ordered inspection steps.
  - `TechnicianTeam` & `TechnicianTeamMember`: Site-scoped or tenant-wide maintenance teams with lead designation and active membership checks.
- **Calendar Recurrence Engine (`CalendarRecurrenceEngine.cs`)**:
  - Supports `Daily`, `Weekly` (weekday bitmask), `Monthly` (month-end clamping), and `Annual` (leap-year Feb 29 clamping) frequencies.
  - DST-safe conversion via `TimeZoneInfo` (skipping invalid spring-forward gaps, resolving ambiguous fall-back times deterministically).
  - Bounded catch-up (`MaxCatchUpOccurrences`) and pause/resume window handling without duplicate generation.
- **Runtime Meter Ingestion (`MeterReadingService.cs`)**:
  - Validates asset site access (`ISiteAccessEvaluator`), monotonic cumulative progression, and epoch resets.
  - Evaluates all active `Runtime` schedules bound to the asset within the same transaction and creates `Pending` occurrences up to `MaxOccurrencesPerBatch`.

---

## 3. Automated Work Order Generation, Worker & API (Tasks 9.8 – 9.11)

- **RBAC Permissions**: Added `tenant.maintenance_schedules.read`, `tenant.maintenance_schedules.manage`, and `tenant.meter_readings.record` to `PermissionCatalog` and `TenantRolePermissionMap`.
- **Work Order Integration (`MaintenanceWorkOrderGenerator.cs` & `WorkOrderService.cs`)**:
  - Generates preventive `WorkOrder` records under dedicated system actor `MaintenanceSystemActors.PreventiveMaintenanceWorkerId` (`00000000-0000-0000-0000-000000000910`), never impersonating human users.
  - Captures immutable `ChecklistSnapshotJson`, `SafetyGuidelines`, `MaintenanceScheduleId`, `MaintenanceOccurrenceId`, `AssignedTeamId`, and eligible default `AssignedToUserId` (filtering out revoked or site-unauthorized assignees).
  - Serializes concurrent direct/manual generation and background worker execution with PostgreSQL advisory transaction locks (`pg_try_advisory_xact_lock`) keyed by `TenantId ^ ScheduleId`.
- **Background Worker (`PreventiveMaintenancePollingDispatcher` & `MaintenX.Worker`)**:
  - Cross-tenant discovery of due `Calendar` schedules and pending `Runtime` occurrences with exponential failure backoff, per-schedule isolated DI/tenant scopes, and multi-instance advisory locking.
- **REST API (`MaintenanceSchedulesModule.cs`)**:
  - `/api/v1/maintenance-schedules` (CRUD, `activate`, `pause`, `resume`, `archive`, `preview`, `occurrences`, `generate`)
  - `/api/v1/maintenance-checklists` (CRUD, archive)
  - `/api/v1/technician-teams` (CRUD, archive, add/remove members)
  - `/api/v1/assets/{assetId}/meter-readings` (record & list)

---

## 4. Next.js Web UI & Regression Suite (Tasks 9.12 – 9.13)

- **Web UI (`apps/web/src/app/maintenance-schedules/`)**:
  - `/maintenance-schedules`: Filterable schedule list (status, recurrence mode, authorized site, search), checklist drawer/creation, workspace-switch cache clearing.
  - `/maintenance-schedules/new`: Create Calendar or Runtime schedules with site/asset/checklist/team selectors.
  - `/maintenance-schedules/[id]`: Lifecycle controls (`Activate`, `Pause`, `Resume`, `Archive`, `Generate Due Work Orders`), upcoming occurrence preview, generated occurrence history linking to `/work-orders/[id]`, and asset meter reading form.
- **Regression Suite (`PreventiveMaintenanceSecurityAndConcurrencyTests.cs`)**:
  - Verifies cross-tenant isolation, cross-site denial + immediate site revocation enforcement, concurrent generation zero-duplicate guarantee under advisory locking, and immutable checklist snapshot preservation after checklist edits.

---

## 5. Sequential CI Evidence Ledger (Strict Sequential Gate)

Every FEAT-009 task was implemented sequentially, with **4/4 GitHub Actions checks green** verified before starting the next task branch:

| Task | Branch | PR | Verified Commit | CI Run ID | Completed (UTC) | Checks |
|---|---|---|---|---|---|---|
| 9.1 | `fix/009-01-facility-site-authorization` | #135 | `b4140b4` | `47680101068` | `2026-12-06T17:40:11Z` | 4/4 PASS |
| 9.2 | `fix/009-02-asset-site-authorization` | #136 | `e94b539` | `47680953558` | `2026-12-06T17:47:57Z` | 4/4 PASS |
| 9.3 | `feat/009-03-pm-domain` | #138 | `2b7bb6a` | `47682030627` | `2026-12-06T17:59:23Z` | 4/4 PASS |
| 9.4 | `feat/009-04-calendar-recurrence-engine` | #139 | `81719fd` | `47682507171` | `2026-12-06T18:03:06Z` | 4/4 PASS |
| 9.5 | `feat/009-05-pm-persistence-migration` | #140 | `853e2a7` | `47683939666` | `2026-12-06T18:18:22Z` | 4/4 PASS |
| 9.6 | `feat/009-06-runtime-meter-readings` | #142 | `427f8da` | `47684598005` | `2026-12-06T18:24:04Z` | 4/4 PASS |
| 9.7 | `feat/009-07-checklists-and-teams` | #144 | `3ec0a03` | `47685140204` | `2026-12-06T18:29:03Z` | 4/4 PASS |
| 9.8 | `feat/009-08-schedule-services-and-rbac` | #145 | `9d5f6db` | `47736023660` | `2026-12-07T02:34:44Z` | 4/4 PASS |
| 9.9 | `feat/009-09-automated-wo-generation` | #147 | `f139d40` | `47737494556` | `2026-12-07T02:47:17Z` | 4/4 PASS |
| 9.10 | `feat/009-10-worker-polling` | #149 | `41e2240` | `47804833814` | `2026-12-07T10:59:03Z` | 4/4 PASS |
| 9.11 | `feat/009-11-pm-rest-api` | #151 | `09efedc` | `47807923288` | `2026-12-07T11:18:44Z` | 4/4 PASS |
| 9.12 | `feat/009-12-pm-web-ui` | #153 | `7a5fc7f` | `47809508810` | `2026-12-07T11:27:06Z` | 4/4 PASS |
| 9.13 | `test/009-13-pm-regression-suite` | #156 | `283ce06` | `47812057330` | `2026-12-07T11:42:16Z` | 4/4 PASS |

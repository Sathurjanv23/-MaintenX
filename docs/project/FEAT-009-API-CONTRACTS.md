# FEAT-009: Preventive Maintenance API Contracts

**Module:** `MaintenX.Api.Application.MaintenanceSchedules.MaintenanceSchedulesModule`  
**Authentication:** Bearer JWT + Active `X-Tenant-Id` Workspace Context  
**Error Format:** RFC 7807 `ProblemDetails` (`400`, `401`, `403`, `404`, `409`)

---

## 1. Maintenance Schedules (`/api/v1/maintenance-schedules`)

| Method | Route | Permission | Description |
|---|---|---|---|
| `GET` | `/api/v1/maintenance-schedules` | `tenant.maintenance_schedules.read` | Paginated schedule list filtered by `siteId`, `assetId`, `status`, `recurrenceType`, `search`; results filtered to authorized sites. |
| `GET` | `/api/v1/maintenance-schedules/{id}` | `tenant.maintenance_schedules.read` | Fetch schedule detail by ID; enforces `ISiteAccessEvaluator` for `schedule.SiteId`. |
| `POST` | `/api/v1/maintenance-schedules` | `tenant.maintenance_schedules.manage` | Create a `Calendar` or `Runtime` schedule (`CreateMaintenanceScheduleRequest`). |
| `PUT` | `/api/v1/maintenance-schedules/{id}` | `tenant.maintenance_schedules.manage` | Update schedule fields & recurrence rule (`UpdateMaintenanceScheduleRequest` with `expectedVersion`). |
| `POST` | `/api/v1/maintenance-schedules/{id}/activate` | `tenant.maintenance_schedules.manage` | Transition `Draft` -> `Active` (`{ expectedVersion }`). |
| `POST` | `/api/v1/maintenance-schedules/{id}/pause` | `tenant.maintenance_schedules.manage` | Transition `Active` -> `Paused` (`{ expectedVersion }`). |
| `POST` | `/api/v1/maintenance-schedules/{id}/resume` | `tenant.maintenance_schedules.manage` | Transition `Paused` -> `Active` (`{ expectedVersion }`). |
| `POST` | `/api/v1/maintenance-schedules/{id}/archive` | `tenant.maintenance_schedules.manage` | Transition `Draft|Active|Paused` -> `Archived` (`{ expectedVersion }`). |
| `GET` | `/api/v1/maintenance-schedules/{id}/preview` | `tenant.maintenance_schedules.read` | Preview next `count` (1–24) UTC occurrence timestamps for a `Calendar` schedule. |
| `GET` | `/api/v1/maintenance-schedules/{id}/occurrences` | `tenant.maintenance_schedules.read` | Paginated history of `MaintenanceScheduleOccurrence` records (`Pending`, `Generated`, `Skipped`, `Failed`). |
| `POST` | `/api/v1/maintenance-schedules/{id}/generate` | `tenant.maintenance_schedules.manage` | Manually trigger due occurrence generation (`ScheduleGenerationBatchResult`). |

---

## 2. Maintenance Checklists (`/api/v1/maintenance-checklists`)

| Method | Route | Permission | Description |
|---|---|---|---|
| `GET` | `/api/v1/maintenance-checklists` | `tenant.maintenance_schedules.read` | Paginated list of reusable checklists (`includeArchived`, `search`). |
| `GET` | `/api/v1/maintenance-checklists/{id}` | `tenant.maintenance_schedules.read` | Fetch checklist and ordered `MaintenanceChecklistItem`s. |
| `POST` | `/api/v1/maintenance-checklists` | `tenant.maintenance_schedules.manage` | Create checklist (`name`, `description`, `safetyGuidelines`, `items[]`). |
| `PUT` | `/api/v1/maintenance-checklists/{id}` | `tenant.maintenance_schedules.manage` | Update checklist & items (`expectedVersion`). Existing generated `WorkOrder.ChecklistSnapshotJson` remains immutable. |
| `POST` | `/api/v1/maintenance-checklists/{id}/archive` | `tenant.maintenance_schedules.manage` | Archive checklist (`{ expectedVersion }`). |

---

## 3. Technician Teams (`/api/v1/technician-teams`)

| Method | Route | Permission | Description |
|---|---|---|---|
| `GET` | `/api/v1/technician-teams` | `tenant.maintenance_schedules.read` | List teams (`siteId`, `includeArchived`); site-scoped teams filtered via `ISiteAccessEvaluator`. |
| `GET` | `/api/v1/technician-teams/{id}` | `tenant.maintenance_schedules.read` | Fetch team detail & member list. |
| `POST` | `/api/v1/technician-teams` | `tenant.maintenance_schedules.manage` | Create tenant-wide or site-scoped technician team. |
| `PUT` | `/api/v1/technician-teams/{id}` | `tenant.maintenance_schedules.manage` | Update team metadata (`expectedVersion`). |
| `POST` | `/api/v1/technician-teams/{id}/archive` | `tenant.maintenance_schedules.manage` | Archive team (`{ expectedVersion }`). |
| `POST` | `/api/v1/technician-teams/{id}/members` | `tenant.maintenance_schedules.manage` | Add active tenant membership (`membershipId`, `isLead`). |
| `DELETE` | `/api/v1/technician-teams/{id}/members/{membershipId}` | `tenant.maintenance_schedules.manage` | Remove member from team. |

---

## 4. Equipment Meter Readings (`/api/v1/assets/{assetId}/meter-readings`)

| Method | Route | Permission | Description |
|---|---|---|---|
| `GET` | `/api/v1/assets/{assetId}/meter-readings` | `tenant.maintenance_schedules.read` | Paginated meter history for an asset (`unit`); enforces `ISiteAccessEvaluator` for `asset.SiteId`. |
| `POST` | `/api/v1/assets/{assetId}/meter-readings` | `tenant.meter_readings.record` | Record `Cumulative`, `Incremental`, or `Reset` meter reading; atomically creates `Pending` runtime occurrences for crossed thresholds. |

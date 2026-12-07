# FEAT-009: Preventive Maintenance Worker Operations Guide

**Host Project:** `services/worker/MaintenX.Worker.csproj`  
**Entry Point:** `services/worker/Worker.cs` (`BackgroundService`)  
**Dispatcher:** `MaintenX.Api.Application.MaintenanceSchedules.Services.PreventiveMaintenancePollingDispatcher`

---

## 1. Configuration (`PreventiveMaintenancePollingOptions`)

Bound from `PreventiveMaintenance` configuration section:

- `PollIntervalSeconds` (default: `30`): Delay between polling cycles.
- `BatchSize` (default: `50`): Maximum number of candidate `(TenantId, ScheduleId)` pairs dispatched per cycle.
- `MaxFailureBackoffMinutes` (default: `60`): Cap for exponential failure backoff (`min(MaxFailureBackoffMinutes, 2^(consecutiveFailures - 1))` minutes).
- `MaxLookaheadLeadTimeDays` (default: `90`): Lookahead window for discovering `Active` `Calendar` schedules whose `NextDueAtUtc <= utcNow + MaxLookaheadLeadTimeDays`.

---

## 2. Execution & Multi-Instance Coordination

1. **Candidate Discovery:** Cross-tenant read-only query (`IgnoreQueryFilters()`) discovers:
   - `Active` `Calendar` schedules where `NextDueAtUtc <= now + MaxLookaheadLeadTimeDays` and failure backoff has elapsed.
   - `Active` `Runtime` schedules with `Pending` occurrences in `MaintenanceScheduleOccurrences` where failure backoff has elapsed.
2. **Per-Schedule Isolation:** For each candidate, the dispatcher creates a fresh `AsyncServiceScope`, sets `ITenantContextAccessor` to the target `TenantId` with `MaintenanceSystemActors.PreventiveMaintenanceWorkerId`, and opens a `ReadCommitted` Npgsql transaction.
3. **Distributed Advisory Lock:** Acquires PostgreSQL transaction-scoped advisory lock `pg_try_advisory_xact_lock(TenantId ^ ScheduleId ^ 0x504D574F524B4552)`.
   - If another worker instance or a manual `POST /api/v1/maintenance-schedules/{id}/generate` request holds the lock, the cycle skips that schedule (`SkippedDueToLock`) without error or duplicate generation.
4. **Restart Recovery & Idempotency:**
   - Occurrences are uniquely indexed on `(TenantId, ScheduleId, OccurrenceKey)`.
   - Work orders are uniquely indexed on `MaintenanceScheduleOccurrenceId` and `(TenantId, IdempotencyKey)`.
   - If a worker crashes mid-cycle, uncommitted transactions roll back automatically, releasing the advisory lock for the next poll cycle.

---

## 3. Failure Handling & Cancellation

- Unhandled exceptions during a schedule batch are caught per schedule, logged, and persisted via `RecordUnhandledFailureAsync` (`ConsecutiveFailureCount++`, `LastFailureAtUtc`, `LastFailureReason`), triggering exponential backoff without halting other schedules or tenants.
- `OperationCanceledException` during host shutdown exits the loop cleanly without recording spurious failure counts.

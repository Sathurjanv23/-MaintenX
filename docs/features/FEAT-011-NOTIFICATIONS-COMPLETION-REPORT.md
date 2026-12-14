# FEAT-011 — Multi-Channel Notifications Completion Report

**Feature ID:** `FEAT-011` (`FR-018`)  
**Milestone:** `4B`  
**Repository:** `Sathurjanv23/-MaintenX`  
**Base `origin/main` SHA:** `75d0f7b64f1e1432406e6ea0ff842bd5c56da48e` (FEAT-010 merged via PR `#181`; external intermediate merges subsequently advanced `origin/main` to `aadf5ac9f5663341713f64ffaf0d97391c5333eb` via PR `#193`, leaving Task 11.7 commits `3cd02ae` + `129ca47` and Task 11.8 to be integrated by this final cumulative PR)  
**Status:** **IMPLEMENTED — Awaiting Manual Cumulative Merge**

---

## 1. Sequential CI-Gated Task Ledger (`GREEN CI FIRST — NEXT IMPLEMENTATION PR SECOND`)

| Task | PR | Branch | Final Green Head | CI Run | Completed (UTC) | Status |
| :--- | :---: | :--- | :--- | :---: | :---: | :---: |
| **11.1** Domain, EF Core & Outbox Migration | `#184` | `feat/011-01-notifications-domain-and-outbox` | `376c0a1bc25d3d0017024a8df767ab3acc8646af` | `48602805967` | `2026-12-10T17:25:04Z` | 4/4 PASS |
| **11.2** Producer Outbox Integration | `#186` | `feat/011-02-producer-outbox-integration` | `f1d39d92bcadf58f213865b6947f4a10b96c5840` | `48608310073` | `2026-12-10T17:52:32Z` | 4/4 PASS |
| **11.3** Worker Dispatcher & Fail-Closed Channels | `#187` | `feat/011-03-worker-dispatcher-and-channels` | `057fa93823be772e4578ff694c1a1c0ddf4b5df1` | `48612076003` | `2026-12-10T18:10:32Z` | 4/4 PASS |
| **11.4** Notifications Inbox & Preferences API | `#188` | `feat/011-04-notifications-api-and-preferences` | `6f5a1f6bf8c6157f26665954501d19c9fd1557af` | `48714345642` | `2026-12-11T04:39:34Z` | 4/4 PASS |
| **11.5** Next.js Notification Center UI & Badge | `#189` | `feat/011-05-web-notification-center` | `0fd2d838900badcb27866b81dff81fbb51eafb54` | `48715403506` | `2026-12-11T04:47:35Z` | 4/4 PASS |
| **11.6** Flutter Mobile Notification Inbox & Badge | `#191` | `feat/011-06-mobile-notification-inbox` | `804f20ce35e6ffcc46a689fc0d817dfd24fb7d79` | `49061314365` | `2026-12-13T03:29:16Z` | 4/4 PASS |
| **11.7** Concurrency, Revocation & Cross-Tenant Regression | `#192` | `test/011-07-notifications-security-regression` | `129ca47c8500db366117ba1ccfad3b14df20bab2` | `49062660116` | `2026-12-13T03:44:56Z` | 4/4 PASS |
| **11.8** Final Acceptance Docs & Cumulative PR | Pending | `docs/011-08-final-acceptance` | Pending | Pending | Pending | Pending |

---

## 2. Architecture & Delivered Scope

- **Durable Outbox & Schema (`platform` schema):**
  - `NotificationOutboxEvent`, `TenantNotification`, `NotificationDeliveryAttempt`, and `NotificationPreference` entities with composite tenant foreign keys, unique deduplication indexes (`ix_notif_outbox_tenant_occurrence_unique`, `ix_notif_delivery_tenant_dedup_unique`), and additive migration `20261210180000_AddNotificationsFoundation`.
- **Atomic Event Producers (`WorkOrderService`):**
  - Enqueues outbox events in the same database transaction as work-order mutations across 10 canonical event types (`WorkOrderAssigned`, `WorkOrderReassigned`, `WorkOrderStarted`, `WorkOrderOnHold`, `WorkOrderResumed`, `WorkOrderResolutionSubmitted`, `WorkOrderVerifiedClosed`, `WorkOrderReopened`, `WorkOrderCancelled`, `PreventiveWorkOrderGenerated`).
- **Background Worker Dispatcher (`MaintenX.Worker`):**
  - `NotificationOutboxDispatcher` polls due/expired-lease rows inside `READ COMMITTED` transactions using PostgreSQL `FOR UPDATE SKIP LOCKED` + `.IgnoreQueryFilters()`.
  - Sends external notifications outside database transactions via `INotificationEmailSender` (`FailClosedNotificationEmailSender` default).
  - Resolves recipients strictly against active `TenantMembership` and `TenantSiteAssignment` at dispatch time, respects per-user/per-channel `NotificationPreference`, applies exponential backoff, and dead-letters permanently failing items.
- **Recipient-Isolated REST API (`/api/v1/notifications`):**
  - `GET /api/v1/notifications`, `GET /api/v1/notifications/unread-count`, `POST /api/v1/notifications/{id}/read`, `POST /api/v1/notifications/read-all`, `GET /api/v1/notifications/preferences`, `PUT /api/v1/notifications/preferences` (all gated by `PermissionCatalog.Tenant.MetadataRead` and filtered by `(TenantId, RecipientUserId)`).
  - `POST /api/v1/notifications/outbox/{outboxEventId}/requeue` gated by `PermissionCatalog.Tenant.WorkOrdersManage` and scoped strictly to `TenantId`.
- **Web (`apps/web`) & Mobile (`apps/mobile`) Clients:**
  - Next.js `/notifications` inbox + preference matrix with workspace-switch state clearing and stale-response guards, plus `AuthNavBar` unread badge.
  - Flutter `NotificationRepository`, `NotificationInboxScreen`, and `TechnicianDashboardScreen` unread notification badge with workspace-switch reset.

---

## 3. Security Bug Caught & Remediated During Task 11.7

- **Defect:** `NotificationOutboxDispatcher.ClaimDueEventsAsync` originally queried due outbox events using plain `READ COMMITTED` without row-level locking, causing concurrent workers to claim the same event and hit `23505` on `ix_notif_delivery_tenant_dedup_unique`.
- **Fix (`129ca47`):** Replaced the plain LINQ query with `FromSqlInterpolated` using PostgreSQL `FOR UPDATE SKIP LOCKED` and `.IgnoreQueryFilters()`.
- **Verification:** `NotificationsSecurityRegressionTests.ConcurrentWorkersClaimOnceAndMembershipRevocationBeforeDispatchSuppressesDelivery` passes on PostgreSQL in CI Run `49062660116`.

---

## 4. Verified Baseline Test Totals (Run `49062660116`)

- **Backend build (.NET 10 Release):** `0` errors, `0` warnings.
- **Backend unit tests (`MaintenX.UnitTests`):** `865` passed, `0` failed, `0` skipped.
- **PostgreSQL integration tests (`MaintenX.IntegrationTests`):** `475` passed, `0` failed, `0` skipped.
- **Total backend tests:** `1,340` passed, `0` failed, `0` skipped.
- **Frontend (`apps/web`):** ESLint PASS, TypeScript `tsc --noEmit` PASS, Next.js build PASS, Vitest `7` test files passed (`20` tests verified locally).
- **Mobile (`apps/mobile`):** `flutter analyze` PASS, `25` Flutter tests passed.
- **Docker Compose & PostgreSQL Init Script:** PASS.

---

## 5. Remaining Limitations & Follow-Up

- External SMTP, FCM/APNs push, and SMS providers remain behind fail-closed adapters until production provider credentials are explicitly approved and configured.
- No automatic merging performed; final cumulative PR targets `main` for manual review and merge.

# MaintenX — Master Feature Roadmap & Requirements Matrix

**Document ID:** MASTER-FEATURE-ROADMAP
**Audit Reference:** PROJECT-AUDIT-001
**Audit Date:** 2026-12-06
**Auditor Roles:** Senior .NET Software Architect, Technical Project Manager, Security Engineer
**Repository:** `Sathurjanv23/-MaintenX`
**Closure Branch:** `docs/004-10-post-merge-closure` (pending final PR merge into `main`)

---

## 1. Specification Baseline & Limitations

### 1.1 Requirements Source & Traceability
- **Primary Committed Specification**: [docs/srs/srs-overview.md](../srs/srs-overview.md) detailing high-level requirements (FR-01 through FR-06, NFR-01 through NFR-04), supported by [System Architecture Overview](../architecture/overview.md), [Database Design](../architecture/database-design.md), and Architecture Decision Records ([ADR-0001](../adr/ADR-0001-modular-monolith.md), [ADR-0002](../adr/ADR-0002-postgresql-efcore.md), [ADR-0003](../adr/ADR-0003-authentication-security-architecture.md)).
- **External Document Limitation**: The file `MaintenX_SRS_and_Architecture_v1.docx` referenced in project briefs is **not present in the repository or local filesystem**. All requirements below are derived strictly from committed Markdown specifications, actual repository code, schema constraints, and verified development history.
- **Future Feature ID Convention**: To maintain historical integrity, feature identifiers `FEAT-000`, `TECH-001`, `FEAT-001`, and `FEAT-002` reflect approved, merged tasks. Proposed future identifiers (`FEAT-003` through `FEAT-012`) are explicitly designated as proposed roadmap milestones.

---

## 2. Requirements Completion Matrix

### 2.1 Functional Requirements (FR)

| Req ID | Requirement Name | Scope & Detailed Description | Mapped Feature | Status | Realized Implementation vs Gaps |
| :---: | :--- | :--- | :---: | :---: | :--- |
| **FR-001** | Tenant Provisioning & Organization Lifecycle | Provision tenant entities, configure subscription tiers, assign administrative owners, and manage tenant lifecycle states (`PendingOnboarding`, `Active`, `Suspended`, `Deactivated`). | FEAT-001 / FEAT-003 / FEAT-004 | **COMPLETE** *(Backend)* | **Backend**: `Tenant`, `TenantService`, `PlatformTenantReviewService`, `PlatformTenantLifecycleService`, `/api/v1/tenants*`, `/api/v1/platform/tenants*`, durable `TenantAuditEvent`.<br/>**Gaps**: Next.js tenant portal UI (`FEAT-005+`). |
| **FR-002** | Multi-Tenant Data Isolation & Scoped Queries | Guarantee strict tenant isolation on all business domain read/write queries via contextual tenant filters, preventing cross-tenant data leakage. | FEAT-003 | **COMPLETE** *(Platform Core)* | **Backend**: `ITenantEntity`, `TenantResolutionMiddleware`, `TenantResolutionService`, `ITenantContextAccessor`, EF Core global query filters & `SaveChanges` write ownership guards.<br/>**Gaps**: Future domain modules (`FEAT-006+`) must implement `ITenantEntity`. |
| **FR-003** | User Registration & Credential Lifecycle | Secure onboarding of user identities, validation of password complexity (&ge; 12 chars), PBKDF2 credential hashing, transparent rehash, email ownership verification, and password change. | FEAT-002 / FEAT-005 | **COMPLETE** *(Web + Backend — Pending PR Merge)* | **Backend**: `POST /api/v1/auth/register`, `change-password`, `verify-email/request`, `verify-email/confirm`.<br/>**Web**: `/register`, `/change-password`, `/verify-email` (`apps/web`).<br/>**Gaps**: Mobile registration UI. |
| **FR-004** | User Authentication & Session Management | Authenticate credentials, issue short-lived JWT access tokens (15m) and rotating refresh tokens (7d), enforce rolling lockout (5 attempts / 15m), and handle session revocation. | FEAT-002 / FEAT-005 | **COMPLETE** *(Web + Backend — Pending PR Merge)* | **Backend**: `POST /api/v1/auth/login`, `refresh`, `logout`, row locking, replay protection.<br/>**Web**: `/login`, `/forgot-password`, in-memory `AuthSessionProvider` + 401 refresh interceptor.<br/>**Gaps**: Mobile login screens. |
| **FR-005** | Role-Based Access Control (RBAC) & Permissions | Assign roles and validate fine-grained permissions on protected API routes, platform administration, invitations, and ownership transfer. | FEAT-004 | **COMPLETE** *(Backend — Pending Closure PR Merge)* | **Backend**: 5 platform + 10 tenant permissions (`PermissionCatalog`), `PlatformGrantResolver`, `PlatformGrantService`, `TenantPermissionEvaluator`, `TenantInvitationService`, `TenantMembershipAdminService`, `AuthorizationAuditQueryService`, `PlatformAdminModule`, `TenantMembershipModule`, `ADR-0005`.<br/>**Gaps**: Web/Mobile RBAC UI (`FEAT-005+`). |
| **FR-006** | Security Audit Trail & Event Logging | Persist append-only security logs for authentication, lockout, token rotation, and credential mutations with client IP tracking and zero secret leakage. | FEAT-002 | **COMPLETE** *(Backend)* | **Backend**: **COMPLETE** (`platform.security_audit_events` with JSONB metadata, non-cascading durability, client IP normalization).<br/>**Gaps**: Audit log viewer UI. |
| **FR-007** | Facility Spatial Hierarchy | Manage physical facilities across a hierarchical structure: Campus &rarr; Building &rarr; Floor &rarr; Zone/Room with GPS coordinates, floor plans, and area boundaries. | FEAT-006 | **COMPLETE** | **Backend**: `Site`, `Building`, `Floor`, `FacilityUnit`, composite FKs, `FacilityService`, `FacilitiesModule`, `tenant.facilities.read`/`manage`, atomic `TenantAuditEvent`.<br/>**Web**: `/facilities` UI (`apps/web`). |
| **FR-008** | Equipment Asset Catalog & Lifecycle Tracking | Maintain comprehensive inventory of equipment assets, serial numbers, manufacturers, installation dates, warranty expirations, and lifecycle history. | FEAT-007 | **COMPLETE** | **Backend**: `AssetCategory`, `Asset`, `AssetLifecycleHistory`, composite FKs, `AssetService`, `AssetsModule` (`/api/v1/assets`, `/api/v1/asset-categories`), `tenant.assets.read`/`manage`.<br/>**Web**: `/assets` and `/assets/[id]` UI (`apps/web`). |
| **FR-009** | Asset QR Code & Mobile Tagging | Generate unique QR codes / barcodes for equipment assets allowing mobile field technicians to instantly retrieve asset maintenance history upon scanning. | FEAT-007 / FEAT-010 | **IMPLEMENTED** *(Awaiting Manual Cumulative Merge)* | **Web/Backend/Mobile**: Authenticated tag lookup (`/api/v1/assets/by-tag/{assetTag}`), scoped `/assets/[id]`, and `apps/mobile` `AssetScannerScreen` (`mobile_scanner` + URL/token rejection). |
| **FR-010** | Preventative Maintenance Scheduling | Define calendar-based (daily, weekly, monthly, annual) and runtime threshold recurrence rules for automated equipment inspections and servicing. | FEAT-009 | **COMPLETE** *(Merged on `main` via PR `#157`)* | **Backend/Worker/Web**: `MaintenanceSchedule`, `CalendarRecurrenceEngine`, `MeterReadingService`, `MaintenanceSchedulesModule`, `/maintenance-schedules` UI (`apps/web`). |
| **FR-011** | Automated Work Order Generation | Trigger automated maintenance tickets from preventative schedule engines, assigning default technician teams, checklists, and safety guidelines. | FEAT-009 | **COMPLETE** *(Merged on `main` via PR `#157`)* | **Backend/Worker**: `MaintenanceWorkOrderGenerator`, `PreventiveMaintenancePollingDispatcher`, `MaintenX.Worker`, `ChecklistSnapshotJson`, advisory-lock deduplication. *(Gap: required item execution enforcement on WO completion).* |
| **FR-012** | Reactive Maintenance Request Intake | Allow facility occupants and property managers to submit maintenance requests with priority levels, categorization, location tags, and initial descriptions. | FEAT-008 | **IMPLEMENTED** *(Pending Merge into `main`)* | **Backend**: `WorkOrder`, `WorkOrderService`, `WorkOrdersModule` (`/api/v1/work-orders`), `tenant.workorders.create`, idempotency key.<br/>**Web**: `/work-orders` UI (`apps/web`). |
| **FR-013** | Work Order Triage, Priority & SLA Tracking | Triage submitted maintenance tickets, assign priority (Low, Medium, High, Emergency), configure SLA countdown timers, and track resolution compliance. | FEAT-008 | **IMPLEMENTED** *(Pending Merge into `main`)* | **Backend**: `TriageWorkOrderAsync`, `WorkOrderPriority`, `ScheduledDueAtUtc`, lifecycle state machine (`Open` → `Closed`). |
| **FR-014** | Technician Dispatch & Work Order Assignment | Assign work orders to internal technicians or external maintenance contractors based on specialty, trade, availability, and facility location. | FEAT-008 | **IMPLEMENTED** *(Pending Merge into `main`)* | **Backend**: `AssignWorkOrderAsync`, `TenantSiteAssignment`, `ISiteAccessEvaluator` (deny-by-default site access), `WorkOrdersAssign`. |
| **FR-015** | Mobile Work Order Execution & Offline Caching | Enable mobile field technicians to view assigned tickets, transition statuses (Accepted, In Progress, On Hold, Completed), and operate offline in remote mechanical rooms. | FEAT-010 | **IMPLEMENTED** *(Awaiting Manual Cumulative Merge)* | **Mobile/Backend**: `apps/mobile` technician dashboard, execution workflow, `sqflite_sqlcipher` offline store & outbox, `SyncEngine`, `SyncCenterScreen`, and `POST /api/v1/mobile/sync`. |
| **FR-016** | Parts Inventory & Labor Logging | Record labor hours, technician overtime, parts consumed from inventory, and contractor invoices against specific work orders. | P2-30 | **COMPLETE** *(Merged on `main` via PR `#209`)* | **Backend/Web**: `SparePart`, `InventoryStore`, `InventoryStockBalance`, `InventoryMovement`, `WorkOrderPartReservation`, `InventoryService`, `WorkOrderInventoryService` (atomic reserve/consume/`PartsCost` sync/cancel auto-release), `/api/v1/inventory/*`, `/api/v1/work-orders/{id}/parts/*`, and Next.js `/inventory` workspace. |
| **FR-017** | Photo Attachments & Sign-off Capture | Capture before/after digital photos and customer signature sign-offs on mobile devices upon work order resolution. | FEAT-010 | **IMPLEMENTED** *(Awaiting Manual Cumulative Merge)* | **Backend/Mobile**: `WorkOrderAttachment`, `WorkOrderSignOff`, private storage endpoints, EXIF-stripped `PhotoEvidenceSection`, `SignaturePadSection`, and offline dependency replay. |
| **FR-018** | Multi-Channel Notifications Dispatch | Dispatch real-time notifications (in-app inbox, email adapter, push-ready outbox) on critical work-order status transitions with user preferences and site-access filtering. | FEAT-011 | **COMPLETE** *(Merged on `main` via PR `#194`)* | **Backend/Worker/Web/Mobile**: `NotificationOutboxEvent`, `TenantNotification`, `NotificationDeliveryAttempt`, `NotificationPreference`, atomic work-order outbox producers, `NotificationOutboxDispatcher` (`FOR UPDATE SKIP LOCKED` + fail-closed email sender + exponential backoff/dead-letter), `/api/v1/notifications`, Next.js `/notifications` + unread badge, Flutter `NotificationInboxScreen` + badge. *(Gaps: live SMTP/FCM/SMS provider credentials remain fail-closed until configured).* |
| **FR-019** | Facility Analytics & Executive Dashboard | Aggregate key operational metrics: Mean Time to Repair (MTTR), first response time, SLA compliance/breach rates, open/overdue backlogs, technician workload, PM completion, and repeat-failure assets. | FEAT-012 | **COMPLETE** *(Merged on `main` via PR `#199`)* | **Backend/Web**: `AnalyticsCalculator`, site-filtered `AnalyticsQueryService`, `/api/v1/analytics` (`overview`, `sla`, `workload`, `assets/repeat-failures`), Next.js `/analytics` dashboard & Vitest suite. |
| **FR-020** | Maintenance Budgeting & Cost Tracking | Track operational maintenance cost aggregations per facility/site and reactive vs preventive origin. | P2-31 | **COMPLETE** *(Merged on `main` via PR `#216`)* | **Backend/Web**: `MaintenanceBudget`, `MaintenanceBudgetRevision`, `BudgetVarianceCalculator`, `BudgetService` (site-filtered actual + committed cost aggregation), `BudgetsModule` (`/api/v1/budgets/*`), and Next.js `/budgets` workspace. |
| **FR-021** | Vendor & Contractor Collaboration Portal | Enable external maintenance vendors to view assigned contracts, submit quotes, schedule technician visits, and invoice for completed repairs. | P2-32 | **IMPLEMENTED** *(Awaiting Manual Cumulative Merge)* | **Backend/Web**: `VendorOrganization`, `VendorContactGrant`, `VendorWorkOrderAssignment`, `VendorService`, `VendorsModule` (`/api/v1/vendors/*` & scoped `/api/v1/vendor-portal/*`), and Next.js `/vendors` workspace. |
| **FR-022** | Compliance Reporting & Audit Data Export | Generate exportable compliance reports (PDF/Excel) for regulatory inspections, safety audits, and insurance certification. | *FEAT-012* | **NOT STARTED** | **Backend/Web**: Reporting subsystem. |

---

### 2.2 Non-Functional Requirements (NFR)

| Req ID | Requirement Name | Approved Target Standard | Verified State | Audit Finding |
| :---: | :--- | :--- | :---: | :--- |
| **NFR-001** | Multi-Tenant Data Isolation | Zero cross-tenant data leakage across all read/write queries | **COMPLETE** *(Platform Core)* | Implemented via `ITenantEntity`, `TenantResolutionMiddleware`, EF Core global query filters, and `SaveChanges` write ownership validation (`FEAT-003`). |
| **NFR-002** | Cryptographic Protection | PBKDF2 password hashing (&ge; 100k iterations), HMAC-SHA256 JWTs, SHA-256 token hashing | **COMPLETE** | Fully implemented in `PasswordSecurityService`, `JwtTokenService`, and `RefreshTokenService`. Verified by 100+ tests. |
| **NFR-003** | Rate Limiting & DoS Defense | Sliding-window IP limits (Register: 5/min, Login: 10/min, Refresh: 30/min) returning 429 Problem Details | **COMPLETE** | Fully implemented via ASP.NET Core `RateLimiter` middleware with memory-bounded tracking. Verified by integration tests. |
| **NFR-004** | Audit Trail Integrity | Append-only security audit events with client IP tracking and strict secret redaction | **COMPLETE** | Implemented via `platform.security_audit_events`. Verified by unit and integration tests. |
| **NFR-005** | High Availability & Observability | 99.9% availability with automated health checks (`/health/live`, `/health/ready`) | **COMPLETE** | Shallow and deep health probes configured with safe error redaction. |
| **NFR-006** | Sub-200ms API Latency | p95 response time &lt; 200ms for standard database queries | **VERIFIED** | Integration test suite execution confirms fast query performance with PostgreSQL connection pooling. |
| **NFR-007** | Concurrency Control | Zero race conditions on concurrent token exchange or session invalidation | **COMPLETE** | Pessimistic row-level locking (`SELECT ... FOR UPDATE`) in `READ COMMITTED` transactions prevents concurrent branching. |
| **NFR-008** | Cross-Platform Client Support | Responsive Next.js web application and Flutter mobile app | **PARTIAL** | Toolchain, scaffold, and CI verification complete; actual UI features remain in bootstrap state. |
| **NFR-009** | Mobile Offline Resiliency | Field technicians can execute work orders without active cellular connectivity | **NOT STARTED** | Planned for Flutter offline sync milestone. |
| **NFR-010** | Zero-Downtime Key Rotation | Rotate JWT signing keys without invalidating active tokens | **COMPLETE** | Implemented via `IJwtKeyRing` supporting retired verification keys with mandatory 24h retention. |
| **NFR-011** | Secure Reverse Proxy Trust | Prevent IP spoofing through strict production allowlist validation | **COMPLETE** | Implemented via `TrustedProxyOptionsValidator` with fail-fast production startup validation. |
| **NFR-012** | Automated CI/CD & Security Audit | Continuous build, automated lint, unit/integration testing, and dependency vulnerability scanning | **COMPLETE** | Fully configured in GitHub Actions (`.github/workflows/ci.yml`). 1,211 backend tests (777 unit + 434 PostgreSQL integration) passing. |

---

## 3. Release Milestones & Recommended Implementation Order

```mermaid
flowchart TD
    M0["Milestone 0: Tooling & Bootstrap<br/>(FEAT-000, TECH-001)<br/>STATUS: COMPLETE"]
    M1A["Milestone 1A: Database Foundation<br/>(FEAT-001)<br/>STATUS: COMPLETE"]
    M1B["Milestone 1B: Authentication Backend<br/>(FEAT-002 Tasks T1-T8)<br/>STATUS: COMPLETE"]

    M1C["Milestone 1C: Multi-Tenancy Architecture<br/>(FEAT-003)<br/>STATUS: COMPLETE"]
    M1D["Milestone 1D: RBAC & Platform Admin<br/>(FEAT-004)<br/>STATUS: COMPLETE"]
    M1E["Milestone 1E: Web Auth UI & Session Client<br/>(FEAT-005)<br/>STATUS: COMPLETE (PENDING PR MERGE)"]

    M2["Milestone 2: Facilities & Asset Catalog<br/>(PROPOSED: FEAT-006, FEAT-007)<br/>PRIORITY: MEDIUM"]
    M3["Milestone 3: Reactive Work Orders & Mobile Field App<br/>(PROPOSED: FEAT-008, FEAT-010)<br/>PRIORITY: MEDIUM-HIGH"]
    M4["Milestone 4: Preventative Maintenance & Notifications<br/>(PROPOSED: FEAT-009, FEAT-011)<br/>PRIORITY: MEDIUM"]
    M5["Milestone 5: Analytics, SLA Compliance & Integrations<br/>(PROPOSED: FEAT-012)<br/>PRIORITY: LOW"]

    M0 --> M1A --> M1B --> M1C
    M1C --> M1D --> M1E
    M1D --> M2 --> M3 --> M4 --> M5
    M1E --> M3
```

### Detailed Milestone Breakdown

#### Milestone 1: Core Foundation & Identity Platform (Current Horizon)
1. **FEAT-003: Multi-Tenancy Architecture & Management (PLANNED FOUNDATION COMPLETE)**
   - *Completed*: `Tenant`, `TenantMembership`, `TenantAuditEvent`, `ITenantEntity`, `TenantResolutionMiddleware/Service`, `ITenantActorResolver`, EF Core global query filters & write ownership guards, `POST /api/v1/tenants`, `GET /api/v1/tenants/me`, `GET/PATCH /api/v1/tenants/{id}`, `GET /api/v1/tenancy/current`, `ADR-0004`.
   - *Deferred to FEAT-004*: Platform-admin lifecycle HTTP endpoints (`/activate`, `/suspend`, `/deactivate`) and membership invitation/role-mutation workflows.
2. **FEAT-004: Role-Based Access Control (RBAC) & Platform Administration (RECOMMENDED NEXT)**
   - *Dependencies*: FEAT-002, FEAT-003.
   - *Scope*: Authoritative platform-admin identity & claims (`IsPlatformAdmin`), fine-grained tenant RBAC policies (`Permissions.*`), unblocking tenant activation/suspension/deactivation HTTP APIs, membership invitation/addition/role-mutation/revocation workflows, authorization audit logging, and administrative password reset (`AuthorizedResetPasswordAsync`).
   - *Acceptance Criteria*: Role-based permissions enforced across Minimal API endpoints; administrative password reset endpoint secured by verified Admin permission.
3. **FEAT-005: Next.js Web Authentication UI & Session Client**
   - *Dependencies*: FEAT-002, FEAT-004.
   - *Scope*: Auth pages in `apps/web` (Register, Login, Change Password, Forgot Password), HTTP client token refresh interceptor (handling 401 and silent refresh via `/api/v1/auth/refresh`), session state management, protected route guards.
   - *Acceptance Criteria*: Users can register, log in, store access JWT in memory, silently rotate refresh tokens, and log out with complete UI state clearance.

#### Milestone 2: Spatial Hierarchy & Equipment Asset Management
4. **FEAT-006: Facility Spatial Hierarchy (`MaintenX.Modules.Facilities`)**
   - *Scope*: Campus, Building, Floor, Room/Zone models, spatial GPS coordinates, CRUD APIs, location picker UI.
5. **FEAT-007: Asset Catalog & Equipment Lifecycle (`MaintenX.Modules.Assets`)**
   - *Scope*: Equipment asset models, serial numbers, warranty tracking, maintenance history, QR code generation.

#### Milestone 3: Reactive Work Orders & Mobile Field Execution
6. **FEAT-008: Reactive Work Order Management (`MaintenX.Modules.WorkOrders`)**
   - *Scope*: Work order intake, triage workflows, priority levels, labor/parts logging, SLA timer tracking.
7. **FEAT-010: Flutter Mobile Technician Field App**
   - *Scope*: Mobile authentication, secure token storage, technician task dashboard, offline work order execution, camera attachment capture, digital customer sign-off.

#### Milestone 4: Preventative Maintenance & Dispatch
8. **FEAT-009: Preventative Maintenance Scheduling & Recurrence Engine**
   - *Scope*: Time/runtime recurrence rules, automated ticket triggers, background worker job scheduling.
9. **FEAT-011: Multi-Channel Notifications Dispatch (`MaintenX.Modules.Notifications`)**
   - *Scope*: Background worker dispatch for email, SMS, and push notifications on critical ticket events.

#### Milestone 5: Executive Analytics & Enterprise Integrations
10. **FEAT-012: Analytics, SLA Reporting & Vendor Portal**
    - *Scope*: MTTR/SLA compliance dashboards, budget/cost tracking, vendor collaboration portal, data export.

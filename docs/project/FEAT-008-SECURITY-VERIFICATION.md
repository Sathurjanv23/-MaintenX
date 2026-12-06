# MaintenX — FEAT-008 Security Verification

**Feature:** FEAT-008 — Reactive Work Order Management  
**Date:** 2026-12-06

---

## 1. Permission Matrix
| Role | `workorders.read` | `workorders.create` | `workorders.complete` | `workorders.assign` | `workorders.manage` | `workorders.verify` | `sites.assignments.manage` |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| `Owner` | Allowed | Allowed | Allowed | Allowed | Allowed | Allowed | Allowed |
| `Administrator` | Allowed | Allowed | Allowed | Allowed | Allowed | Allowed | Allowed |
| `Member` | Allowed | Allowed | Allowed | Denied | Denied | Denied | Denied |
| `PlatformAdministrator` | Denied | Denied | Denied | Denied | Denied | Denied | Denied |

## 2. Per-Site Authorization & Separation of Duties
- **Deny-by-Default Site Access (`ISiteAccessEvaluator`)**: `Owner` and `Administrator` hold tenant-wide site authority; `Member` requires an active `TenantSiteAssignment` (`RevokedAtUtc IS NULL`) for every `ListWorkOrdersAsync`, `GetWorkOrderAsync`, `CreateWorkOrderAsync`, `AssignWorkOrderAsync`, `StartWorkAsync`, `ResumeWorkAsync`, `SubmitResolutionAsync`, and `ListWorkOrderHistoryAsync` call.
- **Technician Eligibility**: `AssignWorkOrderAsync` requires an active `User`, active `TenantMembership`, `WorkOrdersComplete` capability, and active `TenantSiteAssignment` for `workOrder.SiteId`.
- **Separation of Duties**: `WorkOrder.VerifyAndClose` rejects self-verification when `AssignedToUserId == verifierUserId`, and `Member` lacks `tenant.workorders.verify`.
- **Multi-Tenant Isolation & Web BFF**: Composite FKs + `ITenantEntity` query filters + `workorders/page.tsx` workspace-switch cache clearing.

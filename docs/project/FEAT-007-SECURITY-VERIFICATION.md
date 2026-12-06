# MaintenX — FEAT-007 Security Verification

**Feature:** FEAT-007 — Equipment Asset Catalog & Lifecycle Tracking  
**Date:** 2026-12-06

---

## 1. Permission Matrix
| Role | `tenant.assets.read` | `tenant.assets.manage` |
| :--- | :---: | :---: |
| `Owner` | Allowed | Allowed |
| `Administrator` | Allowed | Allowed |
| `Member` | Allowed | Denied |
| `PlatformAdministrator` (without tenant membership) | Denied | Denied |

## 2. Enforced Security Controls
- **Multi-Tenant Isolation:** `AssetCategory`, `Asset`, and `AssetLifecycleHistory` all implement `ITenantEntity` (EF Core global query filters + `SaveChanges` write ownership checks) AND PostgreSQL composite foreign keys referencing `platform.sites`, `platform.buildings`, `platform.floors`, `platform.facility_units`, and `platform.asset_categories`.
- **Authenticated Asset Identification:** `/api/v1/assets/by-tag/{assetTag}` and `/assets/[id]` require valid JWT authentication, active tenant membership, and `tenant.assets.read`; QR/tag targets contain only opaque route identifiers (`/assets/<id>`), never access tokens or credentials.
- **Web BFF & Workspace Isolation:** `apps/web/src/app/assets/page.tsx` and `[id]/page.tsx` preserve HttpOnly refresh cookies and clear all cached asset/category/facility state immediately upon workspace switch with sequence-guarded async requests.
- **Known Scope Limitation:** Per-site resource-level ACLs are not yet modeled on `TenantMembership` (tenant-level RBAC + site existence/ownership are enforced; per-site membership scoping will be added when site-assigned technician scopes are introduced).

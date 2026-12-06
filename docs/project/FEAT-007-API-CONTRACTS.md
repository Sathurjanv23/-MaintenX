# MaintenX — FEAT-007 Asset API Contracts

**Base Routes:** `/api/v1/asset-categories`, `/api/v1/assets`  
**Authentication:** Bearer JWT + `X-Tenant-Id` (or resolved tenant context)  
**Rate Limiting:** `TenancyRateLimitPolicies.Standard`

---

## 1. Asset Categories (`/api/v1/asset-categories`)
| Method | Route | Permission | Description |
| :--- | :--- | :--- | :--- |
| `GET` | `/api/v1/asset-categories` | `tenant.assets.read` | Paginated, searchable, sortable category list |
| `GET` | `/api/v1/asset-categories/{categoryId}` | `tenant.assets.read` | Get category by ID |
| `POST` | `/api/v1/asset-categories` | `tenant.assets.manage` | Create category (`201 Created`) |
| `PATCH` | `/api/v1/asset-categories/{categoryId}` | `tenant.assets.manage` | Update metadata (`expectedVersion` required) |
| `POST` | `/api/v1/asset-categories/{categoryId}/archive` | `tenant.assets.manage` | Archive category (`409 ACTIVE_ASSETS_EXIST` if active assets exist) |
| `POST` | `/api/v1/asset-categories/{categoryId}/restore` | `tenant.assets.manage` | Restore archived category |

---

## 2. Equipment Assets (`/api/v1/assets`)
| Method | Route | Permission | Description |
| :--- | :--- | :--- | :--- |
| `GET` | `/api/v1/assets` | `tenant.assets.read` | Paginated catalog with search, category, site/building/floor/unit, status, and warrantyStatus filters |
| `GET` | `/api/v1/assets/by-tag/{assetTag}` | `tenant.assets.read` | Authenticated lookup by normalized asset tag |
| `GET` | `/api/v1/assets/{assetId}` | `tenant.assets.read` | Get asset details + deterministic `warrantyStatus` |
| `GET` | `/api/v1/assets/{assetId}/history` | `tenant.assets.read` | Paginated durable lifecycle history |
| `POST` | `/api/v1/assets` | `tenant.assets.manage` | Register asset (`201 Created`) |
| `PATCH` | `/api/v1/assets/{assetId}` | `tenant.assets.manage` | Update metadata (`expectedVersion` required) |
| `POST` | `/api/v1/assets/{assetId}/status` | `tenant.assets.manage` | Transition lifecycle status (`expectedVersion` required) |
| `POST` | `/api/v1/assets/{assetId}/move` | `tenant.assets.manage` | Move asset to another active facility location |
| `POST` | `/api/v1/assets/{assetId}/archive` | `tenant.assets.manage` | Soft-archive asset |
| `POST` | `/api/v1/assets/{assetId}/restore` | `tenant.assets.manage` | Restore archived asset to `OutOfService` |

# MaintenX — FEAT-006 REST API Contracts

**Base Prefix:** `/api/v1`  
**Authentication:** JWT Bearer + `X-Tenant-Id` active tenant context  
**Rate Limiting:** `TenancyRateLimitPolicies.Standard`  
**Error Format:** RFC 7807 `ProblemDetails` (`400`, `401`, `403`, `404`, `409`)

---

## 1. Permissions (`PermissionCatalog.Tenant`)

- `tenant.facilities.read` — `Owner`, `Administrator`, `Member`
- `tenant.facilities.manage` — `Owner`, `Administrator`

---

## 2. Endpoints (`FacilitiesModule`)

### Sites (`/api/v1/sites`)
- `GET /api/v1/sites?page=&pageSize=&search=&status=&sortBy=&sortDescending=` (`tenant.facilities.read`)
- `GET /api/v1/sites/{siteId}` (`tenant.facilities.read`)
- `GET /api/v1/sites/{siteId}/hierarchy?includeArchived=` (`tenant.facilities.read`)
- `POST /api/v1/sites` (`tenant.facilities.manage`) → `201 Created`
- `PATCH /api/v1/sites/{siteId}` (`tenant.facilities.manage`, requires `expectedVersion`)
- `POST /api/v1/sites/{siteId}/archive` (`tenant.facilities.manage`, requires `expectedVersion`)
- `POST /api/v1/sites/{siteId}/restore` (`tenant.facilities.manage`, requires `expectedVersion`)

### Buildings (`/api/v1/buildings`)
- `GET /api/v1/buildings?page=&pageSize=&search=&status=&siteId=&sortDescending=` (`tenant.facilities.read`)
- `GET /api/v1/buildings/{buildingId}` (`tenant.facilities.read`)
- `POST /api/v1/buildings` (`tenant.facilities.manage`) → `201 Created`
- `PATCH /api/v1/buildings/{buildingId}` (`tenant.facilities.manage`, requires `expectedVersion`)
- `POST /api/v1/buildings/{buildingId}/archive` (`tenant.facilities.manage`, requires `expectedVersion`)
- `POST /api/v1/buildings/{buildingId}/restore` (`tenant.facilities.manage`, requires `expectedVersion`)

### Floors (`/api/v1/floors`)
- `GET /api/v1/floors?page=&pageSize=&search=&status=&buildingId=&sortDescending=` (`tenant.facilities.read`)
- `GET /api/v1/floors/{floorId}` (`tenant.facilities.read`)
- `POST /api/v1/floors` (`tenant.facilities.manage`) → `201 Created`
- `PATCH /api/v1/floors/{floorId}` (`tenant.facilities.manage`, requires `expectedVersion`)
- `POST /api/v1/floors/{floorId}/archive` (`tenant.facilities.manage`, requires `expectedVersion`)
- `POST /api/v1/floors/{floorId}/restore` (`tenant.facilities.manage`, requires `expectedVersion`)

### Units (`/api/v1/units`)
- `GET /api/v1/units?page=&pageSize=&search=&status=&floorId=&sortDescending=` (`tenant.facilities.read`)
- `GET /api/v1/units/{unitId}` (`tenant.facilities.read`)
- `POST /api/v1/units` (`tenant.facilities.manage`) → `201 Created`
- `PATCH /api/v1/units/{unitId}` (`tenant.facilities.manage`, requires `expectedVersion`)
- `POST /api/v1/units/{unitId}/archive` (`tenant.facilities.manage`, requires `expectedVersion`)
- `POST /api/v1/units/{unitId}/restore` (`tenant.facilities.manage`, requires `expectedVersion`)

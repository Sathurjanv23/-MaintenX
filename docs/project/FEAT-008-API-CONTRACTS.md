# MaintenX — FEAT-008 Work Order & Site Assignment API Contracts

**Base Routes:** `/api/v1/work-orders`, `/api/v1/site-assignments`  
**Authentication:** Bearer JWT + `X-Tenant-Id`  
**Rate Limiting:** `TenancyRateLimitPolicies.Standard`

---

## 1. Site Access Assignments (`/api/v1/site-assignments`)
| Method | Route | Permission | Description |
| :--- | :--- | :--- | :--- |
| `GET` | `/api/v1/site-assignments` | `tenant.sites.assignments.manage` | List active per-site membership assignments |
| `POST` | `/api/v1/site-assignments` | `tenant.sites.assignments.manage` | Grant per-site access to an active membership (`201 Created`) |
| `POST` | `/api/v1/site-assignments/{assignmentId}/revoke` | `tenant.sites.assignments.manage` | Revoke per-site access |

---

## 2. Work Orders (`/api/v1/work-orders`)
| Method | Route | Permission | Description |
| :--- | :--- | :--- | :--- |
| `GET` | `/api/v1/work-orders` | `tenant.workorders.read` | Paginated, site-filtered catalog with search/status/priority/category/site filters |
| `GET` | `/api/v1/work-orders/{workOrderId}` | `tenant.workorders.read` | Get work order details (site access enforced) |
| `GET` | `/api/v1/work-orders/{workOrderId}/history` | `tenant.workorders.read` | Paginated lifecycle & assignment history |
| `POST` | `/api/v1/work-orders` | `tenant.workorders.create` | Submit work order with optional `idempotencyKey` (`201 Created`) |
| `PATCH` | `/api/v1/work-orders/{workOrderId}` | `tenant.workorders.manage` | Update metadata (`expectedVersion` required) |
| `POST` | `/api/v1/work-orders/{workOrderId}/triage` | `tenant.workorders.manage` | Set priority and due date (`Triaged`) |
| `POST` | `/api/v1/work-orders/{workOrderId}/assign` | `tenant.workorders.assign` | Assign/reassign eligible technician with active site access |
| `POST` | `/api/v1/work-orders/{workOrderId}/start` | `tenant.workorders.complete` | Start assigned work (`InProgress`) |
| `POST` | `/api/v1/work-orders/{workOrderId}/hold` | `tenant.workorders.manage` | Put on hold with reason (`OnHold`) |
| `POST` | `/api/v1/work-orders/{workOrderId}/resume` | `tenant.workorders.complete` | Resume work (`InProgress`) |
| `POST` | `/api/v1/work-orders/{workOrderId}/complete` | `tenant.workorders.complete` | Submit resolution, labor minutes, labor cost, and parts cost (`PendingVerification`) |
| `POST` | `/api/v1/work-orders/{workOrderId}/verify` | `tenant.workorders.verify` | Verify and close (separation of duties enforced) |
| `POST` | `/api/v1/work-orders/{workOrderId}/reopen` | `tenant.workorders.manage` | Reopen work order with reason (`Reopened`) |
| `POST` | `/api/v1/work-orders/{workOrderId}/cancel` | `tenant.workorders.manage` | Cancel work order with reason (`Cancelled`) |

import type {
  AnalyticsQueryParams,
  AssetRepeatFailuresResponse,
  CostAnalyticsResponse,
  ExecutiveOverviewResponse,
  SlaAnalyticsResponse,
  WorkloadAnalyticsResponse,
} from "./analytics-types";
import type {
  CreateVendorRequest,
  PagedVendorResponse,
  VendorAssignmentDto,
  VendorDto,
} from "./vendors-types";
import type {
  BudgetLifecycleActionRequest,
  BudgetSummaryDto,
  CreateBudgetRequest,
  PagedBudgetResponse,
} from "./budgets-types";
import type {
  AdjustStockRequest,
  CreateInventoryStoreRequest,
  CreateSparePartRequest,
  InventoryBalanceDto,
  InventoryMovementDto,
  InventoryStoreDto,
  PagedInventoryResponse,
  ReceiveStockRequest,
  SparePartDto,
  TransferStockRequest,
  TransferStockResponse,
} from "./inventory-types";
import type {
  MarkAllNotificationsReadResponse,
  NotificationDto,
  NotificationPreferenceDto,
  NotificationPreferencesResponse,
  PagedNotificationResponse,
  UnreadNotificationCountResponse,
  UpdateNotificationPreferenceRequest,
} from "./notifications-types";
import type {
  ChangePasswordRequest,
  ConfirmEmailVerificationRequest,
  EffectiveTenantPermissionsResponse,
  EmailVerificationConfirmResponse,
  EmailVerificationRequestResponse,
  LoginRequest,
  LoginResponse,
  PasswordMutationResponse,
  RefreshTokenResponse,
  RegisterRequest,
  RegisterResponse,
  UserTenantMembership,
} from "./auth-types";
import type {
  AssetCategoryResponse,
  AssetLifecycleHistoryResponse,
  AssetResponse,
  AssetStatus,
  ChangeAssetStatusRequest,
  CreateAssetCategoryRequest,
  CreateAssetRequest,
  MoveAssetLocationRequest,
  UpdateAssetRequest,
  WarrantyStatus,
} from "./assets-types";
import type {
  AcknowledgeWorkOrderSafetyRequest,
  AssignWorkOrderRequest,
  CreateWorkOrderRequest,
  SubmitWorkOrderResolutionRequest,
  TriageWorkOrderRequest,
  UpdateWorkOrderChecklistItemRequest,
  VerifyWorkOrderRequest,
  WorkOrderCategory,
  WorkOrderChecklistItemStateResponse,
  WorkOrderChecklistResponse,
  WorkOrderHistoryResponse,
  WorkOrderPriority,
  WorkOrderResponse,
  WorkOrderSafetyAcknowledgementResponse,
  WorkOrderSafetyStatusResponse,
  WorkOrderStatus,
} from "./workorders-types";
import type {
  CreateMaintenanceChecklistRequest,
  CreateMaintenanceScheduleRequest,
  EquipmentMeterReadingResponse,
  GenerateMaintenanceScheduleResponse,
  MaintenanceChecklistResponse,
  MaintenanceScheduleOccurrenceResponse,
  MaintenanceScheduleResponse,
  RecordMeterReadingRequest,
  RecordMeterReadingResponse,
  TechnicianTeamResponse,
} from "./maintenance-schedules-types";
import type {
  BuildingResponse,
  CreateBuildingRequest,
  CreateFacilityUnitRequest,
  CreateFloorRequest,
  CreateSiteRequest,
  FacilityUnitResponse,
  FloorResponse,
  PagedResult,
  SiteHierarchyResponse,
  SiteResponse,
} from "./facilities-types";

export interface HealthCheckResponse {
  status: "Healthy" | "Unhealthy" | "Degraded";
  timestamp: string;
  totalDurationMs: number;
  checks?: Array<{
    component: string;
    status: string;
    description: string | null;
    durationMs: number;
    error: string | null;
  }>;
}

export interface ApiInfoResponse {
  application: string;
  version: string;
  environment: string;
  timestampUtc: string;
  status: string;
  apiVersioningConvention: string;
  plannedModules: string[];
}

export interface ProblemDetailsError {
  title?: string;
  status?: number;
  detail?: string;
}

export class ApiClientError extends Error {
  constructor(
    message: string,
    public readonly statusCode?: number,
    public readonly rawResponse?: unknown
  ) {
    super(message);
    this.name = "ApiClientError";
  }
}

export interface AuthInterceptorHooks {
  getAccessToken: () => string | null;
  refreshSession: () => Promise<string | null>;
  onUnauthorized: () => void;
}

export class ApiClient {
  private readonly baseUrl: string;
  private authHooks: AuthInterceptorHooks | null = null;
  private inFlightRefresh: Promise<string | null> | null = null;

  constructor(baseUrl?: string) {
    this.baseUrl = baseUrl || process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";
  }

  configureAuthHooks(hooks: AuthInterceptorHooks | null): void {
    this.authHooks = hooks;
  }

  private async request<T>(
    endpoint: string,
    options?: RequestInit,
    config?: { authenticated?: boolean; skipRefreshRetry?: boolean; sameOriginBff?: boolean }
  ): Promise<T> {
    const url = config?.sameOriginBff ? endpoint : `${this.baseUrl}${endpoint}`;
    const authenticated = config?.authenticated ?? false;

    const executeFetch = async (overrideToken?: string | null): Promise<Response> => {
      const headers = new Headers(options?.headers);
      headers.set("Accept", "application/json");
      if (options?.body && !headers.has("Content-Type")) {
        headers.set("Content-Type", "application/json");
      }

      if (authenticated) {
        const token = overrideToken ?? this.authHooks?.getAccessToken() ?? null;
        if (token) {
          headers.set("Authorization", `Bearer ${token}`);
        }
      }

      return fetch(url, {
        ...options,
        headers,
        credentials: config?.sameOriginBff ? "same-origin" : options?.credentials,
        cache: "no-store",
      });
    };

    try {
      let response = await executeFetch();

      if (
        response.status === 401 &&
        authenticated &&
        !config?.skipRefreshRetry &&
        this.authHooks
      ) {
        const newAccessToken = await this.runSingleFlightRefresh();
        if (newAccessToken) {
          response = await executeFetch(newAccessToken);
        } else {
          this.authHooks.onUnauthorized();
        }
      }

      if (response.status === 204) {
        return undefined as T;
      }

      const data = await response.json().catch(() => null);

      if (!response.ok) {
        const problem = data as ProblemDetailsError | null;
        const detail = problem?.detail || problem?.title;
        throw new ApiClientError(
          detail || `Request to ${endpoint} failed with HTTP ${response.status}`,
          response.status,
          data
        );
      }

      return data as T;
    } catch (err: unknown) {
      if (err instanceof ApiClientError) {
        throw err;
      }
      const message = err instanceof Error ? err.message : "Unknown network error";
      throw new ApiClientError(`Cannot connect to backend API at ${this.baseUrl}: ${message}`);
    }
  }

  private async runSingleFlightRefresh(): Promise<string | null> {
    if (!this.authHooks) {
      return null;
    }

    if (!this.inFlightRefresh) {
      this.inFlightRefresh = this.authHooks
        .refreshSession()
        .finally(() => {
          this.inFlightRefresh = null;
        });
    }

    return this.inFlightRefresh;
  }

  async checkLiveHealth(): Promise<HealthCheckResponse> {
    return this.request<HealthCheckResponse>("/health/live");
  }

  async checkReadyHealth(): Promise<HealthCheckResponse> {
    return this.request<HealthCheckResponse>("/health/ready");
  }

  async getApiInfo(): Promise<ApiInfoResponse> {
    return this.request<ApiInfoResponse>("/api/v1/info");
  }

  async register(payload: RegisterRequest): Promise<RegisterResponse> {
    return this.request<RegisterResponse>("/api/v1/auth/register", {
      method: "POST",
      body: JSON.stringify(payload),
    });
  }

  async login(payload: LoginRequest): Promise<LoginResponse> {
    return this.request<LoginResponse>(
      "/api/auth/login",
      {
        method: "POST",
        body: JSON.stringify(payload),
      },
      { sameOriginBff: true, skipRefreshRetry: true }
    );
  }

  async refresh(): Promise<RefreshTokenResponse> {
    return this.request<RefreshTokenResponse>(
      "/api/auth/refresh",
      {
        method: "POST",
      },
      { sameOriginBff: true, skipRefreshRetry: true }
    );
  }

  async logout(): Promise<void> {
    await this.request<void>(
      "/api/auth/logout",
      { method: "POST" },
      { authenticated: true, skipRefreshRetry: true, sameOriginBff: true }
    );
  }

  async changePassword(payload: ChangePasswordRequest): Promise<PasswordMutationResponse> {
    return this.request<PasswordMutationResponse>(
      "/api/auth/change-password",
      {
        method: "POST",
        body: JSON.stringify(payload),
      },
      { authenticated: true, sameOriginBff: true }
    );
  }

  async requestEmailVerification(): Promise<EmailVerificationRequestResponse> {
    return this.request<EmailVerificationRequestResponse>(
      "/api/v1/auth/verify-email/request",
      { method: "POST" },
      { authenticated: true }
    );
  }

  async confirmEmailVerification(
    payload: ConfirmEmailVerificationRequest
  ): Promise<EmailVerificationConfirmResponse> {
    return this.request<EmailVerificationConfirmResponse>("/api/v1/auth/verify-email/confirm", {
      method: "POST",
      body: JSON.stringify(payload),
    });
  }

  async getMyMemberships(): Promise<UserTenantMembership[]> {
    return this.request<UserTenantMembership[]>(
      "/api/v1/tenants/me",
      { method: "GET" },
      { authenticated: true }
    );
  }

  async getEffectivePermissions(tenantId: string): Promise<EffectiveTenantPermissionsResponse> {
    return this.request<EffectiveTenantPermissionsResponse>(
      "/api/v1/tenants/permissions/me",
      {
        method: "GET",
        headers: { "X-Tenant-Id": tenantId },
      },
      { authenticated: true }
    );
  }

  async listSites(
    tenantId: string,
    params?: { page?: number; pageSize?: number; search?: string; status?: string }
  ): Promise<PagedResult<SiteResponse>> {
    const qs = new URLSearchParams();
    if (params?.page) qs.set("page", String(params.page));
    if (params?.pageSize) qs.set("pageSize", String(params.pageSize));
    if (params?.search) qs.set("search", params.search);
    if (params?.status) qs.set("status", params.status);
    const suffix = qs.toString() ? `?${qs.toString()}` : "";

    return this.request<PagedResult<SiteResponse>>(
      `/api/v1/sites${suffix}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getSiteHierarchy(
    tenantId: string,
    siteId: string,
    includeArchived = false
  ): Promise<SiteHierarchyResponse> {
    return this.request<SiteHierarchyResponse>(
      `/api/v1/sites/${siteId}/hierarchy?includeArchived=${includeArchived}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async createSite(tenantId: string, payload: CreateSiteRequest): Promise<SiteResponse> {
    return this.request<SiteResponse>(
      "/api/v1/sites",
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async archiveSite(tenantId: string, siteId: string, expectedVersion: number): Promise<SiteResponse> {
    return this.request<SiteResponse>(
      `/api/v1/sites/${siteId}/archive`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion }) },
      { authenticated: true }
    );
  }

  async restoreSite(tenantId: string, siteId: string, expectedVersion: number): Promise<SiteResponse> {
    return this.request<SiteResponse>(
      `/api/v1/sites/${siteId}/restore`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion }) },
      { authenticated: true }
    );
  }

  async createBuilding(tenantId: string, payload: CreateBuildingRequest): Promise<BuildingResponse> {
    return this.request<BuildingResponse>(
      "/api/v1/buildings",
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async archiveBuilding(tenantId: string, buildingId: string, expectedVersion: number): Promise<BuildingResponse> {
    return this.request<BuildingResponse>(
      `/api/v1/buildings/${buildingId}/archive`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion }) },
      { authenticated: true }
    );
  }

  async createFloor(tenantId: string, payload: CreateFloorRequest): Promise<FloorResponse> {
    return this.request<FloorResponse>(
      "/api/v1/floors",
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async archiveFloor(tenantId: string, floorId: string, expectedVersion: number): Promise<FloorResponse> {
    return this.request<FloorResponse>(
      `/api/v1/floors/${floorId}/archive`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion }) },
      { authenticated: true }
    );
  }

  async createUnit(tenantId: string, payload: CreateFacilityUnitRequest): Promise<FacilityUnitResponse> {
    return this.request<FacilityUnitResponse>(
      "/api/v1/units",
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async archiveUnit(tenantId: string, unitId: string, expectedVersion: number): Promise<FacilityUnitResponse> {
    return this.request<FacilityUnitResponse>(
      `/api/v1/units/${unitId}/archive`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion }) },
      { authenticated: true }
    );
  }

  async listAssetCategories(
    tenantId: string,
    params?: { page?: number; pageSize?: number; search?: string; status?: string }
  ): Promise<PagedResult<AssetCategoryResponse>> {
    const sp = new URLSearchParams();
    if (params?.page) sp.set("page", String(params.page));
    if (params?.pageSize) sp.set("pageSize", String(params.pageSize));
    if (params?.search) sp.set("search", params.search);
    if (params?.status) sp.set("status", params.status);
    const qs = sp.toString();
    return this.request<PagedResult<AssetCategoryResponse>>(
      `/api/v1/asset-categories${qs ? `?${qs}` : ""}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async createAssetCategory(tenantId: string, payload: CreateAssetCategoryRequest): Promise<AssetCategoryResponse> {
    return this.request<AssetCategoryResponse>(
      "/api/v1/asset-categories",
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async archiveAssetCategory(tenantId: string, categoryId: string, expectedVersion: number): Promise<AssetCategoryResponse> {
    return this.request<AssetCategoryResponse>(
      `/api/v1/asset-categories/${categoryId}/archive`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion }) },
      { authenticated: true }
    );
  }

  async listAssets(
    tenantId: string,
    params?: {
      page?: number;
      pageSize?: number;
      search?: string;
      categoryId?: string;
      siteId?: string;
      status?: AssetStatus;
      warrantyStatus?: WarrantyStatus;
    }
  ): Promise<PagedResult<AssetResponse>> {
    const sp = new URLSearchParams();
    if (params?.page) sp.set("page", String(params.page));
    if (params?.pageSize) sp.set("pageSize", String(params.pageSize));
    if (params?.search) sp.set("search", params.search);
    if (params?.categoryId) sp.set("categoryId", params.categoryId);
    if (params?.siteId) sp.set("siteId", params.siteId);
    if (params?.status) sp.set("status", params.status);
    if (params?.warrantyStatus) sp.set("warrantyStatus", params.warrantyStatus);
    const qs = sp.toString();
    return this.request<PagedResult<AssetResponse>>(
      `/api/v1/assets${qs ? `?${qs}` : ""}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getAsset(tenantId: string, assetId: string): Promise<AssetResponse> {
    return this.request<AssetResponse>(
      `/api/v1/assets/${assetId}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getAssetByTag(tenantId: string, assetTag: string): Promise<AssetResponse> {
    return this.request<AssetResponse>(
      `/api/v1/assets/by-tag/${encodeURIComponent(assetTag)}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async createAsset(tenantId: string, payload: CreateAssetRequest): Promise<AssetResponse> {
    return this.request<AssetResponse>(
      "/api/v1/assets",
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async updateAsset(tenantId: string, assetId: string, payload: UpdateAssetRequest): Promise<AssetResponse> {
    return this.request<AssetResponse>(
      `/api/v1/assets/${assetId}`,
      { method: "PATCH", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async changeAssetStatus(tenantId: string, assetId: string, payload: ChangeAssetStatusRequest): Promise<AssetResponse> {
    return this.request<AssetResponse>(
      `/api/v1/assets/${assetId}/status`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async moveAssetLocation(tenantId: string, assetId: string, payload: MoveAssetLocationRequest): Promise<AssetResponse> {
    return this.request<AssetResponse>(
      `/api/v1/assets/${assetId}/move`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async archiveAsset(tenantId: string, assetId: string, expectedVersion: number, reason?: string): Promise<AssetResponse> {
    return this.request<AssetResponse>(
      `/api/v1/assets/${assetId}/archive`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion, reason }) },
      { authenticated: true }
    );
  }

  async restoreAsset(tenantId: string, assetId: string, expectedVersion: number, reason?: string): Promise<AssetResponse> {
    return this.request<AssetResponse>(
      `/api/v1/assets/${assetId}/restore`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion, reason }) },
      { authenticated: true }
    );
  }

  async listAssetHistory(tenantId: string, assetId: string, page = 1, pageSize = 25): Promise<PagedResult<AssetLifecycleHistoryResponse>> {
    return this.request<PagedResult<AssetLifecycleHistoryResponse>>(
      `/api/v1/assets/${assetId}/history?page=${page}&pageSize=${pageSize}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async listWorkOrders(
    tenantId: string,
    params?: {
      page?: number;
      pageSize?: number;
      search?: string;
      status?: WorkOrderStatus;
      priority?: WorkOrderPriority;
      category?: WorkOrderCategory;
      siteId?: string;
    }
  ): Promise<PagedResult<WorkOrderResponse>> {
    const sp = new URLSearchParams();
    if (params?.page) sp.set("page", String(params.page));
    if (params?.pageSize) sp.set("pageSize", String(params.pageSize));
    if (params?.search) sp.set("search", params.search);
    if (params?.status) sp.set("status", params.status);
    if (params?.priority) sp.set("priority", params.priority);
    if (params?.category) sp.set("category", params.category);
    if (params?.siteId) sp.set("siteId", params.siteId);
    const qs = sp.toString();
    return this.request<PagedResult<WorkOrderResponse>>(
      `/api/v1/work-orders${qs ? `?${qs}` : ""}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getWorkOrder(tenantId: string, workOrderId: string): Promise<WorkOrderResponse> {
    return this.request<WorkOrderResponse>(
      `/api/v1/work-orders/${workOrderId}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getWorkOrderHistory(tenantId: string, workOrderId: string, page = 1, pageSize = 50): Promise<PagedResult<WorkOrderHistoryResponse>> {
    return this.request<PagedResult<WorkOrderHistoryResponse>>(
      `/api/v1/work-orders/${workOrderId}/history?page=${page}&pageSize=${pageSize}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getWorkOrderChecklist(tenantId: string, workOrderId: string): Promise<WorkOrderChecklistResponse> {
    return this.request<WorkOrderChecklistResponse>(
      `/api/v1/work-orders/${workOrderId}/checklist`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async upsertWorkOrderChecklistItem(
    tenantId: string,
    workOrderId: string,
    payload: UpdateWorkOrderChecklistItemRequest
  ): Promise<WorkOrderChecklistItemStateResponse> {
    return this.request<WorkOrderChecklistItemStateResponse>(
      `/api/v1/work-orders/${workOrderId}/checklist/items`,
      { method: "PUT", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async getWorkOrderSafetyStatus(tenantId: string, workOrderId: string): Promise<WorkOrderSafetyStatusResponse> {
    return this.request<WorkOrderSafetyStatusResponse>(
      `/api/v1/work-orders/${workOrderId}/safety-acknowledgements`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async acknowledgeWorkOrderSafety(
    tenantId: string,
    workOrderId: string,
    payload: AcknowledgeWorkOrderSafetyRequest
  ): Promise<WorkOrderSafetyAcknowledgementResponse> {
    return this.request<WorkOrderSafetyAcknowledgementResponse>(
      `/api/v1/work-orders/${workOrderId}/safety-acknowledgements`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async createWorkOrder(tenantId: string, payload: CreateWorkOrderRequest): Promise<WorkOrderResponse> {
    return this.request<WorkOrderResponse>(
      "/api/v1/work-orders",
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async triageWorkOrder(tenantId: string, workOrderId: string, payload: TriageWorkOrderRequest): Promise<WorkOrderResponse> {
    return this.request<WorkOrderResponse>(
      `/api/v1/work-orders/${workOrderId}/triage`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async assignWorkOrder(tenantId: string, workOrderId: string, payload: AssignWorkOrderRequest): Promise<WorkOrderResponse> {
    return this.request<WorkOrderResponse>(
      `/api/v1/work-orders/${workOrderId}/assign`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async startWorkOrder(tenantId: string, workOrderId: string, expectedVersion: number): Promise<WorkOrderResponse> {
    return this.request<WorkOrderResponse>(
      `/api/v1/work-orders/${workOrderId}/start`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion }) },
      { authenticated: true }
    );
  }

  async holdWorkOrder(tenantId: string, workOrderId: string, expectedVersion: number, reason: string): Promise<WorkOrderResponse> {
    return this.request<WorkOrderResponse>(
      `/api/v1/work-orders/${workOrderId}/hold`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion, reason }) },
      { authenticated: true }
    );
  }

  async resumeWorkOrder(tenantId: string, workOrderId: string, expectedVersion: number): Promise<WorkOrderResponse> {
    return this.request<WorkOrderResponse>(
      `/api/v1/work-orders/${workOrderId}/resume`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion }) },
      { authenticated: true }
    );
  }

  async completeWorkOrder(tenantId: string, workOrderId: string, payload: SubmitWorkOrderResolutionRequest): Promise<WorkOrderResponse> {
    return this.request<WorkOrderResponse>(
      `/api/v1/work-orders/${workOrderId}/complete`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async verifyWorkOrder(tenantId: string, workOrderId: string, payload: VerifyWorkOrderRequest): Promise<WorkOrderResponse> {
    return this.request<WorkOrderResponse>(
      `/api/v1/work-orders/${workOrderId}/verify`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async reopenWorkOrder(tenantId: string, workOrderId: string, expectedVersion: number, reason: string): Promise<WorkOrderResponse> {
    return this.request<WorkOrderResponse>(
      `/api/v1/work-orders/${workOrderId}/reopen`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion, reason }) },
      { authenticated: true }
    );
  }

  async cancelWorkOrder(tenantId: string, workOrderId: string, expectedVersion: number, reason: string): Promise<WorkOrderResponse> {
    return this.request<WorkOrderResponse>(
      `/api/v1/work-orders/${workOrderId}/cancel`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion, reason }) },
      { authenticated: true }
    );
  }

  async getMaintenanceSchedules(
    tenantId: string,
    params?: {
      siteId?: string;
      assetId?: string;
      status?: string;
      recurrenceType?: string;
      search?: string;
      page?: number;
      pageSize?: number;
    }
  ): Promise<PagedResult<MaintenanceScheduleResponse>> {
    const searchParams = new URLSearchParams();
    if (params?.siteId) searchParams.set("siteId", params.siteId);
    if (params?.assetId) searchParams.set("assetId", params.assetId);
    if (params?.status) searchParams.set("status", params.status);
    if (params?.recurrenceType) searchParams.set("recurrenceType", params.recurrenceType);
    if (params?.search) searchParams.set("search", params.search);
    if (params?.page) searchParams.set("page", String(params.page));
    if (params?.pageSize) searchParams.set("pageSize", String(params.pageSize));
    const query = searchParams.toString();
    return this.request<PagedResult<MaintenanceScheduleResponse>>(
      `/api/v1/maintenance-schedules${query ? `?${query}` : ""}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getMaintenanceScheduleById(tenantId: string, scheduleId: string): Promise<MaintenanceScheduleResponse> {
    return this.request<MaintenanceScheduleResponse>(
      `/api/v1/maintenance-schedules/${scheduleId}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async createMaintenanceSchedule(
    tenantId: string,
    payload: CreateMaintenanceScheduleRequest
  ): Promise<MaintenanceScheduleResponse> {
    return this.request<MaintenanceScheduleResponse>(
      "/api/v1/maintenance-schedules",
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async activateMaintenanceSchedule(
    tenantId: string,
    scheduleId: string,
    expectedVersion: number
  ): Promise<MaintenanceScheduleResponse> {
    return this.request<MaintenanceScheduleResponse>(
      `/api/v1/maintenance-schedules/${scheduleId}/activate`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion }) },
      { authenticated: true }
    );
  }

  async pauseMaintenanceSchedule(
    tenantId: string,
    scheduleId: string,
    expectedVersion: number
  ): Promise<MaintenanceScheduleResponse> {
    return this.request<MaintenanceScheduleResponse>(
      `/api/v1/maintenance-schedules/${scheduleId}/pause`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion }) },
      { authenticated: true }
    );
  }

  async resumeMaintenanceSchedule(
    tenantId: string,
    scheduleId: string,
    expectedVersion: number
  ): Promise<MaintenanceScheduleResponse> {
    return this.request<MaintenanceScheduleResponse>(
      `/api/v1/maintenance-schedules/${scheduleId}/resume`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion }) },
      { authenticated: true }
    );
  }

  async archiveMaintenanceSchedule(
    tenantId: string,
    scheduleId: string,
    expectedVersion: number
  ): Promise<MaintenanceScheduleResponse> {
    return this.request<MaintenanceScheduleResponse>(
      `/api/v1/maintenance-schedules/${scheduleId}/archive`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify({ expectedVersion }) },
      { authenticated: true }
    );
  }

  async getMaintenanceSchedulePreview(
    tenantId: string,
    scheduleId: string,
    count = 10
  ): Promise<string[]> {
    return this.request<string[]>(
      `/api/v1/maintenance-schedules/${scheduleId}/preview?count=${count}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getMaintenanceScheduleOccurrences(
    tenantId: string,
    scheduleId: string,
    page = 1,
    pageSize = 25
  ): Promise<PagedResult<MaintenanceScheduleOccurrenceResponse>> {
    return this.request<PagedResult<MaintenanceScheduleOccurrenceResponse>>(
      `/api/v1/maintenance-schedules/${scheduleId}/occurrences?page=${page}&pageSize=${pageSize}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async generateMaintenanceScheduleNow(
    tenantId: string,
    scheduleId: string
  ): Promise<GenerateMaintenanceScheduleResponse> {
    return this.request<GenerateMaintenanceScheduleResponse>(
      `/api/v1/maintenance-schedules/${scheduleId}/generate`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getMaintenanceChecklists(
    tenantId: string,
    params?: { includeArchived?: boolean; search?: string; page?: number; pageSize?: number }
  ): Promise<PagedResult<MaintenanceChecklistResponse>> {
    const searchParams = new URLSearchParams();
    if (params?.includeArchived) searchParams.set("includeArchived", "true");
    if (params?.search) searchParams.set("search", params.search);
    if (params?.page) searchParams.set("page", String(params.page));
    if (params?.pageSize) searchParams.set("pageSize", String(params.pageSize));
    const query = searchParams.toString();
    return this.request<PagedResult<MaintenanceChecklistResponse>>(
      `/api/v1/maintenance-checklists${query ? `?${query}` : ""}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async createMaintenanceChecklist(
    tenantId: string,
    payload: CreateMaintenanceChecklistRequest
  ): Promise<MaintenanceChecklistResponse> {
    return this.request<MaintenanceChecklistResponse>(
      "/api/v1/maintenance-checklists",
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async getTechnicianTeams(
    tenantId: string,
    params?: { siteId?: string; includeArchived?: boolean }
  ): Promise<TechnicianTeamResponse[]> {
    const searchParams = new URLSearchParams();
    if (params?.siteId) searchParams.set("siteId", params.siteId);
    if (params?.includeArchived) searchParams.set("includeArchived", "true");
    const query = searchParams.toString();
    return this.request<TechnicianTeamResponse[]>(
      `/api/v1/technician-teams${query ? `?${query}` : ""}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getAssetMeterReadings(
    tenantId: string,
    assetId: string,
    params?: { unit?: string; page?: number; pageSize?: number }
  ): Promise<PagedResult<EquipmentMeterReadingResponse>> {
    const searchParams = new URLSearchParams();
    if (params?.unit) searchParams.set("unit", params.unit);
    if (params?.page) searchParams.set("page", String(params.page));
    if (params?.pageSize) searchParams.set("pageSize", String(params.pageSize));
    const query = searchParams.toString();
    return this.request<PagedResult<EquipmentMeterReadingResponse>>(
      `/api/v1/assets/${assetId}/meter-readings${query ? `?${query}` : ""}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async recordAssetMeterReading(
    tenantId: string,
    assetId: string,
    payload: RecordMeterReadingRequest
  ): Promise<RecordMeterReadingResponse> {
    return this.request<RecordMeterReadingResponse>(
      `/api/v1/assets/${assetId}/meter-readings`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  async getNotifications(
    tenantId: string,
    params?: { unreadOnly?: boolean; page?: number; pageSize?: number }
  ): Promise<PagedNotificationResponse> {
    const searchParams = new URLSearchParams();
    if (params?.unreadOnly) searchParams.set("unreadOnly", "true");
    if (params?.page) searchParams.set("page", String(params.page));
    if (params?.pageSize) searchParams.set("pageSize", String(params.pageSize));
    const query = searchParams.toString();
    return this.request<PagedNotificationResponse>(
      `/api/v1/notifications${query ? `?${query}` : ""}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getUnreadNotificationCount(tenantId: string): Promise<UnreadNotificationCountResponse> {
    return this.request<UnreadNotificationCountResponse>(
      "/api/v1/notifications/unread-count",
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async markNotificationRead(tenantId: string, notificationId: string): Promise<NotificationDto> {
    return this.request<NotificationDto>(
      `/api/v1/notifications/${notificationId}/read`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async markAllNotificationsRead(tenantId: string): Promise<MarkAllNotificationsReadResponse> {
    return this.request<MarkAllNotificationsReadResponse>(
      "/api/v1/notifications/read-all",
      { method: "POST", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getNotificationPreferences(tenantId: string): Promise<NotificationPreferencesResponse> {
    return this.request<NotificationPreferencesResponse>(
      "/api/v1/notifications/preferences",
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async updateNotificationPreference(
    tenantId: string,
    payload: UpdateNotificationPreferenceRequest
  ): Promise<NotificationPreferenceDto> {
    return this.request<NotificationPreferenceDto>(
      "/api/v1/notifications/preferences",
      { method: "PUT", headers: { "X-Tenant-Id": tenantId }, body: JSON.stringify(payload) },
      { authenticated: true }
    );
  }

  private buildAnalyticsQuery(params?: AnalyticsQueryParams): string {
    const search = new URLSearchParams();
    if (params?.fromUtc) search.set("fromUtc", params.fromUtc);
    if (params?.toUtc) search.set("toUtc", params.toUtc);
    if (params?.siteId) search.set("siteId", params.siteId);
    if (params?.priority) search.set("priority", params.priority);
    if (params?.category) search.set("category", params.category);
    const qs = search.toString();
    return qs ? `?${qs}` : "";
  }

  async getAnalyticsOverview(
    tenantId: string,
    params?: AnalyticsQueryParams
  ): Promise<ExecutiveOverviewResponse> {
    return this.request<ExecutiveOverviewResponse>(
      `/api/v1/analytics/overview${this.buildAnalyticsQuery(params)}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getAnalyticsSla(
    tenantId: string,
    params?: AnalyticsQueryParams
  ): Promise<SlaAnalyticsResponse> {
    return this.request<SlaAnalyticsResponse>(
      `/api/v1/analytics/sla${this.buildAnalyticsQuery(params)}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getAnalyticsCosts(
    tenantId: string,
    params?: AnalyticsQueryParams
  ): Promise<CostAnalyticsResponse> {
    return this.request<CostAnalyticsResponse>(
      `/api/v1/analytics/costs${this.buildAnalyticsQuery(params)}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getAnalyticsWorkload(
    tenantId: string,
    params?: AnalyticsQueryParams
  ): Promise<WorkloadAnalyticsResponse> {
    return this.request<WorkloadAnalyticsResponse>(
      `/api/v1/analytics/workload${this.buildAnalyticsQuery(params)}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async getAnalyticsRepeatFailures(
    tenantId: string,
    params?: AnalyticsQueryParams
  ): Promise<AssetRepeatFailuresResponse> {
    return this.request<AssetRepeatFailuresResponse>(
      `/api/v1/analytics/assets/repeat-failures${this.buildAnalyticsQuery(params)}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async exportAnalyticsCsv(
    tenantId: string,
    params?: AnalyticsQueryParams
  ): Promise<string> {
    const token = this.authHooks?.getAccessToken();
    const headers: Record<string, string> = { "X-Tenant-Id": tenantId };
    if (token) {
      headers.Authorization = `Bearer ${token}`;
    }
    const response = await fetch(
      `${this.baseUrl}/api/v1/analytics/export.csv${this.buildAnalyticsQuery(params)}`,
      { method: "GET", headers }
    );
    if (!response.ok) {
      throw new ApiClientError("Failed to export analytics CSV.", response.status);
    }
    return response.text();
  }

  async exportComplianceXlsx(tenantId: string): Promise<Blob> {
    const token = this.authHooks?.getAccessToken();
    const headers: Record<string, string> = { "X-Tenant-Id": tenantId };
    if (token) {
      headers.Authorization = `Bearer ${token}`;
    }
    const response = await fetch(
      `${this.baseUrl}/api/v1/reports/compliance/export.xlsx`,
      { method: "GET", headers }
    );
    if (!response.ok) {
      throw new ApiClientError("Failed to export compliance Excel report.", response.status);
    }
    return response.blob();
  }

  async exportCompliancePdf(tenantId: string): Promise<Blob> {
    const token = this.authHooks?.getAccessToken();
    const headers: Record<string, string> = { "X-Tenant-Id": tenantId };
    if (token) {
      headers.Authorization = `Bearer ${token}`;
    }
    const response = await fetch(
      `${this.baseUrl}/api/v1/reports/compliance/export.pdf`,
      { method: "GET", headers }
    );
    if (!response.ok) {
      throw new ApiClientError("Failed to export compliance PDF report.", response.status);
    }
    return response.blob();
  }

  async listSpareParts(
    tenantId: string,
    search?: string
  ): Promise<PagedInventoryResponse<SparePartDto>> {
    const q = search ? `?search=${encodeURIComponent(search)}` : "";
    return this.request<PagedInventoryResponse<SparePartDto>>(
      `/api/v1/inventory/parts${q}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async createSparePart(
    tenantId: string,
    body: CreateSparePartRequest
  ): Promise<SparePartDto> {
    return this.request<SparePartDto>(
      "/api/v1/inventory/parts",
      {
        method: "POST",
        headers: { "X-Tenant-Id": tenantId },
        body: JSON.stringify(body),
      },
      { authenticated: true }
    );
  }

  async archiveSparePart(tenantId: string, partId: string): Promise<SparePartDto> {
    return this.request<SparePartDto>(
      `/api/v1/inventory/parts/${partId}/archive`,
      { method: "POST", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async listInventoryStores(
    tenantId: string,
    siteId?: string
  ): Promise<PagedInventoryResponse<InventoryStoreDto>> {
    const q = siteId ? `?siteId=${encodeURIComponent(siteId)}` : "";
    return this.request<PagedInventoryResponse<InventoryStoreDto>>(
      `/api/v1/inventory/stores${q}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async createInventoryStore(
    tenantId: string,
    body: CreateInventoryStoreRequest
  ): Promise<InventoryStoreDto> {
    return this.request<InventoryStoreDto>(
      "/api/v1/inventory/stores",
      {
        method: "POST",
        headers: { "X-Tenant-Id": tenantId },
        body: JSON.stringify(body),
      },
      { authenticated: true }
    );
  }

  async listInventoryBalances(
    tenantId: string,
    storeId?: string
  ): Promise<PagedInventoryResponse<InventoryBalanceDto>> {
    const q = storeId ? `?storeId=${encodeURIComponent(storeId)}` : "";
    return this.request<PagedInventoryResponse<InventoryBalanceDto>>(
      `/api/v1/inventory/balances${q}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async listInventoryMovements(
    tenantId: string,
    storeId?: string
  ): Promise<PagedInventoryResponse<InventoryMovementDto>> {
    const q = storeId ? `?storeId=${encodeURIComponent(storeId)}` : "";
    return this.request<PagedInventoryResponse<InventoryMovementDto>>(
      `/api/v1/inventory/movements${q}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async receiveInventoryStock(
    tenantId: string,
    body: ReceiveStockRequest
  ): Promise<InventoryMovementDto> {
    return this.request<InventoryMovementDto>(
      "/api/v1/inventory/movements/receive",
      {
        method: "POST",
        headers: { "X-Tenant-Id": tenantId },
        body: JSON.stringify(body),
      },
      { authenticated: true }
    );
  }

  async adjustInventoryStock(
    tenantId: string,
    body: AdjustStockRequest
  ): Promise<InventoryMovementDto> {
    return this.request<InventoryMovementDto>(
      "/api/v1/inventory/movements/adjust",
      {
        method: "POST",
        headers: { "X-Tenant-Id": tenantId },
        body: JSON.stringify(body),
      },
      { authenticated: true }
    );
  }

  async transferInventoryStock(
    tenantId: string,
    body: TransferStockRequest
  ): Promise<TransferStockResponse> {
    return this.request<TransferStockResponse>(
      "/api/v1/inventory/movements/transfer",
      {
        method: "POST",
        headers: { "X-Tenant-Id": tenantId },
        body: JSON.stringify(body),
      },
      { authenticated: true }
    );
  }

  async listBudgets(
    tenantId: string,
    siteId?: string
  ): Promise<PagedBudgetResponse<BudgetSummaryDto>> {
    const q = siteId ? `?siteId=${encodeURIComponent(siteId)}` : "";
    return this.request<PagedBudgetResponse<BudgetSummaryDto>>(
      `/api/v1/budgets${q}`,
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async createBudget(
    tenantId: string,
    body: CreateBudgetRequest
  ): Promise<BudgetSummaryDto> {
    return this.request<BudgetSummaryDto>(
      "/api/v1/budgets",
      {
        method: "POST",
        headers: { "X-Tenant-Id": tenantId },
        body: JSON.stringify(body),
      },
      { authenticated: true }
    );
  }

  async activateBudget(
    tenantId: string,
    budgetId: string,
    body: BudgetLifecycleActionRequest
  ): Promise<BudgetSummaryDto> {
    return this.request<BudgetSummaryDto>(
      `/api/v1/budgets/${budgetId}/activate`,
      {
        method: "POST",
        headers: { "X-Tenant-Id": tenantId },
        body: JSON.stringify(body),
      },
      { authenticated: true }
    );
  }

  async closeBudget(
    tenantId: string,
    budgetId: string,
    body: BudgetLifecycleActionRequest
  ): Promise<BudgetSummaryDto> {
    return this.request<BudgetSummaryDto>(
      `/api/v1/budgets/${budgetId}/close`,
      {
        method: "POST",
        headers: { "X-Tenant-Id": tenantId },
        body: JSON.stringify(body),
      },
      { authenticated: true }
    );
  }

  async listVendors(tenantId: string): Promise<PagedVendorResponse<VendorDto>> {
    return this.request<PagedVendorResponse<VendorDto>>(
      "/api/v1/vendors",
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async createVendor(tenantId: string, body: CreateVendorRequest): Promise<VendorDto> {
    return this.request<VendorDto>(
      "/api/v1/vendors",
      {
        method: "POST",
        headers: { "X-Tenant-Id": tenantId },
        body: JSON.stringify(body),
      },
      { authenticated: true }
    );
  }

  async listVendorPortalAssignments(tenantId: string): Promise<VendorAssignmentDto[]> {
    return this.request<VendorAssignmentDto[]>(
      "/api/v1/vendor-portal/assignments",
      { method: "GET", headers: { "X-Tenant-Id": tenantId } },
      { authenticated: true }
    );
  }

  async acknowledgeVendorAssignment(
    tenantId: string,
    assignmentId: string,
    notes?: string
  ): Promise<VendorAssignmentDto> {
    return this.request<VendorAssignmentDto>(
      `/api/v1/vendor-portal/assignments/${assignmentId}/acknowledge`,
      {
        method: "POST",
        headers: { "X-Tenant-Id": tenantId },
        body: JSON.stringify({ notes: notes ?? null }),
      },
      { authenticated: true }
    );
  }

  async completeVendorAssignment(
    tenantId: string,
    assignmentId: string,
    invoiceReference?: string,
    invoiceAmount?: number,
    notes?: string
  ): Promise<VendorAssignmentDto> {
    return this.request<VendorAssignmentDto>(
      `/api/v1/vendor-portal/assignments/${assignmentId}/complete`,
      {
        method: "POST",
        headers: { "X-Tenant-Id": tenantId },
        body: JSON.stringify({
          invoiceReference: invoiceReference ?? null,
          invoiceAmount: invoiceAmount ?? null,
          notes: notes ?? null,
        }),
      },
      { authenticated: true }
    );
  }
}

export const apiClient = new ApiClient();

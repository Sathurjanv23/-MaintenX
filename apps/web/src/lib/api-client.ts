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
}

export const apiClient = new ApiClient();

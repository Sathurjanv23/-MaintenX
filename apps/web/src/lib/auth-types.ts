export interface RegisterRequest {
  email: string;
  password: string;
}

export interface RegisterResponse {
  message: string;
}

export interface LoginRequest {
  email: string;
  password: string;
}

export interface LoginResponse {
  accessToken: string;
  refreshToken: string;
  expiresInSeconds: number;
  tokenType: string;
  sessionId: string;
}

export interface RefreshTokenRequest {
  refreshToken: string;
}

export type RefreshTokenResponse = LoginResponse;

export interface ChangePasswordRequest {
  currentPassword: string;
  newPassword: string;
}

export interface PasswordMutationResponse {
  message: string;
}

export interface EmailVerificationRequestResponse {
  status: string;
  expiresAtUtc?: string;
}

export interface ConfirmEmailVerificationRequest {
  token: string;
}

export interface EmailVerificationConfirmResponse {
  status: string;
  verifiedAtUtc: string;
}

export interface AuthSession {
  email: string;
  accessToken: string;
  refreshToken: string;
  sessionId: string;
  expiresAtMs: number;
}

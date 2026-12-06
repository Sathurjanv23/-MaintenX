"use client";

import React, { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { apiClient } from "@/lib/api-client";
import type {
  AuthSession,
  ChangePasswordRequest,
  EmailVerificationConfirmResponse,
  EmailVerificationRequestResponse,
  LoginRequest,
  RegisterRequest,
  RegisterResponse,
} from "@/lib/auth-types";

interface AuthSessionContextValue {
  session: AuthSession | null;
  isAuthenticated: boolean;
  isBusy: boolean;
  login: (payload: LoginRequest) => Promise<void>;
  register: (payload: RegisterRequest) => Promise<RegisterResponse>;
  logout: () => Promise<void>;
  refreshSession: () => Promise<string | null>;
  changePassword: (payload: ChangePasswordRequest) => Promise<void>;
  requestEmailVerification: () => Promise<EmailVerificationRequestResponse>;
  confirmEmailVerification: (token: string) => Promise<EmailVerificationConfirmResponse>;
}

const AuthSessionContext = createContext<AuthSessionContextValue | undefined>(undefined);

export function AuthSessionProvider({ children }: { children: React.ReactNode }) {
  const [session, setSession] = useState<AuthSession | null>(null);
  const [isBusy, setIsBusy] = useState(false);

  // Ref keeps latest in-memory tokens accessible to the single-flight 401 interceptor
  const sessionRef = useRef<AuthSession | null>(null);
  sessionRef.current = session;

  const clearSessionState = useCallback(() => {
    sessionRef.current = null;
    setSession(null);
  }, []);

  const refreshSession = useCallback(async (): Promise<string | null> => {
    const current = sessionRef.current;
    if (!current?.refreshToken) {
      return null;
    }

    try {
      const rotated = await apiClient.refresh(current.refreshToken);
      const updated: AuthSession = {
        email: current.email,
        accessToken: rotated.accessToken,
        refreshToken: rotated.refreshToken,
        sessionId: rotated.sessionId,
        expiresAtMs: Date.now() + rotated.expiresInSeconds * 1000,
      };
      sessionRef.current = updated;
      setSession(updated);
      return updated.accessToken;
    } catch {
      clearSessionState();
      return null;
    }
  }, [clearSessionState]);

  useEffect(() => {
    apiClient.configureAuthHooks({
      getAccessToken: () => sessionRef.current?.accessToken ?? null,
      refreshSession,
      onUnauthorized: clearSessionState,
    });

    return () => {
      apiClient.configureAuthHooks(null);
    };
  }, [refreshSession, clearSessionState]);

  const login = useCallback(async (payload: LoginRequest) => {
    setIsBusy(true);
    try {
      const result = await apiClient.login(payload);
      const nextSession: AuthSession = {
        email: payload.email.trim().toLowerCase(),
        accessToken: result.accessToken,
        refreshToken: result.refreshToken,
        sessionId: result.sessionId,
        expiresAtMs: Date.now() + result.expiresInSeconds * 1000,
      };
      sessionRef.current = nextSession;
      setSession(nextSession);
    } finally {
      setIsBusy(false);
    }
  }, []);

  const register = useCallback(async (payload: RegisterRequest) => {
    setIsBusy(true);
    try {
      return await apiClient.register(payload);
    } finally {
      setIsBusy(false);
    }
  }, []);

  const logout = useCallback(async () => {
    setIsBusy(true);
    try {
      if (sessionRef.current?.accessToken) {
        await apiClient.logout().catch(() => undefined);
      }
    } finally {
      clearSessionState();
      setIsBusy(false);
    }
  }, [clearSessionState]);

  const changePassword = useCallback(
    async (payload: ChangePasswordRequest) => {
      setIsBusy(true);
      try {
        await apiClient.changePassword(payload);
        // Backend revokes all active sessions on password change
        clearSessionState();
      } finally {
        setIsBusy(false);
      }
    },
    [clearSessionState]
  );

  const requestEmailVerification = useCallback(async () => {
    return apiClient.requestEmailVerification();
  }, []);

  const confirmEmailVerification = useCallback(async (token: string) => {
    return apiClient.confirmEmailVerification({ token });
  }, []);

  const value = useMemo<AuthSessionContextValue>(
    () => ({
      session,
      isAuthenticated: Boolean(session?.accessToken),
      isBusy,
      login,
      register,
      logout,
      refreshSession,
      changePassword,
      requestEmailVerification,
      confirmEmailVerification,
    }),
    [
      session,
      isBusy,
      login,
      register,
      logout,
      refreshSession,
      changePassword,
      requestEmailVerification,
      confirmEmailVerification,
    ]
  );

  return <AuthSessionContext.Provider value={value}>{children}</AuthSessionContext.Provider>;
}

export function useAuthSession(): AuthSessionContextValue {
  const ctx = useContext(AuthSessionContext);
  if (!ctx) {
    throw new Error("useAuthSession must be used within an AuthSessionProvider.");
  }
  return ctx;
}

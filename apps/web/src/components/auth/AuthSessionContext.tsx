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
  isInitializing: boolean;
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
  const [isInitializing, setIsInitializing] = useState(true);
  const [isBusy, setIsBusy] = useState(false);

  const sessionRef = useRef<AuthSession | null>(null);
  sessionRef.current = session;

  const clearSessionState = useCallback(() => {
    sessionRef.current = null;
    setSession(null);
  }, []);

  const refreshSession = useCallback(async (): Promise<string | null> => {
    try {
      const rotated = await apiClient.refresh();
      const updated: AuthSession = {
        email: rotated.email || sessionRef.current?.email || "",
        accessToken: rotated.accessToken,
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

    // Silently restore in-memory access token on reload/deep-link via HttpOnly refresh cookie
    refreshSession().finally(() => {
      setIsInitializing(false);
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
        email: result.email || payload.email.trim().toLowerCase(),
        accessToken: result.accessToken,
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
      await apiClient.logout().catch(() => undefined);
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
      isInitializing,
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
      isInitializing,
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

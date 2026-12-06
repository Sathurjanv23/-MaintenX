"use client";

import React, { createContext, useCallback, useContext, useEffect, useMemo, useState } from "react";
import { useAuthSession } from "@/components/auth/AuthSessionContext";
import { apiClient, ApiClientError } from "@/lib/api-client";
import type { UserTenantMembership } from "@/lib/auth-types";

interface WorkspaceContextValue {
  memberships: UserTenantMembership[];
  selectedWorkspace: UserTenantMembership | null;
  effectivePermissions: string[];
  isLoading: boolean;
  error: string | null;
  refreshWorkspaces: () => Promise<void>;
  selectWorkspace: (membership: UserTenantMembership) => Promise<void>;
  clearWorkspaceState: () => void;
}

const WorkspaceContext = createContext<WorkspaceContextValue | undefined>(undefined);

export function WorkspaceProvider({ children }: { children: React.ReactNode }) {
  const { isAuthenticated } = useAuthSession();
  const [memberships, setMemberships] = useState<UserTenantMembership[]>([]);
  const [selectedWorkspace, setSelectedWorkspace] = useState<UserTenantMembership | null>(null);
  const [effectivePermissions, setEffectivePermissions] = useState<string[]>([]);
  const [isLoading, setIsLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const clearWorkspaceState = useCallback(() => {
    setMemberships([]);
    setSelectedWorkspace(null);
    setEffectivePermissions([]);
    setError(null);
  }, []);

  const refreshWorkspaces = useCallback(async () => {
    if (!isAuthenticated) {
      clearWorkspaceState();
      return;
    }

    setIsLoading(true);
    setError(null);
    try {
      const list = await apiClient.getMyMemberships();
      setMemberships(list);
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to load workspaces.");
    } finally {
      setIsLoading(false);
    }
  }, [isAuthenticated, clearWorkspaceState]);

  useEffect(() => {
    if (!isAuthenticated) {
      clearWorkspaceState();
      return;
    }
    refreshWorkspaces();
  }, [isAuthenticated, refreshWorkspaces, clearWorkspaceState]);

  const selectWorkspace = useCallback(async (membership: UserTenantMembership) => {
    if (!membership.isSelectable) {
      setError(`Workspace '${membership.tenantDisplayName}' is currently ${membership.tenantStatus} (${membership.status}) and cannot be selected.`);
      return;
    }

    // Clear tenant-sensitive cached permissions immediately before switching
    setEffectivePermissions([]);
    setSelectedWorkspace(membership);
    setError(null);
    setIsLoading(true);

    try {
      const perms = await apiClient.getEffectivePermissions(membership.tenantId);
      setEffectivePermissions(perms.permissions);
    } catch (err) {
      setEffectivePermissions([]);
      setError(err instanceof ApiClientError ? err.message : "Failed to load workspace permissions.");
    } finally {
      setIsLoading(false);
    }
  }, []);

  const value = useMemo<WorkspaceContextValue>(
    () => ({
      memberships,
      selectedWorkspace,
      effectivePermissions,
      isLoading,
      error,
      refreshWorkspaces,
      selectWorkspace,
      clearWorkspaceState,
    }),
    [
      memberships,
      selectedWorkspace,
      effectivePermissions,
      isLoading,
      error,
      refreshWorkspaces,
      selectWorkspace,
      clearWorkspaceState,
    ]
  );

  return <WorkspaceContext.Provider value={value}>{children}</WorkspaceContext.Provider>;
}

export function useWorkspace(): WorkspaceContextValue {
  const ctx = useContext(WorkspaceContext);
  if (!ctx) {
    throw new Error("useWorkspace must be used within a WorkspaceProvider.");
  }
  return ctx;
}

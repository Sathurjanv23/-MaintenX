"use client";

import React from "react";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";

export default function WorkspacesPage() {
  const {
    memberships,
    selectedWorkspace,
    effectivePermissions,
    isLoading,
    error,
    refreshWorkspaces,
    selectWorkspace,
  } = useWorkspace();

  return (
    <AuthGuard>
      <main className="mx-auto max-w-4xl px-6 py-10">
        <div className="flex flex-wrap items-center justify-between gap-4">
          <div>
            <h1 className="text-2xl font-semibold text-white">Workspaces</h1>
            <p className="mt-1 text-sm text-slate-400">
              Select an active organization workspace. Non-active workspaces remain locked until approved.
            </p>
          </div>
          <button
            type="button"
            disabled={isLoading}
            onClick={refreshWorkspaces}
            className="rounded-md border border-slate-700 bg-slate-900 px-3 py-1.5 text-sm text-slate-200 transition hover:border-slate-500 disabled:opacity-50"
          >
            {isLoading ? "Refreshing..." : "Refresh"}
          </button>
        </div>

        {error && (
          <div role="alert" className="mt-4 rounded-md border border-rose-500/40 bg-rose-950/50 p-3 text-sm text-rose-200">
            {error}
          </div>
        )}

        {!isLoading && memberships.length === 0 && (
          <div className="mt-8 rounded-xl border border-slate-800 bg-slate-900/60 p-8 text-center text-sm text-slate-400">
            No tenant organization memberships found for your account.
          </div>
        )}

        <div className="mt-6 grid gap-4 sm:grid-cols-2">
          {memberships.map((m) => {
            const isSelected = selectedWorkspace?.membershipId === m.membershipId;
            return (
              <div
                key={m.membershipId}
                className={`rounded-xl border p-5 transition ${
                  isSelected
                    ? "border-sky-500 bg-slate-900"
                    : "border-slate-800 bg-slate-900/60"
                }`}
              >
                <div className="flex items-start justify-between gap-2">
                  <div>
                    <h2 className="text-base font-semibold text-white">{m.tenantDisplayName}</h2>
                    <p className="text-xs text-slate-400">/{m.tenantSlug}</p>
                  </div>
                  <span
                    className={`rounded-full px-2.5 py-0.5 text-xs font-medium ${
                      m.isSelectable
                        ? "bg-emerald-950 text-emerald-300 border border-emerald-700/50"
                        : "bg-amber-950 text-amber-300 border border-amber-700/50"
                    }`}
                  >
                    {m.tenantStatus}
                  </span>
                </div>

                <div className="mt-3 flex items-center justify-between text-xs text-slate-400">
                  <span>Role: {m.role}</span>
                  <span>Membership: {m.status}</span>
                </div>

                <button
                  type="button"
                  disabled={!m.isSelectable || isLoading}
                  onClick={() => selectWorkspace(m)}
                  className="mt-4 w-full rounded-md bg-sky-600 px-3 py-1.5 text-sm font-medium text-white transition hover:bg-sky-500 disabled:cursor-not-allowed disabled:bg-slate-800 disabled:text-slate-500"
                >
                  {isSelected
                    ? "Active Workspace"
                    : m.isSelectable
                      ? "Switch Workspace"
                      : `Unavailable (${m.tenantStatus})`}
                </button>
              </div>
            );
          })}
        </div>

        {selectedWorkspace && (
          <section className="mt-8 rounded-xl border border-slate-800 bg-slate-900/70 p-6">
            <h2 className="text-sm font-semibold uppercase tracking-wider text-slate-300">
              Authoritative Permissions — {selectedWorkspace.tenantDisplayName}
            </h2>
            <div className="mt-3 flex flex-wrap gap-2">
              {effectivePermissions.map((perm) => (
                <span
                  key={perm}
                  className="rounded-md border border-slate-700 bg-slate-950 px-2.5 py-1 font-mono text-xs text-sky-300"
                >
                  {perm}
                </span>
              ))}
            </div>
          </section>
        )}
      </main>
    </AuthGuard>
  );
}

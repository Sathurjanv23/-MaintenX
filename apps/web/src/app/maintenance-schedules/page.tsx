"use client";

import Link from "next/link";
import { useCallback, useEffect, useMemo, useState } from "react";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { ApiClientError, apiClient } from "@/lib/api-client";
import type { SiteResponse } from "@/lib/facilities-types";
import type {
  MaintenanceChecklistResponse,
  MaintenanceRecurrenceType,
  MaintenanceScheduleResponse,
  MaintenanceScheduleStatus,
} from "@/lib/maintenance-schedules-types";

const STATUS_BADGE_CLASS: Record<MaintenanceScheduleStatus, string> = {
  Draft: "border-slate-700 bg-slate-800/80 text-slate-300",
  Active: "border-emerald-500/40 bg-emerald-500/10 text-emerald-300",
  Paused: "border-amber-500/40 bg-amber-500/10 text-amber-300",
  Archived: "border-rose-500/40 bg-rose-500/10 text-rose-300",
};

export default function MaintenanceSchedulesPage() {
  const { selectedWorkspace, effectivePermissions } = useWorkspace();
  const tenantId = selectedWorkspace?.tenantId ?? null;

  const canRead = effectivePermissions.includes("tenant.maintenance_schedules.read");
  const canManage = effectivePermissions.includes("tenant.maintenance_schedules.manage");

  const [schedules, setSchedules] = useState<MaintenanceScheduleResponse[]>([]);
  const [sites, setSites] = useState<SiteResponse[]>([]);
  const [checklists, setChecklists] = useState<MaintenanceChecklistResponse[]>([]);
  const [totalCount, setTotalCount] = useState(0);

  const [statusFilter, setStatusFilter] = useState<string>("");
  const [recurrenceFilter, setRecurrenceFilter] = useState<string>("");
  const [siteFilter, setSiteFilter] = useState<string>("");
  const [searchTerm, setSearchTerm] = useState<string>("");

  const [isLoading, setIsLoading] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const [showChecklists, setShowChecklists] = useState(false);
  const [newChecklistName, setNewChecklistName] = useState("");
  const [newChecklistSafety, setNewChecklistSafety] = useState("");
  const [newChecklistItemTitle, setNewChecklistItemTitle] = useState("");
  const [isSavingChecklist, setIsSavingChecklist] = useState(false);

  const siteNameById = useMemo(() => {
    const map = new Map<string, string>();
    for (const s of sites) {
      map.set(s.id, `${s.code} - ${s.name}`);
    }
    return map;
  }, [sites]);

  const loadData = useCallback(async () => {
    if (!tenantId || !canRead) {
      return;
    }

    setIsLoading(true);
    setErrorMessage(null);
    try {
      const [scheduleResult, sitesResult, checklistsResult] = await Promise.all([
        apiClient.getMaintenanceSchedules(tenantId, {
          siteId: siteFilter || undefined,
          status: statusFilter || undefined,
          recurrenceType: recurrenceFilter || undefined,
          search: searchTerm.trim() || undefined,
          page: 1,
          pageSize: 50,
        }),
        apiClient.listSites(tenantId, { page: 1, pageSize: 100 }),
        apiClient.getMaintenanceChecklists(tenantId, { page: 1, pageSize: 50 }),
      ]);

      setSchedules(scheduleResult.items);
      setTotalCount(scheduleResult.totalCount);
      setSites(sitesResult.items);
      setChecklists(checklistsResult.items);
    } catch (err) {
      if (err instanceof ApiClientError) {
        setErrorMessage(err.message);
      } else {
        setErrorMessage("Failed to load preventive maintenance schedules.");
      }
    } finally {
      setIsLoading(false);
    }
  }, [tenantId, canRead, siteFilter, statusFilter, recurrenceFilter, searchTerm]);

  useEffect(() => {
    setSchedules([]);
    setSites([]);
    setChecklists([]);
    setTotalCount(0);
    setErrorMessage(null);
    void loadData();
  }, [tenantId, loadData]);

  async function handleCreateChecklist(e: React.FormEvent) {
    e.preventDefault();
    if (!tenantId || !canManage || !newChecklistName.trim()) {
      return;
    }

    setIsSavingChecklist(true);
    setErrorMessage(null);
    try {
      await apiClient.createMaintenanceChecklist(tenantId, {
        name: newChecklistName.trim(),
        safetyGuidelines: newChecklistSafety.trim() || null,
        items: newChecklistItemTitle.trim()
          ? [{ title: newChecklistItemTitle.trim(), instructions: null, isRequired: true }]
          : [],
      });
      setNewChecklistName("");
      setNewChecklistSafety("");
      setNewChecklistItemTitle("");
      await loadData();
    } catch (err) {
      if (err instanceof ApiClientError) {
        setErrorMessage(err.message);
      } else {
        setErrorMessage("Failed to create maintenance checklist.");
      }
    } finally {
      setIsSavingChecklist(false);
    }
  }

  function formatRecurrenceSummary(schedule: MaintenanceScheduleResponse): string {
    if (schedule.recurrenceType === "Calendar" && schedule.calendarRule) {
      const freq = schedule.calendarRule.frequency;
      const interval = schedule.calendarRule.interval;
      return interval > 1 ? `Every ${interval} (${freq})` : freq;
    }
    if (schedule.recurrenceType === "Runtime" && schedule.runtimeRule) {
      return `Every ${schedule.runtimeRule.thresholdInterval} ${schedule.runtimeRule.meterUnit}`;
    }
    return schedule.recurrenceType;
  }

  return (
    <AuthGuard>
      <div className="mx-auto max-w-6xl space-y-6 px-4 py-8 text-slate-100">
        <div className="flex flex-wrap items-center justify-between gap-4">
          <div>
            <h1 className="text-2xl font-semibold text-white">Preventive Maintenance Schedules</h1>
            <p className="mt-1 text-sm text-slate-400">
              Manage calendar-based and runtime-meter preventive maintenance programs and checklists.
            </p>
          </div>
          <div className="flex items-center gap-3">
            <button
              type="button"
              onClick={() => setShowChecklists((prev) => !prev)}
              className="rounded-lg border border-slate-700 bg-slate-900 px-3.5 py-2 text-sm font-medium text-slate-200 hover:border-slate-500"
            >
              {showChecklists ? "Hide Checklists" : `Checklists (${checklists.length})`}
            </button>
            {canManage && (
              <Link
                href="/maintenance-schedules/new"
                className="rounded-lg bg-cyan-500 px-4 py-2 text-sm font-semibold text-slate-950 transition hover:bg-cyan-400"
              >
                New Schedule
              </Link>
            )}
          </div>
        </div>

        {!tenantId && (
          <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-6 text-sm text-slate-300">
            Select a workspace to view preventive maintenance schedules.
          </div>
        )}

        {tenantId && !canRead && (
          <div className="rounded-xl border border-amber-500/30 bg-amber-500/10 p-6 text-sm text-amber-200">
            You do not have permission (<code>tenant.maintenance_schedules.read</code>) to view preventive maintenance schedules in this workspace.
          </div>
        )}

        {errorMessage && (
          <div className="rounded-lg border border-rose-500/40 bg-rose-500/10 px-4 py-3 text-sm text-rose-200">
            {errorMessage}
          </div>
        )}

        {tenantId && canRead && (
          <>
            <div className="grid gap-3 rounded-xl border border-slate-800 bg-slate-900/60 p-4 sm:grid-cols-2 lg:grid-cols-4">
              <input
                type="text"
                placeholder="Search code or title..."
                value={searchTerm}
                onChange={(e) => setSearchTerm(e.target.value)}
                className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white placeholder-slate-500"
              />
              <select
                aria-label="Filter by status"
                value={statusFilter}
                onChange={(e) => setStatusFilter(e.target.value)}
                className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              >
                <option value="">All Statuses</option>
                <option value="Draft">Draft</option>
                <option value="Active">Active</option>
                <option value="Paused">Paused</option>
                <option value="Archived">Archived</option>
              </select>
              <select
                aria-label="Filter by recurrence type"
                value={recurrenceFilter}
                onChange={(e) => setRecurrenceFilter(e.target.value as MaintenanceRecurrenceType | "")}
                className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              >
                <option value="">All Recurrence Types</option>
                <option value="Calendar">Calendar</option>
                <option value="Runtime">Runtime</option>
              </select>
              <select
                aria-label="Filter by site"
                value={siteFilter}
                onChange={(e) => setSiteFilter(e.target.value)}
                className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              >
                <option value="">All Authorized Sites</option>
                {sites.map((site) => (
                  <option key={site.id} value={site.id}>
                    {site.code} - {site.name}
                  </option>
                ))}
              </select>
            </div>

            {showChecklists && (
              <div className="space-y-4 rounded-xl border border-slate-800 bg-slate-900/70 p-5">
                <h2 className="text-lg font-medium text-white">Reusable Maintenance Checklists</h2>
                {checklists.length === 0 ? (
                  <p className="text-sm text-slate-400">No checklists defined yet.</p>
                ) : (
                  <ul className="grid gap-3 sm:grid-cols-2">
                    {checklists.map((cl) => (
                      <li key={cl.id} className="rounded-lg border border-slate-800 bg-slate-950/70 p-3">
                        <div className="font-medium text-white">{cl.name}</div>
                        <div className="mt-1 text-xs text-slate-400">
                          {cl.items.length} step(s){cl.safetyGuidelines ? ` • Safety: ${cl.safetyGuidelines}` : ""}
                        </div>
                      </li>
                    ))}
                  </ul>
                )}

                {canManage && (
                  <form onSubmit={handleCreateChecklist} className="grid gap-3 border-t border-slate-800 pt-4 sm:grid-cols-3">
                    <input
                      type="text"
                      placeholder="Checklist name"
                      value={newChecklistName}
                      onChange={(e) => setNewChecklistName(e.target.value)}
                      required
                      className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                    />
                    <input
                      type="text"
                      placeholder="First checklist step (optional)"
                      value={newChecklistItemTitle}
                      onChange={(e) => setNewChecklistItemTitle(e.target.value)}
                      className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                    />
                    <div className="flex gap-2">
                      <input
                        type="text"
                        placeholder="Safety note (optional)"
                        value={newChecklistSafety}
                        onChange={(e) => setNewChecklistSafety(e.target.value)}
                        className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                      />
                      <button
                        type="submit"
                        disabled={isSavingChecklist}
                        className="shrink-0 rounded-lg bg-slate-800 px-3 py-2 text-sm font-medium text-white hover:bg-slate-700 disabled:opacity-50"
                      >
                        {isSavingChecklist ? "Saving..." : "Add"}
                      </button>
                    </div>
                  </form>
                )}
              </div>
            )}

            <div className="rounded-xl border border-slate-800 bg-slate-900/50">
              <div className="flex items-center justify-between border-b border-slate-800 px-4 py-3 text-xs uppercase tracking-wider text-slate-400">
                <span>Showing {schedules.length} of {totalCount} schedules</span>
                {isLoading && <span className="text-cyan-400">Refreshing...</span>}
              </div>

              {schedules.length === 0 && !isLoading ? (
                <div className="p-8 text-center text-sm text-slate-400">
                  No preventive maintenance schedules match your filters.
                </div>
              ) : (
                <div className="divide-y divide-slate-800">
                  {schedules.map((schedule) => (
                    <div
                      key={schedule.id}
                      className="flex flex-wrap items-center justify-between gap-4 px-4 py-4 transition hover:bg-slate-900/80"
                    >
                      <div className="min-w-0 flex-1 space-y-1">
                        <div className="flex flex-wrap items-center gap-2">
                          <span className="font-mono text-xs text-cyan-300">{schedule.code}</span>
                          <Link
                            href={`/maintenance-schedules/${schedule.id}`}
                            className="font-medium text-white hover:text-cyan-300"
                          >
                            {schedule.title}
                          </Link>
                          <span
                            className={`rounded-full border px-2.5 py-0.5 text-xs font-medium ${STATUS_BADGE_CLASS[schedule.status]}`}
                          >
                            {schedule.status}
                          </span>
                          <span className="rounded-full border border-slate-700 bg-slate-800 px-2.5 py-0.5 text-xs text-slate-300">
                            {formatRecurrenceSummary(schedule)}
                          </span>
                        </div>
                        <div className="flex flex-wrap gap-4 text-xs text-slate-400">
                          <span>Site: {siteNameById.get(schedule.siteId) ?? schedule.siteId}</span>
                          <span>Category: {schedule.workOrderCategory}</span>
                          <span>Priority: {schedule.workOrderPriority}</span>
                          {schedule.recurrenceType === "Calendar" && schedule.nextDueAtUtc && (
                            <span>Next Due: {new Date(schedule.nextDueAtUtc).toLocaleString()}</span>
                          )}
                          {schedule.recurrenceType === "Runtime" && schedule.nextRuntimeThreshold !== null && (
                            <span>
                              Next Threshold: {schedule.nextRuntimeThreshold} {schedule.runtimeRule?.meterUnit}
                            </span>
                          )}
                        </div>
                      </div>
                      <Link
                        href={`/maintenance-schedules/${schedule.id}`}
                        className="rounded-lg border border-slate-700 px-3 py-1.5 text-xs font-medium text-slate-200 hover:border-cyan-400 hover:text-cyan-300"
                      >
                        Manage
                      </Link>
                    </div>
                  ))}
                </div>
              )}
            </div>
          </>
        )}
      </div>
    </AuthGuard>
  );
}

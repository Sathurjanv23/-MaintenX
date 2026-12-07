"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { ApiClientError, apiClient } from "@/lib/api-client";
import type { AssetResponse } from "@/lib/assets-types";
import type { SiteResponse } from "@/lib/facilities-types";
import type {
  CalendarRecurrenceFrequency,
  EquipmentMeterUnit,
  MaintenanceChecklistResponse,
  MaintenanceRecurrenceType,
  TechnicianTeamResponse,
} from "@/lib/maintenance-schedules-types";
import type { WorkOrderCategory, WorkOrderPriority } from "@/lib/workorders-types";

export default function NewMaintenanceSchedulePage() {
  const router = useRouter();
  const { selectedWorkspace, effectivePermissions } = useWorkspace();
  const tenantId = selectedWorkspace?.tenantId ?? null;
  const canManage = effectivePermissions.includes("tenant.maintenance_schedules.manage");

  const [sites, setSites] = useState<SiteResponse[]>([]);
  const [assets, setAssets] = useState<AssetResponse[]>([]);
  const [checklists, setChecklists] = useState<MaintenanceChecklistResponse[]>([]);
  const [teams, setTeams] = useState<TechnicianTeamResponse[]>([]);

  const [code, setCode] = useState("");
  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [siteId, setSiteId] = useState("");
  const [assetId, setAssetId] = useState("");
  const [checklistId, setChecklistId] = useState("");
  const [teamId, setTeamId] = useState("");

  const [recurrenceType, setRecurrenceType] = useState<MaintenanceRecurrenceType>("Calendar");
  const [frequency, setFrequency] = useState<CalendarRecurrenceFrequency>("Monthly");
  const [interval, setInterval] = useState(1);
  const [dayOfMonth, setDayOfMonth] = useState(1);
  const [timeZoneId, setTimeZoneId] = useState("UTC");

  const [meterUnit, setMeterUnit] = useState<EquipmentMeterUnit>("OperatingHours");
  const [thresholdInterval, setThresholdInterval] = useState(250);
  const [startingBaselineReading, setStartingBaselineReading] = useState(0);

  const [workOrderCategory, setWorkOrderCategory] = useState<WorkOrderCategory>("Mechanical");
  const [workOrderPriority, setWorkOrderPriority] = useState<WorkOrderPriority>("Medium");
  const [safetyGuidelines, setSafetyGuidelines] = useState("");
  const [activateImmediately, setActivateImmediately] = useState(true);

  const [isSubmitting, setIsSubmitting] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  useEffect(() => {
    setSites([]);
    setAssets([]);
    setChecklists([]);
    setTeams([]);
    setSiteId("");
    setAssetId("");
    setErrorMessage(null);

    if (!tenantId || !canManage) {
      return;
    }

    let cancelled = false;
    async function loadLookups() {
      if (!tenantId) return;
      try {
        const [sitesRes, checklistsRes, teamsRes] = await Promise.all([
          apiClient.listSites(tenantId, { page: 1, pageSize: 100 }),
          apiClient.getMaintenanceChecklists(tenantId, { page: 1, pageSize: 50 }),
          apiClient.getTechnicianTeams(tenantId),
        ]);
        if (cancelled) return;
        setSites(sitesRes.items);
        setChecklists(checklistsRes.items);
        setTeams(teamsRes);
        if (sitesRes.items.length > 0) {
          setSiteId(sitesRes.items[0].id);
        }
      } catch (err) {
        if (!cancelled) {
          setErrorMessage(err instanceof ApiClientError ? err.message : "Failed to load schedule options.");
        }
      }
    }

    void loadLookups();
    return () => {
      cancelled = true;
    };
  }, [tenantId, canManage]);

  useEffect(() => {
    setAssets([]);
    setAssetId("");
    if (!tenantId || !siteId || !canManage) {
      return;
    }

    let cancelled = false;
    async function loadAssets() {
      if (!tenantId) return;
      try {
        const res = await apiClient.listAssets(tenantId, { siteId, page: 1, pageSize: 100 });
        if (!cancelled) {
          setAssets(res.items);
        }
      } catch {
        // Optional selector; ignore lookup failure if assets are unavailable.
      }
    }

    void loadAssets();
    return () => {
      cancelled = true;
    };
  }, [tenantId, siteId, canManage]);

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    if (!tenantId || !canManage) {
      return;
    }

    setIsSubmitting(true);
    setErrorMessage(null);
    try {
      const created = await apiClient.createMaintenanceSchedule(tenantId, {
        code: code.trim(),
        title: title.trim(),
        description: description.trim(),
        recurrenceType,
        siteId,
        startAtUtc: new Date().toISOString(),
        workOrderCategory,
        workOrderPriority,
        leadTimeDays: 0,
        safetyGuidelines: safetyGuidelines.trim() || null,
        assetId: assetId || null,
        checklistId: checklistId || null,
        defaultTechnicianTeamId: teamId || null,
        calendarRule:
          recurrenceType === "Calendar"
            ? {
                frequency,
                interval,
                daysOfWeekMask: frequency === "Weekly" ? 1 : 0,
                dayOfMonth: frequency === "Monthly" || frequency === "Annual" ? dayOfMonth : null,
                monthOfYear: frequency === "Annual" ? 1 : null,
                timeOfDayMinutes: 480,
                timeZoneId: timeZoneId.trim() || "UTC",
                maxCatchUpOccurrences: 12,
              }
            : null,
        runtimeRule:
          recurrenceType === "Runtime"
            ? {
                meterUnit,
                thresholdInterval,
                startingBaselineReading,
                maxOccurrencesPerBatch: 20,
              }
            : null,
        activateImmediately,
      });

      router.push(`/maintenance-schedules/${created.id}`);
    } catch (err) {
      setErrorMessage(err instanceof ApiClientError ? err.message : "Failed to create schedule.");
    } finally {
      setIsSubmitting(false);
    }
  }

  return (
    <AuthGuard>
      <div className="mx-auto max-w-3xl space-y-6 px-4 py-8 text-slate-100">
        <div className="flex items-center justify-between">
          <div>
            <h1 className="text-2xl font-semibold text-white">New Preventive Maintenance Schedule</h1>
            <p className="mt-1 text-sm text-slate-400">
              Define a calendar-based or runtime-meter schedule to automate preventive work orders.
            </p>
          </div>
          <Link
            href="/maintenance-schedules"
            className="rounded-lg border border-slate-700 px-3 py-1.5 text-sm text-slate-300 hover:text-white"
          >
            Back
          </Link>
        </div>

        {!canManage ? (
          <div className="rounded-xl border border-amber-500/30 bg-amber-500/10 p-6 text-sm text-amber-200">
            You do not have permission (<code>tenant.maintenance_schedules.manage</code>) to create schedules.
          </div>
        ) : (
          <form onSubmit={handleSubmit} className="space-y-5 rounded-xl border border-slate-800 bg-slate-900/60 p-6">
            {errorMessage && (
              <div className="rounded-lg border border-rose-500/40 bg-rose-500/10 px-4 py-3 text-sm text-rose-200">
                {errorMessage}
              </div>
            )}

            <div className="grid gap-4 sm:grid-cols-2">
              <label className="block space-y-1 text-sm">
                <span className="text-slate-300">Schedule Code</span>
                <input
                  type="text"
                  required
                  placeholder="PM-HVAC-001"
                  value={code}
                  onChange={(e) => setCode(e.target.value)}
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-white"
                />
              </label>
              <label className="block space-y-1 text-sm">
                <span className="text-slate-300">Title</span>
                <input
                  type="text"
                  required
                  placeholder="Monthly Filter Inspection"
                  value={title}
                  onChange={(e) => setTitle(e.target.value)}
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-white"
                />
              </label>
            </div>

            <label className="block space-y-1 text-sm">
              <span className="text-slate-300">Description</span>
              <textarea
                required
                rows={3}
                value={description}
                onChange={(e) => setDescription(e.target.value)}
                className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-white"
              />
            </label>

            <div className="grid gap-4 sm:grid-cols-2">
              <label className="block space-y-1 text-sm">
                <span className="text-slate-300">Site</span>
                <select
                  required
                  value={siteId}
                  onChange={(e) => setSiteId(e.target.value)}
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-white"
                >
                  <option value="">Select site...</option>
                  {sites.map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.code} - {s.name}
                    </option>
                  ))}
                </select>
              </label>
              <label className="block space-y-1 text-sm">
                <span className="text-slate-300">Equipment Asset (required for Runtime)</span>
                <select
                  required={recurrenceType === "Runtime"}
                  value={assetId}
                  onChange={(e) => setAssetId(e.target.value)}
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-white"
                >
                  <option value="">Site-level / No specific asset</option>
                  {assets.map((a) => (
                    <option key={a.id} value={a.id}>
                      {a.assetTag} - {a.name}
                    </option>
                  ))}
                </select>
              </label>
            </div>

            <div className="grid gap-4 sm:grid-cols-2">
              <label className="block space-y-1 text-sm">
                <span className="text-slate-300">Recurrence Mode</span>
                <select
                  value={recurrenceType}
                  onChange={(e) => setRecurrenceType(e.target.value as MaintenanceRecurrenceType)}
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-white"
                >
                  <option value="Calendar">Calendar</option>
                  <option value="Runtime">Runtime</option>
                </select>
              </label>
              <label className="block space-y-1 text-sm">
                <span className="text-slate-300">Work Order Priority</span>
                <select
                  value={workOrderPriority}
                  onChange={(e) => setWorkOrderPriority(e.target.value as WorkOrderPriority)}
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-white"
                >
                  <option value="Low">Low</option>
                  <option value="Medium">Medium</option>
                  <option value="High">High</option>
                  <option value="Emergency">Emergency</option>
                </select>
              </label>
            </div>

            {recurrenceType === "Calendar" ? (
              <div className="grid gap-4 rounded-lg border border-slate-800 bg-slate-950/60 p-4 sm:grid-cols-4">
                <label className="block space-y-1 text-xs">
                  <span className="text-slate-400">Frequency</span>
                  <select
                    value={frequency}
                    onChange={(e) => setFrequency(e.target.value as CalendarRecurrenceFrequency)}
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-2.5 py-2 text-sm text-white"
                  >
                    <option value="Daily">Daily</option>
                    <option value="Weekly">Weekly</option>
                    <option value="Monthly">Monthly</option>
                    <option value="Annual">Annual</option>
                  </select>
                </label>
                <label className="block space-y-1 text-xs">
                  <span className="text-slate-400">Interval</span>
                  <input
                    type="number"
                    min={1}
                    value={interval}
                    onChange={(e) => setInterval(Number(e.target.value) || 1)}
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-2.5 py-2 text-sm text-white"
                  />
                </label>
                <label className="block space-y-1 text-xs">
                  <span className="text-slate-400">Day of Month</span>
                  <input
                    type="number"
                    min={1}
                    max={31}
                    value={dayOfMonth}
                    onChange={(e) => setDayOfMonth(Number(e.target.value) || 1)}
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-2.5 py-2 text-sm text-white"
                  />
                </label>
                <label className="block space-y-1 text-xs">
                  <span className="text-slate-400">Time Zone</span>
                  <input
                    type="text"
                    value={timeZoneId}
                    onChange={(e) => setTimeZoneId(e.target.value)}
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-2.5 py-2 text-sm text-white"
                  />
                </label>
              </div>
            ) : (
              <div className="grid gap-4 rounded-lg border border-slate-800 bg-slate-950/60 p-4 sm:grid-cols-3">
                <label className="block space-y-1 text-xs">
                  <span className="text-slate-400">Meter Unit</span>
                  <select
                    value={meterUnit}
                    onChange={(e) => setMeterUnit(e.target.value as EquipmentMeterUnit)}
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-2.5 py-2 text-sm text-white"
                  >
                    <option value="OperatingHours">OperatingHours</option>
                    <option value="Cycles">Cycles</option>
                    <option value="Miles">Miles</option>
                    <option value="Kilometers">Kilometers</option>
                    <option value="UnitsProduced">UnitsProduced</option>
                  </select>
                </label>
                <label className="block space-y-1 text-xs">
                  <span className="text-slate-400">Threshold Interval</span>
                  <input
                    type="number"
                    min={1}
                    step="0.01"
                    value={thresholdInterval}
                    onChange={(e) => setThresholdInterval(Number(e.target.value) || 1)}
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-2.5 py-2 text-sm text-white"
                  />
                </label>
                <label className="block space-y-1 text-xs">
                  <span className="text-slate-400">Baseline Reading</span>
                  <input
                    type="number"
                    min={0}
                    step="0.01"
                    value={startingBaselineReading}
                    onChange={(e) => setStartingBaselineReading(Number(e.target.value) || 0)}
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-2.5 py-2 text-sm text-white"
                  />
                </label>
              </div>
            )}

            <div className="grid gap-4 sm:grid-cols-3">
              <label className="block space-y-1 text-sm">
                <span className="text-slate-300">Work Order Category</span>
                <select
                  value={workOrderCategory}
                  onChange={(e) => setWorkOrderCategory(e.target.value as WorkOrderCategory)}
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-white"
                >
                  <option value="General">General</option>
                  <option value="Mechanical">Mechanical</option>
                  <option value="Electrical">Electrical</option>
                  <option value="Hvac">HVAC</option>
                  <option value="Plumbing">Plumbing</option>
                  <option value="Safety">Safety</option>
                </select>
              </label>
              <label className="block space-y-1 text-sm">
                <span className="text-slate-300">Checklist</span>
                <select
                  value={checklistId}
                  onChange={(e) => setChecklistId(e.target.value)}
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-white"
                >
                  <option value="">None</option>
                  {checklists.map((cl) => (
                    <option key={cl.id} value={cl.id}>
                      {cl.name}
                    </option>
                  ))}
                </select>
              </label>
              <label className="block space-y-1 text-sm">
                <span className="text-slate-300">Technician Team</span>
                <select
                  value={teamId}
                  onChange={(e) => setTeamId(e.target.value)}
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-white"
                >
                  <option value="">Unassigned</option>
                  {teams.map((t) => (
                    <option key={t.id} value={t.id}>
                      {t.name}
                    </option>
                  ))}
                </select>
              </label>
            </div>

            <label className="block space-y-1 text-sm">
              <span className="text-slate-300">Safety Guidelines (optional)</span>
              <input
                type="text"
                placeholder="Lockout/Tagout required before servicing"
                value={safetyGuidelines}
                onChange={(e) => setSafetyGuidelines(e.target.value)}
                className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-white"
              />
            </label>

            <label className="flex items-center gap-2 text-sm text-slate-300">
              <input
                type="checkbox"
                checked={activateImmediately}
                onChange={(e) => setActivateImmediately(e.target.checked)}
                className="h-4 w-4 rounded border-slate-600 bg-slate-950"
              />
              Activate schedule immediately
            </label>

            <div className="flex justify-end gap-3 pt-2">
              <Link
                href="/maintenance-schedules"
                className="rounded-lg border border-slate-700 px-4 py-2 text-sm text-slate-300 hover:text-white"
              >
                Cancel
              </Link>
              <button
                type="submit"
                disabled={isSubmitting || !siteId}
                className="rounded-lg bg-cyan-500 px-5 py-2 text-sm font-semibold text-slate-950 hover:bg-cyan-400 disabled:opacity-50"
              >
                {isSubmitting ? "Creating..." : "Create Schedule"}
              </button>
            </div>
          </form>
        )}
      </div>
    </AuthGuard>
  );
}

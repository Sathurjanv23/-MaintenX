"use client";

import React, { useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { ApiClientError, apiClient } from "@/lib/api-client";
import type {
  AssetRepeatFailuresResponse,
  CostAnalyticsResponse,
  ExecutiveOverviewResponse,
  SlaAnalyticsResponse,
  WorkloadAnalyticsResponse,
} from "@/lib/analytics-types";
import type { SiteResponse } from "@/lib/facilities-types";
import type { WorkOrderPriority } from "@/lib/workorders-types";

const PRIORITIES: WorkOrderPriority[] = ["Low", "Medium", "High", "Emergency"];

function formatMetric(value?: number | null, suffix = ""): string {
  if (value === null || value === undefined) return "N/A";
  return `${value.toFixed(2)}${suffix}`;
}

export default function AnalyticsPage() {
  const { selectedWorkspace, effectivePermissions } = useWorkspace();
  const tenantId = selectedWorkspace?.tenantId ?? null;
  const canViewCosts = effectivePermissions.includes("tenant.audit.read");

  const [sites, setSites] = useState<SiteResponse[]>([]);
  const [siteId, setSiteId] = useState("");
  const [priority, setPriority] = useState<"" | WorkOrderPriority>("");

  const [overview, setOverview] = useState<ExecutiveOverviewResponse | null>(null);
  const [sla, setSla] = useState<SlaAnalyticsResponse | null>(null);
  const [costs, setCosts] = useState<CostAnalyticsResponse | null>(null);
  const [workload, setWorkload] = useState<WorkloadAnalyticsResponse | null>(null);
  const [repeatFailures, setRepeatFailures] = useState<AssetRepeatFailuresResponse | null>(null);

  const [loading, setLoading] = useState(false);
  const [exporting, setExporting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const requestVersionRef = useRef(0);

  const loadAnalytics = useCallback(async () => {
    const version = ++requestVersionRef.current;
    if (!tenantId) {
      setSites([]);
      setOverview(null);
      setSla(null);
      setCosts(null);
      setWorkload(null);
      setRepeatFailures(null);
      return;
    }

    setLoading(true);
    setError(null);
    const params = {
      siteId: siteId || undefined,
      priority: priority || undefined,
    };

    try {
      const [sitesRes, overviewRes, slaRes, workloadRes, assetsRes, costsRes] = await Promise.all([
        apiClient.listSites(tenantId, { page: 1, pageSize: 100 }),
        apiClient.getAnalyticsOverview(tenantId, params),
        apiClient.getAnalyticsSla(tenantId, params),
        apiClient.getAnalyticsWorkload(tenantId, params),
        apiClient.getAnalyticsRepeatFailures(tenantId, params),
        canViewCosts ? apiClient.getAnalyticsCosts(tenantId, params) : Promise.resolve(null),
      ]);

      if (requestVersionRef.current !== version) {
        return;
      }

      setSites(sitesRes.items);
      setOverview(overviewRes);
      setSla(slaRes);
      setWorkload(workloadRes);
      setRepeatFailures(assetsRes);
      setCosts(costsRes);
    } catch (err) {
      if (requestVersionRef.current !== version) {
        return;
      }
      setError(err instanceof ApiClientError ? err.message : "Failed to load executive analytics.");
    } finally {
      if (requestVersionRef.current === version) {
        setLoading(false);
      }
    }
  }, [tenantId, siteId, priority, canViewCosts]);

  useEffect(() => {
    setSites([]);
    setOverview(null);
    setSla(null);
    setCosts(null);
    setWorkload(null);
    setRepeatFailures(null);
    setError(null);
    void loadAnalytics();
  }, [loadAnalytics]);

  const handleExportCsv = async () => {
    if (!tenantId || !canViewCosts) return;
    setExporting(true);
    setError(null);
    try {
      const csv = await apiClient.exportAnalyticsCsv(tenantId, {
        siteId: siteId || undefined,
        priority: priority || undefined,
      });
      const blob = new Blob([csv], { type: "text/csv;charset=utf-8;" });
      const url = URL.createObjectURL(blob);
      const link = document.createElement("a");
      link.href = url;
      link.setAttribute("download", "maintenx-work-orders-analytics.csv");
      document.body.appendChild(link);
      link.click();
      document.body.removeChild(link);
      URL.revokeObjectURL(url);
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to export CSV.");
    } finally {
      setExporting(false);
    }
  };

  const handleExportCompliance = async (format: "xlsx" | "pdf") => {
    if (!tenantId || !canViewCosts) return;
    setExporting(true);
    setError(null);
    try {
      const blob =
        format === "xlsx"
          ? await apiClient.exportComplianceXlsx(tenantId)
          : await apiClient.exportCompliancePdf(tenantId);
      const url = URL.createObjectURL(blob);
      const link = document.createElement("a");
      link.href = url;
      link.setAttribute("download", `maintenx-compliance-report.${format}`);
      document.body.appendChild(link);
      link.click();
      document.body.removeChild(link);
      URL.revokeObjectURL(url);
    } catch (err) {
      setError(
        err instanceof ApiClientError
          ? err.message
          : `Failed to export ${format.toUpperCase()} report.`
      );
    } finally {
      setExporting(false);
    }
  };

  return (
    <AuthGuard>
      <main className="mx-auto max-w-6xl space-y-6 px-6 py-8">
        <div className="flex flex-wrap items-center justify-between gap-4">
          <div>
            <h1 className="text-2xl font-semibold text-white">Executive SLA &amp; Cost Analytics</h1>
            <p className="text-sm text-slate-400">
              {selectedWorkspace
                ? `${selectedWorkspace.tenantDisplayName} · Last 30 days`
                : "Select a workspace to inspect operational analytics."}
            </p>
          </div>
          {tenantId && canViewCosts ? (
            <div className="flex flex-wrap items-center gap-2">
              <button
                type="button"
                disabled={exporting || loading}
                onClick={handleExportCsv}
                className="rounded-md bg-sky-600 px-4 py-2 text-sm font-medium text-white transition hover:bg-sky-500 disabled:opacity-50"
              >
                {exporting ? "Exporting..." : "Export CSV"}
              </button>
              <button
                type="button"
                disabled={exporting || loading}
                onClick={() => void handleExportCompliance("xlsx")}
                className="rounded-md bg-emerald-600 px-4 py-2 text-sm font-medium text-white transition hover:bg-emerald-500 disabled:opacity-50"
              >
                Export Excel (.xlsx)
              </button>
              <button
                type="button"
                disabled={exporting || loading}
                onClick={() => void handleExportCompliance("pdf")}
                className="rounded-md bg-indigo-600 px-4 py-2 text-sm font-medium text-white transition hover:bg-indigo-500 disabled:opacity-50"
              >
                Export PDF
              </button>
            </div>
          ) : null}
        </div>

        {error ? (
          <div className="rounded-md border border-rose-700 bg-rose-950/60 px-4 py-3 text-sm text-rose-200">
            {error}
          </div>
        ) : null}

        {!tenantId ? (
          <div className="rounded-lg border border-slate-800 bg-slate-900/60 p-6 text-sm text-slate-300">
            Please select a workspace from{" "}
            <Link href="/workspaces" className="text-sky-400 underline">
              Workspaces
            </Link>{" "}
            to view analytics.
          </div>
        ) : (
          <>
            <div className="flex flex-wrap items-center gap-4 rounded-lg border border-slate-800 bg-slate-900/60 p-4">
              <label className="flex flex-col gap-1 text-xs text-slate-300">
                <span>Site</span>
                <select
                  aria-label="Filter by site"
                  value={siteId}
                  onChange={(e) => setSiteId(e.target.value)}
                  className="rounded-md border border-slate-700 bg-slate-950 px-3 py-1.5 text-sm text-white"
                >
                  <option value="">All Authorized Sites</option>
                  {sites.map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.code} — {s.name}
                    </option>
                  ))}
                </select>
              </label>

              <label className="flex flex-col gap-1 text-xs text-slate-300">
                <span>Priority</span>
                <select
                  aria-label="Filter by priority"
                  value={priority}
                  onChange={(e) => setPriority(e.target.value as "" | WorkOrderPriority)}
                  className="rounded-md border border-slate-700 bg-slate-950 px-3 py-1.5 text-sm text-white"
                >
                  <option value="">All Priorities</option>
                  {PRIORITIES.map((p) => (
                    <option key={p} value={p}>
                      {p}
                    </option>
                  ))}
                </select>
              </label>
            </div>

            {loading ? (
              <p className="text-sm text-slate-400">Loading executive analytics...</p>
            ) : overview ? (
              <>
                <section aria-label="KPI Summary" className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
                  <div className="rounded-lg border border-slate-800 bg-slate-900/70 p-4">
                    <p className="text-xs uppercase text-slate-400">Total Work Orders</p>
                    <p className="mt-1 text-2xl font-semibold text-white">{overview.totalWorkOrders}</p>
                    <p className="mt-1 text-xs text-slate-400">
                      {overview.preventiveWorkOrders} PM · {overview.reactiveWorkOrders} Reactive
                    </p>
                  </div>
                  <div className="rounded-lg border border-slate-800 bg-slate-900/70 p-4">
                    <p className="text-xs uppercase text-slate-400">SLA Compliance</p>
                    <p className="mt-1 text-2xl font-semibold text-sky-400">
                      {formatMetric(overview.slaCompliancePercent, "%")}
                    </p>
                    <p className="mt-1 text-xs text-rose-300">
                      {overview.overdueOpenWorkOrders} open overdue
                    </p>
                  </div>
                  <div className="rounded-lg border border-slate-800 bg-slate-900/70 p-4">
                    <p className="text-xs uppercase text-slate-400">Mean Time to Resolve</p>
                    <p className="mt-1 text-2xl font-semibold text-white">
                      {formatMetric(overview.meanTimeToResolutionHours, " h")}
                    </p>
                    <p className="mt-1 text-xs text-slate-400">
                      First response: {formatMetric(overview.meanFirstResponseHours, " h")}
                    </p>
                  </div>
                  <div className="rounded-lg border border-slate-800 bg-slate-900/70 p-4">
                    <p className="text-xs uppercase text-slate-400">PM Completion</p>
                    <p className="mt-1 text-2xl font-semibold text-emerald-400">
                      {formatMetric(overview.preventiveCompletionPercent, "%")}
                    </p>
                    <p className="mt-1 text-xs text-slate-400">
                      {overview.completedOrClosedWorkOrders} completed · {overview.cancelledWorkOrders} cancelled
                    </p>
                  </div>
                </section>

                {sla ? (
                  <section className="rounded-lg border border-slate-800 bg-slate-900/60 p-4">
                    <h2 className="mb-3 text-base font-semibold text-white">SLA Breakdown by Priority</h2>
                    <div className="overflow-x-auto">
                      <table className="w-full text-left text-sm">
                        <thead>
                          <tr className="border-b border-slate-800 text-xs uppercase text-slate-400">
                            <th className="py-2 pr-4">Priority</th>
                            <th className="px-3 py-2">Evaluated</th>
                            <th className="px-3 py-2">Met</th>
                            <th className="px-3 py-2">Breached</th>
                            <th className="px-3 py-2">Open Overdue</th>
                            <th className="px-3 py-2">Compliance</th>
                          </tr>
                        </thead>
                        <tbody>
                          {sla.byPriority.map((row) => (
                            <tr key={row.priority} className="border-b border-slate-800/60">
                              <td className="py-2 pr-4 font-medium text-slate-200">{row.priority}</td>
                              <td className="px-3 py-2 text-slate-300">{row.evaluatedCount}</td>
                              <td className="px-3 py-2 text-emerald-300">{row.metCount}</td>
                              <td className="px-3 py-2 text-rose-300">{row.breachedCount}</td>
                              <td className="px-3 py-2 text-amber-300">{row.openOverdueCount}</td>
                              <td className="px-3 py-2 text-slate-200">
                                {formatMetric(row.compliancePercent, "%")}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </section>
                ) : null}

                {canViewCosts && costs ? (
                  <section className="rounded-lg border border-slate-800 bg-slate-900/60 p-4">
                    <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
                      <h2 className="text-base font-semibold text-white">
                        Recorded Cost Summary ({costs.totalRecordedCost.toFixed(2)})
                      </h2>
                      <span className="text-xs text-slate-400">{costs.currencyNotice}</span>
                    </div>
                    <p className="mb-3 text-xs text-slate-400">{costs.costDataSourceNotice}</p>
                    <div className="overflow-x-auto">
                      <table className="w-full text-left text-sm">
                        <thead>
                          <tr className="border-b border-slate-800 text-xs uppercase text-slate-400">
                            <th className="py-2 pr-4">Site</th>
                            <th className="px-3 py-2">Work Orders</th>
                            <th className="px-3 py-2">Labor Min</th>
                            <th className="px-3 py-2">Labor Cost</th>
                            <th className="px-3 py-2">Parts Cost</th>
                            <th className="px-3 py-2">Total Recorded</th>
                          </tr>
                        </thead>
                        <tbody>
                          {costs.bySite.map((site) => (
                            <tr key={site.siteId} className="border-b border-slate-800/60">
                              <td className="py-2 pr-4 font-medium text-slate-200">
                                {site.siteCode} — {site.siteName}
                              </td>
                              <td className="px-3 py-2 text-slate-300">{site.workOrderCount}</td>
                              <td className="px-3 py-2 text-slate-300">{site.totalLaborMinutes}</td>
                              <td className="px-3 py-2 text-slate-300">{site.totalLaborCost.toFixed(2)}</td>
                              <td className="px-3 py-2 text-slate-300">{site.totalPartsCost.toFixed(2)}</td>
                              <td className="px-3 py-2 font-semibold text-white">
                                {site.totalRecordedCost.toFixed(2)}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </section>
                ) : null}

                {repeatFailures && repeatFailures.topAssets.length > 0 ? (
                  <section className="rounded-lg border border-slate-800 bg-slate-900/60 p-4">
                    <h2 className="mb-3 text-base font-semibold text-white">Top Repeat Failure Assets</h2>
                    <div className="overflow-x-auto">
                      <table className="w-full text-left text-sm">
                        <thead>
                          <tr className="border-b border-slate-800 text-xs uppercase text-slate-400">
                            <th className="py-2 pr-4">Asset</th>
                            <th className="px-3 py-2">Reactive Tickets</th>
                            <th className="px-3 py-2">Total Tickets</th>
                            <th className="px-3 py-2">Recorded Cost</th>
                          </tr>
                        </thead>
                        <tbody>
                          {repeatFailures.topAssets.map((asset) => (
                            <tr key={asset.assetId} className="border-b border-slate-800/60">
                              <td className="py-2 pr-4 font-medium text-slate-200">
                                <Link href={`/assets/${asset.assetId}`} className="text-sky-400 hover:underline">
                                  {asset.assetTag} — {asset.assetName}
                                </Link>
                              </td>
                              <td className="px-3 py-2 text-rose-300">{asset.reactiveWorkOrderCount}</td>
                              <td className="px-3 py-2 text-slate-300">{asset.totalWorkOrderCount}</td>
                              <td className="px-3 py-2 text-slate-200">{asset.totalRecordedCost.toFixed(2)}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </section>
                ) : null}

                {workload ? (
                  <section className="rounded-lg border border-slate-800 bg-slate-900/60 p-4">
                    <h2 className="mb-2 text-base font-semibold text-white">
                      Technician Workload (Unassigned active: {workload.unassignedActiveCount})
                    </h2>
                    {workload.technicians.length === 0 ? (
                      <p className="text-sm text-slate-400">No technician assignments in range.</p>
                    ) : (
                      <div className="overflow-x-auto">
                        <table className="w-full text-left text-sm">
                          <thead>
                            <tr className="border-b border-slate-800 text-xs uppercase text-slate-400">
                              <th className="py-2 pr-4">Technician ID</th>
                              <th className="px-3 py-2">Active</th>
                              <th className="px-3 py-2">In Progress</th>
                              <th className="px-3 py-2">Completed</th>
                              <th className="px-3 py-2">Overdue</th>
                              <th className="px-3 py-2">Labor Min</th>
                            </tr>
                          </thead>
                          <tbody>
                            {workload.technicians.map((t) => (
                              <tr key={t.technicianUserId} className="border-b border-slate-800/60">
                                <td className="py-2 pr-4 font-mono text-xs text-slate-300">{t.technicianUserId}</td>
                                <td className="px-3 py-2 text-slate-200">{t.assignedActiveCount}</td>
                                <td className="px-3 py-2 text-sky-300">{t.inProgressCount}</td>
                                <td className="px-3 py-2 text-emerald-300">{t.completedInRangeCount}</td>
                                <td className="px-3 py-2 text-rose-300">{t.overdueActiveCount}</td>
                                <td className="px-3 py-2 text-slate-300">{t.totalLaborMinutes}</td>
                              </tr>
                            ))}
                          </tbody>
                        </table>
                      </div>
                    )}
                  </section>
                ) : null}
              </>
            ) : null}
          </>
        )}
      </main>
    </AuthGuard>
  );
}

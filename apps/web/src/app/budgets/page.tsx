"use client";

import React, { useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { ApiClientError, apiClient } from "@/lib/api-client";
import type { BudgetPeriodType, BudgetSummaryDto } from "@/lib/budgets-types";
import type { SiteResponse } from "@/lib/facilities-types";

const PERIOD_TYPES: BudgetPeriodType[] = ["Monthly", "Quarterly", "Annual", "Custom"];

function formatMoney(currency: string, amount: number): string {
  return `${currency} ${amount.toFixed(2)}`;
}

export default function BudgetsPage() {
  const { selectedWorkspace, effectivePermissions } = useWorkspace();
  const tenantId = selectedWorkspace?.tenantId ?? null;
  const canRead = effectivePermissions.includes("tenant.budgets.read");
  const canManage = effectivePermissions.includes("tenant.budgets.manage");
  const canApprove = effectivePermissions.includes("tenant.budgets.approve");

  const [sites, setSites] = useState<SiteResponse[]>([]);
  const [budgets, setBudgets] = useState<BudgetSummaryDto[]>([]);
  const [siteFilter, setSiteFilter] = useState("");
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [statusMsg, setStatusMsg] = useState<string | null>(null);

  const [code, setCode] = useState("");
  const [name, setName] = useState("");
  const [siteId, setSiteId] = useState("");
  const [costCenter, setCostCenter] = useState("");
  const [periodType, setPeriodType] = useState<BudgetPeriodType>("Quarterly");
  const [periodStart, setPeriodStart] = useState("2026-10-01");
  const [periodEnd, setPeriodEnd] = useState("2027-01-01");
  const [currencyCode, setCurrencyCode] = useState("USD");
  const [targetAmount, setTargetAmount] = useState("10000");

  const requestVersionRef = useRef(0);

  const loadBudgets = useCallback(async () => {
    const version = ++requestVersionRef.current;
    if (!tenantId || !canRead) {
      setSites([]);
      setBudgets([]);
      return;
    }

    setLoading(true);
    setError(null);
    try {
      const [sitesRes, budgetsRes] = await Promise.all([
        apiClient.listSites(tenantId),
        apiClient.listBudgets(tenantId, siteFilter || undefined),
      ]);
      if (requestVersionRef.current !== version) return;
      setSites(sitesRes.items);
      setBudgets(budgetsRes.items);
    } catch (err) {
      if (requestVersionRef.current !== version) return;
      setError(err instanceof ApiClientError ? err.message : "Failed to load budgets.");
    } finally {
      if (requestVersionRef.current === version) {
        setLoading(false);
      }
    }
  }, [tenantId, canRead, siteFilter]);

  useEffect(() => {
    setSiteFilter("");
    setSites([]);
    setBudgets([]);
    setError(null);
    setStatusMsg(null);
  }, [tenantId]);

  useEffect(() => {
    void loadBudgets();
  }, [loadBudgets]);

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId) return;
    setError(null);
    setStatusMsg(null);
    try {
      await apiClient.createBudget(tenantId, {
        code: code.trim(),
        name: name.trim(),
        siteId: siteId || null,
        costCenter: costCenter.trim() || null,
        periodType,
        periodStartUtc: `${periodStart}T00:00:00Z`,
        periodEndUtc: `${periodEnd}T00:00:00Z`,
        currencyCode: currencyCode.trim().toUpperCase(),
        targetAmount: Number(targetAmount),
      });
      setCode("");
      setName("");
      setStatusMsg("Budget created in Draft status.");
      await loadBudgets();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to create budget.");
    }
  };

  const handleActivate = async (b: BudgetSummaryDto) => {
    if (!tenantId) return;
    setError(null);
    setStatusMsg(null);
    try {
      await apiClient.activateBudget(tenantId, b.id, {
        reason: "Approved from web workspace",
        expectedVersion: b.version,
      });
      setStatusMsg(`Budget ${b.code} activated.`);
      await loadBudgets();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to activate budget.");
    }
  };

  const overBudgetCount = budgets.filter((b) => b.direction === "OverBudget").length;

  return (
    <AuthGuard>
      <main className="mx-auto max-w-6xl space-y-6 px-6 py-8">
        <div className="flex flex-wrap items-center justify-between gap-4">
          <div>
            <h1 className="text-2xl font-semibold text-white">Maintenance Budgets</h1>
            <p className="text-sm text-slate-400">
              {selectedWorkspace
                ? `Workspace: ${selectedWorkspace.tenantDisplayName} (${selectedWorkspace.role})`
                : "Select a workspace to manage maintenance budgets."}
            </p>
          </div>
          <div className="flex items-center gap-3">
            <select
              aria-label="Filter by Site"
              value={siteFilter}
              onChange={(e) => setSiteFilter(e.target.value)}
              className="rounded-lg border border-slate-700 bg-slate-900 px-3 py-2 text-sm text-slate-100"
            >
              <option value="">All Authorized Sites</option>
              {sites.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.code} — {s.name}
                </option>
              ))}
            </select>
            <Link
              href="/analytics"
              className="rounded-lg border border-slate-700 px-3 py-2 text-sm text-slate-200 hover:bg-slate-800"
            >
              Analytics
            </Link>
          </div>
        </div>

        {!canRead && selectedWorkspace && (
          <div className="rounded-lg border border-amber-500/40 bg-amber-950/40 px-4 py-3 text-sm text-amber-200">
            Your role does not have permission to view maintenance budgets.
          </div>
        )}

        {error && (
          <div role="alert" className="rounded-lg border border-rose-500/40 bg-rose-950/50 px-4 py-3 text-sm text-rose-200">
            {error}
          </div>
        )}
        {statusMsg && (
          <div className="rounded-lg border border-emerald-500/40 bg-emerald-950/50 px-4 py-3 text-sm text-emerald-200">
            {statusMsg}
          </div>
        )}

        {canRead && (
          <>
            <section className="grid grid-cols-1 gap-4 sm:grid-cols-3">
              <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-4">
                <div className="text-xs uppercase text-slate-400">Tracked Budgets</div>
                <div className="mt-1 text-2xl font-semibold text-white">{budgets.length}</div>
              </div>
              <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-4">
                <div className="text-xs uppercase text-slate-400">Active</div>
                <div className="mt-1 text-2xl font-semibold text-emerald-300">
                  {budgets.filter((b) => b.status === "Active").length}
                </div>
              </div>
              <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-4">
                <div className="text-xs uppercase text-slate-400">Over Budget</div>
                <div className="mt-1 text-2xl font-semibold text-rose-300">{overBudgetCount}</div>
              </div>
            </section>

            <section className="rounded-xl border border-slate-800 bg-slate-900/60 p-5">
              <div className="mb-3 flex items-center justify-between">
                <h2 className="text-lg font-medium text-white">Budget Targets &amp; Variance</h2>
                {loading && <span className="text-xs text-slate-400">Loading...</span>}
              </div>
              <div className="overflow-x-auto">
                <table className="w-full text-left text-sm">
                  <thead className="border-b border-slate-800 text-xs uppercase text-slate-400">
                    <tr>
                      <th className="py-2 pr-4">Code</th>
                      <th className="py-2 pr-4">Name</th>
                      <th className="py-2 pr-4">Scope</th>
                      <th className="py-2 pr-4">Target</th>
                      <th className="py-2 pr-4">Actual</th>
                      <th className="py-2 pr-4">Committed</th>
                      <th className="py-2 pr-4">Utilization</th>
                      <th className="py-2 pr-4">Status</th>
                      <th className="py-2">Actions</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-800/70 text-slate-200">
                    {budgets.length === 0 ? (
                      <tr>
                        <td colSpan={9} className="py-4 text-center text-slate-400">
                          No maintenance budgets defined yet.
                        </td>
                      </tr>
                    ) : (
                      budgets.map((b) => (
                        <tr key={b.id}>
                          <td className="py-2 pr-4 font-mono text-xs">{b.code}</td>
                          <td className="py-2 pr-4">{b.name}</td>
                          <td className="py-2 pr-4 text-xs text-slate-300">
                            {b.siteCode ?? "Tenant-Wide"}
                            {b.category ? ` · ${b.category}` : ""}
                          </td>
                          <td className="py-2 pr-4">{formatMoney(b.currencyCode, b.targetAmount)}</td>
                          <td className="py-2 pr-4">{formatMoney(b.currencyCode, b.actualAmount)}</td>
                          <td className="py-2 pr-4">{formatMoney(b.currencyCode, b.committedAmount)}</td>
                          <td className="py-2 pr-4">
                            {b.utilizationPercent !== null && b.utilizationPercent !== undefined
                              ? `${b.utilizationPercent.toFixed(1)}%`
                              : "N/A (Zero Target)"}
                          </td>
                          <td className="py-2 pr-4">
                            <span className="rounded-full bg-slate-800 px-2 py-0.5 text-xs">
                              {b.status} · {b.direction}
                            </span>
                          </td>
                          <td className="py-2">
                            {canApprove && b.status === "Draft" && (
                              <button
                                type="button"
                                onClick={() => void handleActivate(b)}
                                className="rounded bg-emerald-600 px-2.5 py-1 text-xs font-medium text-white hover:bg-emerald-500"
                              >
                                Activate
                              </button>
                            )}
                          </td>
                        </tr>
                      ))
                    )}
                  </tbody>
                </table>
              </div>
            </section>

            {canManage && (
              <form onSubmit={handleCreate} className="space-y-3 rounded-xl border border-slate-800 bg-slate-900/60 p-5">
                <h2 className="text-base font-medium text-white">Create Budget Target</h2>
                <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
                  <input
                    required
                    placeholder="Budget Code (e.g. FY26-Q4)"
                    value={code}
                    onChange={(e) => setCode(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <input
                    required
                    placeholder="Budget Name"
                    value={name}
                    onChange={(e) => setName(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <select
                    value={siteId}
                    onChange={(e) => setSiteId(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  >
                    <option value="">Tenant-Wide</option>
                    {sites.map((s) => (
                      <option key={s.id} value={s.id}>
                        {s.code} — {s.name}
                      </option>
                    ))}
                  </select>
                  <select
                    value={periodType}
                    onChange={(e) => setPeriodType(e.target.value as BudgetPeriodType)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  >
                    {PERIOD_TYPES.map((p) => (
                      <option key={p} value={p}>{p}</option>
                    ))}
                  </select>
                  <input
                    required
                    type="date"
                    value={periodStart}
                    onChange={(e) => setPeriodStart(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <input
                    required
                    type="date"
                    value={periodEnd}
                    onChange={(e) => setPeriodEnd(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <input
                    required
                    placeholder="Currency (USD)"
                    maxLength={3}
                    value={currencyCode}
                    onChange={(e) => setCurrencyCode(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <input
                    required
                    type="number"
                    step="0.01"
                    min="0"
                    placeholder="Target Amount"
                    value={targetAmount}
                    onChange={(e) => setTargetAmount(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <input
                    placeholder="Cost Center (optional)"
                    value={costCenter}
                    onChange={(e) => setCostCenter(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                </div>
                <button type="submit" className="rounded-lg bg-sky-600 px-4 py-2 text-sm font-medium text-white hover:bg-sky-500">
                  Create Budget
                </button>
              </form>
            )}
          </>
        )}
      </main>
    </AuthGuard>
  );
}

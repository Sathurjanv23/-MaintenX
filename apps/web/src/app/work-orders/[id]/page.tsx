"use client";

import React, { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useParams } from "next/navigation";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { ApiClientError, apiClient } from "@/lib/api-client";
import type {
  WorkOrderChecklistResponse,
  WorkOrderHistoryResponse,
  WorkOrderResponse,
  WorkOrderSafetyStatusResponse,
} from "@/lib/workorders-types";

export default function WorkOrderDetailPage() {
  const params = useParams<{ id: string }>();
  const workOrderId = params?.id ?? "";
  const { selectedWorkspace, effectivePermissions } = useWorkspace();
  const tenantId = selectedWorkspace?.tenantId ?? null;

  const canAssign = effectivePermissions.includes("tenant.workorders.assign");
  const canManage = effectivePermissions.includes("tenant.workorders.manage");
  const canComplete = effectivePermissions.includes("tenant.workorders.complete");
  const canVerify = effectivePermissions.includes("tenant.workorders.verify");

  const [workOrder, setWorkOrder] = useState<WorkOrderResponse | null>(null);
  const [checklist, setChecklist] = useState<WorkOrderChecklistResponse | null>(null);
  const [safetyStatus, setSafetyStatus] = useState<WorkOrderSafetyStatusResponse | null>(null);
  const [history, setHistory] = useState<WorkOrderHistoryResponse[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [assigneeId, setAssigneeId] = useState("");
  const [resolutionSummary, setResolutionSummary] = useState("");
  const [laborMinutes, setLaborMinutes] = useState("60");
  const [laborCost, setLaborCost] = useState("0");
  const [partsCost, setPartsCost] = useState("0");
  const [actionNotes, setActionNotes] = useState("");

  const loadWorkOrder = useCallback(async () => {
    if (!tenantId || !workOrderId) return;
    setLoading(true);
    setError(null);
    try {
      const [wo, hist, chk, saf] = await Promise.all([
        apiClient.getWorkOrder(tenantId, workOrderId),
        apiClient.getWorkOrderHistory(tenantId, workOrderId, 1, 50),
        apiClient.getWorkOrderChecklist(tenantId, workOrderId).catch(() => null),
        apiClient.getWorkOrderSafetyStatus(tenantId, workOrderId).catch(() => null),
      ]);
      setWorkOrder(wo);
      setHistory(hist.items);
      setChecklist(chk);
      setSafetyStatus(saf);
    } catch (err) {
      setWorkOrder(null);
      setChecklist(null);
      setSafetyStatus(null);
      setHistory([]);
      setError(err instanceof ApiClientError ? err.message : "Failed to load work order.");
    } finally {
      setLoading(false);
    }
  }, [tenantId, workOrderId]);

  useEffect(() => {
    setWorkOrder(null);
    setChecklist(null);
    setSafetyStatus(null);
    setHistory([]);
    if (tenantId && workOrderId) {
      void loadWorkOrder();
    }
  }, [tenantId, workOrderId, loadWorkOrder]);

  const runAction = async (fn: () => Promise<WorkOrderResponse>) => {
    setError(null);
    try {
      await fn();
      setActionNotes("");
      await loadWorkOrder();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Work order action failed.");
    }
  };

  return (
    <AuthGuard>
      <main className="mx-auto max-w-5xl space-y-6 px-6 py-8">
        <div>
          <Link href="/work-orders" className="text-sm text-sky-400 hover:underline">
            ← Back to Work Orders
          </Link>
        </div>

        {error && (
          <div role="alert" className="rounded-md border border-rose-500/40 bg-rose-950/50 px-4 py-3 text-sm text-rose-200">
            {error}
          </div>
        )}

        {loading || !workOrder ? (
          <div className="rounded-lg border border-slate-800 bg-slate-900/60 p-6 text-sm text-slate-400">
            {loading ? "Loading work order..." : "Work order not available."}
          </div>
        ) : (
          <>
            <section className="rounded-lg border border-slate-800 bg-slate-900/60 p-6">
              <div className="flex flex-wrap items-start justify-between gap-4">
                <div>
                  <span className="font-mono text-xs text-sky-400">{workOrder.referenceNumber}</span>
                  <h1 className="text-2xl font-semibold text-white">{workOrder.title}</h1>
                  <p className="mt-1 text-sm text-slate-300">{workOrder.description}</p>
                </div>
                <div className="flex gap-2 text-xs font-medium">
                  <span className="rounded-full border border-slate-700 bg-slate-800 px-3 py-1 text-white">
                    Status: {workOrder.status}
                  </span>
                  <span className="rounded-full border border-slate-700 bg-slate-800 px-3 py-1 text-amber-300">
                    Priority: {workOrder.priority}
                  </span>
                </div>
              </div>

              <dl className="mt-6 grid gap-4 text-sm sm:grid-cols-2 lg:grid-cols-4">
                <div>
                  <dt className="text-slate-400">Site</dt>
                  <dd className="text-white">
                    {workOrder.siteCode} — {workOrder.siteName}
                  </dd>
                </div>
                <div>
                  <dt className="text-slate-400">Asset</dt>
                  <dd className="text-white">
                    {workOrder.assetTag ? `${workOrder.assetTag} — ${workOrder.assetName}` : "None"}
                  </dd>
                </div>
                <div>
                  <dt className="text-slate-400">Labor / Parts</dt>
                  <dd className="text-white">
                    {workOrder.laborMinutes} min · \${workOrder.laborCost} labor · \${workOrder.partsCost} parts
                  </dd>
                </div>
                <div>
                  <dt className="text-slate-400">Version</dt>
                  <dd className="text-white">v{workOrder.version}</dd>
                </div>
              </dl>
            </section>

            <section className="space-y-4 rounded-lg border border-slate-800 bg-slate-900/60 p-6">
              <h2 className="text-lg font-medium text-white">Workflow Actions</h2>

              {canAssign && tenantId && (
                <div className="flex flex-wrap items-center gap-2">
                  <input
                    type="text"
                    placeholder="Technician User ID (UUID)"
                    value={assigneeId}
                    onChange={(e) => setAssigneeId(e.target.value)}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-1.5 text-sm text-white"
                  />
                  <button
                    type="button"
                    onClick={() =>
                      runAction(() =>
                        apiClient.assignWorkOrder(tenantId, workOrder.id, {
                          assigneeUserId: assigneeId.trim(),
                          expectedVersion: workOrder.version,
                        })
                      )
                    }
                    className="rounded-md bg-slate-800 px-3 py-1.5 text-sm text-white hover:bg-slate-700"
                  >
                    Assign Technician
                  </button>
                </div>
              )}

              {canComplete && tenantId && workOrder.status === "Assigned" && (
                <button
                  type="button"
                  onClick={() => runAction(() => apiClient.startWorkOrder(tenantId, workOrder.id, workOrder.version))}
                  className="rounded-md bg-sky-600 px-3 py-1.5 text-sm font-medium text-white hover:bg-sky-500"
                >
                  Start Work
                </button>
              )}

              {safetyStatus?.requiresAcknowledgement && tenantId && (
                <div className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-amber-500/40 bg-amber-500/10 p-4">
                  <div className="space-y-1">
                    <div className="text-xs font-semibold uppercase tracking-wider text-amber-300">
                      Safety Guidelines
                    </div>
                    <p className="text-sm text-amber-100">{safetyStatus.safetyGuidelines}</p>
                  </div>
                  {safetyStatus.currentUserAcknowledged ? (
                    <span className="rounded-full border border-emerald-500/40 bg-emerald-500/15 px-3 py-1 text-xs font-medium text-emerald-300">
                      Safety Acknowledged
                    </span>
                  ) : (
                    canComplete &&
                    workOrder.status !== "Closed" &&
                    workOrder.status !== "Cancelled" && (
                      <button
                        type="button"
                        onClick={async () => {
                          setError(null);
                          try {
                            await apiClient.acknowledgeWorkOrderSafety(tenantId, workOrder.id, {
                              isConfirmed: true,
                              expectedSafetyHash: safetyStatus.safetySnapshotHash,
                            });
                            await loadWorkOrder();
                          } catch (err) {
                            setError(err instanceof ApiClientError ? err.message : "Failed to acknowledge safety guidelines.");
                          }
                        }}
                        className="rounded-md bg-amber-500 px-3 py-1.5 text-xs font-semibold text-slate-950 hover:bg-amber-400"
                      >
                        Acknowledge Safety Guidelines
                      </button>
                    )
                  )}
                </div>
              )}

              {checklist?.hasChecklist && tenantId && (
                <div className="space-y-2 rounded-lg border border-slate-800 bg-slate-950/60 p-4">
                  <div className="flex items-center justify-between">
                    <h3 className="text-sm font-semibold text-white">
                      Checklist: {checklist.checklistName ?? "Attached Checklist"}
                    </h3>
                    <span className="text-xs text-slate-400">
                      {checklist.allRequiredCompleted ? "Required items complete" : "Required items pending"}
                    </span>
                  </div>
                  <ul className="space-y-2">
                    {checklist.items.map((item) => (
                      <li key={item.checklistItemKey} className="flex items-start justify-between gap-3 text-sm">
                        <label className="flex items-start gap-2 text-slate-200">
                          <input
                            type="checkbox"
                            checked={item.isCompleted}
                            disabled={
                              !canComplete ||
                              workOrder.status === "Closed" ||
                              workOrder.status === "Cancelled" ||
                              workOrder.status === "PendingVerification"
                            }
                            onChange={async (e) => {
                              setError(null);
                              try {
                                await apiClient.upsertWorkOrderChecklistItem(tenantId, workOrder.id, {
                                  checklistItemKey: item.checklistItemKey,
                                  isCompleted: e.target.checked,
                                  expectedVersion: item.version ?? 0,
                                });
                                await loadWorkOrder();
                              } catch (err) {
                                setError(err instanceof ApiClientError ? err.message : "Failed to update checklist item.");
                              }
                            }}
                            className="mt-1 h-4 w-4 rounded border-slate-600 bg-slate-900"
                          />
                          <span>
                            {item.title}
                            {item.isRequired && <span className="ml-1 text-xs text-rose-400">(Required)</span>}
                            {item.instructions && (
                              <span className="block text-xs text-slate-400">{item.instructions}</span>
                            )}
                          </span>
                        </label>
                      </li>
                    ))}
                  </ul>
                </div>
              )}

              {canComplete && tenantId && workOrder.status === "InProgress" && (
                <div className="grid gap-2 sm:grid-cols-4">
                  <input
                    type="text"
                    placeholder="Resolution summary"
                    value={resolutionSummary}
                    onChange={(e) => setResolutionSummary(e.target.value)}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-1.5 text-sm text-white sm:col-span-2"
                  />
                  <input
                    type="number"
                    placeholder="Labor min"
                    value={laborMinutes}
                    onChange={(e) => setLaborMinutes(e.target.value)}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-1.5 text-sm text-white"
                  />
                  <button
                    type="button"
                    onClick={() =>
                      runAction(() =>
                        apiClient.completeWorkOrder(tenantId, workOrder.id, {
                          resolutionSummary,
                          laborMinutes: Number(laborMinutes) || 0,
                          laborCost: Number(laborCost) || 0,
                          partsCost: Number(partsCost) || 0,
                          expectedVersion: workOrder.version,
                        })
                      )
                    }
                    className="rounded-md bg-emerald-600 px-3 py-1.5 text-sm font-medium text-white hover:bg-emerald-500"
                  >
                    Submit Resolution
                  </button>
                </div>
              )}

              {(canVerify || canManage) && tenantId && (
                <div className="flex flex-wrap items-center gap-2">
                  <input
                    type="text"
                    placeholder="Verification / cancel notes"
                    value={actionNotes}
                    onChange={(e) => setActionNotes(e.target.value)}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-1.5 text-sm text-white"
                  />
                  {canVerify && workOrder.status === "PendingVerification" && (
                    <button
                      type="button"
                      onClick={() =>
                        runAction(() =>
                          apiClient.verifyWorkOrder(tenantId, workOrder.id, {
                            expectedVersion: workOrder.version,
                            verificationNotes: actionNotes.trim() || null,
                          })
                        )
                      }
                      className="rounded-md bg-sky-600 px-3 py-1.5 text-sm font-medium text-white hover:bg-sky-500"
                    >
                      Verify & Close
                    </button>
                  )}
                  {canManage && workOrder.status !== "Closed" && workOrder.status !== "Cancelled" && (
                    <button
                      type="button"
                      onClick={() =>
                        runAction(() =>
                          apiClient.cancelWorkOrder(
                            tenantId,
                            workOrder.id,
                            workOrder.version,
                            actionNotes.trim() || "Cancelled by manager"
                          )
                        )
                      }
                      className="rounded-md border border-rose-500/40 bg-rose-950/40 px-3 py-1.5 text-sm text-rose-200 hover:bg-rose-900/40"
                    >
                      Cancel Work Order
                    </button>
                  )}
                </div>
              )}
            </section>

            <section className="rounded-lg border border-slate-800 bg-slate-900/60 p-6">
              <h2 className="text-lg font-medium text-white">Activity & Lifecycle History</h2>
              {history.length === 0 ? (
                <p className="mt-2 text-sm text-slate-400">No history events recorded.</p>
              ) : (
                <ul className="mt-3 divide-y divide-slate-800 text-sm">
                  {history.map((item) => (
                    <li key={item.id} className="flex flex-wrap items-center justify-between gap-2 py-2.5 text-slate-300">
                      <span>
                        <strong className="text-white">{item.action}</strong> ({item.previousStatus || "None"} →{" "}
                        {item.resultingStatus}) {item.reason ? `· ${item.reason}` : ""}
                      </span>
                      <span className="text-xs text-slate-500">
                        v{item.resultingVersion} · {new Date(item.occurredAtUtc).toISOString()}
                      </span>
                    </li>
                  ))}
                </ul>
              )}
            </section>
          </>
        )}
      </main>
    </AuthGuard>
  );
}

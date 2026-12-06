"use client";

import React, { useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { ApiClientError, apiClient } from "@/lib/api-client";
import type { AssetResponse } from "@/lib/assets-types";
import type { SiteHierarchyResponse, SiteResponse } from "@/lib/facilities-types";
import type {
  WorkOrderCategory,
  WorkOrderPriority,
  WorkOrderResponse,
  WorkOrderStatus,
} from "@/lib/workorders-types";

const STATUSES: WorkOrderStatus[] = [
  "Open",
  "Triaged",
  "Assigned",
  "InProgress",
  "OnHold",
  "PendingVerification",
  "Closed",
  "Reopened",
  "Cancelled",
];

const PRIORITIES: WorkOrderPriority[] = ["Low", "Medium", "High", "Emergency"];
const CATEGORIES: WorkOrderCategory[] = [
  "Electrical",
  "Plumbing",
  "Hvac",
  "Mechanical",
  "Structural",
  "Safety",
  "Cleaning",
  "General",
];

export default function WorkOrdersPage() {
  const { selectedWorkspace, effectivePermissions } = useWorkspace();
  const tenantId = selectedWorkspace?.tenantId ?? null;
  const canCreate = effectivePermissions.includes("tenant.workorders.create");

  const [workOrders, setWorkOrders] = useState<WorkOrderResponse[]>([]);
  const [sites, setSites] = useState<SiteResponse[]>([]);
  const [siteAssets, setSiteAssets] = useState<AssetResponse[]>([]);
  const [hierarchy, setHierarchy] = useState<SiteHierarchyResponse | null>(null);
  const [totalCount, setTotalCount] = useState(0);
  const [page, setPage] = useState(1);

  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState<"" | WorkOrderStatus>("");
  const [priorityFilter, setPriorityFilter] = useState<"" | WorkOrderPriority>("");
  const [categoryFilter, setCategoryFilter] = useState<"" | WorkOrderCategory>("");
  const [siteFilter, setSiteFilter] = useState("");

  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [category, setCategory] = useState<WorkOrderCategory>("General");
  const [priority, setPriority] = useState<WorkOrderPriority>("Medium");
  const [selectedSiteId, setSelectedSiteId] = useState("");
  const [selectedBuildingId, setSelectedBuildingId] = useState("");
  const [selectedFloorId, setSelectedFloorId] = useState("");
  const [selectedUnitId, setSelectedUnitId] = useState("");
  const [selectedAssetId, setSelectedAssetId] = useState("");
  const [submitting, setSubmitting] = useState(false);

  const requestSeqRef = useRef(0);

  const loadData = useCallback(async () => {
    if (!tenantId) return;
    const seq = ++requestSeqRef.current;
    setLoading(true);
    setError(null);
    try {
      const [woRes, sitesRes] = await Promise.all([
        apiClient.listWorkOrders(tenantId, {
          page,
          pageSize: 10,
          search: search.trim() || undefined,
          status: statusFilter || undefined,
          priority: priorityFilter || undefined,
          category: categoryFilter || undefined,
          siteId: siteFilter || undefined,
        }),
        apiClient.listSites(tenantId, { page: 1, pageSize: 100, status: "Active" }),
      ]);
      if (requestSeqRef.current !== seq) return;
      setWorkOrders(woRes.items);
      setTotalCount(woRes.totalCount);
      setSites(sitesRes.items);
    } catch (err) {
      if (requestSeqRef.current !== seq) return;
      setError(err instanceof ApiClientError ? err.message : "Failed to load work orders.");
    } finally {
      if (requestSeqRef.current === seq) setLoading(false);
    }
  }, [tenantId, page, search, statusFilter, priorityFilter, categoryFilter, siteFilter]);

  useEffect(() => {
    requestSeqRef.current++;
    setWorkOrders([]);
    setSites([]);
    setSiteAssets([]);
    setHierarchy(null);
    setTotalCount(0);
    setError(null);
    setSelectedSiteId("");
    setSelectedBuildingId("");
    setSelectedFloorId("");
    setSelectedUnitId("");
    setSelectedAssetId("");
    if (tenantId) {
      void loadData();
    }
  }, [tenantId, loadData]);

  useEffect(() => {
    if (!tenantId || !selectedSiteId) {
      setHierarchy(null);
      setSiteAssets([]);
      return;
    }
    let cancelled = false;
    Promise.all([
      apiClient.getSiteHierarchy(tenantId, selectedSiteId, false),
      apiClient.listAssets(tenantId, { page: 1, pageSize: 100, siteId: selectedSiteId }),
    ])
      .then(([h, assetsRes]) => {
        if (!cancelled) {
          setHierarchy(h);
          setSiteAssets(assetsRes.items.filter((a) => a.status !== "Archived" && a.status !== "Retired"));
        }
      })
      .catch(() => {
        if (!cancelled) {
          setHierarchy(null);
          setSiteAssets([]);
        }
      });
    return () => {
      cancelled = true;
    };
  }, [tenantId, selectedSiteId]);

  const buildings = hierarchy?.buildings ?? [];
  const selectedBuildingNode = buildings.find((b) => b.building.id === selectedBuildingId) ?? null;
  const floors = selectedBuildingNode?.floors ?? [];
  const selectedFloorNode = floors.find((f) => f.floor.id === selectedFloorId) ?? null;
  const units = selectedFloorNode?.units ?? [];

  const handleCreateWorkOrder = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId) return;
    setSubmitting(true);
    setError(null);
    try {
      await apiClient.createWorkOrder(tenantId, {
        title,
        description,
        category,
        priority,
        siteId: selectedSiteId,
        buildingId: selectedBuildingId || null,
        floorId: selectedFloorId || null,
        facilityUnitId: selectedUnitId || null,
        assetId: selectedAssetId || null,
      });
      setTitle("");
      setDescription("");
      setSelectedAssetId("");
      await loadData();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to create work order.");
    } finally {
      setSubmitting(false);
    }
  };

  const totalPages = Math.max(1, Math.ceil(totalCount / 10));

  return (
    <AuthGuard>
      <main className="mx-auto max-w-6xl space-y-6 px-6 py-8">
        <div>
          <h1 className="text-2xl font-semibold text-white">Work Orders</h1>
          <p className="text-sm text-slate-400">
            {selectedWorkspace
              ? `Workspace: ${selectedWorkspace.tenantDisplayName}`
              : "Select a workspace to manage maintenance work orders."}
          </p>
        </div>

        {error && (
          <div role="alert" className="rounded-md border border-rose-500/40 bg-rose-950/50 px-4 py-3 text-sm text-rose-200">
            {error}
          </div>
        )}

        {!tenantId ? (
          <div className="rounded-lg border border-slate-800 bg-slate-900/50 p-6 text-sm text-slate-300">
            Please select an active workspace from{" "}
            <Link href="/workspaces" className="text-sky-400 underline">
              Workspaces
            </Link>
            .
          </div>
        ) : (
          <>
            <section className="grid gap-3 rounded-lg border border-slate-800 bg-slate-900/60 p-4 sm:grid-cols-2 lg:grid-cols-5">
              <input
                type="text"
                aria-label="Search work orders"
                placeholder="Search reference or title..."
                value={search}
                onChange={(e) => {
                  setSearch(e.target.value);
                  setPage(1);
                }}
                className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              />
              <select
                aria-label="Filter by status"
                value={statusFilter}
                onChange={(e) => {
                  setStatusFilter(e.target.value as "" | WorkOrderStatus);
                  setPage(1);
                }}
                className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              >
                <option value="">All Statuses</option>
                {STATUSES.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
              <select
                aria-label="Filter by priority"
                value={priorityFilter}
                onChange={(e) => {
                  setPriorityFilter(e.target.value as "" | WorkOrderPriority);
                  setPage(1);
                }}
                className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              >
                <option value="">All Priorities</option>
                {PRIORITIES.map((p) => (
                  <option key={p} value={p}>
                    {p}
                  </option>
                ))}
              </select>
              <select
                aria-label="Filter by category"
                value={categoryFilter}
                onChange={(e) => {
                  setCategoryFilter(e.target.value as "" | WorkOrderCategory);
                  setPage(1);
                }}
                className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              >
                <option value="">All Categories</option>
                {CATEGORIES.map((c) => (
                  <option key={c} value={c}>
                    {c}
                  </option>
                ))}
              </select>
              <select
                aria-label="Filter by site"
                value={siteFilter}
                onChange={(e) => {
                  setSiteFilter(e.target.value);
                  setPage(1);
                }}
                className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              >
                <option value="">All Sites</option>
                {sites.map((s) => (
                  <option key={s.id} value={s.id}>
                    {s.code} — {s.name}
                  </option>
                ))}
              </select>
            </section>

            <section className="overflow-x-auto rounded-lg border border-slate-800 bg-slate-900/60">
              {loading ? (
                <div className="p-6 text-sm text-slate-400">Loading work orders...</div>
              ) : workOrders.length === 0 ? (
                <div className="p-6 text-sm text-slate-400">No work orders match the current filters.</div>
              ) : (
                <table className="w-full text-left text-sm">
                  <thead className="border-b border-slate-800 bg-slate-950/60 text-xs uppercase text-slate-400">
                    <tr>
                      <th className="px-4 py-3">Reference</th>
                      <th className="px-4 py-3">Title</th>
                      <th className="px-4 py-3">Site</th>
                      <th className="px-4 py-3">Category</th>
                      <th className="px-4 py-3">Priority</th>
                      <th className="px-4 py-3">Status</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-800 text-slate-200">
                    {workOrders.map((wo) => (
                      <tr key={wo.id} className="hover:bg-slate-800/40">
                        <td className="px-4 py-3 font-mono text-sky-400">
                          <Link href={`/work-orders/${wo.id}`} className="hover:underline">
                            {wo.referenceNumber}
                          </Link>
                        </td>
                        <td className="px-4 py-3 font-medium text-white">{wo.title}</td>
                        <td className="px-4 py-3">{wo.siteCode}</td>
                        <td className="px-4 py-3">{wo.category}</td>
                        <td className="px-4 py-3">{wo.priority}</td>
                        <td className="px-4 py-3">{wo.status}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
              <div className="flex items-center justify-between border-t border-slate-800 px-4 py-3 text-xs text-slate-400">
                <span>
                  Page {page} of {totalPages} ({totalCount} total)
                </span>
                <div className="flex gap-2">
                  <button
                    type="button"
                    disabled={page <= 1}
                    onClick={() => setPage((p) => Math.max(1, p - 1))}
                    className="rounded border border-slate-700 px-2.5 py-1 text-slate-200 disabled:opacity-40"
                  >
                    Previous
                  </button>
                  <button
                    type="button"
                    disabled={page >= totalPages}
                    onClick={() => setPage((p) => p + 1)}
                    className="rounded border border-slate-700 px-2.5 py-1 text-slate-200 disabled:opacity-40"
                  >
                    Next
                  </button>
                </div>
              </div>
            </section>

            {canCreate && (
              <form
                onSubmit={handleCreateWorkOrder}
                className="space-y-3 rounded-lg border border-slate-800 bg-slate-900/60 p-5"
              >
                <h2 className="text-lg font-medium text-white">Submit Maintenance Request</h2>
                <div className="grid gap-3 sm:grid-cols-2">
                  <input
                    required
                    placeholder="Work Order Title"
                    value={title}
                    onChange={(e) => setTitle(e.target.value)}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <select
                    aria-label="Category"
                    value={category}
                    onChange={(e) => setCategory(e.target.value as WorkOrderCategory)}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  >
                    {CATEGORIES.map((c) => (
                      <option key={c} value={c}>
                        {c}
                      </option>
                    ))}
                  </select>
                  <select
                    aria-label="Priority"
                    value={priority}
                    onChange={(e) => setPriority(e.target.value as WorkOrderPriority)}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  >
                    {PRIORITIES.map((p) => (
                      <option key={p} value={p}>
                        {p}
                      </option>
                    ))}
                  </select>
                  <select
                    required
                    aria-label="Site"
                    value={selectedSiteId}
                    onChange={(e) => {
                      setSelectedSiteId(e.target.value);
                      setSelectedBuildingId("");
                      setSelectedFloorId("");
                      setSelectedUnitId("");
                      setSelectedAssetId("");
                    }}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  >
                    <option value="">Select Site</option>
                    {sites.map((s) => (
                      <option key={s.id} value={s.id}>
                        {s.code} — {s.name}
                      </option>
                    ))}
                  </select>
                  <select
                    aria-label="Building"
                    disabled={!selectedSiteId}
                    value={selectedBuildingId}
                    onChange={(e) => {
                      setSelectedBuildingId(e.target.value);
                      setSelectedFloorId("");
                      setSelectedUnitId("");
                    }}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white disabled:opacity-40"
                  >
                    <option value="">Site-level (No Building)</option>
                    {buildings.map((b) => (
                      <option key={b.building.id} value={b.building.id}>
                        {b.building.code} — {b.building.name}
                      </option>
                    ))}
                  </select>
                  <select
                    aria-label="Floor"
                    disabled={!selectedBuildingId}
                    value={selectedFloorId}
                    onChange={(e) => {
                      setSelectedFloorId(e.target.value);
                      setSelectedUnitId("");
                    }}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white disabled:opacity-40"
                  >
                    <option value="">Building-level (No Floor)</option>
                    {floors.map((f) => (
                      <option key={f.floor.id} value={f.floor.id}>
                        {f.floor.code} — {f.floor.name}
                      </option>
                    ))}
                  </select>
                  <select
                    aria-label="Unit"
                    disabled={!selectedFloorId}
                    value={selectedUnitId}
                    onChange={(e) => setSelectedUnitId(e.target.value)}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white disabled:opacity-40"
                  >
                    <option value="">Floor-level (No Unit)</option>
                    {units.map((u) => (
                      <option key={u.id} value={u.id}>
                        {u.code} — {u.name}
                      </option>
                    ))}
                  </select>
                  <select
                    aria-label="Equipment asset"
                    disabled={!selectedSiteId}
                    value={selectedAssetId}
                    onChange={(e) => setSelectedAssetId(e.target.value)}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white disabled:opacity-40"
                  >
                    <option value="">No specific asset</option>
                    {siteAssets.map((a) => (
                      <option key={a.id} value={a.id}>
                        {a.assetTag} — {a.name}
                      </option>
                    ))}
                  </select>
                </div>
                <textarea
                  required
                  rows={3}
                  placeholder="Describe the maintenance issue..."
                  value={description}
                  onChange={(e) => setDescription(e.target.value)}
                  className="w-full rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                />
                <button
                  type="submit"
                  disabled={submitting}
                  className="rounded-md bg-sky-600 px-4 py-2 text-sm font-medium text-white hover:bg-sky-500 disabled:opacity-50"
                >
                  Create Work Order
                </button>
              </form>
            )}
          </>
        )}
      </main>
    </AuthGuard>
  );
}

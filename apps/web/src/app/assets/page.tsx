"use client";

import React, { useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { ApiClientError, apiClient } from "@/lib/api-client";
import type {
  AssetCategoryResponse,
  AssetResponse,
  AssetStatus,
  WarrantyStatus,
} from "@/lib/assets-types";
import type { SiteHierarchyResponse, SiteResponse } from "@/lib/facilities-types";

const ASSET_STATUSES: AssetStatus[] = [
  "Operational",
  "UnderMaintenance",
  "OutOfService",
  "Retired",
  "Archived",
];

const WARRANTY_STATUSES: WarrantyStatus[] = [
  "Active",
  "ExpiringSoon",
  "Expired",
  "NotStarted",
  "Unknown",
];

export default function AssetsPage() {
  const router = useRouter();
  const { selectedWorkspace, effectivePermissions } = useWorkspace();
  const tenantId = selectedWorkspace?.tenantId ?? null;
  const canManage = effectivePermissions.includes("tenant.assets.manage");

  const [assets, setAssets] = useState<AssetResponse[]>([]);
  const [categories, setCategories] = useState<AssetCategoryResponse[]>([]);
  const [sites, setSites] = useState<SiteResponse[]>([]);
  const [hierarchy, setHierarchy] = useState<SiteHierarchyResponse | null>(null);
  const [totalCount, setTotalCount] = useState(0);
  const [page, setPage] = useState(1);

  const [search, setSearch] = useState("");
  const [categoryFilter, setCategoryFilter] = useState("");
  const [siteFilter, setSiteFilter] = useState("");
  const [statusFilter, setStatusFilter] = useState<"" | AssetStatus>("");
  const [warrantyFilter, setWarrantyFilter] = useState<"" | WarrantyStatus>("");
  const [tagLookup, setTagLookup] = useState("");

  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [catCode, setCatCode] = useState("");
  const [catName, setCatName] = useState("");
  const [assetTag, setAssetTag] = useState("");
  const [assetName, setAssetName] = useState("");
  const [assetCategoryId, setAssetCategoryId] = useState("");
  const [assetSiteId, setAssetSiteId] = useState("");
  const [assetBuildingId, setAssetBuildingId] = useState("");
  const [assetFloorId, setAssetFloorId] = useState("");
  const [assetUnitId, setAssetUnitId] = useState("");
  const [manufacturer, setManufacturer] = useState("");
  const [serialNumber, setSerialNumber] = useState("");
  const [warrantyEndDate, setWarrantyEndDate] = useState("");
  const [submitting, setSubmitting] = useState(false);

  const requestSeqRef = useRef(0);

  const loadData = useCallback(async () => {
    if (!tenantId) return;
    const seq = ++requestSeqRef.current;
    setLoading(true);
    setError(null);
    try {
      const [assetsRes, catsRes, sitesRes] = await Promise.all([
        apiClient.listAssets(tenantId, {
          page,
          pageSize: 10,
          search: search.trim() || undefined,
          categoryId: categoryFilter || undefined,
          siteId: siteFilter || undefined,
          status: statusFilter || undefined,
          warrantyStatus: warrantyFilter || undefined,
        }),
        apiClient.listAssetCategories(tenantId, { page: 1, pageSize: 100 }),
        apiClient.listSites(tenantId, { page: 1, pageSize: 100, status: "Active" }),
      ]);
      if (requestSeqRef.current !== seq) return;
      setAssets(assetsRes.items);
      setTotalCount(assetsRes.totalCount);
      setCategories(catsRes.items);
      setSites(sitesRes.items);
    } catch (err) {
      if (requestSeqRef.current !== seq) return;
      setError(err instanceof ApiClientError ? err.message : "Failed to load equipment assets.");
    } finally {
      if (requestSeqRef.current === seq) setLoading(false);
    }
  }, [tenantId, page, search, categoryFilter, siteFilter, statusFilter, warrantyFilter]);

  useEffect(() => {
    // Clear tenant-sensitive cached data immediately on workspace change
    requestSeqRef.current++;
    setAssets([]);
    setCategories([]);
    setSites([]);
    setHierarchy(null);
    setTotalCount(0);
    setError(null);
    setAssetCategoryId("");
    setAssetSiteId("");
    setAssetBuildingId("");
    setAssetFloorId("");
    setAssetUnitId("");
    if (tenantId) {
      void loadData();
    }
  }, [tenantId, loadData]);

  useEffect(() => {
    if (!tenantId || !assetSiteId) {
      setHierarchy(null);
      return;
    }
    let cancelled = false;
    apiClient
      .getSiteHierarchy(tenantId, assetSiteId, false)
      .then((h) => {
        if (!cancelled) setHierarchy(h);
      })
      .catch(() => {
        if (!cancelled) setHierarchy(null);
      });
    return () => {
      cancelled = true;
    };
  }, [tenantId, assetSiteId]);

  const buildings = hierarchy?.buildings ?? [];
  const selectedBuildingNode = buildings.find((b) => b.building.id === assetBuildingId) ?? null;
  const floors = selectedBuildingNode?.floors ?? [];
  const selectedFloorNode = floors.find((f) => f.floor.id === assetFloorId) ?? null;
  const units = selectedFloorNode?.units ?? [];

  const handleTagLookup = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId || !tagLookup.trim()) return;
    setError(null);
    try {
      const found = await apiClient.getAssetByTag(tenantId, tagLookup.trim());
      router.push(`/assets/${found.id}`);
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Asset tag not found.");
    }
  };

  const handleCreateCategory = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId) return;
    setSubmitting(true);
    setError(null);
    try {
      await apiClient.createAssetCategory(tenantId, {
        code: catCode,
        name: catName,
      });
      setCatCode("");
      setCatName("");
      await loadData();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to create category.");
    } finally {
      setSubmitting(false);
    }
  };

  const handleCreateAsset = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId) return;
    setSubmitting(true);
    setError(null);
    try {
      await apiClient.createAsset(tenantId, {
        categoryId: assetCategoryId,
        assetTag,
        name: assetName,
        siteId: assetSiteId,
        buildingId: assetBuildingId || null,
        floorId: assetFloorId || null,
        facilityUnitId: assetUnitId || null,
        manufacturer: manufacturer.trim() || null,
        serialNumber: serialNumber.trim() || null,
        warrantyEndDate: warrantyEndDate || null,
      });
      setAssetTag("");
      setAssetName("");
      setManufacturer("");
      setSerialNumber("");
      setWarrantyEndDate("");
      await loadData();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to create asset.");
    } finally {
      setSubmitting(false);
    }
  };

  const totalPages = Math.max(1, Math.ceil(totalCount / 10));

  return (
    <AuthGuard>
      <main className="mx-auto max-w-6xl space-y-6 px-6 py-8">
        <div className="flex flex-wrap items-center justify-between gap-4">
          <div>
            <h1 className="text-2xl font-semibold text-white">Equipment Assets</h1>
            <p className="text-sm text-slate-400">
              {selectedWorkspace
                ? `Workspace: ${selectedWorkspace.tenantDisplayName}`
                : "Select a workspace to manage equipment assets."}
            </p>
          </div>

          <form onSubmit={handleTagLookup} className="flex items-center gap-2">
            <input
              type="text"
              aria-label="Lookup by asset tag"
              placeholder="Find by tag (e.g. CHILLER-01)"
              value={tagLookup}
              onChange={(e) => setTagLookup(e.target.value)}
              className="rounded-md border border-slate-700 bg-slate-900 px-3 py-1.5 text-sm text-white placeholder-slate-500"
            />
            <button
              type="submit"
              className="rounded-md bg-slate-800 px-3 py-1.5 text-sm font-medium text-slate-200 hover:bg-slate-700"
            >
              Lookup Tag
            </button>
          </form>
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
                aria-label="Search assets"
                placeholder="Search tag, name, serial..."
                value={search}
                onChange={(e) => {
                  setSearch(e.target.value);
                  setPage(1);
                }}
                className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              />
              <select
                aria-label="Filter by category"
                value={categoryFilter}
                onChange={(e) => {
                  setCategoryFilter(e.target.value);
                  setPage(1);
                }}
                className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              >
                <option value="">All Categories</option>
                {categories.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.code} — {c.name}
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
              <select
                aria-label="Filter by status"
                value={statusFilter}
                onChange={(e) => {
                  setStatusFilter(e.target.value as "" | AssetStatus);
                  setPage(1);
                }}
                className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              >
                <option value="">All Statuses</option>
                {ASSET_STATUSES.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
              <select
                aria-label="Filter by warranty"
                value={warrantyFilter}
                onChange={(e) => {
                  setWarrantyFilter(e.target.value as "" | WarrantyStatus);
                  setPage(1);
                }}
                className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              >
                <option value="">All Warranties</option>
                {WARRANTY_STATUSES.map((w) => (
                  <option key={w} value={w}>
                    {w}
                  </option>
                ))}
              </select>
            </section>

            <section className="overflow-x-auto rounded-lg border border-slate-800 bg-slate-900/60">
              {loading ? (
                <div className="p-6 text-sm text-slate-400">Loading equipment assets...</div>
              ) : assets.length === 0 ? (
                <div className="p-6 text-sm text-slate-400">No assets match the current filters.</div>
              ) : (
                <table className="w-full text-left text-sm">
                  <thead className="border-b border-slate-800 bg-slate-950/60 text-xs uppercase text-slate-400">
                    <tr>
                      <th className="px-4 py-3">Tag</th>
                      <th className="px-4 py-3">Name</th>
                      <th className="px-4 py-3">Category</th>
                      <th className="px-4 py-3">Location</th>
                      <th className="px-4 py-3">Status</th>
                      <th className="px-4 py-3">Warranty</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-800 text-slate-200">
                    {assets.map((asset) => (
                      <tr key={asset.id} className="hover:bg-slate-800/40">
                        <td className="px-4 py-3 font-mono text-sky-400">
                          <Link href={`/assets/${asset.id}`} className="hover:underline">
                            {asset.assetTag}
                          </Link>
                        </td>
                        <td className="px-4 py-3 font-medium text-white">{asset.name}</td>
                        <td className="px-4 py-3">{asset.categoryName}</td>
                        <td className="px-4 py-3 text-slate-300">
                          {[asset.siteCode, asset.buildingCode, asset.floorCode, asset.facilityUnitCode]
                            .filter(Boolean)
                            .join(" / ")}
                        </td>
                        <td className="px-4 py-3">{asset.status}</td>
                        <td className="px-4 py-3">{asset.warrantyStatus}</td>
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

            {canManage && (
              <div className="grid gap-6 lg:grid-cols-2">
                <form
                  onSubmit={handleCreateAsset}
                  className="space-y-3 rounded-lg border border-slate-800 bg-slate-900/60 p-5"
                >
                  <h2 className="text-lg font-medium text-white">Register Equipment Asset</h2>
                  <div className="grid gap-3 sm:grid-cols-2">
                    <input
                      required
                      placeholder="Asset Tag (e.g. AHU-01)"
                      value={assetTag}
                      onChange={(e) => setAssetTag(e.target.value)}
                      className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                    />
                    <input
                      required
                      placeholder="Asset Name"
                      value={assetName}
                      onChange={(e) => setAssetName(e.target.value)}
                      className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                    />
                    <select
                      required
                      aria-label="Asset category"
                      value={assetCategoryId}
                      onChange={(e) => setAssetCategoryId(e.target.value)}
                      className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                    >
                      <option value="">Select Category</option>
                      {categories
                        .filter((c) => c.status === "Active")
                        .map((c) => (
                          <option key={c.id} value={c.id}>
                            {c.code} — {c.name}
                          </option>
                        ))}
                    </select>
                    <select
                      required
                      aria-label="Asset site"
                      value={assetSiteId}
                      onChange={(e) => {
                        setAssetSiteId(e.target.value);
                        setAssetBuildingId("");
                        setAssetFloorId("");
                        setAssetUnitId("");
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
                      aria-label="Asset building"
                      disabled={!assetSiteId}
                      value={assetBuildingId}
                      onChange={(e) => {
                        setAssetBuildingId(e.target.value);
                        setAssetFloorId("");
                        setAssetUnitId("");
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
                      aria-label="Asset floor"
                      disabled={!assetBuildingId}
                      value={assetFloorId}
                      onChange={(e) => {
                        setAssetFloorId(e.target.value);
                        setAssetUnitId("");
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
                      aria-label="Asset unit"
                      disabled={!assetFloorId}
                      value={assetUnitId}
                      onChange={(e) => setAssetUnitId(e.target.value)}
                      className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white disabled:opacity-40"
                    >
                      <option value="">Floor-level (No Unit)</option>
                      {units.map((u) => (
                        <option key={u.id} value={u.id}>
                          {u.code} — {u.name}
                        </option>
                      ))}
                    </select>
                    <input
                      placeholder="Manufacturer (optional)"
                      value={manufacturer}
                      onChange={(e) => setManufacturer(e.target.value)}
                      className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                    />
                    <input
                      placeholder="Serial Number (optional)"
                      value={serialNumber}
                      onChange={(e) => setSerialNumber(e.target.value)}
                      className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                    />
                    <input
                      type="date"
                      aria-label="Warranty end date"
                      value={warrantyEndDate}
                      onChange={(e) => setWarrantyEndDate(e.target.value)}
                      className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                    />
                  </div>
                  <button
                    type="submit"
                    disabled={submitting}
                    className="rounded-md bg-sky-600 px-4 py-2 text-sm font-medium text-white hover:bg-sky-500 disabled:opacity-50"
                  >
                    Create Asset
                  </button>
                </form>

                <form
                  onSubmit={handleCreateCategory}
                  className="space-y-3 rounded-lg border border-slate-800 bg-slate-900/60 p-5"
                >
                  <h2 className="text-lg font-medium text-white">Asset Categories</h2>
                  <div className="grid gap-3 sm:grid-cols-2">
                    <input
                      required
                      placeholder="Category Code (e.g. HVAC)"
                      value={catCode}
                      onChange={(e) => setCatCode(e.target.value)}
                      className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                    />
                    <input
                      required
                      placeholder="Category Name"
                      value={catName}
                      onChange={(e) => setCatName(e.target.value)}
                      className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                    />
                  </div>
                  <button
                    type="submit"
                    disabled={submitting}
                    className="rounded-md bg-slate-800 px-4 py-2 text-sm font-medium text-white hover:bg-slate-700 disabled:opacity-50"
                  >
                    Add Category
                  </button>

                  <ul className="divide-y divide-slate-800 text-sm text-slate-300">
                    {categories.map((c) => (
                      <li key={c.id} className="flex items-center justify-between py-2">
                        <span>
                          <strong className="text-white">{c.code}</strong> — {c.name} ({c.status})
                        </span>
                        {c.status === "Active" && (
                          <button
                            type="button"
                            onClick={() => apiClient.archiveAssetCategory(tenantId, c.id, c.version).then(loadData)}
                            className="text-xs text-amber-400 hover:underline"
                          >
                            Archive
                          </button>
                        )}
                      </li>
                    ))}
                  </ul>
                </form>
              </div>
            )}
          </>
        )}
      </main>
    </AuthGuard>
  );
}

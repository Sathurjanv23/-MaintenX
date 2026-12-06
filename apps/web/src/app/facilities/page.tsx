"use client";

import React, { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { apiClient, ApiClientError } from "@/lib/api-client";
import type { SiteHierarchyResponse, SiteResponse } from "@/lib/facilities-types";

export default function FacilitiesPage() {
  const { selectedWorkspace, effectivePermissions } = useWorkspace();
  const tenantId = selectedWorkspace?.tenantId ?? null;
  const canManage = effectivePermissions.includes("tenant.facilities.manage");

  const [sites, setSites] = useState<SiteResponse[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [page, setPage] = useState(1);
  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState<string>("Active");
  const [hierarchy, setHierarchy] = useState<SiteHierarchyResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Create Site form
  const [showCreateSite, setShowCreateSite] = useState(false);
  const [siteCode, setSiteCode] = useState("");
  const [siteName, setSiteName] = useState("");
  const [siteCity, setSiteCity] = useState("");

  // Create Building / Floor / Unit inline forms
  const [buildingFormSiteId, setBuildingFormSiteId] = useState<string | null>(null);
  const [bldCode, setBldCode] = useState("");
  const [bldName, setBldName] = useState("");

  const [floorFormBuildingId, setFloorFormBuildingId] = useState<string | null>(null);
  const [floorNumber, setFloorNumber] = useState("0");
  const [floorCode, setFloorCode] = useState("");
  const [floorName, setFloorName] = useState("");

  const [unitFormFloorId, setUnitFormFloorId] = useState<string | null>(null);
  const [unitCode, setUnitCode] = useState("");
  const [unitName, setUnitName] = useState("");
  const [unitType, setUnitType] = useState("Room");

  const [confirmArchiveSite, setConfirmArchiveSite] = useState<SiteResponse | null>(null);

  // Clear all tenant-sensitive facility state immediately when workspace changes or clears
  useEffect(() => {
    setSites([]);
    setTotalCount(0);
    setHierarchy(null);
    setError(null);
    setPage(1);
    setShowCreateSite(false);
    setBuildingFormSiteId(null);
    setFloorFormBuildingId(null);
    setUnitFormFloorId(null);
    setConfirmArchiveSite(null);
  }, [tenantId]);

  const loadSites = useCallback(async () => {
    if (!tenantId) return;
    setLoading(true);
    setError(null);
    try {
      const res = await apiClient.listSites(tenantId, {
        page,
        pageSize: 10,
        search: search.trim() || undefined,
        status: statusFilter === "All" ? undefined : statusFilter,
      });
      setSites(res.items);
      setTotalCount(res.totalCount);
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to load sites.");
    } finally {
      setLoading(false);
    }
  }, [tenantId, page, search, statusFilter]);

  useEffect(() => {
    loadSites();
  }, [loadSites]);

  const loadHierarchy = async (siteId: string) => {
    if (!tenantId) return;
    setLoading(true);
    setError(null);
    try {
      const tree = await apiClient.getSiteHierarchy(tenantId, siteId, statusFilter !== "Active");
      setHierarchy(tree);
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to load site hierarchy.");
    } finally {
      setLoading(false);
    }
  };

  const handleCreateSite = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId) return;
    setError(null);
    try {
      await apiClient.createSite(tenantId, {
        code: siteCode,
        name: siteName,
        city: siteCity || undefined,
      });
      setSiteCode("");
      setSiteName("");
      setSiteCity("");
      setShowCreateSite(false);
      await loadSites();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to create site.");
    }
  };

  const handleArchiveSite = async () => {
    if (!tenantId || !confirmArchiveSite) return;
    setError(null);
    try {
      await apiClient.archiveSite(tenantId, confirmArchiveSite.id, confirmArchiveSite.version);
      setConfirmArchiveSite(null);
      if (hierarchy?.site.id === confirmArchiveSite.id) setHierarchy(null);
      await loadSites();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to archive site.");
      setConfirmArchiveSite(null);
    }
  };

  const handleRestoreSite = async (site: SiteResponse) => {
    if (!tenantId) return;
    setError(null);
    try {
      await apiClient.restoreSite(tenantId, site.id, site.version);
      await loadSites();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to restore site.");
    }
  };

  const handleCreateBuilding = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId || !buildingFormSiteId) return;
    setError(null);
    try {
      await apiClient.createBuilding(tenantId, {
        siteId: buildingFormSiteId,
        code: bldCode,
        name: bldName,
      });
      setBldCode("");
      setBldName("");
      setBuildingFormSiteId(null);
      await loadHierarchy(buildingFormSiteId);
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to create building.");
    }
  };

  const handleCreateFloor = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId || !floorFormBuildingId || !hierarchy) return;
    setError(null);
    try {
      await apiClient.createFloor(tenantId, {
        buildingId: floorFormBuildingId,
        floorNumber: Number(floorNumber),
        code: floorCode,
        name: floorName,
      });
      setFloorCode("");
      setFloorName("");
      setFloorNumber("0");
      setFloorFormBuildingId(null);
      await loadHierarchy(hierarchy.site.id);
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to create floor.");
    }
  };

  const handleCreateUnit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId || !unitFormFloorId || !hierarchy) return;
    setError(null);
    try {
      await apiClient.createUnit(tenantId, {
        floorId: unitFormFloorId,
        code: unitCode,
        name: unitName,
        unitType,
      });
      setUnitCode("");
      setUnitName("");
      setUnitFormFloorId(null);
      await loadHierarchy(hierarchy.site.id);
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to create unit.");
    }
  };

  return (
    <AuthGuard>
      <main className="mx-auto max-w-6xl px-6 py-10">
        {!selectedWorkspace ? (
          <div className="rounded-xl border border-slate-800 bg-slate-900/70 p-8 text-center">
            <h1 className="text-xl font-semibold text-white">Select an Active Workspace</h1>
            <p className="mt-2 text-sm text-slate-400">
              Facilities are strictly isolated per organization. Choose an active workspace first.
            </p>
            <Link
              href="/workspaces"
              className="mt-4 inline-block rounded-md bg-sky-600 px-4 py-2 text-sm font-medium text-white hover:bg-sky-500"
            >
              Go to Workspaces
            </Link>
          </div>
        ) : (
          <>
            <div className="flex flex-wrap items-center justify-between gap-4">
              <div>
                <h1 className="text-2xl font-semibold text-white">
                  Facilities — {selectedWorkspace.tenantDisplayName}
                </h1>
                <p className="mt-1 text-sm text-slate-400">
                  Manage Sites, Buildings, Floors, and Units within your organization.
                </p>
              </div>
              {canManage && (
                <button
                  type="button"
                  onClick={() => setShowCreateSite((v) => !v)}
                  className="rounded-md bg-sky-600 px-4 py-2 text-sm font-medium text-white transition hover:bg-sky-500"
                >
                  {showCreateSite ? "Cancel" : "New Site"}
                </button>
              )}
            </div>

            {error && (
              <div role="alert" className="mt-4 rounded-md border border-rose-500/40 bg-rose-950/50 p-3 text-sm text-rose-200">
                {error}
              </div>
            )}

            {showCreateSite && canManage && (
              <form onSubmit={handleCreateSite} className="mt-6 grid gap-4 rounded-xl border border-slate-800 bg-slate-900/80 p-6 sm:grid-cols-3">
                <div>
                  <label htmlFor="siteCode" className="block text-xs font-medium text-slate-300">Site Code</label>
                  <input id="siteCode" required value={siteCode} onChange={(e) => setSiteCode(e.target.value)} placeholder="HQ-01" className="mt-1 w-full rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white" />
                </div>
                <div>
                  <label htmlFor="siteName" className="block text-xs font-medium text-slate-300">Site Name</label>
                  <input id="siteName" required value={siteName} onChange={(e) => setSiteName(e.target.value)} placeholder="Main Campus" className="mt-1 w-full rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white" />
                </div>
                <div>
                  <label htmlFor="siteCity" className="block text-xs font-medium text-slate-300">City</label>
                  <input id="siteCity" value={siteCity} onChange={(e) => setSiteCity(e.target.value)} placeholder="Optional" className="mt-1 w-full rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white" />
                </div>
                <div className="sm:col-span-3">
                  <button type="submit" className="rounded-md bg-emerald-600 px-4 py-2 text-sm font-medium text-white hover:bg-emerald-500">
                    Create Site
                  </button>
                </div>
              </form>
            )}

            <div className="mt-6 flex flex-wrap items-center gap-3">
              <input
                type="search"
                aria-label="Search sites"
                placeholder="Search sites by code or name..."
                value={search}
                onChange={(e) => { setSearch(e.target.value); setPage(1); }}
                className="w-full max-w-xs rounded-md border border-slate-700 bg-slate-950 px-3 py-1.5 text-sm text-white"
              />
              <select
                aria-label="Status filter"
                value={statusFilter}
                onChange={(e) => { setStatusFilter(e.target.value); setPage(1); }}
                className="rounded-md border border-slate-700 bg-slate-950 px-3 py-1.5 text-sm text-white"
              >
                <option value="Active">Active</option>
                <option value="Archived">Archived</option>
                <option value="All">All</option>
              </select>
              <span className="text-xs text-slate-400">{totalCount} site(s)</span>
            </div>

            {loading && <p className="mt-6 text-sm text-slate-400">Loading facility data...</p>}

            {!loading && sites.length === 0 && (
              <div className="mt-6 rounded-xl border border-slate-800 bg-slate-900/50 p-8 text-center text-sm text-slate-400">
                No sites match the current filter.
              </div>
            )}

            <div className="mt-6 grid gap-4 sm:grid-cols-2">
              {sites.map((s) => (
                <div key={s.id} className="rounded-xl border border-slate-800 bg-slate-900/60 p-5">
                  <div className="flex items-start justify-between">
                    <div>
                      <h2 className="text-base font-semibold text-white">{s.name}</h2>
                      <p className="font-mono text-xs text-slate-400">{s.code} {s.city ? `• ${s.city}` : ""}</p>
                    </div>
                    <span className={`rounded-full px-2.5 py-0.5 text-xs ${s.status === "Active" ? "bg-emerald-950 text-emerald-300" : "bg-slate-800 text-slate-400"}`}>
                      {s.status}
                    </span>
                  </div>
                  <div className="mt-4 flex flex-wrap gap-2">
                    <button
                      type="button"
                      onClick={() => loadHierarchy(s.id)}
                      className="rounded-md border border-slate-700 bg-slate-950 px-3 py-1 text-xs text-sky-300 hover:border-sky-500"
                    >
                      Inspect Hierarchy
                    </button>
                    {canManage && s.status === "Active" && (
                      <button
                        type="button"
                        onClick={() => setConfirmArchiveSite(s)}
                        className="rounded-md border border-rose-800/60 bg-rose-950/40 px-3 py-1 text-xs text-rose-200 hover:border-rose-500"
                      >
                        Archive
                      </button>
                    )}
                    {canManage && s.status === "Archived" && (
                      <button
                        type="button"
                        onClick={() => handleRestoreSite(s)}
                        className="rounded-md border border-emerald-800/60 bg-emerald-950/40 px-3 py-1 text-xs text-emerald-200 hover:border-emerald-500"
                      >
                        Restore
                      </button>
                    )}
                  </div>
                </div>
              ))}
            </div>

            {totalCount > 10 && (
              <div className="mt-6 flex items-center gap-3 text-sm">
                <button type="button" disabled={page <= 1} onClick={() => setPage((p) => p - 1)} className="rounded border border-slate-700 px-3 py-1 disabled:opacity-40">Previous</button>
                <span className="text-slate-400">Page {page}</span>
                <button type="button" disabled={page * 10 >= totalCount} onClick={() => setPage((p) => p + 1)} className="rounded border border-slate-700 px-3 py-1 disabled:opacity-40">Next</button>
              </div>
            )}

            {confirmArchiveSite && (
              <div role="dialog" aria-modal="true" className="mt-6 rounded-xl border border-rose-700 bg-rose-950/60 p-5">
                <p className="text-sm text-white">
                  Confirm archiving site <strong>{confirmArchiveSite.name}</strong> ({confirmArchiveSite.code})?
                  Sites with active buildings cannot be archived.
                </p>
                <div className="mt-3 flex gap-3">
                  <button type="button" onClick={handleArchiveSite} className="rounded-md bg-rose-600 px-3 py-1.5 text-xs font-medium text-white">Confirm Archive</button>
                  <button type="button" onClick={() => setConfirmArchiveSite(null)} className="rounded-md border border-slate-600 px-3 py-1.5 text-xs text-slate-200">Cancel</button>
                </div>
              </div>
            )}

            {hierarchy && (
              <section className="mt-8 rounded-xl border border-slate-800 bg-slate-900/70 p-6">
                <div className="flex items-center justify-between">
                  <h2 className="text-lg font-semibold text-white">
                    Hierarchy: {hierarchy.site.name} ({hierarchy.site.code})
                  </h2>
                  {canManage && hierarchy.site.status === "Active" && (
                    <button
                      type="button"
                      onClick={() => setBuildingFormSiteId(hierarchy.site.id)}
                      className="rounded-md bg-sky-600 px-3 py-1 text-xs font-medium text-white"
                    >
                      + Building
                    </button>
                  )}
                </div>

                {buildingFormSiteId === hierarchy.site.id && (
                  <form onSubmit={handleCreateBuilding} className="mt-4 flex flex-wrap gap-2">
                    <input required value={bldCode} onChange={(e) => setBldCode(e.target.value)} placeholder="BLD-1" className="rounded border border-slate-700 bg-slate-950 px-2 py-1 text-xs text-white" />
                    <input required value={bldName} onChange={(e) => setBldName(e.target.value)} placeholder="Building Name" className="rounded border border-slate-700 bg-slate-950 px-2 py-1 text-xs text-white" />
                    <button type="submit" className="rounded bg-emerald-600 px-3 py-1 text-xs text-white">Save Building</button>
                  </form>
                )}

                <div className="mt-4 space-y-4">
                  {hierarchy.buildings.length === 0 && (
                    <p className="text-sm text-slate-400">No buildings in this site.</p>
                  )}
                  {hierarchy.buildings.map((bNode) => (
                    <div key={bNode.building.id} className="rounded-lg border border-slate-800 bg-slate-950/70 p-4">
                      <div className="flex items-center justify-between">
                        <span className="font-medium text-sky-300">
                          {bNode.building.name} ({bNode.building.code})
                        </span>
                        {canManage && (
                          <button type="button" onClick={() => setFloorFormBuildingId(bNode.building.id)} className="text-xs text-sky-400 hover:underline">
                            + Floor
                          </button>
                        )}
                      </div>

                      {floorFormBuildingId === bNode.building.id && (
                        <form onSubmit={handleCreateFloor} className="mt-2 flex flex-wrap gap-2">
                          <input required type="number" value={floorNumber} onChange={(e) => setFloorNumber(e.target.value)} placeholder="0" className="w-16 rounded border border-slate-700 bg-slate-900 px-2 py-1 text-xs text-white" />
                          <input required value={floorCode} onChange={(e) => setFloorCode(e.target.value)} placeholder="F1" className="w-20 rounded border border-slate-700 bg-slate-900 px-2 py-1 text-xs text-white" />
                          <input required value={floorName} onChange={(e) => setFloorName(e.target.value)} placeholder="Floor Name" className="rounded border border-slate-700 bg-slate-900 px-2 py-1 text-xs text-white" />
                          <button type="submit" className="rounded bg-emerald-600 px-2 py-1 text-xs text-white">Save Floor</button>
                        </form>
                      )}

                      <div className="mt-3 space-y-2 pl-4">
                        {bNode.floors.map((fNode) => (
                          <div key={fNode.floor.id} className="border-l border-slate-700 pl-3">
                            <div className="flex items-center justify-between text-xs text-slate-200">
                              <span>
                                Floor {fNode.floor.floorNumber}: {fNode.floor.name} ({fNode.floor.code})
                              </span>
                              {canManage && (
                                <button type="button" onClick={() => setUnitFormFloorId(fNode.floor.id)} className="text-sky-400 hover:underline">
                                  + Unit
                                </button>
                              )}
                            </div>

                            {unitFormFloorId === fNode.floor.id && (
                              <form onSubmit={handleCreateUnit} className="mt-2 flex flex-wrap gap-2">
                                <input required value={unitCode} onChange={(e) => setUnitCode(e.target.value)} placeholder="RM-101" className="w-24 rounded border border-slate-700 bg-slate-900 px-2 py-1 text-xs text-white" />
                                <input required value={unitName} onChange={(e) => setUnitName(e.target.value)} placeholder="Unit Name" className="rounded border border-slate-700 bg-slate-900 px-2 py-1 text-xs text-white" />
                                <input value={unitType} onChange={(e) => setUnitType(e.target.value)} placeholder="Room" className="w-24 rounded border border-slate-700 bg-slate-900 px-2 py-1 text-xs text-white" />
                                <button type="submit" className="rounded bg-emerald-600 px-2 py-1 text-xs text-white">Save Unit</button>
                              </form>
                            )}

                            <div className="mt-1 flex flex-wrap gap-1.5">
                              {fNode.units.map((u) => (
                                <span key={u.id} className="rounded bg-slate-900 px-2 py-0.5 text-xs text-slate-300 border border-slate-800">
                                  {u.code}: {u.name} ({u.unitType})
                                </span>
                              ))}
                            </div>
                          </div>
                        ))}
                      </div>
                    </div>
                  ))}
                </div>
              </section>
            )}
          </>
        )}
      </main>
    </AuthGuard>
  );
}

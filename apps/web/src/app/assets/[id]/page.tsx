"use client";

import React, { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useParams } from "next/navigation";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { ApiClientError, apiClient } from "@/lib/api-client";
import type {
  AssetLifecycleHistoryResponse,
  AssetResponse,
  AssetStatus,
} from "@/lib/assets-types";

export default function AssetDetailPage() {
  const params = useParams<{ id: string }>();
  const assetId = params?.id ?? "";
  const { selectedWorkspace, effectivePermissions } = useWorkspace();
  const tenantId = selectedWorkspace?.tenantId ?? null;
  const canManage = effectivePermissions.includes("tenant.assets.manage");

  const [asset, setAsset] = useState<AssetResponse | null>(null);
  const [history, setHistory] = useState<AssetLifecycleHistoryResponse[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [reason, setReason] = useState("");
  const [targetStatus, setTargetStatus] = useState<Exclude<AssetStatus, "Archived">>("UnderMaintenance");

  const loadAsset = useCallback(async () => {
    if (!tenantId || !assetId) return;
    setLoading(true);
    setError(null);
    try {
      const [assetRes, histRes] = await Promise.all([
        apiClient.getAsset(tenantId, assetId),
        apiClient.listAssetHistory(tenantId, assetId, 1, 50),
      ]);
      setAsset(assetRes);
      setHistory(histRes.items);
    } catch (err) {
      setAsset(null);
      setHistory([]);
      setError(err instanceof ApiClientError ? err.message : "Failed to load asset details.");
    } finally {
      setLoading(false);
    }
  }, [tenantId, assetId]);

  useEffect(() => {
    setAsset(null);
    setHistory([]);
    if (tenantId && assetId) {
      void loadAsset();
    }
  }, [tenantId, assetId, loadAsset]);

  const handleStatusChange = async () => {
    if (!tenantId || !asset) return;
    setError(null);
    try {
      await apiClient.changeAssetStatus(tenantId, asset.id, {
        targetStatus,
        expectedVersion: asset.version,
        reason: reason.trim() || null,
      });
      setReason("");
      await loadAsset();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to change asset status.");
    }
  };

  const handleArchiveToggle = async () => {
    if (!tenantId || !asset) return;
    setError(null);
    try {
      if (asset.status === "Archived") {
        await apiClient.restoreAsset(tenantId, asset.id, asset.version, reason.trim() || undefined);
      } else {
        await apiClient.archiveAsset(tenantId, asset.id, asset.version, reason.trim() || undefined);
      }
      setReason("");
      await loadAsset();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to update archive state.");
    }
  };

  return (
    <AuthGuard>
      <main className="mx-auto max-w-5xl space-y-6 px-6 py-8">
        <div className="flex items-center justify-between">
          <Link href="/assets" className="text-sm text-sky-400 hover:underline">
            ← Back to Equipment Assets
          </Link>
        </div>

        {error && (
          <div role="alert" className="rounded-md border border-rose-500/40 bg-rose-950/50 px-4 py-3 text-sm text-rose-200">
            {error}
          </div>
        )}

        {loading || !asset ? (
          <div className="rounded-lg border border-slate-800 bg-slate-900/60 p-6 text-sm text-slate-400">
            {loading ? "Loading asset..." : "Asset not available."}
          </div>
        ) : (
          <>
            <section className="rounded-lg border border-slate-800 bg-slate-900/60 p-6">
              <div className="flex flex-wrap items-start justify-between gap-4">
                <div>
                  <span className="font-mono text-xs text-sky-400">{asset.assetTag}</span>
                  <h1 className="text-2xl font-semibold text-white">{asset.name}</h1>
                  <p className="text-sm text-slate-400">
                    {asset.categoryCode} — {asset.categoryName} · Version {asset.version}
                  </p>
                </div>
                <div className="flex gap-2 text-xs font-medium">
                  <span className="rounded-full border border-slate-700 bg-slate-800 px-3 py-1 text-white">
                    Status: {asset.status}
                  </span>
                  <span className="rounded-full border border-slate-700 bg-slate-800 px-3 py-1 text-sky-300">
                    Warranty: {asset.warrantyStatus}
                  </span>
                </div>
              </div>

              <dl className="mt-6 grid gap-4 text-sm sm:grid-cols-2 lg:grid-cols-3">
                <div>
                  <dt className="text-slate-400">Location</dt>
                  <dd className="text-white">
                    {[asset.siteName, asset.buildingName, asset.floorName, asset.facilityUnitName]
                      .filter(Boolean)
                      .join(" / ")}
                  </dd>
                </div>
                <div>
                  <dt className="text-slate-400">Manufacturer / Model</dt>
                  <dd className="text-white">
                    {asset.manufacturer || "—"} {asset.modelNumber ? `/ ${asset.modelNumber}` : ""}
                  </dd>
                </div>
                <div>
                  <dt className="text-slate-400">Serial Number</dt>
                  <dd className="text-white">{asset.serialNumber || "—"}</dd>
                </div>
                <div>
                  <dt className="text-slate-400">Warranty Window</dt>
                  <dd className="text-white">
                    {asset.warrantyStartDate || "—"} → {asset.warrantyEndDate || "—"}
                  </dd>
                </div>
                <div>
                  <dt className="text-slate-400">Scoped QR / Asset Lookup Target</dt>
                  <dd className="font-mono text-xs text-slate-300">/assets/{asset.id}</dd>
                </div>
              </dl>
            </section>

            {canManage && (
              <section className="space-y-3 rounded-lg border border-slate-800 bg-slate-900/60 p-6">
                <h2 className="text-lg font-medium text-white">Lifecycle Actions</h2>
                <div className="flex flex-wrap items-center gap-3">
                  <select
                    aria-label="Target status"
                    disabled={asset.status === "Archived"}
                    value={targetStatus}
                    onChange={(e) => setTargetStatus(e.target.value as Exclude<AssetStatus, "Archived">)}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white disabled:opacity-40"
                  >
                    <option value="Operational">Operational</option>
                    <option value="UnderMaintenance">UnderMaintenance</option>
                    <option value="OutOfService">OutOfService</option>
                    <option value="Retired">Retired</option>
                  </select>
                  <input
                    type="text"
                    placeholder="Reason (optional)"
                    value={reason}
                    onChange={(e) => setReason(e.target.value)}
                    className="rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <button
                    type="button"
                    disabled={asset.status === "Archived"}
                    onClick={handleStatusChange}
                    className="rounded-md bg-sky-600 px-3 py-2 text-sm font-medium text-white hover:bg-sky-500 disabled:opacity-40"
                  >
                    Update Status
                  </button>
                  <button
                    type="button"
                    onClick={handleArchiveToggle}
                    className="rounded-md border border-amber-500/40 bg-amber-950/40 px-3 py-2 text-sm font-medium text-amber-200 hover:bg-amber-900/40"
                  >
                    {asset.status === "Archived" ? "Restore Asset" : "Archive Asset"}
                  </button>
                </div>
              </section>
            )}

            <section className="rounded-lg border border-slate-800 bg-slate-900/60 p-6">
              <h2 className="text-lg font-medium text-white">Lifecycle History</h2>
              {history.length === 0 ? (
                <p className="mt-2 text-sm text-slate-400">No lifecycle events recorded.</p>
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

            <section className="rounded-lg border border-slate-800 bg-slate-900/40 p-4 text-xs text-slate-400">
              Service history and secure equipment attachments will integrate with upcoming Work Orders (FEAT-008) and
              Object Storage modules.
            </section>
          </>
        )}
      </main>
    </AuthGuard>
  );
}

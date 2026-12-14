"use client";

import React, { useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { ApiClientError, apiClient } from "@/lib/api-client";
import type { SiteResponse } from "@/lib/facilities-types";
import type {
  InventoryBalanceDto,
  InventoryMovementDto,
  InventoryStoreDto,
  SparePartDto,
} from "@/lib/inventory-types";

export default function InventoryPage() {
  const { selectedWorkspace, effectivePermissions } = useWorkspace();
  const tenantId = selectedWorkspace?.tenantId ?? null;
  const canManage = effectivePermissions.includes("tenant.inventory.manage");
  const canAdjust = effectivePermissions.includes("tenant.inventory.adjust");

  const [sites, setSites] = useState<SiteResponse[]>([]);
  const [parts, setParts] = useState<SparePartDto[]>([]);
  const [stores, setStores] = useState<InventoryStoreDto[]>([]);
  const [balances, setBalances] = useState<InventoryBalanceDto[]>([]);
  const [movements, setMovements] = useState<InventoryMovementDto[]>([]);
  const [selectedStoreId, setSelectedStoreId] = useState("");

  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);

  // Create Part form
  const [sku, setSku] = useState("");
  const [partName, setPartName] = useState("");
  const [uom, setUom] = useState("EA");
  const [unitCost, setUnitCost] = useState("0");
  const [reorderPoint, setReorderPoint] = useState("0");

  // Create Store form
  const [storeSiteId, setStoreSiteId] = useState("");
  const [storeCode, setStoreCode] = useState("");
  const [storeName, setStoreName] = useState("");

  // Receive Stock form
  const [rcvStoreId, setRcvStoreId] = useState("");
  const [rcvPartId, setRcvPartId] = useState("");
  const [rcvQty, setRcvQty] = useState("1");
  const [rcvNotes, setRcvNotes] = useState("");

  // Adjust Stock form
  const [adjStoreId, setAdjStoreId] = useState("");
  const [adjPartId, setAdjPartId] = useState("");
  const [adjDelta, setAdjDelta] = useState("0");
  const [adjReason, setAdjReason] = useState("");

  const requestVersionRef = useRef(0);

  const loadInventory = useCallback(async () => {
    const version = ++requestVersionRef.current;
    if (!tenantId) {
      setSites([]);
      setParts([]);
      setStores([]);
      setBalances([]);
      setMovements([]);
      return;
    }

    setLoading(true);
    setError(null);
    try {
      const storeFilter = selectedStoreId || undefined;
      const [sitesRes, partsRes, storesRes, balancesRes, movementsRes] = await Promise.all([
        apiClient.listSites(tenantId),
        apiClient.listSpareParts(tenantId),
        apiClient.listInventoryStores(tenantId),
        apiClient.listInventoryBalances(tenantId, storeFilter),
        apiClient.listInventoryMovements(tenantId, storeFilter),
      ]);

      if (requestVersionRef.current !== version) return;

      setSites(sitesRes.items);
      setParts(partsRes.items);
      setStores(storesRes.items);
      setBalances(balancesRes.items);
      setMovements(movementsRes.items);
    } catch (err) {
      if (requestVersionRef.current !== version) return;
      setError(err instanceof ApiClientError ? err.message : "Failed to load inventory data.");
    } finally {
      if (requestVersionRef.current === version) {
        setLoading(false);
      }
    }
  }, [tenantId, selectedStoreId]);

  useEffect(() => {
    setSelectedStoreId("");
    setSites([]);
    setParts([]);
    setStores([]);
    setBalances([]);
    setMovements([]);
    setStatusMessage(null);
    setError(null);
  }, [tenantId]);

  useEffect(() => {
    void loadInventory();
  }, [loadInventory]);

  const handleCreatePart = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId) return;
    setError(null);
    setStatusMessage(null);
    try {
      await apiClient.createSparePart(tenantId, {
        sku: sku.trim(),
        name: partName.trim(),
        unitOfMeasure: uom.trim(),
        unitCost: Number(unitCost),
        reorderPoint: Number(reorderPoint),
      });
      setSku("");
      setPartName("");
      setStatusMessage("Spare part created.");
      await loadInventory();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to create spare part.");
    }
  };

  const handleCreateStore = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId) return;
    setError(null);
    setStatusMessage(null);
    try {
      await apiClient.createInventoryStore(tenantId, {
        siteId: storeSiteId,
        code: storeCode.trim(),
        name: storeName.trim(),
      });
      setStoreCode("");
      setStoreName("");
      setStatusMessage("Inventory store created.");
      await loadInventory();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to create inventory store.");
    }
  };

  const handleReceiveStock = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId) return;
    setError(null);
    setStatusMessage(null);
    try {
      await apiClient.receiveInventoryStock(tenantId, {
        storeId: rcvStoreId,
        partId: rcvPartId,
        quantity: Number(rcvQty),
        idempotencyKey: `ui-rcv-${crypto.randomUUID()}`,
        notes: rcvNotes.trim() || null,
      });
      setRcvNotes("");
      setStatusMessage("Stock received.");
      await loadInventory();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to receive stock.");
    }
  };

  const handleAdjustStock = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId) return;
    setError(null);
    setStatusMessage(null);
    try {
      await apiClient.adjustInventoryStock(tenantId, {
        storeId: adjStoreId,
        partId: adjPartId,
        quantityDelta: Number(adjDelta),
        idempotencyKey: `ui-adj-${crypto.randomUUID()}`,
        reason: adjReason.trim(),
      });
      setAdjReason("");
      setStatusMessage("Stock adjusted.");
      await loadInventory();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to adjust stock.");
    }
  };

  const lowStockCount = balances.filter((b) => b.availableQuantity <= b.reorderPoint).length;

  return (
    <AuthGuard>
      <main className="mx-auto max-w-6xl space-y-6 px-6 py-8">
        <div className="flex flex-wrap items-center justify-between gap-4">
          <div>
            <h1 className="text-2xl font-semibold text-white">Spare Parts &amp; Inventory</h1>
            <p className="text-sm text-slate-400">
              {selectedWorkspace
                ? `Workspace: ${selectedWorkspace.tenantDisplayName} (${selectedWorkspace.role})`
                : "Select a workspace to manage spare parts and stock balances."}
            </p>
          </div>
          <div className="flex items-center gap-3">
            <select
              aria-label="Filter by Store"
              value={selectedStoreId}
              onChange={(e) => setSelectedStoreId(e.target.value)}
              className="rounded-lg border border-slate-700 bg-slate-900 px-3 py-2 text-sm text-slate-100"
            >
              <option value="">All Stores</option>
              {stores.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.code} — {s.name}
                </option>
              ))}
            </select>
            <Link
              href="/work-orders"
              className="rounded-lg border border-slate-700 px-3 py-2 text-sm text-slate-200 hover:bg-slate-800"
            >
              Work Orders
            </Link>
          </div>
        </div>

        {error && (
          <div role="alert" className="rounded-lg border border-rose-500/40 bg-rose-950/50 px-4 py-3 text-sm text-rose-200">
            {error}
          </div>
        )}
        {statusMessage && (
          <div className="rounded-lg border border-emerald-500/40 bg-emerald-950/50 px-4 py-3 text-sm text-emerald-200">
            {statusMessage}
          </div>
        )}

        <section className="grid grid-cols-1 gap-4 sm:grid-cols-4">
          <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-4">
            <div className="text-xs uppercase text-slate-400">Active Parts</div>
            <div className="mt-1 text-2xl font-semibold text-white">{parts.length}</div>
          </div>
          <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-4">
            <div className="text-xs uppercase text-slate-400">Stores</div>
            <div className="mt-1 text-2xl font-semibold text-white">{stores.length}</div>
          </div>
          <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-4">
            <div className="text-xs uppercase text-slate-400">Low-Stock Alerts</div>
            <div className="mt-1 text-2xl font-semibold text-amber-300">{lowStockCount}</div>
          </div>
          <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-4">
            <div className="text-xs uppercase text-slate-400">Movements</div>
            <div className="mt-1 text-2xl font-semibold text-white">{movements.length}</div>
          </div>
        </section>

        <section className="rounded-xl border border-slate-800 bg-slate-900/60 p-5">
          <div className="mb-3 flex items-center justify-between">
            <h2 className="text-lg font-medium text-white">Stock Balances</h2>
            {loading && <span className="text-xs text-slate-400">Loading...</span>}
          </div>
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead className="border-b border-slate-800 text-xs uppercase text-slate-400">
                <tr>
                  <th className="py-2 pr-4">Store</th>
                  <th className="py-2 pr-4">SKU</th>
                  <th className="py-2 pr-4">Part</th>
                  <th className="py-2 pr-4">On Hand</th>
                  <th className="py-2 pr-4">Reserved</th>
                  <th className="py-2 pr-4">Available</th>
                  <th className="py-2">Status</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-800/70 text-slate-200">
                {balances.length === 0 ? (
                  <tr>
                    <td colSpan={7} className="py-4 text-center text-slate-400">
                      No stock balances recorded yet.
                    </td>
                  </tr>
                ) : (
                  balances.map((b) => {
                    const isLow = b.availableQuantity <= b.reorderPoint;
                    return (
                      <tr key={b.id}>
                        <td className="py-2 pr-4 font-mono text-xs">{b.storeCode}</td>
                        <td className="py-2 pr-4 font-mono text-xs">{b.sku}</td>
                        <td className="py-2 pr-4">{b.partName}</td>
                        <td className="py-2 pr-4">{b.onHandQuantity}</td>
                        <td className="py-2 pr-4">{b.reservedQuantity}</td>
                        <td className="py-2 pr-4">{b.availableQuantity}</td>
                        <td className="py-2">
                          <span
                            className={`rounded-full px-2 py-0.5 text-xs font-medium ${
                              isLow
                                ? "bg-amber-500/20 text-amber-300"
                                : "bg-emerald-500/20 text-emerald-300"
                            }`}
                          >
                            {isLow ? "Low Stock" : "Healthy"}
                          </span>
                        </td>
                      </tr>
                    );
                  })
                )}
              </tbody>
            </table>
          </div>
        </section>

        {(canManage || canAdjust) && (
          <section className="grid grid-cols-1 gap-6 lg:grid-cols-2">
            {canManage && (
              <form onSubmit={handleCreatePart} className="space-y-3 rounded-xl border border-slate-800 bg-slate-900/60 p-5">
                <h2 className="text-base font-medium text-white">Add Spare Part</h2>
                <div className="grid grid-cols-2 gap-3">
                  <input
                    required
                    placeholder="SKU (e.g. BRG-205)"
                    value={sku}
                    onChange={(e) => setSku(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <input
                    required
                    placeholder="Part Name"
                    value={partName}
                    onChange={(e) => setPartName(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <input
                    required
                    placeholder="UOM (EA)"
                    value={uom}
                    onChange={(e) => setUom(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <input
                    required
                    type="number"
                    step="0.01"
                    min="0"
                    placeholder="Unit Cost"
                    value={unitCost}
                    onChange={(e) => setUnitCost(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <input
                    required
                    type="number"
                    step="0.01"
                    min="0"
                    placeholder="Reorder Point"
                    value={reorderPoint}
                    onChange={(e) => setReorderPoint(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                </div>
                <button type="submit" className="rounded-lg bg-sky-600 px-4 py-2 text-sm font-medium text-white hover:bg-sky-500">
                  Create Part
                </button>
              </form>
            )}

            {canManage && (
              <form onSubmit={handleCreateStore} className="space-y-3 rounded-xl border border-slate-800 bg-slate-900/60 p-5">
                <h2 className="text-base font-medium text-white">Add Inventory Store</h2>
                <select
                  required
                  value={storeSiteId}
                  onChange={(e) => setStoreSiteId(e.target.value)}
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                >
                  <option value="">Select Site</option>
                  {sites.map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.code} — {s.name}
                    </option>
                  ))}
                </select>
                <div className="grid grid-cols-2 gap-3">
                  <input
                    required
                    placeholder="Store Code"
                    value={storeCode}
                    onChange={(e) => setStoreCode(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <input
                    required
                    placeholder="Store Name"
                    value={storeName}
                    onChange={(e) => setStoreName(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                </div>
                <button type="submit" className="rounded-lg bg-sky-600 px-4 py-2 text-sm font-medium text-white hover:bg-sky-500">
                  Create Store
                </button>
              </form>
            )}

            {canManage && (
              <form onSubmit={handleReceiveStock} className="space-y-3 rounded-xl border border-slate-800 bg-slate-900/60 p-5">
                <h2 className="text-base font-medium text-white">Receive Stock</h2>
                <div className="grid grid-cols-2 gap-3">
                  <select
                    required
                    value={rcvStoreId}
                    onChange={(e) => setRcvStoreId(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  >
                    <option value="">Select Store</option>
                    {stores.map((s) => (
                      <option key={s.id} value={s.id}>{s.code}</option>
                    ))}
                  </select>
                  <select
                    required
                    value={rcvPartId}
                    onChange={(e) => setRcvPartId(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  >
                    <option value="">Select Part</option>
                    {parts.map((p) => (
                      <option key={p.id} value={p.id}>{p.sku}</option>
                    ))}
                  </select>
                  <input
                    required
                    type="number"
                    step="0.01"
                    min="0.01"
                    value={rcvQty}
                    onChange={(e) => setRcvQty(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <input
                    placeholder="Notes"
                    value={rcvNotes}
                    onChange={(e) => setRcvNotes(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                </div>
                <button type="submit" className="rounded-lg bg-emerald-600 px-4 py-2 text-sm font-medium text-white hover:bg-emerald-500">
                  Receive
                </button>
              </form>
            )}

            {canAdjust && (
              <form onSubmit={handleAdjustStock} className="space-y-3 rounded-xl border border-slate-800 bg-slate-900/60 p-5">
                <h2 className="text-base font-medium text-white">Cycle Count Adjustment</h2>
                <div className="grid grid-cols-2 gap-3">
                  <select
                    required
                    value={adjStoreId}
                    onChange={(e) => setAdjStoreId(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  >
                    <option value="">Select Store</option>
                    {stores.map((s) => (
                      <option key={s.id} value={s.id}>{s.code}</option>
                    ))}
                  </select>
                  <select
                    required
                    value={adjPartId}
                    onChange={(e) => setAdjPartId(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  >
                    <option value="">Select Part</option>
                    {parts.map((p) => (
                      <option key={p.id} value={p.id}>{p.sku}</option>
                    ))}
                  </select>
                  <input
                    required
                    type="number"
                    step="0.01"
                    placeholder="Delta (+/-)"
                    value={adjDelta}
                    onChange={(e) => setAdjDelta(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                  <input
                    required
                    placeholder="Adjustment Reason"
                    value={adjReason}
                    onChange={(e) => setAdjReason(e.target.value)}
                    className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                  />
                </div>
                <button type="submit" className="rounded-lg bg-amber-600 px-4 py-2 text-sm font-medium text-white hover:bg-amber-500">
                  Adjust Stock
                </button>
              </form>
            )}
          </section>
        )}

        <section className="rounded-xl border border-slate-800 bg-slate-900/60 p-5">
          <h2 className="mb-3 text-lg font-medium text-white">Movement Ledger</h2>
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead className="border-b border-slate-800 text-xs uppercase text-slate-400">
                <tr>
                  <th className="py-2 pr-4">Type</th>
                  <th className="py-2 pr-4">Store</th>
                  <th className="py-2 pr-4">SKU</th>
                  <th className="py-2 pr-4">Qty</th>
                  <th className="py-2 pr-4">Balance After</th>
                  <th className="py-2">Notes</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-800/70 text-slate-200">
                {movements.length === 0 ? (
                  <tr>
                    <td colSpan={6} className="py-4 text-center text-slate-400">
                      No movements recorded yet.
                    </td>
                  </tr>
                ) : (
                  movements.map((m) => (
                    <tr key={m.id}>
                      <td className="py-2 pr-4 font-medium">{m.movementType}</td>
                      <td className="py-2 pr-4 font-mono text-xs">{m.storeCode}</td>
                      <td className="py-2 pr-4 font-mono text-xs">{m.sku}</td>
                      <td className="py-2 pr-4">{m.quantity}</td>
                      <td className="py-2 pr-4">{m.balanceAfterOnHand}</td>
                      <td className="py-2 text-slate-400">{m.notes ?? "—"}</td>
                    </tr>
                  ))
                )}
              </tbody>
            </table>
          </div>
        </section>
      </main>
    </AuthGuard>
  );
}

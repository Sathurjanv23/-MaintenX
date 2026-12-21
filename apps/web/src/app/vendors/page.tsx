"use client";

import React, { useCallback, useEffect, useRef, useState } from "react";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { ApiClientError, apiClient } from "@/lib/api-client";
import type { VendorAssignmentDto, VendorDto } from "@/lib/vendors-types";

export default function VendorsPage() {
  const { selectedWorkspace, effectivePermissions } = useWorkspace();
  const tenantId = selectedWorkspace?.tenantId ?? null;
  const canReadVendors = effectivePermissions.includes("tenant.vendors.read");
  const canManageVendors = effectivePermissions.includes("tenant.vendors.manage");

  const [vendors, setVendors] = useState<VendorDto[]>([]);
  const [portalAssignments, setPortalAssignments] = useState<VendorAssignmentDto[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [statusMsg, setStatusMsg] = useState<string | null>(null);

  const [code, setCode] = useState("");
  const [name, setName] = useState("");
  const [trade, setTrade] = useState("");
  const [email, setEmail] = useState("");

  const requestVersionRef = useRef(0);

  const loadData = useCallback(async () => {
    const version = ++requestVersionRef.current;
    if (!tenantId) {
      setVendors([]);
      setPortalAssignments([]);
      return;
    }

    setLoading(true);
    setError(null);
    try {
      if (canReadVendors) {
        const res = await apiClient.listVendors(tenantId);
        if (requestVersionRef.current !== version) return;
        setVendors(res.items);
      } else {
        setVendors([]);
      }

      try {
        const portal = await apiClient.listVendorPortalAssignments(tenantId);
        if (requestVersionRef.current === version) {
          setPortalAssignments(portal);
        }
      } catch {
        if (requestVersionRef.current === version) {
          setPortalAssignments([]);
        }
      }
    } catch (err) {
      if (requestVersionRef.current !== version) return;
      setError(err instanceof ApiClientError ? err.message : "Failed to load vendor data.");
    } finally {
      if (requestVersionRef.current === version) {
        setLoading(false);
      }
    }
  }, [tenantId, canReadVendors]);

  useEffect(() => {
    setVendors([]);
    setPortalAssignments([]);
    setError(null);
    setStatusMsg(null);
  }, [tenantId]);

  useEffect(() => {
    void loadData();
  }, [loadData]);

  const handleCreateVendor = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!tenantId) return;
    setError(null);
    setStatusMsg(null);
    try {
      await apiClient.createVendor(tenantId, {
        code: code.trim(),
        name: name.trim(),
        tradeSpecialty: trade.trim(),
        contactEmail: email.trim(),
      });
      setCode("");
      setName("");
      setTrade("");
      setEmail("");
      setStatusMsg("Vendor onboarded.");
      await loadData();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to onboard vendor.");
    }
  };

  const handleAcknowledge = async (assignmentId: string) => {
    if (!tenantId) return;
    setError(null);
    try {
      await apiClient.acknowledgeVendorAssignment(tenantId, assignmentId, "Acknowledged via portal");
      setStatusMsg("Assignment acknowledged.");
      await loadData();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to acknowledge assignment.");
    }
  };

  return (
    <AuthGuard>
      <main className="mx-auto max-w-6xl space-y-6 px-6 py-8">
        <div>
          <h1 className="text-2xl font-semibold text-white">Vendor Management &amp; Portal</h1>
          <p className="text-sm text-slate-400">
            {selectedWorkspace
              ? `Workspace: ${selectedWorkspace.tenantDisplayName} (${selectedWorkspace.role})`
              : "Select a workspace to manage external vendors or view scoped portal assignments."}
          </p>
        </div>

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

        {canReadVendors && (
          <section className="rounded-xl border border-slate-800 bg-slate-900/60 p-5">
            <div className="mb-3 flex items-center justify-between">
              <h2 className="text-lg font-medium text-white">Vendor Directory</h2>
              {loading && <span className="text-xs text-slate-400">Loading...</span>}
            </div>
            <div className="overflow-x-auto">
              <table className="w-full text-left text-sm">
                <thead className="border-b border-slate-800 text-xs uppercase text-slate-400">
                  <tr>
                    <th className="py-2 pr-4">Code</th>
                    <th className="py-2 pr-4">Name</th>
                    <th className="py-2 pr-4">Trade</th>
                    <th className="py-2 pr-4">Email</th>
                    <th className="py-2">Status</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-slate-800/70 text-slate-200">
                  {vendors.length === 0 ? (
                    <tr>
                      <td colSpan={5} className="py-4 text-center text-slate-400">
                        No vendors onboarded yet.
                      </td>
                    </tr>
                  ) : (
                    vendors.map((v) => (
                      <tr key={v.id}>
                        <td className="py-2 pr-4 font-mono text-xs">{v.code}</td>
                        <td className="py-2 pr-4">{v.name}</td>
                        <td className="py-2 pr-4">{v.tradeSpecialty}</td>
                        <td className="py-2 pr-4 text-slate-300">{v.contactEmail}</td>
                        <td className="py-2">{v.status}</td>
                      </tr>
                    ))
                  )}
                </tbody>
              </table>
            </div>
          </section>
        )}

        {canManageVendors && (
          <form onSubmit={handleCreateVendor} className="space-y-3 rounded-xl border border-slate-800 bg-slate-900/60 p-5">
            <h2 className="text-base font-medium text-white">Onboard Vendor</h2>
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <input
                required
                placeholder="Vendor Code (e.g. APEX-HVAC)"
                value={code}
                onChange={(e) => setCode(e.target.value)}
                className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              />
              <input
                required
                placeholder="Vendor Name"
                value={name}
                onChange={(e) => setName(e.target.value)}
                className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              />
              <input
                required
                placeholder="Trade Specialty"
                value={trade}
                onChange={(e) => setTrade(e.target.value)}
                className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              />
              <input
                required
                type="email"
                placeholder="Contact Email"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
              />
            </div>
            <button type="submit" className="rounded-lg bg-sky-600 px-4 py-2 text-sm font-medium text-white hover:bg-sky-500">
              Onboard Vendor
            </button>
          </form>
        )}

        <section className="rounded-xl border border-slate-800 bg-slate-900/60 p-5">
          <h2 className="mb-3 text-lg font-medium text-white">Scoped Vendor Portal Assignments</h2>
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead className="border-b border-slate-800 text-xs uppercase text-slate-400">
                <tr>
                  <th className="py-2 pr-4">WO Ref</th>
                  <th className="py-2 pr-4">Title</th>
                  <th className="py-2 pr-4">Vendor</th>
                  <th className="py-2 pr-4">Status</th>
                  <th className="py-2">Action</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-800/70 text-slate-200">
                {portalAssignments.length === 0 ? (
                  <tr>
                    <td colSpan={5} className="py-4 text-center text-slate-400">
                      No active vendor portal assignments.
                    </td>
                  </tr>
                ) : (
                  portalAssignments.map((a) => (
                    <tr key={a.id}>
                      <td className="py-2 pr-4 font-mono text-xs">{a.workOrderReference}</td>
                      <td className="py-2 pr-4">{a.workOrderTitle}</td>
                      <td className="py-2 pr-4">{a.vendorName}</td>
                      <td className="py-2 pr-4">{a.status}</td>
                      <td className="py-2">
                        {a.status === "Assigned" && (
                          <button
                            type="button"
                            onClick={() => void handleAcknowledge(a.id)}
                            className="rounded bg-emerald-600 px-2.5 py-1 text-xs font-medium text-white hover:bg-emerald-500"
                          >
                            Acknowledge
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
      </main>
    </AuthGuard>
  );
}

import React from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import AnalyticsPage from "@/app/analytics/page";

const useWorkspaceMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  usePathname: () => "/analytics",
}));

vi.mock("@/components/auth/AuthGuard", () => ({
  AuthGuard: ({ children }: { children: React.ReactNode }) => <>{children}</>,
}));

vi.mock("@/components/workspace/WorkspaceContext", () => ({
  useWorkspace: () => useWorkspaceMock(),
}));

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  vi.clearAllMocks();
});

const workspaceA = {
  membershipId: "m-1",
  tenantId: "tenant-a",
  tenantSlug: "org-a",
  tenantDisplayName: "Org A",
  role: "Owner",
  status: "Active",
  tenantStatus: "Active",
  isSelectable: true,
  createdAtUtc: "2026-12-06T00:00:00Z",
};

const workspaceB = {
  ...workspaceA,
  membershipId: "m-2",
  tenantId: "tenant-b",
  tenantSlug: "org-b",
  tenantDisplayName: "Org B",
};

describe("AnalyticsPage", () => {
  it("renders executive KPIs, cost disclaimer, and clears stale data on workspace switch", async () => {
    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: workspaceA,
      effectivePermissions: ["tenant.workorders.read", "tenant.audit.read"],
    });

    vi.stubGlobal(
      "fetch",
      vi.fn(async (url: string | URL | Request, init?: RequestInit) => {
        const tenantHeader = new Headers(init?.headers).get("X-Tenant-Id");
        const u = String(url);
        if (u.includes("/sites")) {
          return new Response(
            JSON.stringify({
              items: [{ id: "s-1", code: tenantHeader === "tenant-a" ? "NORTH-A" : "SOUTH-B", name: "Plant" }],
              page: 1,
              pageSize: 100,
              totalCount: 1,
            }),
            { status: 200 }
          );
        }
        if (u.includes("/api/v1/analytics/overview")) {
          return new Response(
            JSON.stringify({
              fromUtc: "2026-11-14T00:00:00Z",
              toUtc: "2026-12-14T00:00:00Z",
              asOfUtc: "2026-12-14T00:00:00Z",
              totalWorkOrders: tenantHeader === "tenant-a" ? 12 : 44,
              openWorkOrders: 3,
              inProgressWorkOrders: 2,
              onHoldWorkOrders: 0,
              completedOrClosedWorkOrders: 7,
              cancelledWorkOrders: 0,
              overdueOpenWorkOrders: 1,
              preventiveWorkOrders: 4,
              reactiveWorkOrders: 8,
              meanTimeToResolutionHours: 5.5,
              meanFirstResponseHours: 1.25,
              slaCompliancePercent: 88.5,
              preventiveCompletionPercent: 100,
              costDataSourceNotice: "Aggregated from recorded WorkOrder LaborMinutes, LaborCost, and PartsCost fields only.",
            }),
            { status: 200 }
          );
        }
        if (u.includes("/api/v1/analytics/sla")) {
          return new Response(
            JSON.stringify({
              fromUtc: "2026-11-14T00:00:00Z",
              toUtc: "2026-12-14T00:00:00Z",
              asOfUtc: "2026-12-14T00:00:00Z",
              totalEvaluatedWithDueDate: 10,
              totalMet: 9,
              totalBreached: 1,
              totalWithoutDueDate: 2,
              overallCompliancePercent: 90,
              byPriority: [{ priority: "High", evaluatedCount: 5, metCount: 5, breachedCount: 0, openOverdueCount: 0, compliancePercent: 100 }],
            }),
            { status: 200 }
          );
        }
        if (u.includes("/api/v1/analytics/costs")) {
          return new Response(
            JSON.stringify({
              fromUtc: "2026-11-14T00:00:00Z",
              toUtc: "2026-12-14T00:00:00Z",
              asOfUtc: "2026-12-14T00:00:00Z",
              currencyNotice: "Tenant-recorded decimal amounts",
              costDataSourceNotice: "Recorded WorkOrder cost fields only.",
              totalWorkOrders: 12,
              totalLaborMinutes: 240,
              totalLaborCost: 500,
              totalPartsCost: 150,
              totalRecordedCost: 650,
              preventiveRecordedCost: 200,
              reactiveRecordedCost: 450,
              bySite: [
                {
                  siteId: "s-1",
                  siteCode: tenantHeader === "tenant-a" ? "NORTH-A" : "SOUTH-B",
                  siteName: "Main Plant",
                  workOrderCount: 12,
                  totalLaborMinutes: 240,
                  totalLaborCost: 500,
                  totalPartsCost: 150,
                  totalRecordedCost: 650,
                },
              ],
            }),
            { status: 200 }
          );
        }
        if (u.includes("/api/v1/analytics/workload")) {
          return new Response(
            JSON.stringify({
              fromUtc: "2026-11-14T00:00:00Z",
              toUtc: "2026-12-14T00:00:00Z",
              asOfUtc: "2026-12-14T00:00:00Z",
              unassignedActiveCount: 1,
              technicians: [],
            }),
            { status: 200 }
          );
        }
        return new Response(
          JSON.stringify({
            fromUtc: "2026-11-14T00:00:00Z",
            toUtc: "2026-12-14T00:00:00Z",
            asOfUtc: "2026-12-14T00:00:00Z",
            topAssets: [],
          }),
          { status: 200 }
        );
      })
    );

    const { rerender } = render(<AnalyticsPage />);
    await waitFor(() => expect(screen.getByText("88.50%")).toBeTruthy());
    expect(screen.getByText("Export CSV")).toBeTruthy();
    expect(screen.getByText("Recorded Cost Summary (650.00)")).toBeTruthy();

    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: workspaceB,
      effectivePermissions: ["tenant.workorders.read"],
    });
    rerender(<AnalyticsPage />);
    await waitFor(() => expect(screen.getByText("44")).toBeTruthy());
    // Member without tenant.audit.read does not see Cost Summary or Export CSV
    expect(screen.queryByText("Export CSV")).toBeNull();
    expect(screen.queryByText(/Recorded Cost Summary/)).toBeNull();
  });
});

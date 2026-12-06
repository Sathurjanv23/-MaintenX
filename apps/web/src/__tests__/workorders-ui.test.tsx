import React from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import WorkOrdersPage from "@/app/work-orders/page";
import WorkOrderDetailPage from "@/app/work-orders/[id]/page";

const useWorkspaceMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  usePathname: () => "/work-orders",
  useParams: () => ({ id: "wo-1" }),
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

describe("WorkOrdersPage and WorkOrderDetailPage", () => {
  it("clears previous tenant work orders immediately when switching workspace", async () => {
    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: {
        membershipId: "m-1",
        tenantId: "tenant-a",
        tenantSlug: "org-a",
        tenantDisplayName: "Org A",
        role: "Owner",
        status: "Active",
        tenantStatus: "Active",
        isSelectable: true,
        createdAtUtc: "2026-12-06T00:00:00Z",
      },
      effectivePermissions: ["tenant.workorders.read", "tenant.workorders.create"],
    });

    vi.stubGlobal(
      "fetch",
      vi.fn(async (url: string | URL | Request, init?: RequestInit) => {
        const tenantHeader = new Headers(init?.headers).get("X-Tenant-Id");
        const u = String(url);
        if (u.includes("/api/v1/work-orders")) {
          return new Response(
            JSON.stringify({
              items: [
                {
                  id: tenantHeader === "tenant-a" ? "wo-a1" : "wo-b1",
                  tenantId: tenantHeader,
                  referenceNumber: tenantHeader === "tenant-a" ? "WO-000001" : "WO-000002",
                  title: tenantHeader === "tenant-a" ? "Tenant A Leak" : "Tenant B Outage",
                  description: "Desc",
                  category: "Plumbing",
                  priority: "High",
                  status: "Open",
                  siteId: "s-1",
                  siteCode: "HQ",
                  siteName: "HQ",
                  laborMinutes: 0,
                  laborCost: 0,
                  partsCost: 0,
                  version: 1,
                },
              ],
              page: 1,
              pageSize: 10,
              totalCount: 1,
            }),
            { status: 200 }
          );
        }
        return new Response(JSON.stringify({ items: [], page: 1, pageSize: 100, totalCount: 0 }), { status: 200 });
      })
    );

    const { rerender } = render(<WorkOrdersPage />);
    await waitFor(() => expect(screen.getByText("WO-000001")).toBeTruthy());

    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: {
        membershipId: "m-2",
        tenantId: "tenant-b",
        tenantSlug: "org-b",
        tenantDisplayName: "Org B",
        role: "Member",
        status: "Active",
        tenantStatus: "Active",
        isSelectable: true,
        createdAtUtc: "2026-12-06T00:00:00Z",
      },
      effectivePermissions: ["tenant.workorders.read"],
    });

    rerender(<WorkOrdersPage />);
    await waitFor(() => {
      expect(screen.queryByText("WO-000001")).toBeNull();
      expect(screen.getByText("WO-000002")).toBeTruthy();
      expect(screen.queryByText("Submit Maintenance Request")).toBeNull();
    });
  });

  it("renders work order detail, labor/parts costs, and lifecycle history", async () => {
    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: {
        membershipId: "m-1",
        tenantId: "tenant-a",
        tenantSlug: "org-a",
        tenantDisplayName: "Org A",
        role: "Owner",
        status: "Active",
        tenantStatus: "Active",
        isSelectable: true,
        createdAtUtc: "2026-12-06T00:00:00Z",
      },
      effectivePermissions: ["tenant.workorders.read", "tenant.workorders.verify"],
    });

    vi.stubGlobal(
      "fetch",
      vi.fn(async (url: string | URL | Request) => {
        const u = String(url);
        if (u.endsWith("/history?page=1&pageSize=50")) {
          return new Response(
            JSON.stringify({
              items: [
                {
                  id: "h-1",
                  tenantId: "tenant-a",
                  workOrderId: "wo-1",
                  actorUserId: "u-1",
                  action: "ResolutionSubmitted",
                  previousStatus: "InProgress",
                  resultingStatus: "PendingVerification",
                  reason: "Replaced valve",
                  occurredAtUtc: "2026-12-06T12:00:00Z",
                  resultingVersion: 3,
                },
              ],
              page: 1,
              pageSize: 50,
              totalCount: 1,
            }),
            { status: 200 }
          );
        }
        return new Response(
          JSON.stringify({
            id: "wo-1",
            tenantId: "tenant-a",
            referenceNumber: "WO-000001",
            title: "Main Chiller Valve",
            description: "Leaking valve",
            category: "Hvac",
            priority: "High",
            status: "PendingVerification",
            siteId: "s-1",
            siteCode: "HQ",
            siteName: "Headquarters",
            laborMinutes: 45,
            laborCost: 90,
            partsCost: 35,
            version: 3,
          }),
          { status: 200 }
        );
      })
    );

    render(<WorkOrderDetailPage />);
    await waitFor(() => {
      expect(screen.getByText("Main Chiller Valve")).toBeTruthy();
      expect(screen.getByText("Verify & Close")).toBeTruthy();
      expect(screen.getByText(/Replaced valve/)).toBeTruthy();
    });
  });
});

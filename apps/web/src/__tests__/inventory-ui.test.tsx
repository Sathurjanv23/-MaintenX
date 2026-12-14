import React from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import InventoryPage from "@/app/inventory/page";

const useWorkspaceMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  usePathname: () => "/inventory",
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
  createdAtUtc: "2026-12-14T00:00:00Z",
};

const workspaceB = {
  ...workspaceA,
  membershipId: "m-2",
  tenantId: "tenant-b",
  tenantSlug: "org-b",
  tenantDisplayName: "Org B",
};

describe("InventoryPage", () => {
  it("renders balances, low-stock badges, and clears stale data on workspace switch", async () => {
    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: workspaceA,
      effectivePermissions: [
        "tenant.inventory.read",
        "tenant.inventory.manage",
        "tenant.inventory.adjust",
      ],
    });

    vi.stubGlobal(
      "fetch",
      vi.fn(async (url: string | URL | Request, init?: RequestInit) => {
        const tenantHeader = new Headers(init?.headers).get("X-Tenant-Id");
        const u = String(url);
        if (u.includes("/sites")) {
          return new Response(JSON.stringify({ items: [], page: 1, pageSize: 100, totalCount: 0 }), { status: 200 });
        }
        if (u.includes("/inventory/parts")) {
          return new Response(
            JSON.stringify({
              items: [
                {
                  id: "p-1",
                  sku: tenantHeader === "tenant-a" ? "SEAL-A" : "VALVE-B",
                  name: tenantHeader === "tenant-a" ? "Pump Seal A" : "Valve B",
                  unitOfMeasure: "EA",
                  unitCost: 20,
                  reorderPoint: 5,
                  status: "Active",
                  createdAtUtc: "2026-12-14T00:00:00Z",
                  updatedAtUtc: "2026-12-14T00:00:00Z",
                  version: 1,
                },
              ],
              page: 1,
              pageSize: 50,
              totalCount: 1,
            }),
            { status: 200 }
          );
        }
        if (u.includes("/inventory/stores")) {
          return new Response(JSON.stringify({ items: [], page: 1, pageSize: 50, totalCount: 0 }), { status: 200 });
        }
        if (u.includes("/inventory/balances")) {
          return new Response(
            JSON.stringify({
              items: [
                {
                  id: "b-1",
                  storeId: "st-1",
                  storeCode: tenantHeader === "tenant-a" ? "CRIB-A" : "CRIB-B",
                  siteId: "s-1",
                  partId: "p-1",
                  sku: tenantHeader === "tenant-a" ? "SEAL-A" : "VALVE-B",
                  partName: tenantHeader === "tenant-a" ? "Pump Seal A" : "Valve B",
                  unitOfMeasure: "EA",
                  unitCost: 20,
                  onHandQuantity: 3,
                  reservedQuantity: 0,
                  availableQuantity: 3,
                  reorderPoint: 5,
                  updatedAtUtc: "2026-12-14T00:00:00Z",
                  version: 1,
                },
              ],
              page: 1,
              pageSize: 50,
              totalCount: 1,
            }),
            { status: 200 }
          );
        }
        if (u.includes("/inventory/movements")) {
          return new Response(JSON.stringify({ items: [], page: 1, pageSize: 50, totalCount: 0 }), { status: 200 });
        }
        return new Response("{}", { status: 404 });
      })
    );

    const { rerender } = render(<InventoryPage />);

    await waitFor(() => expect(screen.getByText("Pump Seal A")).toBeTruthy());
    expect(screen.getByText("Low Stock")).toBeTruthy();

    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: workspaceB,
      effectivePermissions: ["tenant.inventory.read"],
    });
    rerender(<InventoryPage />);

    await waitFor(() => expect(screen.getByText("Valve B")).toBeTruthy());
    expect(screen.queryByText("Pump Seal A")).toBeNull();
  });
});

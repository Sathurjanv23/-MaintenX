import React from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import AssetsPage from "@/app/assets/page";
import AssetDetailPage from "@/app/assets/[id]/page";

const useWorkspaceMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  usePathname: () => "/assets",
  useParams: () => ({ id: "asset-1" }),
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

describe("AssetsPage and AssetDetailPage", () => {
  it("clears previous tenant assets when switching workspace", async () => {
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
      effectivePermissions: ["tenant.assets.read", "tenant.assets.manage"],
    });

    vi.stubGlobal(
      "fetch",
      vi.fn(async (url: string | URL | Request, init?: RequestInit) => {
        const tenantHeader = new Headers(init?.headers).get("X-Tenant-Id");
        const u = String(url);
        if (u.includes("/api/v1/assets")) {
          return new Response(
            JSON.stringify({
              items: [
                {
                  id: tenantHeader === "tenant-a" ? "a-1" : "b-1",
                  tenantId: tenantHeader,
                  categoryId: "c-1",
                  categoryCode: "HVAC",
                  categoryName: "HVAC",
                  assetTag: tenantHeader === "tenant-a" ? "TAG-A1" : "TAG-B1",
                  name: tenantHeader === "tenant-a" ? "Tenant A Chiller" : "Tenant B Boiler",
                  siteId: "s-1",
                  siteCode: "HQ",
                  siteName: "HQ",
                  status: "Operational",
                  warrantyStatus: "Active",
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

    const { rerender } = render(<AssetsPage />);
    await waitFor(() => expect(screen.getByText("TAG-A1")).toBeTruthy());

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
      effectivePermissions: ["tenant.assets.read"],
    });

    rerender(<AssetsPage />);
    await waitFor(() => {
      expect(screen.queryByText("TAG-A1")).toBeNull();
      expect(screen.getByText("TAG-B1")).toBeTruthy();
      expect(screen.queryByText("Register Equipment Asset")).toBeNull();
    });
  });

  it("renders asset detail, warranty status, and lifecycle history", async () => {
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
      effectivePermissions: ["tenant.assets.read", "tenant.assets.manage"],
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
                  assetId: "asset-1",
                  actorUserId: "u-1",
                  action: "Created",
                  previousStatus: null,
                  resultingStatus: "Operational",
                  resultingSiteId: "s-1",
                  reason: "Initial commission",
                  occurredAtUtc: "2026-12-06T10:00:00Z",
                  resultingVersion: 1,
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
            id: "asset-1",
            tenantId: "tenant-a",
            categoryId: "c-1",
            categoryCode: "HVAC",
            categoryName: "HVAC",
            assetTag: "CHILLER-01",
            name: "Main Chiller",
            siteId: "s-1",
            siteCode: "HQ",
            siteName: "Headquarters",
            status: "Operational",
            warrantyStatus: "ExpiringSoon",
            warrantyStartDate: "2026-01-01",
            warrantyEndDate: "2026-12-20",
            version: 1,
          }),
          { status: 200 }
        );
      })
    );

    render(<AssetDetailPage />);
    await waitFor(() => {
      expect(screen.getByText("Main Chiller")).toBeTruthy();
      expect(screen.getByText("Warranty: ExpiringSoon")).toBeTruthy();
      expect(screen.getByText(/Initial commission/)).toBeTruthy();
    });
  });
});

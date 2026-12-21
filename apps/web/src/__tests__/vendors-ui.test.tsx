import React from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import VendorsPage from "@/app/vendors/page";

const useWorkspaceMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  usePathname: () => "/vendors",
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
  createdAtUtc: "2026-12-20T00:00:00Z",
};

const workspaceB = {
  ...workspaceA,
  membershipId: "m-2",
  tenantId: "tenant-b",
  tenantSlug: "org-b",
  tenantDisplayName: "Org B",
};

describe("VendorsPage", () => {
  it("renders vendor directory and clears stale data on workspace switch", async () => {
    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: workspaceA,
      effectivePermissions: ["tenant.vendors.read", "tenant.vendors.manage"],
    });

    vi.stubGlobal(
      "fetch",
      vi.fn(async (url: string | URL | Request, init?: RequestInit) => {
        const tenantHeader = new Headers(init?.headers).get("X-Tenant-Id");
        const u = String(url);
        if (u.includes("/vendor-portal/assignments")) {
          return new Response(JSON.stringify([]), { status: 200 });
        }
        if (u.includes("/vendors")) {
          return new Response(
            JSON.stringify({
              items: [
                {
                  id: "v-1",
                  code: tenantHeader === "tenant-a" ? "APEX-A" : "VOLT-B",
                  name: tenantHeader === "tenant-a" ? "Apex HVAC A" : "Volt Elec B",
                  tradeSpecialty: "HVAC",
                  contactEmail: "ops@vendor.test",
                  status: "Active",
                  createdAtUtc: "2026-12-20T00:00:00Z",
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
        return new Response("{}", { status: 404 });
      })
    );

    const { rerender } = render(<VendorsPage />);
    await waitFor(() => expect(screen.getByText("Apex HVAC A")).toBeTruthy());

    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: workspaceB,
      effectivePermissions: ["tenant.vendors.read"],
    });
    rerender(<VendorsPage />);

    await waitFor(() => expect(screen.getByText("Volt Elec B")).toBeTruthy());
    expect(screen.queryByText("Apex HVAC A")).toBeNull();
  });
});

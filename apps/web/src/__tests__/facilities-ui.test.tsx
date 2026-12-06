import React from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import FacilitiesPage from "@/app/facilities/page";

const useWorkspaceMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  usePathname: () => "/facilities",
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

describe("FacilitiesPage", () => {
  it("clears previous tenant sites immediately when switching workspace", async () => {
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
      effectivePermissions: ["tenant.facilities.read", "tenant.facilities.manage"],
    });

    vi.stubGlobal(
      "fetch",
      vi.fn(async (_url: string | URL | Request, init?: RequestInit) => {
        const tenantHeader = new Headers(init?.headers).get("X-Tenant-Id");
        if (tenantHeader === "tenant-a") {
          return new Response(
            JSON.stringify({
              items: [
                {
                  id: "s-a",
                  tenantId: "tenant-a",
                  code: "A-HQ",
                  name: "Tenant A Campus",
                  status: "Active",
                  timeZoneId: "UTC",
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
        return new Response(
          JSON.stringify({
            items: [
              {
                id: "s-b",
                tenantId: "tenant-b",
                code: "B-HQ",
                name: "Tenant B Campus",
                status: "Active",
                timeZoneId: "UTC",
                version: 1,
              },
            ],
            page: 1,
            pageSize: 10,
            totalCount: 1,
          }),
          { status: 200 }
        );
      })
    );

    const { rerender } = render(<FacilitiesPage />);

    await waitFor(() => {
      expect(screen.getByText("Tenant A Campus")).toBeInTheDocument();
      expect(screen.getByRole("button", { name: /New Site/i })).toBeInTheDocument();
    });

    // Switch to Tenant B where user is Member (read-only)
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
      effectivePermissions: ["tenant.facilities.read"],
    });

    rerender(<FacilitiesPage />);

    await waitFor(() => {
      expect(screen.queryByText("Tenant A Campus")).not.toBeInTheDocument();
      expect(screen.getByText("Tenant B Campus")).toBeInTheDocument();
      expect(screen.queryByRole("button", { name: /New Site/i })).not.toBeInTheDocument();
    });
  });

  it("prompts to select a workspace when none is selected", () => {
    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: null,
      effectivePermissions: [],
    });

    render(<FacilitiesPage />);
    expect(screen.getByText(/Select an Active Workspace/i)).toBeInTheDocument();
  });

  it("opens archive confirmation dialog when Archive is clicked", async () => {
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
      effectivePermissions: ["tenant.facilities.read", "tenant.facilities.manage"],
    });

    vi.stubGlobal(
      "fetch",
      vi.fn(async () =>
        new Response(
          JSON.stringify({
            items: [
              {
                id: "s-a",
                tenantId: "tenant-a",
                code: "A-HQ",
                name: "Tenant A Campus",
                status: "Active",
                timeZoneId: "UTC",
                version: 1,
              },
            ],
            page: 1,
            pageSize: 10,
            totalCount: 1,
          }),
          { status: 200 }
        )
      )
    );

    render(<FacilitiesPage />);
    await waitFor(() => expect(screen.getByText("Tenant A Campus")).toBeInTheDocument());

    fireEvent.click(screen.getByRole("button", { name: /^Archive$/i }));
    expect(screen.getByRole("dialog")).toBeInTheDocument();
  });
});

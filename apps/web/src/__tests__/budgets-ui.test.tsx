import React from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import BudgetsPage from "@/app/budgets/page";

const useWorkspaceMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  usePathname: () => "/budgets",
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
  createdAtUtc: "2026-12-19T00:00:00Z",
};

const workspaceB = {
  ...workspaceA,
  membershipId: "m-2",
  tenantId: "tenant-b",
  tenantSlug: "org-b",
  tenantDisplayName: "Org B",
};

describe("BudgetsPage", () => {
  it("renders budget variance rows and clears stale data on workspace switch", async () => {
    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: workspaceA,
      effectivePermissions: [
        "tenant.budgets.read",
        "tenant.budgets.manage",
        "tenant.budgets.approve",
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
        if (u.includes("/budgets")) {
          return new Response(
            JSON.stringify({
              items: [
                {
                  id: "b-1",
                  code: tenantHeader === "tenant-a" ? "FY26-A" : "FY26-B",
                  name: tenantHeader === "tenant-a" ? "Alpha HVAC Budget" : "Beta Plumbing Budget",
                  siteId: null,
                  siteCode: null,
                  category: "Hvac",
                  costCenter: "CC-1",
                  periodType: "Quarterly",
                  periodStartUtc: "2026-10-01T00:00:00Z",
                  periodEndUtc: "2027-01-01T00:00:00Z",
                  currencyCode: "USD",
                  targetAmount: 1000,
                  status: "Active",
                  actualAmount: 400,
                  committedAmount: 100,
                  remainingAgainstActual: 600,
                  remainingIncludingCommitted: 500,
                  varianceAmount: -600,
                  utilizationPercent: 40,
                  direction: "UnderBudget",
                  createdAtUtc: "2026-12-19T00:00:00Z",
                  updatedAtUtc: "2026-12-19T00:00:00Z",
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

    const { rerender } = render(<BudgetsPage />);

    await waitFor(() => expect(screen.getByText("Alpha HVAC Budget")).toBeTruthy());
    expect(screen.getByText("40.0%")).toBeTruthy();

    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: workspaceB,
      effectivePermissions: ["tenant.budgets.read"],
    });
    rerender(<BudgetsPage />);

    await waitFor(() => expect(screen.getByText("Beta Plumbing Budget")).toBeTruthy());
    expect(screen.queryByText("Alpha HVAC Budget")).toBeNull();
  });
});

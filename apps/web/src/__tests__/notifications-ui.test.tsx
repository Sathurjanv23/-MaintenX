import React from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import NotificationsPage from "@/app/notifications/page";
import { AuthNavBar } from "@/components/auth/AuthNavBar";

const useWorkspaceMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  usePathname: () => "/notifications",
}));

vi.mock("@/components/auth/AuthGuard", () => ({
  AuthGuard: ({ children }: { children: React.ReactNode }) => <>{children}</>,
}));

vi.mock("@/components/auth/AuthSessionContext", () => ({
  useAuthSession: () => ({
    session: { email: "tech@maintenx.test" },
    isAuthenticated: true,
    isBusy: false,
    logout: vi.fn(),
  }),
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

describe("NotificationsPage and AuthNavBar unread badge", () => {
  it("clears previous tenant notifications when workspace switches and supports mark read + preferences", async () => {
    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: workspaceA,
      effectivePermissions: ["tenant.metadata.read"],
    });

    const fetchMock = vi.fn(async (url: string | URL | Request, init?: RequestInit) => {
      const tenantHeader = new Headers(init?.headers).get("X-Tenant-Id");
      const u = String(url);
      if (u.includes("/api/v1/notifications/preferences") && (!init?.method || init.method === "GET")) {
        return new Response(
          JSON.stringify({
            items: [
              { eventType: "WorkOrderAssigned", channel: "InApp", isEnabled: true },
              { eventType: "WorkOrderAssigned", channel: "Email", isEnabled: true },
            ],
          }),
          { status: 200 }
        );
      }
      if (u.includes("/api/v1/notifications/preferences") && init?.method === "PUT") {
        const body = JSON.parse(String(init.body));
        return new Response(
          JSON.stringify({
            eventType: body.eventType,
            channel: body.channel,
            isEnabled: body.isEnabled,
            updatedAtUtc: "2026-12-11T05:00:00Z",
          }),
          { status: 200 }
        );
      }
      if (u.includes("/read") && init?.method === "POST") {
        return new Response(
          JSON.stringify({
            id: "n-a1",
            eventType: "WorkOrderAssigned",
            severity: "Info",
            title: "Tenant A Chiller Alert",
            message: "Assigned to you",
            resourceType: "WorkOrder",
            resourceId: "wo-1",
            isRead: true,
            readAtUtc: "2026-12-11T05:00:00Z",
            createdAtUtc: "2026-12-11T04:00:00Z",
          }),
          { status: 200 }
        );
      }
      if (u.includes("/api/v1/notifications")) {
        return new Response(
          JSON.stringify({
            items: [
              {
                id: tenantHeader === "tenant-a" ? "n-a1" : "n-b1",
                eventType: "WorkOrderAssigned",
                severity: "Info",
                title: tenantHeader === "tenant-a" ? "Tenant A Chiller Alert" : "Tenant B Boiler Alert",
                message: "Assigned to you",
                resourceType: "WorkOrder",
                resourceId: "wo-1",
                isRead: false,
                createdAtUtc: "2026-12-11T04:00:00Z",
              },
            ],
            totalCount: 1,
            unreadCount: 1,
            page: 1,
            pageSize: 50,
          }),
          { status: 200 }
        );
      }
      return new Response(JSON.stringify({}), { status: 200 });
    });

    vi.stubGlobal("fetch", fetchMock);

    const { rerender } = render(<NotificationsPage />);
    await waitFor(() => expect(screen.getByText("Tenant A Chiller Alert")).toBeTruthy());

    // Mark notification read
    fireEvent.click(screen.getByText("Mark read"));
    await waitFor(() => expect(screen.queryByText("Mark read")).toBeNull());

    // Toggle Email preference
    fireEvent.click(screen.getByText("Preferences"));
    const emailCheckbox = await screen.findByLabelText("WorkOrderAssigned Email");
    fireEvent.click(emailCheckbox);
    await waitFor(() =>
      expect(
        fetchMock.mock.calls.some(
          ([u, init]) => String(u).includes("/api/v1/notifications/preferences") && init?.method === "PUT"
        )
      ).toBe(true)
    );

    // Switch workspace -> must clear Tenant A and load Tenant B
    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: workspaceB,
      effectivePermissions: ["tenant.metadata.read"],
    });
    rerender(<NotificationsPage />);
    expect(screen.queryByText("Tenant A Chiller Alert")).toBeNull();
    fireEvent.click(screen.getByText(/Inbox/));
    await waitFor(() => expect(screen.getByText("Tenant B Boiler Alert")).toBeTruthy());
  });

  it("renders unread badge in AuthNavBar for active workspace", async () => {
    useWorkspaceMock.mockReturnValue({
      selectedWorkspace: workspaceA,
      effectivePermissions: ["tenant.metadata.read"],
    });

    vi.stubGlobal(
      "fetch",
      vi.fn(async (url: string | URL | Request) => {
        if (String(url).includes("/api/v1/notifications/unread-count")) {
          return new Response(JSON.stringify({ unreadCount: 3 }), { status: 200 });
        }
        return new Response(JSON.stringify({}), { status: 200 });
      })
    );

    render(<AuthNavBar />);
    const badge = await screen.findByTestId("nav-unread-badge");
    expect(badge.textContent).toBe("3");
  });
});

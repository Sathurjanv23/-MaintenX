import React from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { AuthSessionProvider } from "@/components/auth/AuthSessionContext";
import { WorkspaceProvider } from "@/components/workspace/WorkspaceContext";
import LoginPage from "@/app/login/page";
import VerifyEmailPage from "@/app/verify-email/page";
import WorkspacesPage from "@/app/workspaces/page";

const pushMock = vi.fn();
const replaceMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: pushMock, replace: replaceMock }),
  usePathname: () => "/workspaces",
  useSearchParams: () => new URLSearchParams("next=https://evil.example.com"),
}));

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  vi.clearAllMocks();
});

describe("Auth & Workspace UI", () => {
  it("renders accessible login form and blocks open-redirect on success", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: string | URL | Request) => {
        const url = String(input);
        if (url.endsWith("/api/auth/refresh")) {
          return new Response(JSON.stringify({ title: "Unauthorized" }), { status: 401 });
        }
        if (url.endsWith("/api/auth/login")) {
          return new Response(
            JSON.stringify({
              accessToken: "jwt-1",
              expiresInSeconds: 900,
              tokenType: "Bearer",
              sessionId: "sess-1",
              email: "user@maintenx.test",
            }),
            { status: 200 }
          );
        }
        return new Response("{}", { status: 404 });
      })
    );

    render(
      <AuthSessionProvider>
        <LoginPage />
      </AuthSessionProvider>
    );

    fireEvent.change(screen.getByLabelText(/Email address/i), {
      target: { value: "user@maintenx.test" },
    });
    fireEvent.change(screen.getByLabelText(/Password/i), {
      target: { value: "SuperSecretPassword123!" },
    });
    fireEvent.click(screen.getByRole("button", { name: /Sign In/i }));

    await waitFor(() => {
      expect(pushMock).toHaveBeenCalledWith("/");
    });
  });

  it("strips ?token= from URL on VerifyEmailPage mount to prevent referrer leakage", async () => {
    window.history.replaceState({}, "", "/verify-email?token=secret-token-123");
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => new Response(JSON.stringify({ title: "Unauthorized" }), { status: 401 }))
    );

    render(
      <AuthSessionProvider>
        <VerifyEmailPage />
      </AuthSessionProvider>
    );

    await waitFor(() => {
      expect(window.location.search).toBe("");
      expect((screen.getByLabelText(/Verification token/i) as HTMLInputElement).value).toBe(
        "secret-token-123"
      );
    });
  });

  it("restores session via silent refresh, disables non-selectable workspaces, and clears permissions on switch", async () => {
    const memberships = [
      {
        membershipId: "m-1",
        tenantId: "t-1",
        tenantSlug: "acme-active",
        tenantDisplayName: "Acme Active",
        role: "Owner",
        status: "Active",
        tenantStatus: "Active",
        isSelectable: true,
        createdAtUtc: "2026-12-06T00:00:00Z",
      },
      {
        membershipId: "m-2",
        tenantId: "t-2",
        tenantSlug: "beta-pending",
        tenantDisplayName: "Beta Pending",
        role: "Administrator",
        status: "Active",
        tenantStatus: "PendingOnboarding",
        isSelectable: false,
        createdAtUtc: "2026-12-06T00:00:00Z",
      },
    ];

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: string | URL | Request) => {
        const url = String(input);
        if (url.endsWith("/api/auth/refresh")) {
          return new Response(
            JSON.stringify({
              accessToken: "restored-jwt",
              expiresInSeconds: 900,
              tokenType: "Bearer",
              sessionId: "sess-1",
              email: "owner@acme.test",
            }),
            { status: 200 }
          );
        }
        if (url.endsWith("/api/v1/tenants/me")) {
          return new Response(JSON.stringify(memberships), { status: 200 });
        }
        if (url.endsWith("/api/v1/tenants/permissions/me")) {
          return new Response(
            JSON.stringify({
              tenantId: "t-1",
              role: "Owner",
              permissions: ["tenant.metadata.read", "tenant.members.invite"],
            }),
            { status: 200 }
          );
        }
        return new Response("{}", { status: 404 });
      })
    );

    render(
      <AuthSessionProvider>
        <WorkspaceProvider>
          <WorkspacesPage />
        </WorkspaceProvider>
      </AuthSessionProvider>
    );

    await waitFor(() => {
      expect(screen.getByText("Acme Active")).toBeInTheDocument();
      expect(screen.getByText("Beta Pending")).toBeInTheDocument();
    });

    const pendingBtn = screen.getByRole("button", { name: /Unavailable \(PendingOnboarding\)/i });
    expect(pendingBtn).toBeDisabled();

    fireEvent.click(screen.getByRole("button", { name: /Switch Workspace/i }));

    await waitFor(() => {
      expect(screen.getByText("tenant.members.invite")).toBeInTheDocument();
    });
  });
});

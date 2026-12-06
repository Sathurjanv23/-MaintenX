import { describe, expect, it, vi } from "vitest";
import { ApiClient } from "@/lib/api-client";
import { validateSameOrigin } from "@/lib/bff-auth";
import { safeRedirectPath } from "@/lib/redirect-utils";

describe("BFF CSRF & Open-Redirect Security", () => {
  it("rejects missing Origin and Referer headers", () => {
    const req = new Request("http://localhost:3000/api/auth/login", {
      method: "POST",
      headers: { host: "localhost:3000" },
    });
    expect(validateSameOrigin(req)).toBe(false);
  });

  it("rejects cross-origin Origin headers", () => {
    const req = new Request("http://localhost:3000/api/auth/refresh", {
      method: "POST",
      headers: { host: "localhost:3000", origin: "https://evil.example.com" },
    });
    expect(validateSameOrigin(req)).toBe(false);
  });

  it("accepts matching same-origin Origin headers", () => {
    const req = new Request("http://localhost:3000/api/auth/refresh", {
      method: "POST",
      headers: { host: "localhost:3000", origin: "http://localhost:3000" },
    });
    expect(validateSameOrigin(req)).toBe(true);
  });

  it("blocks open redirect payloads and allows safe relative paths", () => {
    expect(safeRedirectPath("https://evil.example.com")).toBe("/");
    expect(safeRedirectPath("//evil.example.com")).toBe("/");
    expect(safeRedirectPath("\\\\evil.example.com")).toBe("/");
    expect(safeRedirectPath("")).toBe("/");
    expect(safeRedirectPath(null)).toBe("/");
    expect(safeRedirectPath("/workspaces")).toBe("/workspaces");
    expect(safeRedirectPath("/change-password?tab=security")).toBe("/change-password?tab=security");
  });
});

describe("ApiClient Single-Flight 401 Refresh", () => {
  it("coalesces concurrent 401 responses into a single refresh call and retries both", async () => {
    const client = new ApiClient("http://localhost:5000");
    let currentToken = "expired-token";
    const refreshSession = vi.fn(async () => {
      await new Promise((r) => setTimeout(r, 15));
      currentToken = "fresh-token";
      return currentToken;
    });
    const onUnauthorized = vi.fn();

    client.configureAuthHooks({
      getAccessToken: () => currentToken,
      refreshSession,
      onUnauthorized,
    });

    const fetchMock = vi.fn(async (_url: string | URL | Request, init?: RequestInit) => {
      const auth = new Headers(init?.headers).get("Authorization");
      if (auth === "Bearer expired-token") {
        return new Response(JSON.stringify({ title: "Unauthorized" }), { status: 401 });
      }
      return new Response(JSON.stringify([]), { status: 200 });
    });

    vi.stubGlobal("fetch", fetchMock);

    const [res1, res2] = await Promise.all([
      client.getMyMemberships(),
      client.getMyMemberships(),
    ]);

    expect(res1).toEqual([]);
    expect(res2).toEqual([]);
    expect(refreshSession).toHaveBeenCalledTimes(1);
    expect(onUnauthorized).not.toHaveBeenCalled();

    vi.unstubAllGlobals();
  });

  it("invokes onUnauthorized when refresh fails", async () => {
    const client = new ApiClient("http://localhost:5000");
    const refreshSession = vi.fn(async () => null);
    const onUnauthorized = vi.fn();

    client.configureAuthHooks({
      getAccessToken: () => "expired-token",
      refreshSession,
      onUnauthorized,
    });

    vi.stubGlobal(
      "fetch",
      vi.fn(async () => new Response(JSON.stringify({ title: "Unauthorized" }), { status: 401 }))
    );

    await expect(client.getMyMemberships()).rejects.toThrow();
    expect(refreshSession).toHaveBeenCalledTimes(1);
    expect(onUnauthorized).toHaveBeenCalledTimes(1);

    vi.unstubAllGlobals();
  });
});

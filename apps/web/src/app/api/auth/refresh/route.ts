import { cookies } from "next/headers";
import { NextResponse } from "next/server";
import {
  clearRefreshCookies,
  EMAIL_COOKIE_NAME,
  getBackendBaseUrl,
  REFRESH_COOKIE_NAME,
  setRefreshCookies,
  validateSameOrigin,
} from "@/lib/bff-auth";

export async function POST(request: Request) {
  if (!validateSameOrigin(request)) {
    return NextResponse.json(
      { title: "Forbidden", detail: "Cross-origin request rejected." },
      { status: 403 }
    );
  }

  const cookieStore = cookies();
  const refreshToken = cookieStore.get(REFRESH_COOKIE_NAME)?.value;
  const email = cookieStore.get(EMAIL_COOKIE_NAME)?.value ?? "";

  if (!refreshToken) {
    return NextResponse.json(
      { title: "Unauthorized", detail: "No active session." },
      { status: 401 }
    );
  }

  const backendRes = await fetch(`${getBackendBaseUrl()}/api/v1/auth/refresh`, {
    method: "POST",
    headers: { "Content-Type": "application/json", Accept: "application/json" },
    body: JSON.stringify({ refreshToken }),
    cache: "no-store",
  });

  const data = await backendRes.json().catch(() => null);
  if (!backendRes.ok || !data?.accessToken || !data?.refreshToken) {
    const failed = NextResponse.json(
      data ?? { title: "Unauthorized", detail: "Session expired or revoked." },
      { status: backendRes.status || 401 }
    );
    clearRefreshCookies(failed);
    return failed;
  }

  const response = NextResponse.json({
    accessToken: data.accessToken,
    expiresInSeconds: data.expiresInSeconds,
    tokenType: data.tokenType,
    sessionId: data.sessionId,
    email,
  });

  setRefreshCookies(response, data.refreshToken);
  return response;
}

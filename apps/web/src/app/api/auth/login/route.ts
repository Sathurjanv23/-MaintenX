import { NextResponse } from "next/server";
import {
  getBackendBaseUrl,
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

  const body = await request.json().catch(() => null);
  if (!body || typeof body.email !== "string" || typeof body.password !== "string") {
    return NextResponse.json(
      { title: "Bad Request", detail: "Email and password are required." },
      { status: 400 }
    );
  }

  const backendRes = await fetch(`${getBackendBaseUrl()}/api/v1/auth/login`, {
    method: "POST",
    headers: { "Content-Type": "application/json", Accept: "application/json" },
    body: JSON.stringify({ email: body.email, password: body.password }),
    cache: "no-store",
  });

  const data = await backendRes.json().catch(() => null);
  if (!backendRes.ok || !data?.accessToken || !data?.refreshToken) {
    return NextResponse.json(
      data ?? { title: "Unauthorized", detail: "Invalid email or password." },
      { status: backendRes.status || 401 }
    );
  }

  const normalizedEmail = body.email.trim().toLowerCase();
  const response = NextResponse.json({
    accessToken: data.accessToken,
    expiresInSeconds: data.expiresInSeconds,
    tokenType: data.tokenType,
    sessionId: data.sessionId,
    email: normalizedEmail,
  });

  setRefreshCookies(response, data.refreshToken, normalizedEmail);
  return response;
}

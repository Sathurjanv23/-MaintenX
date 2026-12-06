import { NextResponse } from "next/server";
import {
  clearRefreshCookies,
  getBackendBaseUrl,
  validateSameOrigin,
} from "@/lib/bff-auth";

export async function POST(request: Request) {
  if (!validateSameOrigin(request)) {
    return NextResponse.json(
      { title: "Forbidden", detail: "Cross-origin request rejected." },
      { status: 403 }
    );
  }

  const authHeader = request.headers.get("authorization");
  if (!authHeader) {
    return NextResponse.json(
      { title: "Unauthorized", detail: "Authentication is required." },
      { status: 401 }
    );
  }

  const body = await request.json().catch(() => null);
  const backendRes = await fetch(`${getBackendBaseUrl()}/api/v1/auth/change-password`, {
    method: "POST",
    headers: {
      Authorization: authHeader,
      "Content-Type": "application/json",
      Accept: "application/json",
    },
    body: JSON.stringify(body ?? {}),
    cache: "no-store",
  });

  const data = await backendRes.json().catch(() => null);
  if (!backendRes.ok) {
    return NextResponse.json(
      data ?? { title: "Bad Request", detail: "Password change failed." },
      { status: backendRes.status }
    );
  }

  const response = NextResponse.json(data);
  clearRefreshCookies(response);
  return response;
}

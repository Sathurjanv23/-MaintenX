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
  if (authHeader) {
    await fetch(`${getBackendBaseUrl()}/api/v1/auth/logout`, {
      method: "POST",
      headers: { Authorization: authHeader, Accept: "application/json" },
      cache: "no-store",
    }).catch(() => undefined);
  }

  const response = new NextResponse(null, { status: 204 });
  clearRefreshCookies(response);
  return response;
}

"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { apiClient } from "@/lib/api-client";
import { useAuthSession } from "./AuthSessionContext";

export function AuthNavBar() {
  const { session, isAuthenticated, isBusy, logout } = useAuthSession();
  const { selectedWorkspace } = useWorkspace();
  const router = useRouter();
  const tenantId = selectedWorkspace?.tenantId ?? null;
  const [unreadCount, setUnreadCount] = useState(0);

  useEffect(() => {
    setUnreadCount(0);
    if (!isAuthenticated || !tenantId) {
      return;
    }

    let cancelled = false;
    apiClient
      .getUnreadNotificationCount(tenantId)
      .then((res) => {
        if (!cancelled) {
          setUnreadCount(res.unreadCount);
        }
      })
      .catch(() => {
        if (!cancelled) {
          setUnreadCount(0);
        }
      });

    return () => {
      cancelled = true;
    };
  }, [isAuthenticated, tenantId]);

  const handleLogout = async () => {
    await logout();
    router.push("/login");
  };

  return (
    <header className="border-b border-slate-800 bg-slate-950/90 backdrop-blur">
      <div className="mx-auto flex max-w-6xl items-center justify-between px-6 py-3">
        <Link href="/" className="text-base font-semibold tracking-tight text-white">
          Mainten<span className="text-sky-400">X</span>
        </Link>

        <nav className="flex items-center gap-4 text-sm">
          {isAuthenticated && session ? (
            <>
              <span className="hidden text-slate-300 sm:inline">{session.email}</span>
              <Link href="/workspaces" className="text-slate-300 transition hover:text-white">
                Workspaces
              </Link>
              <Link href="/facilities" className="text-slate-300 transition hover:text-white">
                Facilities
              </Link>
              <Link href="/assets" className="text-slate-300 transition hover:text-white">
                Assets
              </Link>
              <Link href="/work-orders" className="text-slate-300 transition hover:text-white">
                Work Orders
              </Link>
              <Link href="/maintenance-schedules" className="text-slate-300 transition hover:text-white">
                Preventive Maintenance
              </Link>
              <Link href="/inventory" className="text-slate-300 transition hover:text-white">
                Inventory
              </Link>
              <Link href="/budgets" className="text-slate-300 transition hover:text-white">
                Budgets
              </Link>
              <Link href="/vendors" className="text-slate-300 transition hover:text-white">
                Vendors
              </Link>
              <Link href="/analytics" className="text-slate-300 transition hover:text-white">
                Analytics
              </Link>
              <Link
                href="/notifications"
                className="inline-flex items-center gap-1.5 text-slate-300 transition hover:text-white"
              >
                <span>Notifications</span>
                {unreadCount > 0 ? (
                  <span
                    data-testid="nav-unread-badge"
                    className="rounded-full bg-sky-600 px-1.5 py-0.5 text-xs font-semibold text-white"
                  >
                    {unreadCount}
                  </span>
                ) : null}
              </Link>
              <Link href="/verify-email" className="text-slate-300 transition hover:text-white">
                Verify Email
              </Link>
              <Link href="/change-password" className="text-slate-300 transition hover:text-white">
                Change Password
              </Link>
              <button
                type="button"
                disabled={isBusy}
                onClick={handleLogout}
                className="rounded-md border border-slate-700 bg-slate-900 px-3 py-1.5 text-slate-200 transition hover:border-slate-500 hover:text-white disabled:opacity-50"
              >
                Sign Out
              </button>
            </>
          ) : (
            <>
              <Link href="/login" className="text-slate-300 transition hover:text-white">
                Sign In
              </Link>
              <Link
                href="/register"
                className="rounded-md bg-sky-600 px-3 py-1.5 font-medium text-white transition hover:bg-sky-500"
              >
                Create Account
              </Link>
            </>
          )}
        </nav>
      </div>
    </header>
  );
}

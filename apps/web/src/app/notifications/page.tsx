"use client";

import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import Link from "next/link";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { ApiClientError, apiClient } from "@/lib/api-client";
import type {
  NotificationChannel,
  NotificationDto,
  NotificationPreferenceDto,
} from "@/lib/notifications-types";

export default function NotificationsPage() {
  const { selectedWorkspace } = useWorkspace();
  const tenantId = selectedWorkspace?.tenantId ?? null;

  const [tab, setTab] = useState<"inbox" | "preferences">("inbox");
  const [unreadOnly, setUnreadOnly] = useState(false);
  const [notifications, setNotifications] = useState<NotificationDto[]>([]);
  const [unreadCount, setUnreadCount] = useState(0);
  const [totalCount, setTotalCount] = useState(0);
  const [preferences, setPreferences] = useState<NotificationPreferenceDto[]>([]);
  const [loading, setLoading] = useState(false);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const requestVersionRef = useRef(0);

  const loadData = useCallback(async () => {
    const requestVersion = ++requestVersionRef.current;
    if (!tenantId) {
      setNotifications([]);
      setPreferences([]);
      setUnreadCount(0);
      setTotalCount(0);
      return;
    }

    setLoading(true);
    setError(null);
    try {
      const [inboxRes, prefsRes] = await Promise.all([
        apiClient.getNotifications(tenantId, { unreadOnly, page: 1, pageSize: 50 }),
        apiClient.getNotificationPreferences(tenantId),
      ]);
      if (requestVersionRef.current !== requestVersion) {
        return;
      }
      setNotifications(inboxRes.items);
      setUnreadCount(inboxRes.unreadCount);
      setTotalCount(inboxRes.totalCount);
      setPreferences(prefsRes.items);
    } catch (err) {
      if (requestVersionRef.current !== requestVersion) {
        return;
      }
      setError(err instanceof ApiClientError ? err.message : "Failed to load notifications.");
    } finally {
      if (requestVersionRef.current === requestVersion) {
        setLoading(false);
      }
    }
  }, [tenantId, unreadOnly]);

  useEffect(() => {
    setNotifications([]);
    setPreferences([]);
    setUnreadCount(0);
    setTotalCount(0);
    setError(null);
    void loadData();
  }, [loadData]);

  const handleMarkRead = async (id: string) => {
    if (!tenantId) return;
    setBusyId(id);
    setError(null);
    try {
      const updated = await apiClient.markNotificationRead(tenantId, id);
      setNotifications((prev) =>
        prev.map((item) => (item.id === id ? updated : item)).filter((item) => !unreadOnly || !item.isRead)
      );
      setUnreadCount((prev) => Math.max(0, prev - 1));
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to mark notification as read.");
    } finally {
      setBusyId(null);
    }
  };

  const handleMarkAllRead = async () => {
    if (!tenantId) return;
    setBusyId("all");
    setError(null);
    try {
      await apiClient.markAllNotificationsRead(tenantId);
      await loadData();
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to mark all notifications as read.");
    } finally {
      setBusyId(null);
    }
  };

  const handleTogglePreference = async (
    eventType: string,
    channel: NotificationChannel,
    nextEnabled: boolean
  ) => {
    if (!tenantId) return;
    const key = `${eventType}:${channel}`;
    setBusyId(key);
    setError(null);
    try {
      const updated = await apiClient.updateNotificationPreference(tenantId, {
        eventType,
        channel,
        isEnabled: nextEnabled,
      });
      setPreferences((prev) =>
        prev.map((p) =>
          p.eventType === updated.eventType && p.channel === updated.channel ? updated : p
        )
      );
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Failed to update notification preference.");
    } finally {
      setBusyId(null);
    }
  };

  const groupedPreferences = useMemo(() => {
    const map = new Map<string, { inApp?: NotificationPreferenceDto; email?: NotificationPreferenceDto }>();
    for (const pref of preferences) {
      const entry = map.get(pref.eventType) ?? {};
      if (pref.channel === "InApp") entry.inApp = pref;
      if (pref.channel === "Email") entry.email = pref;
      map.set(pref.eventType, entry);
    }
    return Array.from(map.entries());
  }, [preferences]);

  return (
    <AuthGuard>
      <main className="mx-auto max-w-6xl px-6 py-8">
        <div className="mb-6 flex flex-wrap items-center justify-between gap-4">
          <div>
            <h1 className="text-2xl font-semibold text-white">Notification Center</h1>
            <p className="text-sm text-slate-400">
              {selectedWorkspace
                ? `${selectedWorkspace.tenantDisplayName} · ${unreadCount} unread of ${totalCount}`
                : "Select a workspace to view notifications."}
            </p>
          </div>
          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => setTab("inbox")}
              className={`rounded-md px-3 py-1.5 text-sm font-medium ${
                tab === "inbox"
                  ? "bg-sky-600 text-white"
                  : "border border-slate-700 bg-slate-900 text-slate-300 hover:text-white"
              }`}
            >
              Inbox ({unreadCount})
            </button>
            <button
              type="button"
              onClick={() => setTab("preferences")}
              className={`rounded-md px-3 py-1.5 text-sm font-medium ${
                tab === "preferences"
                  ? "bg-sky-600 text-white"
                  : "border border-slate-700 bg-slate-900 text-slate-300 hover:text-white"
              }`}
            >
              Preferences
            </button>
          </div>
        </div>

        {error ? (
          <div className="mb-4 rounded-md border border-rose-700 bg-rose-950/60 px-4 py-3 text-sm text-rose-200">
            {error}
          </div>
        ) : null}

        {!tenantId ? (
          <div className="rounded-lg border border-slate-800 bg-slate-900/60 p-6 text-sm text-slate-300">
            Please select a workspace from{" "}
            <Link href="/workspaces" className="text-sky-400 underline">
              Workspaces
            </Link>{" "}
            to inspect your notifications.
          </div>
        ) : tab === "inbox" ? (
          <section className="space-y-4">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <div className="flex items-center gap-2">
                <button
                  type="button"
                  onClick={() => setUnreadOnly(false)}
                  className={`rounded-md px-3 py-1.5 text-xs font-medium ${
                    !unreadOnly
                      ? "bg-slate-700 text-white"
                      : "border border-slate-800 bg-slate-900 text-slate-400 hover:text-white"
                  }`}
                >
                  All
                </button>
                <button
                  type="button"
                  onClick={() => setUnreadOnly(true)}
                  className={`rounded-md px-3 py-1.5 text-xs font-medium ${
                    unreadOnly
                      ? "bg-slate-700 text-white"
                      : "border border-slate-800 bg-slate-900 text-slate-400 hover:text-white"
                  }`}
                >
                  Unread only
                </button>
              </div>
              <button
                type="button"
                disabled={unreadCount === 0 || busyId === "all"}
                onClick={handleMarkAllRead}
                className="rounded-md border border-slate-700 bg-slate-900 px-3 py-1.5 text-xs font-medium text-slate-200 transition hover:border-slate-500 hover:text-white disabled:opacity-50"
              >
                Mark all read
              </button>
            </div>

            {loading ? (
              <p className="text-sm text-slate-400">Loading notifications...</p>
            ) : notifications.length === 0 ? (
              <div className="rounded-lg border border-slate-800 bg-slate-900/60 p-6 text-sm text-slate-400">
                No notifications found.
              </div>
            ) : (
              <ul className="space-y-3">
                {notifications.map((item) => (
                  <li
                    key={item.id}
                    className={`rounded-lg border p-4 ${
                      item.isRead
                        ? "border-slate-800 bg-slate-900/40 text-slate-300"
                        : "border-sky-800/80 bg-slate-900 text-white"
                    }`}
                  >
                    <div className="flex flex-wrap items-start justify-between gap-3">
                      <div className="space-y-1">
                        <div className="flex items-center gap-2">
                          <span className="rounded bg-slate-800 px-2 py-0.5 text-xs font-medium text-sky-300">
                            {item.eventType}
                          </span>
                          <span className="text-xs text-slate-400">{item.severity}</span>
                          {!item.isRead ? (
                            <span className="rounded-full bg-sky-600 px-2 py-0.5 text-[10px] font-semibold uppercase text-white">
                              Unread
                            </span>
                          ) : null}
                        </div>
                        <h2 className="text-sm font-semibold">{item.title}</h2>
                        <p className="text-sm text-slate-300">{item.message}</p>
                        {item.resourceType === "WorkOrder" && item.resourceId ? (
                          <Link
                            href={`/work-orders/${item.resourceId}`}
                            className="inline-block text-xs font-medium text-sky-400 hover:underline"
                          >
                            View Work Order
                          </Link>
                        ) : null}
                      </div>
                      {!item.isRead ? (
                        <button
                          type="button"
                          disabled={busyId === item.id}
                          onClick={() => handleMarkRead(item.id)}
                          className="rounded-md border border-slate-700 bg-slate-950 px-3 py-1 text-xs font-medium text-slate-200 hover:border-slate-500 hover:text-white disabled:opacity-50"
                        >
                          Mark read
                        </button>
                      ) : null}
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </section>
        ) : (
          <section className="rounded-lg border border-slate-800 bg-slate-900/60 p-4">
            <h2 className="mb-3 text-base font-semibold text-white">Channel Preferences</h2>
            <div className="overflow-x-auto">
              <table className="w-full text-left text-sm">
                <thead>
                  <tr className="border-b border-slate-800 text-xs uppercase text-slate-400">
                    <th className="py-2 pr-4">Event Type</th>
                    <th className="px-4 py-2">In-App</th>
                    <th className="px-4 py-2">Email</th>
                  </tr>
                </thead>
                <tbody>
                  {groupedPreferences.map(([eventType, channels]) => (
                    <tr key={eventType} className="border-b border-slate-800/60">
                      <td className="py-2.5 pr-4 font-medium text-slate-200">{eventType}</td>
                      <td className="px-4 py-2.5">
                        {channels.inApp ? (
                          <input
                            type="checkbox"
                            aria-label={`${eventType} In-App`}
                            checked={channels.inApp.isEnabled}
                            disabled={busyId === `${eventType}:InApp`}
                            onChange={(e) =>
                              void handleTogglePreference(eventType, "InApp", e.target.checked)
                            }
                          />
                        ) : null}
                      </td>
                      <td className="px-4 py-2.5">
                        {channels.email ? (
                          <input
                            type="checkbox"
                            aria-label={`${eventType} Email`}
                            checked={channels.email.isEnabled}
                            disabled={busyId === `${eventType}:Email`}
                            onChange={(e) =>
                              void handleTogglePreference(eventType, "Email", e.target.checked)
                            }
                          />
                        ) : null}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>
        )}
      </main>
    </AuthGuard>
  );
}

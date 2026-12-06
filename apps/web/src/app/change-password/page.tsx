"use client";

import React, { useState } from "react";
import { useRouter } from "next/navigation";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useAuthSession } from "@/components/auth/AuthSessionContext";
import { ApiClientError } from "@/lib/api-client";

export default function ChangePasswordPage() {
  const { changePassword, isBusy } = useAuthSession();
  const router = useRouter();
  const [currentPassword, setCurrentPassword] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [error, setError] = useState<string | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    try {
      await changePassword({ currentPassword, newPassword });
      router.push("/login");
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Unable to update password.");
    }
  };

  return (
    <AuthGuard>
      <main className="mx-auto flex min-h-[calc(100vh-57px)] max-w-md items-center px-6 py-12">
        <div className="w-full rounded-xl border border-slate-800 bg-slate-900/70 p-8 shadow-xl">
          <h1 className="text-2xl font-semibold text-white">Change Password</h1>
          <p className="mt-1 text-sm text-slate-400">
            Updating your password revokes all active sessions across devices.
          </p>

          {error && (
            <div role="alert" className="mt-4 rounded-md border border-rose-500/40 bg-rose-950/50 p-3 text-sm text-rose-200">
              {error}
            </div>
          )}

          <form onSubmit={handleSubmit} className="mt-6 space-y-4">
            <div>
              <label htmlFor="currentPassword" className="block text-sm font-medium text-slate-300">
                Current password
              </label>
              <input
                id="currentPassword"
                type="password"
                required
                autoComplete="current-password"
                value={currentPassword}
                onChange={(e) => setCurrentPassword(e.target.value)}
                className="mt-1 w-full rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white focus:border-sky-500 focus:outline-none"
              />
            </div>

            <div>
              <label htmlFor="newPassword" className="block text-sm font-medium text-slate-300">
                New password
              </label>
              <input
                id="newPassword"
                type="password"
                required
                minLength={12}
                autoComplete="new-password"
                value={newPassword}
                onChange={(e) => setNewPassword(e.target.value)}
                className="mt-1 w-full rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white focus:border-sky-500 focus:outline-none"
              />
            </div>

            <button
              type="submit"
              disabled={isBusy}
              className="w-full rounded-md bg-sky-600 px-4 py-2 text-sm font-medium text-white transition hover:bg-sky-500 disabled:opacity-50"
            >
              {isBusy ? "Updating..." : "Update Password"}
            </button>
          </form>
        </div>
      </main>
    </AuthGuard>
  );
}

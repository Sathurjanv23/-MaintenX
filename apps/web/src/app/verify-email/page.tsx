"use client";

import React, { useEffect, useState } from "react";
import { useAuthSession } from "@/components/auth/AuthSessionContext";
import { ApiClientError } from "@/lib/api-client";

export default function VerifyEmailPage() {
  const { isAuthenticated, requestEmailVerification, confirmEmailVerification } = useAuthSession();
  const [token, setToken] = useState("");
  const [statusMessage, setStatusMessage] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (typeof window !== "undefined") {
      const params = new URLSearchParams(window.location.search);
      const urlToken = params.get("token");
      if (urlToken) {
        setToken(urlToken);
        // Strip secret token from URL immediately to prevent referrer/history leakage
        window.history.replaceState({}, document.title, window.location.pathname);
      }
    }
  }, []);

  const handleRequest = async () => {
    setError(null);
    setStatusMessage(null);
    try {
      const res = await requestEmailVerification();
      setStatusMessage(
        res.status === "AlreadyVerified"
          ? "Your email ownership is already verified."
          : "Verification token dispatched to your registered email address."
      );
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Unable to request verification.");
    }
  };

  const handleConfirm = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setStatusMessage(null);
    try {
      const res = await confirmEmailVerification(token);
      setStatusMessage(`Email ownership verified at ${res.verifiedAtUtc}.`);
      setToken("");
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Unable to confirm verification token.");
    }
  };

  return (
    <main className="mx-auto flex min-h-[calc(100vh-57px)] max-w-md items-center px-6 py-12">
      <div className="w-full rounded-xl border border-slate-800 bg-slate-900/70 p-8 shadow-xl">
        <h1 className="text-2xl font-semibold text-white">Verify Email Ownership</h1>
        <p className="mt-1 text-sm text-slate-400">
          Verified email ownership is required before accepting tenant organization invitations.
        </p>

        {error && (
          <div role="alert" className="mt-4 rounded-md border border-rose-500/40 bg-rose-950/50 p-3 text-sm text-rose-200">
            {error}
          </div>
        )}

        {statusMessage && (
          <div role="status" className="mt-4 rounded-md border border-emerald-500/40 bg-emerald-950/50 p-3 text-sm text-emerald-200">
            {statusMessage}
          </div>
        )}

        {isAuthenticated && (
          <div className="mt-6">
            <button
              type="button"
              onClick={handleRequest}
              className="w-full rounded-md border border-slate-700 bg-slate-800 px-4 py-2 text-sm font-medium text-white transition hover:bg-slate-700"
            >
              Send Verification Token
            </button>
          </div>
        )}

        <form onSubmit={handleConfirm} className="mt-6 space-y-4">
          <div>
            <label htmlFor="token" className="block text-sm font-medium text-slate-300">
              Verification token
            </label>
            <input
              id="token"
              type="text"
              required
              value={token}
              onChange={(e) => setToken(e.target.value)}
              className="mt-1 w-full rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white focus:border-sky-500 focus:outline-none"
            />
          </div>

          <button
            type="submit"
            className="w-full rounded-md bg-sky-600 px-4 py-2 text-sm font-medium text-white transition hover:bg-sky-500"
          >
            Confirm Email Ownership
          </button>
        </form>
      </div>
    </main>
  );
}

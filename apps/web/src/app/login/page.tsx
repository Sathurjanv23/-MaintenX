"use client";

import React, { Suspense, useState } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { useAuthSession } from "@/components/auth/AuthSessionContext";
import { ApiClientError } from "@/lib/api-client";
import { safeRedirectPath } from "@/lib/redirect-utils";

function LoginForm() {
  const { login, isBusy } = useAuthSession();
  const router = useRouter();
  const searchParams = useSearchParams();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<string | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    try {
      await login({ email, password });
      const target = safeRedirectPath(searchParams.get("next"));
      router.push(target);
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : "Unable to sign in.");
    }
  };

  return (
    <div className="w-full rounded-xl border border-slate-800 bg-slate-900/70 p-8 shadow-xl">
      <h1 className="text-2xl font-semibold text-white">Sign in to MaintenX</h1>
      <p className="mt-1 text-sm text-slate-400">
        Access tokens are held strictly in memory; refresh tokens use HttpOnly cookies.
      </p>

      {error && (
        <div role="alert" className="mt-4 rounded-md border border-rose-500/40 bg-rose-950/50 p-3 text-sm text-rose-200">
          {error}
        </div>
      )}

      <form onSubmit={handleSubmit} className="mt-6 space-y-4">
        <div>
          <label htmlFor="email" className="block text-sm font-medium text-slate-300">
            Email address
          </label>
          <input
            id="email"
            type="email"
            required
            autoComplete="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            className="mt-1 w-full rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white focus:border-sky-500 focus:outline-none"
          />
        </div>

        <div>
          <label htmlFor="password" className="block text-sm font-medium text-slate-300">
            Password
          </label>
          <input
            id="password"
            type="password"
            required
            autoComplete="current-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            className="mt-1 w-full rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white focus:border-sky-500 focus:outline-none"
          />
        </div>

        <button
          type="submit"
          disabled={isBusy}
          className="w-full rounded-md bg-sky-600 px-4 py-2 text-sm font-medium text-white transition hover:bg-sky-500 disabled:opacity-50"
        >
          {isBusy ? "Signing in..." : "Sign In"}
        </button>
      </form>

      <div className="mt-6 flex items-center justify-between text-xs text-slate-400">
        <Link href="/forgot-password" className="hover:text-sky-400">
          Forgot password?
        </Link>
        <Link href="/register" className="hover:text-sky-400">
          Create an account
        </Link>
      </div>
    </div>
  );
}

export default function LoginPage() {
  return (
    <main className="mx-auto flex min-h-[calc(100vh-57px)] max-w-md items-center px-6 py-12">
      <Suspense fallback={<div className="text-sm text-slate-400">Loading sign-in form...</div>}>
        <LoginForm />
      </Suspense>
    </main>
  );
}

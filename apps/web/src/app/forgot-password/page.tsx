"use client";

import React, { useState } from "react";
import Link from "next/link";

export default function ForgotPasswordPage() {
  const [email, setEmail] = useState("");
  const [submitted, setSubmitted] = useState(false);

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    setSubmitted(true);
  };

  return (
    <main className="mx-auto flex min-h-[calc(100vh-57px)] max-w-md items-center px-6 py-12">
      <div className="w-full rounded-xl border border-slate-800 bg-slate-900/70 p-8 shadow-xl">
        <h1 className="text-2xl font-semibold text-white">Password Recovery</h1>
        <p className="mt-1 text-sm text-slate-400">
          Enter your account email to request administrator-assisted recovery instructions.
        </p>

        {submitted ? (
          <div role="status" className="mt-6 rounded-md border border-sky-500/40 bg-sky-950/40 p-4 text-sm text-sky-200">
            If an eligible account exists for <span className="font-medium">{email}</span>, contact your
            organization administrator or platform operator to complete a secure password reset.
          </div>
        ) : (
          <form onSubmit={handleSubmit} className="mt-6 space-y-4">
            <div>
              <label htmlFor="email" className="block text-sm font-medium text-slate-300">
                Email address
              </label>
              <input
                id="email"
                type="email"
                required
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                className="mt-1 w-full rounded-md border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white focus:border-sky-500 focus:outline-none"
              />
            </div>

            <button
              type="submit"
              className="w-full rounded-md bg-sky-600 px-4 py-2 text-sm font-medium text-white transition hover:bg-sky-500"
            >
              Submit Recovery Request
            </button>
          </form>
        )}

        <p className="mt-6 text-center text-xs text-slate-400">
          <Link href="/login" className="text-sky-400 hover:underline">
            Return to Sign In
          </Link>
        </p>
      </div>
    </main>
  );
}

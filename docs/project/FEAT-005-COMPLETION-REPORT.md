# MaintenX — FEAT-005 & SEC-004/SEC-005 Final Acceptance & Completion Report

**Features:**
1. Email Ownership Verification & Fail-Closed Delivery Prerequisite (`PR #88`, `PR #89`, `PR #93`)
2. `FEAT-005` — Next.js Web Authentication UI, BFF `HttpOnly` Cookie Session & Workspace Foundation (`PR #90`–`#92`, `PR #94`–`#97`)
**Status:** **IMPLEMENTED — AWAITING MANUAL MERGE**
**Final Cumulative Branch:** `docs/005-07-feat-005-final-acceptance`
**Date:** 2026-12-06

---

## 1. Email Ownership Verification & Fail-Closed Delivery (`SEC-004` / `SEC-005`)

- **`EmailVerificationToken` (`platform.email_verification_tokens`):**
  - 256-bit CSPRNG token (`RandomNumberGenerator.GetBytes(32)`), SHA-256 `TokenHash` with unique index, bound to `UserId` + normalized `Email`, 24h expiry, single-use `VerifiedAtUtc`, revocation support.
  - EF Core migrations: `20261206035304_AddEmailVerificationPersistence` and `20261206040042_MoveEmailVerificationToTokenTable`.
- **Fail-Closed Delivery & Verification Services:**
  - `EmailDeliveryOptions`, `SmtpEmailDeliveryService` (SMTP relay / local mail catcher), `LoggingEmailDeliveryService` (`Development`/`Testing` only; never logs raw tokens), and `FailClosedEmailDeliveryService` (throws `EmailDeliveryUnavailableException` → `503 Service Unavailable` in deployed environments when no trusted delivery provider is configured).
  - `EmailVerificationService` uses `pg_advisory_xact_lock`, rolls back token creation if delivery fails, and emits `SecurityAuditEventType.EmailVerificationRequested` (`15`) / `EmailVerified` (`16`).
  - Endpoints: `POST /api/v1/auth/verify-email/request` (`Auth.Registration` rate limit) and `POST /api/v1/auth/verify-email/confirm` (`Auth.Login` rate limit).
- **Invitation Recipient Binding (`TenantInvitationService.AcceptInvitationAsync`):**
  - Rejects unverified users (`403 Forbidden`, `EMAIL_NOT_VERIFIED`) even when holding a matching registered email and `rawToken`.

---

## 2. FEAT-005 Next.js Authentication, BFF Cookie Session & Workspace Foundation (`apps/web`)

- **BFF `HttpOnly` Cookie Session & CSRF Protection (`PR #94`):**
  - Route handlers: `/api/auth/login`, `/api/auth/refresh`, `/api/auth/logout`, `/api/auth/change-password`.
  - `validateSameOrigin()` enforces `Origin`/`Referer` host matching on all state-changing BFF routes.
  - Refresh tokens are stored strictly in `HttpOnly; SameSite=Lax; Path=/api/auth` cookies (`Secure` in production) and never exposed in browser state, `localStorage`, or client bundles.
  - Access JWT is stored in memory only, restored silently on reload/deep-link via `POST /api/auth/refresh`, with single-flight 401 refresh coalescing in `ApiClient`.
  - `safeRedirectPath()` blocks open redirects on `/login?next=...`; `/verify-email` strips `?token=` from browser history on mount.
  - `/forgot-password` clearly states administrator-assisted recovery is required (no fake self-service password reset).
- **Workspace Discovery & Cache Isolation (`PR #95`):**
  - `WorkspaceProvider` + `/workspaces` (`AuthGuard`-protected) consumes `GET /api/v1/tenants/me`, disables non-selectable (`PendingOnboarding`, `Suspended`, `Deactivated`) workspaces, derives `X-Tenant-Id` from selected workspace for `GET /api/v1/tenants/permissions/me`, and clears tenant-sensitive cached permissions immediately on switch or logout.
- **Frontend Security & Component Tests (`PR #96`):**
  - Vitest + Testing Library suite (`apps/web/src/__tests__/auth-security.test.ts`, `auth-ui.test.tsx`): 9/9 passing tests, wired into `.github/workflows/ci.yml` (`frontend-ci`).

---

## 3. Verified Baseline (on `docs/005-07-feat-005-final-acceptance`)

- **Backend Build (`MaintenX.sln` Release):** `0 Warning(s)`, `0 Error(s)`
- **EF Core Model Check:** `0` pending model changes
- **Backend Unit Tests:** `779 passed`, `0 failed`, `0 skipped`
- **Backend Integration Tests (PostgreSQL 16):** `438 passed`, `0 failed`, `0 skipped`
- **Total Backend Tests:** **`1,217 passed`**, `0 failed`, `0 skipped`
- **Frontend (`apps/web`):** `pnpm run lint` (0 warnings/errors), `pnpm test` (**9 passed**, 0 failed), `pnpm run build` (Next.js `14.2.35` across 12 routes)
- **Candidate Merge with `origin/main`:** Clean (`0` conflicts)

---

## 4. Safe Integration Plan & External Prerequisites

- **Do NOT merge `PR #88` (`b892e51`) alone** — its historical migration issue is resolved by `PR #89` (`5eecfed`).
- **Recommended Cumulative Option:** `PR #97` (`docs/005-07-feat-005-final-acceptance`) is retargeted directly to `main`; once 4/4 CI checks pass against `main`, merge with **Create a merge commit** (which brings `b892e51`, `5eecfed`, `49a4745`, `442cdcb`, `a4c7b54`, `16f2569`, `cffeaa4`, `97578dc`, `076b332`, `fcd6414`, and this final sync commit into `main` atomically), then close superseded intermediate PRs `#88`–`#96`.
- **External Production Prerequisites:** Configure `EmailDelivery:Enabled=true` + `SmtpHost`/`SmtpPort`/`FromAddress` (otherwise deployed runtime fails closed with `503`), production JWT key ring secrets, `TrustedProxyOptions`, and `NEXT_PUBLIC_API_URL` / `INTERNAL_API_URL`.

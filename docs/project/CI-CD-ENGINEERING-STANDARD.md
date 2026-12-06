# MaintenX — CI/CD Engineering Standard & Stacked PR Workflow

**Document ID:** CI-CD-ENGINEERING-STANDARD  
**Effective Date:** 2026-12-06  
**Repository:** `Sathurjanv23/-MaintenX`  
**Applies To:** All future features (`FEAT-007+`), security remediations (`SEC-*`), and infrastructure changes.

---

## 1. Purpose

This standard establishes mandatory preflight, validation, CI verification, failure containment, stacked Pull Request, and post-merge verification rules for MaintenX. It prevents compilation, EF Core migration, DI registration, and deterministic test failures from propagating across stacked PRs.

---

## 2. Mandatory Engineering Rules

### RULE 1 — PREFLIGHT

Before starting any main feature:

1. Verify latest `origin/main` (`git fetch origin main`).
2. Verify previous feature integration (confirm prior cumulative PR commits are ancestors of `origin/main`).
3. Verify `main` CI is green (`gh run list --branch main --limit 3`).
4. Inspect relevant existing workflow configuration (`.github/workflows/ci.yml`).
5. Verify required local development tools (`.NET SDK` matching `global.json`, Node.js / `pnpm`, Docker / PostgreSQL 16, Flutter where applicable).

---

### RULE 2 — SMALL TASK VALIDATION

Before committing every internal implementation task:

1. Inspect actual existing interfaces.
2. Verify method signatures.
3. Verify dependency injection registration.
4. Verify module registration (`IModule.RegisterModule` / DI container wiring).
5. Verify compilation (`dotnet build MaintenX.sln -c Release` or equivalent).
6. Run affected unit tests.
7. Run affected integration tests.
8. Verify migrations and model snapshot (`MaintenXDbContextModelSnapshot`) when changed (no `PendingModelChangesWarning`).

**Do not publish obviously broken code.**

---

### RULE 3 — AUTOMATIC CI VERIFICATION

After publishing every task:

1. Inspect the actual workflow status (`gh pr checks <number>` or `gh run list --branch <branch>`).
2. Verify the workflow tested the intended head SHA.
3. Inspect failure logs immediately (`gh run view <run-id> --log-failed`).
4. Automatically diagnose confirmed failures.

**Do not repeatedly wait on timers without checking real CI status.**

---

### RULE 4 — MANDATORY STRICT SEQUENTIAL CI GATE & FAILURE CONTAINMENT

**GREEN CI FIRST — NEXT IMPLEMENTATION PR SECOND.**

1. Every internal implementation task MUST follow strict sequential execution:
   - Implement, validate locally, commit, push, and open one focused PR targeting the immediate verified predecessor branch.
   - Verify all **4 required GitHub Actions CI checks** (`Backend Build & Tests (.NET 10)`, `Frontend Lint & Build (Next.js)`, `Flutter Lint & Tests (Mobile)`, `Validate Docker Compose`) pass on the exact head SHA before beginning the next implementation task.
   - **Do not** create the next implementation branch, start the next implementation task, or open future PRs while the current task's CI is pending or failing (applies to both dependent and independent tasks).
2. If an implementation task introduces a confirmed compilation, migration, security, or deterministic test failure:
   - Stop feature advancement immediately and inspect the actual failure logs.
   - Fix the root cause via a focused corrective commit on the current PR (or a dedicated correction PR only if genuinely required), never amending published commits or force-pushing.
   - Verify **4/4 green checks** on the corrected head before advancing.
3. No waiting for intermediate merges; no routine user confirmation; manual merge only at final cumulative integration.

---

### RULE 5 — FAST VALIDATION

1. Run focused local tests for small changes (e.g., `dotnet test --filter ...`, `pnpm test`, `pnpm exec tsc --noEmit`).
2. Use broader CI validation and full regression at meaningful checkpoints.
3. Do not unnecessarily rerun unrelated local builds.
4. Do not reduce required final test coverage.

---

### RULE 6 — STACKED PULL REQUESTS

1. One main feature receives one master prompt.
2. Automatically divide it into small internal tasks.
3. One task equals one focused commit and one PR.
4. First branch starts from latest `main`.
5. Each dependent branch starts from the latest verified predecessor branch.
6. Do not wait for intermediate merges.
7. Do not request routine user confirmation.

---

### RULE 7 — FINAL CUMULATIVE INTEGRATION

At the end of the entire feature:

1. Prepare one final cumulative PR targeting `main`.
2. Verify every required implementation commit and correction commit is included.
3. Verify actual merge compatibility (`MERGEABLE` status against `main`).
4. Run all required CI checks (`Backend Build & Tests (.NET 10)`, `Frontend Lint & Build (Next.js)`, `Flutter Lint & Tests (Mobile)`, `Validate Docker Compose`).
5. Require complete successful results before recommending manual merge.
6. **Never merge automatically.**

---

### RULE 8 — POST-MERGE VERIFICATION

After the user manually merges the feature:

1. Verify actual `origin/main` ancestry (`git merge-base --is-ancestor <commit> origin/main`).
2. Verify integrated `main` CI (`gh run list --branch main`).
3. Confirm superseded PRs contain no unique changes before recommending closure.
4. **Do not delete branches automatically.**

---

## 3. CI/CD Pipeline Architecture Summary

| Job | Trigger Coverage | Key Controls |
| :--- | :--- | :--- |
| `Validate Docker Compose` | `push` (`main`, `develop`), `pull_request` (`opened`, `synchronize`, `reopened`, `edited` on `main`, `develop`, `chore/**`, `feat/**`, `fix/**`, `test/**`, `docs/**`), `workflow_dispatch` | Validates `docker compose config` and runs `infra/docker/test-init-script.sh` against `postgres:16-alpine` (`NOINHERIT`, `NOSUPERUSER`, `NOCREATEDB`, `NOCREATEROLE`, secret-leak check). |
| `Backend Build & Tests (.NET 10)` | Same | Provisions restricted `maintenx_app` role, caches `~/.nuget/packages`, audits NuGet vulnerabilities (`--vulnerable --include-transitive`), builds Release, runs xUnit unit tests + PostgreSQL 16 integration tests, uploads `.trx` artifacts. |
| `Frontend Lint & Build (Next.js)` | Same | Uses `pnpm@11` + Node `22` with lockfile cache, `pnpm install --frozen-lockfile`, `pnpm run lint`, `pnpm test` (Vitest), `pnpm exec tsc --noEmit`, `pnpm run build`. |
| `Flutter Lint & Tests (Mobile)` | Same | Java `17` + Flutter `3.29.0` cached, `flutter pub get`, `flutter analyze`, `flutter test`. |

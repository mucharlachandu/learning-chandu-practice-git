# Progress log

## 2026-12-03 — Initial build

### Environment
- Found: .NET SDK 9.0.201, Node 22.17, git. Missing: .NET 10, PostgreSQL, Docker, Redis, Terraform, AWS CLI, gh.
- Installed via winget: .NET SDK 10.0.404, PostgreSQL 17.12 (service `postgresql-x64-17`), Docker Desktop 4.101,
  Terraform 1.17.2. Docker Desktop **cannot start** until WSL2 is installed (`wsl --install`, which needs admin rights and a reboot).
- Created the local role `bank_app` (CREATEDB) and database `digitalbank`.

### Delivered
- Docs: PRD, TRD, architecture, database, API, security, test strategy, deployment, roadmap with risk register,
  13 ADRs, CLAUDE.md, README.
- Backend: domain (Money, ledger, accounts, customers, cards, loans, notifications, audit), application services,
  EF Core + PostgreSQL with integrity triggers, Identity cookie auth, CSRF, rate limiting, Problem Details,
  OpenTelemetry, health checks, email outbox worker, seeding.
- Frontend: React 19 + TypeScript SPA covering customer, employee and admin journeys.
- Delivery: Dockerfile, docker-compose (Postgres + API + Jaeger), GitHub Actions CI and OIDC deploy workflow,
  Terraform for VPC/ALB/ECS Fargate/RDS/Secrets Manager/ECR.

### Executed test results (latest run)
| Suite | Result |
|---|---|
| Unit (`DigitalBank.UnitTests`) | **61 passed**, 0 failed |
| Integration (`DigitalBank.IntegrationTests`, local PostgreSQL 17) | **59 passed**, 0 failed (final run, Release build). Earlier 58-test version passed 3 consecutive runs |
| End-to-end (Playwright, Chromium) | **6 passed**, 0 failed (final run; also 2 consecutive runs earlier) |
| Release build (`dotnet build -c Release`, warnings as errors) | 0 warnings, 0 errors |
| Frontend `tsc` + `vite build` | Passed |
| Frontend lint (oxlint) | 0 errors, 9 warnings (see KNOWN-ISSUES) |
| API `--migrate-only` against an empty database | Applied both migrations, seeded 12 GL accounts, created all 9 integrity triggers and exited 0 without starting the web server. A second run was a no-op (exit 0) |
| `terraform validate` | Passed |
| Docker build / compose / CI / AWS deploy | **Not executed** |

### Defects found by testing and fixed
1. `FOR UPDATE` query omitted PostgreSQL's `xmin` system column, so every posting failed (500). Found by a manual
   smoke test. Fixed by selecting `*, xmin`. Covered by every ledger integration test.
2. The idempotency request hash was not stored, so a legitimate retry returned 409 `idempotency_key_reused`. Found by
   a smoke test. Fixed by passing the hash into the posting. Regression: `Idempotent_retry_returns_original_and_posts_once`.
3. Report queries ordered after projecting to a DTO, which EF could not translate (500 on dashboard and reports).
   Found by integration tests. Fixed.
4. Concurrent logins of the same user returned 409, because `UserManager.UpdateAsync` checks the concurrency stamp
   when recording `LastLoginAt`. Found by Playwright parallel runs. Fixed with a direct column update. Regression:
   `Same_user_can_sign_in_concurrently_from_several_clients`.
5. SPA: a reload replaced pages with a spinner, unmounting forms and losing results. Fixed by making `loading` mean the
   first load only.
6. SPA: client-side validation errors showed a generic message. Fixed.
7. SPA: after sign-out, the next user was redirected to the previous user's last page. Fixed by leaving the protected
   area before clearing the session.
8. PL/pgSQL trigger design flaw (one function referencing fields from two tables). Caught in review before applying
   the migration. Split into two functions.

### Decisions made during the build
- Renamed the simulation to **Quillstone Digital Bank** with its own visual identity. The existing `bank-ui/` page's
  colours and navigation closely resemble a real bank's branding, so it was not reused (`bank-ui/` was left untouched).

## 2026-12-04 — Beginner walkthrough and VS Code debugging

### Delivered
- `docs/BEGINNER-WALKTHROUGH.md`: how to run and use the app, then one deposit traced through every layer (React page,
  API client, Vite proxy, middleware pipeline, endpoint, `LedgerService`, domain rules, SQL and triggers, receipt,
  email outbox), with breakpoint instructions and a glossary. The HTTP request and response, SQL statements, database
  rows, error response and screenshots (`docs/images/walkthrough-*.png`) were captured from a real run, not written by hand.
- `.vscode/launch.json` (**API (debug)**, **Website in Edge (debug)**), `.vscode/tasks.json` (build task) and
  `.vscode/extensions.json` (recommends the C# extension).

### Verified
- All 78 links in the walkthrough resolve, and each line link points at the code the text describes (script check).
- The build task's command builds with 0 errors. Starting the API the way **API (debug)** does (same program, working
  folder and environment) serves `/health/ready` = Healthy in the Development environment, and the website proxy reaches it.
- Not verified: pressing F5 inside VS Code (needs the C# extension, which is not installed on this machine yet) and the
  Edge debug configuration.
- Correction: the troubleshooting table said a stopped API shows `Request failed (500)`. Signing in with the API stopped
  actually shows `Request failed (502)` (reproduced in a browser; Vite's proxy answers 502), so the row now says 502.
  With the API started, all three documented sign-ins (customer, employee, admin) worked through the website.

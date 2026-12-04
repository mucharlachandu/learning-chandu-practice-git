# Technical Requirements Document

## 1. Stack

| Concern | Choice | Notes |
|---|---|---|
| Runtime | .NET 10 (SDK 10.0.404, pinned in `global.json`) | NuGet packages pinned to the 10.x line in `Directory.Packages.props` |
| API | ASP.NET Core Minimal APIs | Endpoint groups per module |
| Persistence | PostgreSQL 17 + EF Core 10 (Npgsql) | snake_case naming, migrations in `DigitalBank.Infrastructure` |
| Identity | ASP.NET Core Identity, cookie authentication | HttpOnly, Secure, SameSite=Strict; antiforgery on unsafe methods |
| Frontend | React 19 + TypeScript + Vite | Same-origin via Vite dev proxy / reverse proxy in production |
| Tests | xUnit, WebApplicationFactory, Testcontainers (PostgreSQL), Playwright | Falls back to a local PostgreSQL when Docker is unavailable |
| Observability | OpenTelemetry traces + metrics (OTLP), structured JSON logs | |
| Containers | Docker (multi-stage) and docker-compose | |
| CI | GitHub Actions | build, test, frontend build, Playwright, container build |
| Cloud | AWS ECS Fargate + RDS PostgreSQL + ALB, provisioned with Terraform | See [DEPLOYMENT.md](DEPLOYMENT.md) |
| Cache | **Redis not used initially** | See ADR-007 in [DECISIONS.md](DECISIONS.md) |

## 2. Technical requirements

| ID | Requirement |
|---|---|
| TR-1 | Money is `decimal` in C# and `numeric(19,4)` in PostgreSQL; never `float`/`double`. |
| TR-2 | Amounts carry an ISO-4217 currency; arithmetic across currencies throws. |
| TR-3 | Amounts entered by users are limited to the currency's minor units (2 decimals for USD/EUR/GBP). |
| TR-4 | Every posted transaction has ≥ 2 entries and Σdebits = Σcredits, enforced in code **and** by a deferred PostgreSQL constraint trigger. |
| TR-5 | Ledger tables are append-only: PostgreSQL triggers reject `UPDATE` and `DELETE`. |
| TR-6 | Money movement runs in one database transaction that locks affected account rows (`SELECT … FOR UPDATE`, ordered by id to avoid deadlocks). |
| TR-7 | Customer accounts cannot go below `-overdraft_limit` (0 for checking/savings), enforced by a `CHECK` constraint. |
| TR-8 | Money-moving `POST`s require an `Idempotency-Key` header; uniqueness enforced by a unique index on (initiator, key). |
| TR-9 | Reversals are new transactions with mirrored entries; a unique index on `reversal_of_id` permits at most one reversal. |
| TR-10 | Errors are returned as RFC 9457 Problem Details with a stable `code` extension and the trace id. |
| TR-11 | List endpoints are paginated (`page`, `pageSize` ≤ 100) with explicit filter and sort parameters. |
| TR-12 | Configuration via `appsettings` + environment variables; secrets never committed (user-secrets locally, AWS Secrets Manager in the cloud). |
| TR-13 | Every state-changing staff or admin action writes an audit record in the same database transaction. |
| TR-14 | Notifications and emails are written to an outbox in the same transaction and delivered asynchronously. |
| TR-15 | Data-protection keys are persisted in PostgreSQL so sessions survive restarts and scale-out. |

## 3. Environments

| Environment | Database | Email | Telemetry |
|---|---|---|---|
| Local | Local PostgreSQL 17 or docker-compose | `.eml` files in `./.mail` | Console exporter |
| CI | Testcontainers PostgreSQL | Pickup folder (temp directory) | Off |
| AWS (sim-prod) | RDS PostgreSQL | Pickup folder only (no real SMTP) | OTLP → ADOT collector → CloudWatch/X-Ray |

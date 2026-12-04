# CLAUDE.md — working rules for this repository

Quillstone Digital Bank: a **simulation** with synthetic data and simulated money. Never connect to real payment,
card or identity networks. Never use a real institution's name, branding or look.

## Layout
- `src/DigitalBank.Domain`: pure domain (no package references). Money, ledger, entities, state machines.
- `src/DigitalBank.Application`: use cases (module services) and read queries. Depends on EF Core abstractions only (ADR-003).
- `src/DigitalBank.Infrastructure`: EF Core/Npgsql, Identity, migrations, outbox worker, seeding.
- `src/DigitalBank.Api`: Minimal API host, endpoint groups, middleware.
- `tests/*`: xUnit unit tests and integration tests (real PostgreSQL). `frontend/e2e`: Playwright.
- `frontend/`: React + TypeScript SPA. `infra/terraform`: AWS. `docs/`: all design docs.

## Commands
```bash
dotnet build DigitalBank.slnx                       # must be warning-free (warnings are errors)
dotnet test tests/DigitalBank.UnitTests
TEST_POSTGRES_CONNECTION="Host=localhost;Username=bank_app;Password=bank_app_dev_only;Database=postgres" dotnet test DigitalBank.slnx
dotnet run --project src/DigitalBank.Api --launch-profile http
cd frontend && npm run build && npm run lint && npx playwright test
dotnet ef migrations add <Name> --project src/DigitalBank.Infrastructure --startup-project src/DigitalBank.Infrastructure --output-dir Persistence/Migrations
```

## Financial correctness rules (non-negotiable)
1. Money is `decimal` / `numeric(19,4)`. Never `double` or `float` (an architecture test enforces this).
2. Only `LedgerService` / `LedgerTransaction.Post` move money. Never write `accounts.balance` anywhere else.
3. Every posting is balanced (Σdebit = Σcredit), has ≥ 2 entries, and runs in one DB transaction that first calls
   `IBankDbContext.LockAccountsAsync` (ordered `FOR UPDATE`).
4. Posted ledger and audit rows are immutable (DB triggers). Corrections are **reversal transactions**, never updates.
5. Customer-initiated money endpoints require `Idempotency-Key`.
6. Foreign resources return **404**, not 403. Route every account access through `AccountAccess`.
7. State changes by staff and every posting write an audit record in the same unit of work (`AuditWriter`).
8. Notifications and emails go through `Notifier` (transactional outbox), never sent inline.

## Conventions
- Errors: throw `DomainException(code, message)` and its subclasses; the API maps them to Problem Details. Add new codes to `ErrorCodes`.
- Validation: DataAnnotations on request records plus invariants in the domain. Keep both.
- Reads: `AsNoTracking` projections to DTOs (light CQRS, ADR-004). Writes: tracked entities.
- Lists: `PageRequest` / `PagedResult` with `pageSize` ≤ 100.
- Do not load an `Account` with tracking before locking it in the same context (stale values). `LockAccountsAsync` detaches if needed.
- Frontend: `api` client only (it handles CSRF and Problem Details). Generate one idempotency key per logical
  submission and reuse it on retry.

## Definition of done
Code, unit tests, integration tests (and e2e for user-facing flows) **executed and passing**, docs updated
(`PROGRESS.md`, `KNOWN-ISSUES.md`, and API/DB docs when contracts change). Never disable or weaken a test to make it
pass, and never claim a result that was not run.

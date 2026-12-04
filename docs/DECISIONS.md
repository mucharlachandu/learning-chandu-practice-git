# Architecture Decision Records

Each record lists the context, the decision and its consequences. New decisions are appended and never rewritten;
a superseded decision is marked as such.

## ADR-001 Modular monolith instead of microservices
- **Context:** Transfers must update balances, ledger, audit and notifications atomically. The team is small.
- **Decision:** One deployable, one PostgreSQL database, with modules separated by namespace.
- **Consequences:** ACID transactions replace sagas. Boundaries are enforced by convention and architecture tests,
  not by the network. A module can still be extracted later behind its service interface.

## ADR-002 Cached balance plus immutable ledger
- **Context:** Computing balances by summing entries on every read is slow, while a balance column alone is not auditable.
- **Decision:** Keep `accounts.balance`, updated only by `LedgerService` in the same transaction as the entries.
  Each entry stores `balance_after`. Reconciliation verifies `balance == Σcredits − Σdebits`.
- **Consequences:** Fast reads and full auditability. The cached balance must never be written outside `LedgerService`.

## ADR-003 Application layer depends on EF Core abstractions
- **Context:** Strict Clean Architecture would wrap EF Core in repositories. That adds a lot of code and little value
  because `DbSet` already acts as a repository and unit of work.
- **Decision:** `DigitalBank.Application` references `Microsoft.EntityFrameworkCore` and uses `IBankDbContext`.
  Row locking (`FOR UPDATE`) sits behind `IBankDbContext.LockAccountsAsync`.
- **Consequences:** Less code. Application services can be tested against real PostgreSQL in integration tests.
  Domain rules stay pure and unit-testable.

## ADR-004 Light CQRS without a mediator library
- **Context:** CQRS helps separate read models (statements, dashboards) from write models (ledger posting).
  MediatR adds indirection and is now commercially licensed.
- **Decision:** Commands are methods on module services that use tracked entities and transactions. Queries are
  separate query services with `AsNoTracking` projections straight to DTOs.
- **Consequences:** Clear read/write separation with no extra package and no mediator indirection.

## ADR-005 Cookie session instead of JWT in the browser
- **Context:** Tokens stored in `localStorage` can be stolen by XSS. The SPA is served from the same origin.
- **Decision:** ASP.NET Core Identity cookies (`HttpOnly`, `Secure`, `SameSite=Strict`, 30-minute sliding expiry)
  plus antiforgery tokens on unsafe methods.
- **Consequences:** No token handling in JavaScript. Non-browser clients need a cookie jar. Data-protection keys are
  persisted to PostgreSQL so cookies survive restarts.

## ADR-006 Pessimistic row locks for money movement
- **Context:** Concurrent withdrawals can overdraw an account under optimistic read-check-write.
- **Decision:** `SELECT … FOR UPDATE` on all affected accounts, ordered by id, inside a `READ COMMITTED` transaction.
  A `CHECK` constraint on balance is the last line of defence.
- **Consequences:** Serializes writes per account, which is acceptable for retail volumes. Ordered locking prevents deadlocks.

## ADR-007 No Redis initially
- **Context:** Redis was listed as "where justified". The API is a single instance at first. Sessions are cookie
  based, data-protection keys live in PostgreSQL, and idempotency must be transactional with the ledger, which Redis
  cannot provide.
- **Decision:** Do not add Redis. Rate limiting uses the in-process limiter.
- **Consequences:** One less moving part. **Revisit** when scaling beyond one API instance: use Redis for distributed
  rate limiting and output caching. Idempotency stays in PostgreSQL.

## ADR-008 Same-currency transfers only
- **Context:** Foreign exchange needs rate sources, spreads and FX gain/loss accounts.
- **Decision:** Accounts carry a currency (USD by default). Transfers between different currencies are rejected
  with `currency_mismatch`.
- **Consequences:** Simpler, correct ledger. FX would be a future module with its own GL accounts.

## ADR-009 Simulated email via pickup directory
- **Context:** No real email may be sent.
- **Decision:** An outbox worker writes RFC 822 `.eml` files to a configurable folder.
- **Consequences:** Developers open emails in any mail client. Password-reset links are visible locally.

## ADR-010 Integration tests: Testcontainers with local-PostgreSQL fallback
- **Context:** The development machine initially had no working Docker (WSL2 missing).
- **Decision:** Tests use Testcontainers when Docker is available. Otherwise they use the connection string in
  `TEST_POSTGRES_CONNECTION` and create a uniquely named database per test run. CI always uses Testcontainers.
- **Consequences:** The same tests run in both environments, against real PostgreSQL in both cases (never an in-memory provider).

## ADR-011 .NET 10 with packages pinned to 10.x
- **Context:** .NET 11 shipped in November 2026, so the latest NuGet packages target `net11.0`.
- **Decision:** Stay on .NET 10 (LTS, as requested). Pin package versions centrally.
- **Consequences:** Upgrades are deliberate and done by editing one file.

## ADR-012 No UI component library in the SPA
- **Context:** The UI needs forms, tables and status badges. Component libraries add weight and a visual identity of their own.
- **Decision:** Hand-written accessible components (`components/ui.tsx`) with plain CSS variables; React Router for routing; no global state library (one auth context plus a small `useApi` hook).
- **Consequences:** 97 kB gzipped bundle and full control of semantics. More CSS to maintain.

## ADR-013 Independent brand for the simulation
- **Context:** The repository's earlier `bank-ui` page resembles a real bank's branding, and "Summit" is the name of real banks.
- **Decision:** Use the fictional name "Quillstone Digital Bank", its own teal and gold palette, and a permanent "Simulation only" banner.
- **Consequences:** The app cannot be mistaken for, or used to impersonate, a real institution.

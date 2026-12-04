# Architecture

## 1. Style

A **modular monolith** that follows Clean Architecture layering. There is one deployable API, one database, and
modules separated by namespace and folder. Distributed transactions are unnecessary because a single PostgreSQL
transaction can make a transfer, its audit record and its notification atomic. That is a deliberate advantage over
microservices for a ledger (ADR-001).

```mermaid
flowchart LR
  subgraph Browser
    SPA[React SPA]
  end
  SPA -- HTTPS same-origin /api, cookie + XSRF header --> API
  subgraph API[DigitalBank.Api - ASP.NET Core]
    EP[Minimal API endpoint groups]
    MW[Middleware: correlation id, problem details, antiforgery, rate limiting]
  end
  EP --> APP[DigitalBank.Application<br/>use-case services, queries]
  APP --> DOM[DigitalBank.Domain<br/>entities, Money, ledger rules]
  INF[DigitalBank.Infrastructure<br/>EF Core, Identity, email, outbox worker] --> APP
  API --> INF
  INF --> PG[(PostgreSQL)]
  INF --> MAIL[[.mail pickup folder]]
  API -. OTLP .-> OTEL[(OpenTelemetry collector)]
```

### Dependency rule
`Domain` ← `Application` ← `Infrastructure` ← `Api`. The domain has no package dependencies. Application depends on
EF Core abstractions only (`DbSet`, `IQueryable`), a pragmatic trade-off (ADR-003). Architecture tests enforce the rule.

## 2. Modules

| Module | Owns (tables) | Public surface |
|---|---|---|
| Identity | `asp_net_*` | register, login, logout, password reset, role management |
| Customers | `customers` | profile, KYC simulation, status management |
| Accounts | `accounts` | open, view, freeze/unfreeze, close, statements |
| Ledger | `ledger_transactions`, `ledger_entries` | `LedgerService.PostAsync` (the only way to move money), deposits, withdrawals, transfers, reversals |
| Cards | `cards`, `card_authorizations` | issue, freeze, limits, simulated purchases |
| Loans | `loans`, `loan_installments` | apply, approve/reject, schedule, repay |
| Notifications | `notifications`, `email_outbox` | in-app notifications, simulated email |
| Audit | `audit_logs` | append-only audit trail |
| Administration | (read models) | dashboard, monitoring, reconciliation, reports |

Cross-module rule: other modules may **call** `LedgerService` and `AuditWriter`, but only the Ledger module writes
ledger tables and changes account balances.

## 3. Money movement sequence

```mermaid
sequenceDiagram
  participant C as Client
  participant E as Transfer endpoint
  participant L as LedgerService
  participant DB as PostgreSQL
  C->>E: POST /api/transfers (Idempotency-Key)
  E->>L: TransferAsync(cmd)
  L->>DB: BEGIN
  L->>DB: SELECT existing txn by (initiator, key)
  alt already processed
    L-->>E: original result (same payload) or 409 (different payload)
  else new
    L->>DB: SELECT accounts WHERE id IN (a,b) ORDER BY id FOR UPDATE
    L->>L: validate ownership, status, currency, funds
    L->>DB: INSERT ledger_transaction + entries, UPDATE balances
    L->>DB: INSERT audit_log, notifications, email_outbox
    L->>DB: COMMIT (deferred trigger re-checks Σdebit = Σcredit)
  end
  E-->>C: 201 receipt
```

## 4. Accounting model

Accounts are presented from the **bank's** perspective. Customer deposit accounts are liabilities, so a **credit**
increases a customer balance and a **debit** decreases it. Internal (general-ledger) accounts are seeded once:

| Code | Purpose |
|---|---|
| `GL-CASH` | Simulated cash vault: the counter-party for deposits and withdrawals |
| `GL-CARD-SETTLEMENT` | Merchant settlement for card purchases |
| `GL-LOANS-RECEIVABLE` | Principal outstanding on loans |
| `GL-INTEREST-INCOME` | Interest earned on loan repayments |

For uniformity every account stores a signed `balance` where credits add and debits subtract. Internal accounts
therefore show the mirror image of customer money, and the sum of all balances is always zero. Reconciliation relies
on that property.

## 5. Request pipeline

Correlation id → exception handler (Problem Details) → HTTPS/HSTS → security headers → authentication →
authorization → antiforgery (unsafe methods) → rate limiter → endpoint → validation filter.

## 6. Deployment view

```mermaid
flowchart TB
  U[User] --> CF[ALB HTTPS]
  CF --> ECS[ECS Fargate service<br/>API container serving the SPA static files]
  ECS --> RDS[(RDS PostgreSQL<br/>Multi-AZ)]
  ECS --> SM[Secrets Manager]
  ECS --> CW[CloudWatch Logs / X-Ray via ADOT]
```

The SPA is built into the API image's `wwwroot`, so browser and API share one origin. That keeps cookies
`SameSite=Strict` and removes the need for CORS.

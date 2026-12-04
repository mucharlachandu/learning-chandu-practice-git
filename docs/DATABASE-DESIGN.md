# Database Design

PostgreSQL 17, EF Core 10 migrations in `src/DigitalBank.Infrastructure/Persistence/Migrations`.
Tables and columns use snake_case. ASP.NET Identity tables keep their default `AspNetUsers`-style names.

## Entity relationships

```mermaid
erDiagram
  AspNetUsers ||--o| customers : "has profile"
  customers ||--o{ accounts : owns
  customers ||--o{ cards : holds
  customers ||--o{ loans : applies
  accounts ||--o{ ledger_entries : "posted to"
  ledger_transactions ||--|{ ledger_entries : "consists of (>=2, balanced)"
  ledger_transactions |o--o| ledger_transactions : "reversal_of (at most one)"
  accounts ||--o{ cards : "debits / credit line"
  cards ||--o{ card_authorizations : records
  card_authorizations |o--o| ledger_transactions : "approved purchase"
  loans ||--|{ loan_installments : schedule
  loans }o--|| accounts : "disbursement account"
  loan_installments |o--o| ledger_transactions : "repayment"
  AspNetUsers ||--o{ notifications : receives
```

`audit_logs`, `email_outbox` and `data_protection_keys` have no foreign keys by design. Audit records must outlive
anything they describe.

## Tables

| Table | Purpose | Key columns |
|---|---|---|
| `customers` | Customer profile and simulated KYC | `user_id` (unique FK), `status`, `kyc_status`, `government_id_last4` (only 4 digits kept), `address_*`, `xmin` row version |
| `accounts` | Customer and internal general-ledger accounts | `account_number` char(12) unique (Luhn), `kind`, `status`, `currency` char(3), `balance` numeric(19,4), `overdraft_limit`, `system_code` |
| `ledger_transactions` | Journal headers (immutable) | `reference` unique, `type`, `amount`, `initiated_by_user_id`, `idempotency_key`, `request_hash`, `reversal_of_id` |
| `ledger_entries` | Journal lines (immutable) | `transaction_id`, `sequence`, `account_id`, `direction` (Debit/Credit), `amount` > 0, `balance_after` |
| `cards` | Simulated cards: last 4 digits only, no full number or CVV | `account_id`, `type`, `status`, `daily_limit` |
| `card_authorizations` | Every purchase attempt, approved or declined | `outcome`, `decline_reason`, `ledger_transaction_id`, `idempotency_key` |
| `loans` / `loan_installments` | Loan application, decision and amortization schedule | `status`, `annual_rate_percent` numeric(7,4), `outstanding_principal`, installment `status`, `ledger_transaction_id` |
| `notifications` | In-app notifications; `user_id IS NULL` marks a staff-wide alert | `category`, `read_at` |
| `email_outbox` | Transactional outbox for simulated email | `sent_at`, `attempts`, `last_error` |
| `audit_logs` | Append-only audit trail | `action`, `entity_type`, `entity_id`, `details` jsonb, `actor_user_id`, `correlation_id`, `ip_address` |
| `data_protection_keys` | ASP.NET data-protection key ring (shared by all instances) | |

## Invariants enforced by the database

| Invariant | Mechanism |
|---|---|
| Customer balance ≥ −overdraft limit (0 for checking/savings) | `ck_accounts_balance_floor` |
| Internal accounts have no customer and have a system code | `ck_accounts_owner`, `ck_accounts_internal_code` |
| Closed accounts have zero balance | `ck_accounts_closed` |
| Account numbers are 12 digits and unique | `ck_accounts_number_format`, `ux_accounts_account_number` |
| Entry and transaction amounts are positive | `ck_ledger_entries_amount_positive`, `ck_ledger_transactions_amount_positive` |
| Σdebits = Σcredits and ≥ 2 entries per journal | Deferred constraint triggers `trg_ledger_transactions_balanced`, `trg_ledger_entries_balanced` (checked at COMMIT) |
| Entry currency = account currency = transaction currency | `trg_ledger_entries_currency` |
| Ledger and audit rows are never modified or deleted | `trg_*_append_only`, `trg_*_no_truncate` (reject UPDATE, DELETE, TRUNCATE) |
| A transaction is reversed at most once | Partial unique index `ux_ledger_transactions_reversal_of` |
| A money-moving request runs at most once per (user, idempotency key) | Partial unique index `ux_ledger_transactions_idempotency` |
| A card purchase runs at most once per (card, idempotency key) | Partial unique index `ux_card_authorizations_idempotency` |
| An approved authorization references a ledger posting; a declined one has a reason | `ck_card_authorizations_outcome` |
| A paid installment references its repayment posting | `ck_loan_installments_paid` |
| Concurrent edits to customers, accounts, cards and loans are detected | `xmin` optimistic concurrency token |

The `DatabaseInvariantTests` integration tests check these rules with raw SQL that bypasses the application.

## Concurrency model

- Money movement: `SELECT *, xmin FROM accounts WHERE id = ANY(@ids) ORDER BY id FOR UPDATE` inside a READ COMMITTED
  transaction. The consistent lock order prevents deadlocks. Opposing concurrent transfers are covered by a test.
- Card daily limits: the linked account row is locked before today's spend is summed, so concurrent purchases serialize.
- Loan approval: the `xmin` check on `loans` turns a concurrent second approval into a rollback (HTTP 409), so the loan
  is disbursed only once.
- Outbox delivery: `FOR UPDATE SKIP LOCKED`, which is safe with several API instances.

## Indexes for main queries

- `ix_ledger_entries_account_id_id` serves account history, statements (opening balance = last `balance_after` before the
  period) and reconciliation.
- `ix_ledger_transactions_created_at` serves monitoring and the 24-hour dashboard figures.
- `ix_card_authorizations_card_id_created_at` serves daily-limit checks.
- `ix_notifications_user_id_created_at`, `ix_audit_logs_*`, `ix_loans_status` and `ix_accounts_customer_id` serve the
  list screens.

## Migrations

```bash
dotnet ef migrations add <Name> --project src/DigitalBank.Infrastructure --startup-project src/DigitalBank.Infrastructure --output-dir Persistence/Migrations
```

Ledger-integrity SQL lives in the hand-written migration `LedgerIntegrityTriggers`. Never edit an applied migration;
add a new one.

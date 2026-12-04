# Test Strategy

## Pyramid

| Level | Project / tool | What it proves | Runs against |
|---|---|---|---|
| Unit | `tests/DigitalBank.UnitTests` (xUnit) | Money arithmetic and rounding, Luhn, ledger balancing and atomic rejection, reversal mirroring, overdraft/credit limits, account/card/customer state machines, KYC rules, amortization maths, architecture rules (layer dependencies, no floating-point money) | In-memory domain objects |
| Integration | `tests/DigitalBank.IntegrationTests` (xUnit + `WebApplicationFactory`) | Full HTTP pipeline: auth, CSRF, authorization matrix, validation, idempotency, **concurrency**, isolation, reversals, cards, loans, notifications/outbox, reconciliation, DB triggers and constraints, restart recovery | **Real PostgreSQL 17**: Testcontainers in CI, or a throwaway database on a local server (`TEST_POSTGRES_CONNECTION`) |
| End-to-end | `frontend/e2e` (Playwright, Chromium) | Real user journeys in the browser through the SPA, API and database | Vite dev server + API (`dotnet run`) + local PostgreSQL |

No test uses an in-memory database provider. Ledger correctness depends on PostgreSQL behaviour (row locks, deferred
triggers, partial unique indexes), so it is tested against PostgreSQL.

## Banking rules → tests

| Rule | Tests |
|---|---|
| Decimal money, currency-aware | `MoneyTests`, `ArchitectureTests.Money_and_balances_are_never_floating_point` |
| Debits = credits | `LedgerTests.Unbalanced_transaction_is_rejected…`, `DatabaseInvariantTests.Unbalanced_journal_is_rejected_at_commit`, reconciliation test |
| Atomic transfers | `Insufficient_funds_rejects_whole_transfer_atomically` (unit), `Insufficient_funds_is_rejected_without_any_ledger_effect` (integration) |
| No unauthorized access | `Customers_cannot_see_or_move_other_customers_money`, `Other_customers_cannot_control_my_card`, auth matrix |
| Idempotency | `Idempotent_retry_returns_original_and_posts_once`, `Concurrent_duplicate_requests_with_same_key_post_exactly_once`, `Purchase_retry_with_same_key_is_not_charged_twice` |
| Concurrency safety | `Concurrent_withdrawals_never_overdraw` (25 parallel), `Concurrent_opposing_transfers_do_not_deadlock_and_conserve_money` (30 parallel), `Concurrent_purchases_respect_daily_limit`, `Concurrent_approvals_disburse_only_once`, `Same_user_can_sign_in_concurrently…` |
| No negative balances | Unit overdraw tests, `DatabaseInvariantTests.Customer_balance_cannot_go_negative_even_via_direct_sql` |
| Immutable postings | `DatabaseInvariantTests.Posted_entries_cannot_be_updated_or_deleted` |
| Reversals via compensating entries | `Reversal_mirrors_entries…` (unit), `Staff_reversal_posts_compensating_entries_exactly_once`, `Reversal_fails_cleanly_when_funds_were_already_spent` |
| Reconciliation and audit | `Admin_sees_audit_trail_dashboard_and_balanced_reconciliation`, e2e admin reconciliation |
| Restart and recovery | `Data_and_sessions_survive_application_restart` |

## Running

```bash
# Unit tests only (no database needed)
dotnet test tests/DigitalBank.UnitTests

# Integration tests with Docker (Testcontainers)
dotnet test tests/DigitalBank.IntegrationTests

# Integration tests against a local PostgreSQL (the role needs CREATEDB)
export TEST_POSTGRES_CONNECTION="Host=localhost;Username=bank_app;Password=bank_app_dev_only;Database=postgres"
dotnet test DigitalBank.slnx

# End-to-end (starts API + Vite automatically, or reuses running ones)
cd frontend && npx playwright test
```

## Rules

- Never disable or weaken a test to make it pass. Fix the cause, or record the issue in `KNOWN-ISSUES.md`.
- Every bug fix gets a regression test (for example `Same_user_can_sign_in_concurrently…` for the concurrent-login 409).
- Integration tests create their own users and accounts, so they are order-independent and share one database per run.
- E2E tests use unique emails and run against the development database. They wait on visible UI state, never on timers.

## Results log

See [PROGRESS.md](PROGRESS.md) for the latest executed results.

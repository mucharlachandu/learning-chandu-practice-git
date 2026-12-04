# Product Requirements Document — Quillstone Digital Bank (Simulation)

> **Simulation only.** Every customer, account, card and amount is synthetic. The system never connects to a real
> payment network, card scheme, credit bureau or identity provider.

## 1. Vision

A realistic, secure digital-banking simulation that shows how a modern retail bank works end to end: onboarding,
accounts, a double-entry ledger, cards, loans, back-office administration and auditing. It serves as a learning and
reference implementation for financial-correctness engineering.

## 2. Goals and non-goals

| Goals | Non-goals |
|---|---|
| Correct money movement (atomic, idempotent, auditable) | Real payments, ACH/SWIFT, card networks |
| Clear role separation (customer / employee / admin) | Foreign exchange between currencies |
| Professional, accessible web UI | Native mobile apps |
| Repeatable automated tests and CI | Regulatory certification (PCI DSS, SOC 2) |
| Deployable to AWS with IaC | Multi-region active/active |

## 3. Personas

| Persona | Description | Primary needs |
|---|---|---|
| **Priya — Retail customer** | 29, salaried, mobile-first | Open accounts quickly, move money, see history, control cards |
| **Marcus — Small saver** | 54, cautious | Clear statements, receipts, notifications for every movement |
| **Elena — Bank employee (operations)** | Back-office officer | Verify customers, freeze accounts, review loans, reverse erroneous transactions |
| **Sam — Administrator** | Platform/risk administrator | Manage staff roles, audit trail, reconciliation, reports |

## 4. User journeys

1. **Onboarding:** Priya registers → profile created as `PendingVerification` → submits identity details → simulated
   KYC verifies her → status `Active` → she opens a checking account.
2. **Fund and spend:** Priya deposits simulated cash → transfers to savings → receives notification and receipt →
   downloads a statement.
3. **Card control:** Priya requests a debit card → sets a daily limit → freezes the card after misplacing it → a
   simulated purchase is declined → she unfreezes it.
4. **Loan:** Marcus applies for a 12-month loan → Elena approves with a rate → funds are disbursed to his checking
   account → he sees the repayment schedule → pays installments.
5. **Operations:** Elena searches customers, freezes a suspicious account, reverses an erroneous deposit (a
   compensating entry, never a deletion).
6. **Oversight:** Sam views the dashboard, runs reconciliation (ledger vs balances), reviews audit logs and reports.

## 5. Functional requirements

IDs are referenced from [ROADMAP.md](ROADMAP.md) and the tests.

### FR-AUTH — Authentication and authorization
- FR-AUTH-1 Customer self-registration with email + strong password.
- FR-AUTH-2 Login / logout with a secure HttpOnly session cookie; account lockout after repeated failures.
- FR-AUTH-3 Password reset via a single-use, time-limited token delivered by simulated email.
- FR-AUTH-4 Roles: `Customer`, `Employee`, `Admin`; administrators assign staff roles.
- FR-AUTH-5 Resource-level access: customers see only their own data.

### FR-CUST — Customer management
- FR-CUST-1 Customer profile (name, date of birth, contact, address).
- FR-CUST-2 Simulated identity verification (deterministic rules; no external calls).
- FR-CUST-3 Customer status lifecycle: `PendingVerification → Active ⇄ Suspended → Closed`.
- FR-CUST-4 Staff search, view and status management of customers.

### FR-ACC — Accounts
- FR-ACC-1 Open checking and savings accounts (active, verified customers only).
- FR-ACC-2 Unique 12-digit account numbers with a Luhn check digit.
- FR-ACC-3 View balances and details.
- FR-ACC-4 Freeze / unfreeze (staff), close (zero balance only).
- FR-ACC-5 Statements for a date range with opening and closing balances.

### FR-TXN — Transactions
- FR-TXN-1 Simulated deposits and withdrawals.
- FR-TXN-2 Internal transfers between any two accounts in the bank (same currency).
- FR-TXN-3 Unique human-readable reference per transaction; receipt view.
- FR-TXN-4 Paginated, filterable transaction history.
- FR-TXN-5 Idempotency: a repeated request with the same `Idempotency-Key` never posts twice.
- FR-TXN-6 Reversals by staff, via compensating ledger entries; each transaction may be reversed at most once.

### FR-CARD — Cards
- FR-CARD-1 Issue simulated debit cards (linked to an account) and credit cards (with their own credit line).
- FR-CARD-2 Freeze / unfreeze by the customer; cancel by the customer or staff.
- FR-CARD-3 Daily spending limit.
- FR-CARD-4 Simulated card purchases that are approved or declined, with the reason recorded.

### FR-LOAN — Loans
- FR-LOAN-1 Loan applications (amount, term, purpose, disbursement account).
- FR-LOAN-2 Staff approval (with annual rate) or rejection (with reason).
- FR-LOAN-3 Amortized repayment schedule (annuity formula).
- FR-LOAN-4 Disbursement on approval; repayments split into principal and interest; repayment history.

### FR-ADM — Administration
- FR-ADM-1 Dashboard with key metrics.
- FR-ADM-2 Customer, account and loan management screens.
- FR-ADM-3 Transaction monitoring (large-transaction flag).
- FR-ADM-4 Audit log search.
- FR-ADM-5 Reports: balances by product and a ledger reconciliation report.

### FR-NOTIF — Notifications
- FR-NOTIF-1 In-app notifications for transactions and account changes.
- FR-NOTIF-2 Simulated email delivered to a local pickup folder (`.eml` files).
- FR-NOTIF-3 Administrative alerts (large transactions, reconciliation failures).

## 6. Non-functional requirements

| ID | Requirement |
|---|---|
| NFR-1 Correctness | Ledger always balanced; cached balances always equal the ledger (verified by reconciliation). |
| NFR-2 Security | OWASP ASVS L2-inspired controls; see [SECURITY.md](SECURITY.md). |
| NFR-3 Performance | p95 < 300 ms for single-account API calls at 50 RPS on one small instance. |
| NFR-4 Availability | 99.5% target for the simulation environment; stateless API, managed PostgreSQL. |
| NFR-5 Observability | Structured logs, traces and metrics via OpenTelemetry; correlation ID on each response. |
| NFR-6 Accessibility | WCAG 2.2 AA: keyboard navigation, labels, contrast, focus management. |
| NFR-7 Maintainability | Modular monolith; module boundaries checked by architecture tests. |
| NFR-8 Data retention | Ledger and audit records are append-only and never deleted. |

## 7. Acceptance criteria (summary)

Detailed per-story acceptance criteria live in [ROADMAP.md](ROADMAP.md). A feature is **done** only when its unit,
integration and (where applicable) end-to-end tests pass and the workflow has been exercised in the running app.

# API Design

Base path `/api`. JSON bodies use camelCase, and enums are serialized as strings. Amounts are JSON numbers backed by `decimal`.
The OpenAPI document is served at `/openapi/v1.json` in Development.

## Conventions

| Topic | Convention |
|---|---|
| Authentication | Identity cookie `__bank_session` (HttpOnly, SameSite=Strict, Secure in production), 30-minute sliding expiry |
| CSRF | Every POST/PUT/PATCH/DELETE needs header `X-XSRF-TOKEN`. Get it from `GET /api/auth/csrf`, and fetch it again after login or logout |
| Idempotency | Deposits, withdrawals, transfers, card purchases and loan repayments need `Idempotency-Key` (8–64 chars `[A-Za-z0-9_-]`). A replay returns **200** with the original body and `"replayed": true`. Reusing a key with a different body returns **409** `idempotency_key_reused` |
| Errors | RFC 9457 Problem Details with `code` (stable), `traceId`, and `errors` (field → messages) for validation |
| Status codes | 400 validation / `csrf_invalid`, 401 not signed in, 403 role not allowed, 404 missing **or not yours**, 409 conflict, 422 business rule, 423 account locked, 429 rate limited |
| Pagination | `page` (≥1), `pageSize` (1–100, clamped) → `{ items, page, pageSize, totalCount, totalPages }` |
| Correlation | Every response carries `X-Correlation-Id`; it is also recorded in audit logs |

### Business error codes (HTTP 422 unless noted)
`insufficient_funds`, `account_not_active` (frozen), `account_closed`, `account_has_balance`, `same_account`,
`currency_mismatch`, `invalid_amount`, `customer_not_active`, `card_not_active`, `daily_limit_exceeded`,
`loan_not_pending`, `loan_not_active`, `invalid_loan_terms`, `not_reversible`, `invalid_status_transition`,
`already_reversed` (409), `idempotency_key_reused` (409), `concurrency_conflict` (409), `validation_failed` (400).

## Endpoints

### Auth (`/api/auth`) — rate limited (10 per minute per IP) on credential endpoints
| Method | Path | Notes |
|---|---|---|
| GET | `/csrf` | Returns `{ token }` and sets the antiforgery cookies |
| POST | `/register` | `{ email, password, firstName, lastName }` → 201 and signed in. If the email already exists, 202 with no session (the owner is emailed) |
| POST | `/login` | `{ email, password }` → 204, 401 `invalid_credentials`, or 423 `account_locked` (after 5 failures, for 15 minutes) |
| POST | `/logout` | 204 |
| POST | `/forgot-password` | Always 202. The reset link is emailed (simulated) |
| POST | `/reset-password` | `{ email, token, newPassword }` → 204 or 400 `invalid_reset_token` |
| POST | `/change-password` | Authenticated |
| GET | `/me` | `{ userId, email, displayName, roles, customerId }` |

### Customer (role `Customer`)
| Method | Path | Notes |
|---|---|---|
| GET/PUT | `/customers/me` | Profile and address |
| POST | `/customers/me/verification` | `{ dateOfBirth, governmentIdNumber }` → simulated KYC result |
| GET/POST | `/accounts` | List own accounts; open `{ kind: Checking\|Savings, currency?, name? }` |
| GET | `/accounts/{id}` | Customers: own accounts only. Staff: any account |
| POST | `/accounts/{id}/close` | `{ reason }`; the balance must be zero |
| GET | `/accounts/{id}/transactions` | `from`, `to`, `type`, `minAmount`, `maxAmount`, `sort` (`date`, `-amount`, `amount`; default newest first), paging |
| GET | `/accounts/{id}/statement?from=&to=` | Opening and closing balances, totals, lines (max 366 days) |
| POST | `/transactions/deposits` | `{ accountId, amount, description? }` + Idempotency-Key |
| POST | `/transactions/withdrawals` | Same shape |
| POST | `/transactions/transfers` | `{ fromAccountId, toAccountNumber, amount, description? }` + Idempotency-Key |
| GET | `/transactions/{reference}` | Receipt. Visible only to parties of the transaction (others' account numbers masked) and to staff |
| GET/POST | `/cards` | List; issue `{ type: Debit\|Credit, accountId?, dailyLimit, creditLimit? }`. The full number is returned **once** |
| POST | `/cards/{id}/freeze` · `/unfreeze` · `/cancel` | |
| PUT | `/cards/{id}/limit` | `{ dailyLimit }` |
| POST | `/cards/{id}/purchases` | `{ merchant, amount }` + Idempotency-Key → 201 authorization (`Approved` or `Declined` with reason) |
| GET | `/cards/{id}/authorizations` | Paged |
| GET | `/loans/quote?amount=&termMonths=` | Indicative schedule |
| GET/POST | `/loans` | List; apply `{ amount, termMonths, purpose, disbursementAccountId }` |
| GET | `/loans/{id}` | With schedule |
| POST | `/loans/{id}/repayments` | `{ fromAccountId? }` + Idempotency-Key. Pays the next due installment |
| GET | `/notifications` · `/notifications/unread-count` | |
| POST | `/notifications/{id}/read` · `/notifications/read-all` | |

### Staff (roles `Employee` or `Admin`) — `/api/staff`
`GET /customers` (query, status) · `GET /customers/{id}` · `POST /customers/{id}/status` `{ status, reason }` ·
`GET /customers/{id}/cards` · `GET /accounts` (accountNumber, customerId, status, kind) ·
`POST /accounts/{id}/freeze|unfreeze` `{ reason }` · `GET /transactions` (reference, type, minAmount, from, to, largeOnly) ·
`POST /transactions/{id}/reversal` `{ reason }` · `GET /loans?status=` · `POST /loans/{id}/approve` `{ annualRatePercent }` ·
`POST /loans/{id}/reject` `{ reason }` · `GET /dashboard` · `GET /alerts` · `POST /alerts/{id}/read` ·
`GET /reports/balances` · `GET /reports/volume?from=&to=`

### Admin (role `Admin`) — `/api/admin`
`POST /reconciliation` · `GET /audit-logs` (action prefix, entityType, entityId, actorUserId, from, to) ·
`GET /users?role=` · `POST /users` `{ email, displayName, password, role: Employee|Admin }` ·
`PUT /users/{id}/roles` `{ roles }` · `POST /users/{id}/lock|unlock`

### Operations
`GET /health/live` (process) · `GET /health/ready` (database reachable)

## Example: transfer

```http
POST /api/transactions/transfers
X-XSRF-TOKEN: CfDJ8…
Idempotency-Key: 4f1c2b8e-9a7d-4c1e-8f7b-2d3e4f5a6b7c
Content-Type: application/json

{ "fromAccountId": "01a23e21-88d1-7a67-90da-b6c321f94f71", "toAccountNumber": "101174530523", "amount": 100.00 }
```

```json
201 Created
{ "id": "…", "reference": "TXN-261203-2Y7XQREK", "type": "Transfer", "status": "Posted", "amount": 100.0000,
  "currency": "USD", "entries": [ { "account": "103527879102", "direction": "Debit", "amount": 100.0000, "balanceAfter": 150.7500 },
  { "account": "101174530523", "direction": "Credit", "amount": 100.0000, "balanceAfter": 100.0000 } ], "replayed": false }
```

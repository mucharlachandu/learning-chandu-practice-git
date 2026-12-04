# Roadmap: epics, stories, acceptance criteria and risks

Status: ✅ done (implemented and tests executed) · 🟡 written but not executed · ⬜ not started.
Dependencies run top to bottom: E0 → E1 → E2 → E3 → (E4, E5) → E6 → E7.

## E0 Foundations ✅
- S0.1 Solution layout, central package pinning, warnings as errors ✅
- S0.2 Planning documents, ADRs, CLAUDE.md ✅
- S0.3 PostgreSQL schema, migrations, integrity triggers ✅
- AC: `dotnet build` produces zero warnings; migrations apply to an empty database; seeding is idempotent.

## E1 Identity and access ✅
| Story | Acceptance criteria | Status |
|---|---|---|
| S1.1 Register | Strong password enforced; a profile is created as PendingVerification; the user is signed in; a duplicate email does not reveal the account | ✅ |
| S1.2 Login/logout | 204 on success; 401 with one generic code; locked after 5 failures (423); logout invalidates the session | ✅ |
| S1.3 Password reset | Always 202; single-use token expires in 30 minutes; delivered by simulated email; old password rejected afterwards | ✅ |
| S1.4 Roles | Customer/Employee/Admin policies; 403 matrix; admin manages staff, roles and locks | ✅ |
| S1.5 CSRF and session hardening | Unsafe requests without a valid token get 400 `csrf_invalid`; cookie flags set | ✅ |

## E2 Customers ✅
| S2.1 Profile edit | Validated fields; audit record | ✅ |
| S2.2 Simulated KYC | Age 18+, address required, IDs ending 0000 rejected, only last 4 digits stored; success activates the profile | ✅ |
| S2.3 Staff management | Search by name or email; status transitions validated; suspension blocks money movement | ✅ |

## E3 Accounts and ledger ✅
| S3.1 Open account | Only active customers; Luhn 12-digit number; at most 10 open accounts | ✅ |
| S3.2 Deposit/withdraw/transfer | Balanced journal; row locks; idempotency; 2-decimal amounts up to 1,000,000; same-currency only | ✅ |
| S3.3 History/receipt/statement | Paging, filtering, sorting; receipts visible only to parties; statement opening + credits − debits = closing | ✅ |
| S3.4 Freeze/unfreeze/close | Freeze blocks debits but not credits; close only at zero balance | ✅ |
| S3.5 Reversal | Staff only; mirrored entries; at most once; fails cleanly if funds are already spent | ✅ |
| S3.6 Reconciliation | Detects unbalanced journals, cached-balance drift and non-zero currency totals; alerts staff | ✅ |

## E4 Cards ✅
| S4.1 Issue debit/credit | Full number shown once; credit card opens a credit-line account | ✅ |
| S4.2 Controls | Freeze, unfreeze, cancel; daily limit 0.01–10,000 | ✅ |
| S4.3 Purchases | Approve or decline (limit, frozen, expired, funds); declines recorded; idempotent; concurrency-safe limit | ✅ |

## E5 Loans ✅
| S5.1 Apply and quote | 500–100,000; 3–84 months; at most 3 open loans | ✅ |
| S5.2 Approve/reject | Approval disburses atomically; concurrent approvals disburse once; rejection needs a reason | ✅ |
| S5.3 Schedule and repay | Annuity schedule sums exactly to principal; repayment splits principal and interest across 3 ledger legs; paid off after the last installment | ✅ |

## E6 Notifications, administration and UI ✅
| S6.1 In-app notifications and simulated email outbox | ✅ |
| S6.2 Staff dashboard, alerts, monitoring, reports | ✅ |
| S6.3 Audit log search | ✅ |
| S6.4 React SPA for all roles; accessible forms; print views | ✅ (manual accessibility review only) |

## E7 Delivery 🟡
| S7.1 Dockerfile and compose | 🟡 written; not built locally (Docker needs WSL2) |
| S7.2 GitHub Actions CI | 🟡 written; not run (not pushed) |
| S7.3 Terraform AWS | 🟡 `terraform validate` passes; never applied |
| S7.4 OpenTelemetry | ✅ wired (console/OTLP); 🟡 AWS collector path untested |

## Risk register

Likelihood (L) and impact (I) are rated before mitigation: High, Medium or Low. The evidence column names tests
that were executed and passed (see PROGRESS); residual risks point to KNOWN-ISSUES.

| # | Risk | L | I | Mitigation in place | Evidence / residual risk |
|---|---|---|---|---|---|
| R1 | Concurrent or repeated requests create or destroy money (double spend, lost update, double submit) | H | H | Ordered `FOR UPDATE` row locks (ADR-006); `Idempotency-Key` with a unique index and request hash; balance `CHECK` constraint | `Concurrent_withdrawals_never_overdraw`, `Concurrent_opposing_transfers_do_not_deadlock_and_conserve_money`, `Concurrent_duplicate_requests_with_same_key_post_exactly_once`, `Concurrent_purchases_respect_daily_limit`, `Concurrent_approvals_disburse_only_once` |
| R2 | Posted financial records are edited, deleted or left unbalanced | M | H | Append-only and no-truncate triggers; deferred debit = credit constraint triggers; corrections only as reversal transactions | `Posted_entries_cannot_be_updated_or_deleted`, `Unbalanced_journal_is_rejected_at_commit`, `Staff_reversal_posts_compensating_entries_exactly_once`. Residual: F2 (a reversal fails if the funds were already spent) |
| R3 | A failure part-way through a posting leaves balances inconsistent | M | H | One database transaction per posting; checks run before any balance changes; notifications through the transactional outbox; reconciliation detects drift | `Insufficient_funds_is_rejected_without_any_ledger_effect`, `Repayment_with_insufficient_funds_changes_nothing`, `Data_and_sessions_survive_application_restart` |
| R4 | A customer reads or moves another customer's money (IDOR) | M | H | Every account access goes through `AccountAccess`; foreign resources return 404; role policies on every endpoint group | `Customers_cannot_see_or_move_other_customers_money`, `Other_customers_cannot_control_my_card`, `Customers_cannot_reach_staff_or_admin_endpoints`, `Employee_cannot_reach_admin_endpoints` |
| R5 | Account takeover (password guessing, CSRF, stolen session) | M | H | Identity password hashing; lockout after 5 failures for 15 minutes; rate limiting; `HttpOnly`, `SameSite=Strict` cookies; antiforgery header; one generic login error | `Wrong_password_is_401_and_repeated_failures_lock_the_account`, `State_changing_request_without_antiforgery_token_is_rejected`, `Unknown_email_login_returns_same_error_as_wrong_password`. Residual: no MFA (S1), unencrypted data-protection keys (S4), per-instance rate limits (S5) |
| R6 | The simulation is mistaken for, or used to impersonate, a real bank | L | H | Fictional brand and palette, a permanent "Simulation only" banner, no connection to real payment, card or identity networks (ADR-013) | Manual review only |
| R7 | Real personal data is entered into the simulation | M | M | The banner states that all data is synthetic; simulated KYC stores only the last 4 digits of an ID number | Residual: free-text fields (names, addresses) cannot tell real data from synthetic |
| R8 | Rounding errors in interest and repayment schedules | M | M | `decimal` arithmetic; half-away-from-zero rounding; the last installment absorbs the remainder | `Principal_parts_sum_exactly_to_principal`, `Rounding_is_half_away_from_zero`, `Approve_builds_schedule_and_repayments_pay_off_loan` |
| R9 | The delivery path fails on first real use (container, CI, AWS) | H | M | `terraform validate` passes; the `--migrate-only` mode used by the deploy migration task was run against an empty database | Residual: K1–K3 (Docker build, CI and Terraform apply never executed) |
| R10 | Requirements in the truncated part of the brief are missed | M | M | The inferred requirements are listed in K4 | Residual: confirm with the requester |

## Next (proposed backlog)
1. Run CI on GitHub, then fix whatever it finds (first priority).
2. MFA (TOTP) for staff and customers; email verification at registration.
3. Scheduled jobs: overdue installments, late fees, monthly statements (Hangfire or Quartz with the PostgreSQL store).
4. Distributed rate limiting with Redis once there is more than one instance (ADR-007).
5. Automated accessibility checks (axe-core in Playwright) and a k6 load test for NFR-3.
6. Encrypt data-protection keys (certificate in Secrets Manager).

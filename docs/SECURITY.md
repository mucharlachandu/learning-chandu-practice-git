# Security

Scope: a simulation with synthetic data. The controls are modelled on OWASP ASVS Level 2 and the OWASP API Security
Top 10, so the design remains credible if the system were ever built for real. It is **not** certified (no PCI DSS or
SOC 2).

## Threat model (summary)

| Asset | Threat | Controls |
|---|---|---|
| Customer money (balances) | Unauthorized transfer, overdraft by racing requests, double posting | Resource-level checks; row locks; `CHECK` balance floor; idempotency keys plus unique index; deferred balance trigger |
| Ledger integrity | Tampering or silent edits | Append-only triggers (UPDATE, DELETE and TRUNCATE rejected); corrections only via reversal journals; reconciliation |
| Accounts of other customers | IDOR / BOLA (id guessing) | Every query is scoped through `AccountAccess`; foreign or unknown ids both return **404**; ids are random UUIDv7 |
| Sessions | Theft, CSRF, fixation | HttpOnly + Secure + SameSite=Strict cookie; antiforgery token on every unsafe request (including login); new session on sign-in; security stamp re-checked every minute |
| Credentials | Brute force, stuffing, enumeration | PBKDF2 hashing (ASP.NET Identity v3); 12+ character complex passwords; lockout after 5 failures for 15 minutes; IP rate limit on auth endpoints; identical errors for unknown email and wrong password; forgot-password always returns 202 |
| Staff functions | Privilege escalation | Role policies (`Customer`, `Staff`, `AdminOnly`); admins cannot remove their own Admin role or lock themselves out; role changes rotate the security stamp |
| Card data | Leakage | Full simulated card number shown once and never stored; no CVV; only last 4 digits persisted; test BIN `400000` |
| Identity data | Over-collection | Only the last 4 digits of the synthetic government id are stored |
| Infrastructure | Lateral movement, credential leaks | Private subnets; security groups chained ALB→API→DB; RDS encrypted with forced TLS; secrets in Secrets Manager; GitHub OIDC deploy role (no static keys); immutable ECR tags with scanning |

## Controls in code

- **Authentication:** ASP.NET Core Identity (`src/DigitalBank.Infrastructure/DependencyInjection.cs`) and cookie options
  in `Program.cs`. API endpoints return 401/403, never redirects.
- **Authorization:** policies in `Program.cs`; resource checks in `AccountAccess`, `CardService.LoadAccessibleAsync`,
  `LoanService.GetAsync` and `TransactionQueries.ReceiptAsync`.
- **CSRF:** `SecurityMiddleware.UseApiAntiforgery` validates `X-XSRF-TOKEN` on every unsafe `/api` request.
- **Injection:** EF Core parameterizes every query. The only raw SQL (`FromSql` with interpolation) is parameterized by
  EF. React escapes output by default, and the code uses no `dangerouslySetInnerHTML`.
- **Validation:** DataAnnotations through `ValidationFilter` on every request DTO, plus domain invariants (`Money.FromUserInput`, entities).
- **Security headers:** CSP (`default-src 'self'`, `frame-ancestors 'none'`), `X-Frame-Options: DENY`, `nosniff`,
  `Referrer-Policy: no-referrer`, `Permissions-Policy`, COOP, HSTS outside Development, and `Cache-Control: no-store` on the API.
- **Error handling:** clients get Problem Details with a trace id, never stack traces. Details are logged server-side.
- **Audit:** every sign-in, failed sign-in, lockout, password reset, profile change, KYC result, account or card status
  change, posting, reversal, loan decision, staff/role change and reconciliation run is written to `audit_logs` in the
  same transaction as the change. The audit table itself is append-only.
- **Rate limiting:** per-IP fixed window on credential endpoints and a per-user token bucket globally.
- **Secrets:** nothing secret is committed. `appsettings.Development.json` holds only local, synthetic development
  credentials. Production values come from environment variables injected from Secrets Manager.
- **Supply chain:** central package pinning, `dotnet list package --vulnerable`, `npm audit` and a Trivy image scan in CI.

## Security tests (all executed)

`AuthTests`: lockout, identical error responses, CSRF rejection, 401/403 matrix, security headers, single-use reset token,
concurrent sign-ins. `LedgerTests`: cross-customer isolation (view, history, receipt, transfer, withdraw, close),
reversal permissions. `CardTests`: cards cannot be controlled cross-customer, and the full card number never reappears.
`DatabaseInvariantTests`: tamper attempts with direct SQL.

## Known gaps

See [KNOWN-ISSUES.md](KNOWN-ISSUES.md). The main ones are: no MFA; email ownership is not verified at registration;
the status code still reveals whether an email is registered (202 vs 201); data-protection keys are stored unencrypted
in PostgreSQL; and rate limiting is per instance.

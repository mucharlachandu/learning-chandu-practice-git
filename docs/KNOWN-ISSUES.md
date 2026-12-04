# Known issues and limitations

## Not yet verified (environment)
| # | Issue | Impact | Next step |
|---|---|---|---|
| K1 | Docker Desktop is installed but cannot start: WSL2 is missing | Dockerfile, docker-compose and the Testcontainers path were **never executed** locally | Run `wsl --install` as admin, reboot, then `docker compose up --build` and `dotnet test` without `TEST_POSTGRES_CONNECTION` |
| K2 | GitHub Actions workflows have not run (nothing pushed) | CI may need adjustments (for example action versions, or a Trivy finding in the base image) | Push a branch and inspect the CI run |
| K3 | Terraform has only been validated, never planned or applied | Runtime issues (quotas, ACM certificate, ADOT config) are unknown | `terraform plan` in a sandbox AWS account |
| K4 | The original requirements text was cut off mid-way through §10 (after "Secure token and") | Requirements after that point were inferred (secure tokens, secrets, headers, logging, dependency scanning, observability, SRE) | Share the remainder to check coverage |

## Security limitations
| # | Issue | Mitigation / plan |
|---|---|---|
| S1 | No multi-factor authentication | Roadmap item: TOTP via Identity authenticator tokens |
| S2 | Email ownership is not verified at registration (simulation) | Add an email confirmation step |
| S3 | Registration answers 201 for a new email and 202 for an existing one, so email existence can be inferred | Switch to "check your inbox" for both, after email verification exists |
| S4 | Data-protection keys are stored unencrypted in PostgreSQL (startup warning "No XML encryptor configured") | `ProtectKeysWithCertificate` using a certificate from Secrets Manager |
| S5 | Rate limiting is in-memory per instance | Redis-backed limiter when scaled out (ADR-007) |
| S6 | ADOT collector image uses the `latest` tag in Terraform | Pin a version or digest |

## Functional limitations
| # | Limitation |
|---|---|
| F1 | Same-currency transfers only. The UI opens USD accounts; EUR and GBP are available through the API (ADR-008) |
| F2 | A reversal fails with `insufficient_funds` if the credited funds were already spent. Resolving that is an operational decision |
| F3 | Loan transactions are not reversible; there is no early payoff, late fees or overdue processing |
| F4 | Day boundaries (statements, card daily limits) are in UTC |
| F5 | A failed money request (for example insufficient funds) is not stored under its idempotency key; retrying the same key re-evaluates it. This is intentional: the outcome can change after a deposit |
| F6 | KYC and card networks are deterministic simulations |
| F7 | Statements are printed from the browser (print stylesheet); no PDF export |

## Quality notes
| # | Note |
|---|---|
| Q1 | oxlint reports 9 warnings: `only-export-components` (helpers exported next to components, affects dev hot-reload only) and `set-state-in-effect` (data-loading hooks). No errors |
| Q2 | Accessibility was reviewed by hand (labels, roles, focus, skip link, contrast) but not with an automated axe scan |
| Q3 | NFR-3 performance target has not been load-tested |
| Q4 | E2E tests run against the shared development database and accumulate synthetic customers |
| Q5 | Development seed passwords are in `appsettings.Development.json` (synthetic, local only; production uses Secrets Manager) |

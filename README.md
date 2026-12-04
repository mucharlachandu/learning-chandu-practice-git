# Quillstone Digital Bank (simulation)

A complete digital-banking **simulation**: customer onboarding with simulated KYC, checking and savings accounts, an
immutable double-entry ledger, transfers with idempotency and concurrency safety, reversals, debit and credit cards,
loans with amortization, notifications with simulated email, and staff and admin back-office tools.

> All data is synthetic. No real money, card network or bank connection is involved.

**Stack:** .NET 10 · ASP.NET Core Minimal APIs · EF Core 10 · PostgreSQL 17 · ASP.NET Core Identity · React 19 + TypeScript (Vite) ·
xUnit · Testcontainers · Playwright · OpenTelemetry · Docker · GitHub Actions · Terraform (AWS ECS Fargate + RDS)

## Quick start (local)

Prerequisites: .NET SDK 10.0.4xx, Node 22, PostgreSQL 17.

```bash
psql -U postgres -c "CREATE ROLE bank_app LOGIN PASSWORD 'bank_app_dev_only' CREATEDB;" -c "CREATE DATABASE digitalbank OWNER bank_app;"
dotnet run --project src/DigitalBank.Api --launch-profile http     # API on :5018; migrates and seeds
cd frontend && npm install && npm run dev                           # open http://localhost:5173
```

Register a customer and complete verification on the Profile page (any ID number not ending in `0000`, age 18+).
Staff logins in development: `employee@bank.local` / `Employee#Passw0rd!` and `admin@bank.local` / `Admin#Passw0rd!`.
Simulated emails (including password-reset links) are written to `./.mail/*.eml`.

Or run everything in containers: `docker compose up --build` → http://localhost:8080.

## Tests

```bash
dotnet test tests/DigitalBank.UnitTests                                   # 61 tests
export TEST_POSTGRES_CONNECTION="Host=localhost;Username=bank_app;Password=bank_app_dev_only;Database=postgres"
dotnet test tests/DigitalBank.IntegrationTests                            # 59 tests, real PostgreSQL (or Testcontainers without the variable)
cd frontend && npx playwright test                                        # 6 browser journeys
```

## Documentation

| | |
|---|---|
| [Beginner walkthrough](docs/BEGINNER-WALKTHROUGH.md) | **New here? Start with this.** Run the app, then follow one deposit from the click to the database |
| [PRD](docs/PRD.md) · [TRD](docs/TRD.md) | Requirements, personas, journeys |
| [Architecture](docs/ARCHITECTURE.md) · [Decisions](docs/DECISIONS.md) | Modular monolith, ledger model, ADRs |
| [Database](docs/DATABASE-DESIGN.md) · [API](docs/API-DESIGN.md) | Schema, invariants, endpoints, error codes |
| [Security](docs/SECURITY.md) · [Test strategy](docs/TEST-STRATEGY.md) | Threat model, controls, rule→test mapping |
| [Deployment](docs/DEPLOYMENT.md) | Docker, AWS, CI/CD, operations |
| [Roadmap](docs/ROADMAP.md) · [Progress](docs/PROGRESS.md) · [Known issues](docs/KNOWN-ISSUES.md) | Epics, risk register, status and honest gaps |

`bank-ui/` is an earlier, unrelated static practice page and is not part of the application.

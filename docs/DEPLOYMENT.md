# Deployment

## Local development

Prerequisites: .NET SDK 10.0.4xx, Node 22, PostgreSQL 17 (or Docker).

```bash
# one-time: create the dev role and database (adjust the superuser password)
psql -U postgres -c "CREATE ROLE bank_app LOGIN PASSWORD 'bank_app_dev_only' CREATEDB;" -c "CREATE DATABASE digitalbank OWNER bank_app;"

dotnet run --project src/DigitalBank.Api --launch-profile http   # http://localhost:5018 (migrates and seeds on start)
cd frontend && npm install && npm run dev                         # http://localhost:5173 (proxies /api)
```

Seeded staff (development only): `admin@bank.local` / `Admin#Passw0rd!`, `employee@bank.local` / `Employee#Passw0rd!`.
Simulated emails (for example password-reset links) appear as `.eml` files in `./.mail`.

## Docker Compose (whole stack)

```bash
docker compose up --build          # app http://localhost:8080, Jaeger traces http://localhost:16686
```

The image is a multi-stage build: Vite builds the SPA, `dotnet publish` builds the API, and the SPA is copied to
`wwwroot` of a non-root `aspnet:10.0` runtime. Browser and API therefore share one origin.

## AWS (simulation environment)

```mermaid
flowchart LR
  GH[GitHub Actions<br/>deploy.yml] -- OIDC --> IAM[Deploy role]
  GH -- push --> ECR[(ECR)]
  User --> ALB[ALB :443 TLS1.3] --> SVC[ECS Fargate service<br/>2 tasks, private subnets]
  SVC --> RDS[(RDS PostgreSQL 17<br/>Multi-AZ, encrypted, TLS)]
  SVC --> SM[Secrets Manager]
  SVC --> ADOT[ADOT sidecar] --> XR[X-Ray / CloudWatch]
```

1. Provision once:
   ```bash
   cd infra/terraform
   terraform init            # configure the S3 backend in versions.tf first
   terraform apply -var-file=prod.tfvars   # see example.tfvars
   ```
2. Copy the Terraform outputs into GitHub repository variables (`AWS_DEPLOY_ROLE_ARN`, `ECR_REPOSITORY`, `ECS_CLUSTER`,
   `ECS_SERVICE`, `ECS_MIGRATION_TASK_FAMILY`, `ECS_SUBNETS`, `ECS_SECURITY_GROUP`, `AWS_REGION`). Create a GitHub
   environment named `simulation`, with required reviewers.
3. Run the **Deploy to AWS** workflow. It builds and pushes an immutable image tag, registers task definitions, runs
   the one-off **migration task** (`--migrate-only`), then rolls the service. The ECS circuit breaker rolls back
   automatically if new tasks fail the `/health/ready` check.

### Configuration reference

| Setting (env var) | Purpose |
|---|---|
| `ConnectionStrings__Bank` | PostgreSQL connection (from Secrets Manager) |
| `Database__MigrateOnStartup` | `true` for local/compose only; deployments use `--migrate-only` |
| `Auth__RequireSecureCookies` | Default `true`; set `false` only for plain-HTTP localhost |
| `App__PublicBaseUrl` | Used in password-reset links |
| `Seed__Admin__Email` / `Seed__Admin__Password` | Initial administrator (password from Secrets Manager) |
| `Email__PickupDirectory` | Simulated mail folder |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Enables OTLP export of traces and metrics |
| `RateLimiting__AuthPermitsPerMinute` | Credential-endpoint limit per IP |

### Operations (SRE notes)

- **Health:** `/health/live` (process) and `/health/ready` (database). The ALB uses `ready`.
- **Telemetry:** ASP.NET Core and Npgsql traces and metrics via OpenTelemetry. In production, logs are JSON on stdout
  and go to CloudWatch. `X-Correlation-Id` links client reports, logs and audit rows.
- **Backups:** RDS automated backups (7 days) plus a final snapshot. Deletion protection is on.
- **Scaling:** the API is stateless (sessions and keys in PostgreSQL). Before running more than one instance, move rate
  limiting to Redis (ADR-007).
- **Runbook, reconciliation failure:** an admin alert appears on the dashboard. Run `POST /api/admin/reconciliation`,
  inspect `accountMismatches`, and freeze affected accounts. Never edit ledger rows; post compensating entries.

## Status

Docker, Compose, Terraform and both workflows are written. Terraform passed `terraform validate`. The `--migrate-only`
mode used by the migration task was run locally: on an empty database it applied both migrations, seeded and exited 0,
and a second run was a no-op. The container build, `docker compose`, the CI workflow and the AWS deployment have
**not** been executed yet (see KNOWN-ISSUES).

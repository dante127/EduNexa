# SchoolOS / EduNexa

School management platform for a single school: academic structure, students and
admissions, staff and assignments, attendance, academics, finance, portals, and reporting.
Bilingual **English / Arabic** UI with full RTL support.

> Planning pack: [`docs/`](docs) — requirements, architecture, ERD, database design,
> security plan, and the milestone-based implementation plan.

## Stack

| Layer | Technology |
|---|---|
| Backend | ASP.NET Core (.NET 10), MediatR, FluentValidation, EF Core 10 + Npgsql |
| Database | PostgreSQL 17 (one schema per module) |
| Frontend | Next.js 16 (App Router), TypeScript strict, Tailwind CSS 4, next-intl |
| Tests | xUnit, WebApplicationFactory + Testcontainers (PostgreSQL), NetArchTest |
| CI | GitHub Actions — build, tests, dependency audits |

## Prerequisites

- **.NET SDK 10.0.1xx** — on some machines the `dotnet` on `PATH` is a host without SDKs;
  in that case call `C:\Program Files\dotnet\dotnet.exe` explicitly.
- **Node.js 22** and npm 10+
- **Docker Desktop** (runs PostgreSQL; the test suite starts its own container)
- **Git**

## Quick start

```bash
# 1. Database
docker compose up -d db

# 2. Environment (optional; defaults match docker-compose)
cp .env.example .env

# 3. Apply migrations
dotnet ef database update --project src/SchoolOS.Infrastructure --startup-project src/SchoolOS.Api

# 4. Backend (http://localhost:5291)
dotnet run --project src/SchoolOS.Api

# 5. Frontend (http://localhost:3000) — proxies /api/* to the backend
npm ci --prefix src/web
npm run dev --prefix src/web
```

In development a SuperAdmin account is seeded automatically when
`Seed:DevAdmin:Enabled` is true (see `appsettings.Development.json`):
`admin@schoolos.local` / `ChangeMe_DevOnly_123`. **Change it and never enable seeding in
production.**

## Commands

```bash
# Backend
dotnet build SchoolOS.sln
dotnet test SchoolOS.sln
dotnet ef migrations add <Name> --project src/SchoolOS.Infrastructure --startup-project src/SchoolOS.Api
dotnet list SchoolOS.sln package --vulnerable --include-transitive

# Frontend
npm ci --prefix src/web
npm run dev --prefix src/web
npm run build --prefix src/web
npm audit --prefix src/web
```

## Configuration

Configuration is environment-based (double underscore for nesting).

| Key | Purpose | Default (dev) |
|---|---|---|
| `ConnectionStrings__Default` | PostgreSQL connection | `localhost:15432/schoolos` |
| `Jwt__SigningKey` | HS256 signing key (**required, ≥32 chars**) | dev-only key |
| `Jwt__AccessTokenMinutes` | Access token lifetime | `15` |
| `Jwt__RefreshTokenDays` | Refresh token lifetime | `14` |
| `RateLimiting__Auth__PermitLimit` | Auth requests per window per IP | `10` |
| `RateLimiting__Uploads__PermitLimit` | Uploads per window per user | `20` |
| `Cors__AllowedOrigins__0` | Frontend origin when not using the proxy | _(empty)_ |
| `Storage__Root` | Uploaded documents directory | `storage` |
| `Storage__MaxFileSizeBytes` | Upload size cap | `10485760` |
| `Seed__DevAdmin__Enabled` | Dev admin bootstrap | `true` (Development only) |

Notes:

- The API refuses to start when `Jwt:SigningKey` is missing or shorter than 32 characters,
  and refuses the development key in Production.
- All endpoints require authentication by default (fallback policy). Anonymous endpoints
  are explicitly marked: login, refresh, logout, password-reset request/confirm, the CSRF
  token bootstrap, health, and the OpenAPI document in Development.
- Refresh and logout read the refresh cookie, so they require an antiforgery token:
  `GET /api/auth/csrf` returns it and the client echoes it in the `X-CSRF-TOKEN` header.
  The frontend client does this automatically.
- Every persisted change is written to `audit.audit_logs` (append-only, enforced by a
  database trigger) with actor, IP, correlation id, and a redacted field-level diff.

## Project layout

```
src/SchoolOS.Domain          entities, enums, domain rules (no dependencies)
src/SchoolOS.Application     use cases (MediatR), validators, module contracts
src/SchoolOS.Infrastructure  EF Core context + migrations, storage, identity adapters
src/SchoolOS.Api             controllers, auth wiring, error handling, composition root
src/web                      Next.js app (App Router, /en and /ar)
tests/SchoolOS.Tests         integration, authorization, and architecture tests
docs                         requirements, architecture, ERD, security, plan
```

Dependency direction is enforced by `tests/SchoolOS.Tests/ArchitectureTests.cs`.

## Status

| Milestone | Scope | State |
|---|---|---|
| M1 | Foundation — scaffold, auth, CI | done |
| M2 | School structure — years, terms, grades, sections, subjects, classrooms | done |
| M3 | Students — admissions, enrollment, guardians, documents | done |
| M4 | Staff — profiles, user linking, assignments, timetable, workload | done |
| M5 | Attendance — sessions, roster, corrections, summaries, staff attendance | done |
| M6 | Academics — policies, assessments, grade workflow, report cards | done |
| M7 | Finance — fee structures, invoices, payments, refunds, balances | done |
| M8 | Portals & communication — parent/student portal, announcements, homework, notifications, outbox | done |
| M9 | Reports & production readiness — §K reports, XLSX/print exports, audit explorer, deployment | done |

See `docs/implementation-plan.md` for the detailed plan and progress log.

## Production deployment

A single-host deployment ships with the repository:

- `docker-compose.prod.yml` — PostgreSQL 17, API, Next.js frontend and Caddy (automatic TLS).
  Secrets are required from the environment; the file has no defaults for any of them.
- `.env.production.example` — copy to `.env`, fill in, `chmod 600 .env`.
- `deploy/Caddyfile` — TLS termination, security headers, `/storage/*` blocked.
- `deploy/migrate.sh` — applies the self-contained EF migration bundle (no SDK in production).
- `deploy/backup.sh` — nightly `pg_dump` + upload volume archive, 14-day retention.
- `docs/deployment.md` — topology, first deploy, zero-downtime upgrade, migration bundle,
  restore drill, monitoring, and the security-operations runbook.

```bash
cp .env.production.example .env    # fill in POSTGRES_PASSWORD, JWT_SIGNING_KEY, PUBLIC_HOST
docker compose -f docker-compose.prod.yml up -d --build
```

## Working agreements

- Small, coherent changes that build and test cleanly — no feature disabling to pass builds.
- Never claim something is implemented or verified without captured evidence.
- Security-sensitive behavior changes (auth, finance, historical records) are documented
  and confirmed before being made irreversible.

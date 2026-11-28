# Risk Game Backend

Backend API for the online Risk board game, built with **.NET 10**, **C#**, and **PostgreSQL** following **Clean Architecture** and **Domain-Driven Design (DDD)** principles.

---

## Architecture Overview

```text
Risk-backend/
├── Risk.Domain/          # Core entities, value objects, and domain rules
├── Risk.Application/     # Use cases, interfaces (repositories/services), and business logic
├── Risk.Infrastructure/  # EF Core AppDbContext, repository implementations, PostgreSQL mapping
└── Risk.Api/             # Presentation layer, controllers, DI setup, and middleware
```

### Core Entities
* **Game & Player:** Aggregates managing game state, turn phases, and participants.
* **Map & Board:** Continent, Territory, and TerritoryBorder (borders between adjacent regions).
* **Cards:** BonusCard and MissionCard.
* **Authentication:** ASP.NET Core Identity with PostgreSQL storage. Login returns a short-lived
  access token (JWT, 15 min) in the body and sets a refresh token (7 days) as an `HttpOnly`,
  `SameSite=Strict` cookie scoped to `/api/auth`. `POST /api/auth/refresh` rotates the refresh token;
  reusing an old one revokes the whole login. `POST /api/auth/logout` revokes it. Only SHA-256 hashes
  of refresh tokens are stored (`refresh_tokens`). Lifetimes: `Jwt:AccessTokenLifetime` / `Jwt:RefreshTokenLifetime`.

---

## Prerequisites

* .NET 10 SDK
* Docker (Desktop or Engine with Compose v2)
* EF Core CLI for the commands below: `dotnet tool restore` (pinned in `.config/dotnet-tools.json`)

---

## Getting Started

### 1. Configure Local Secrets
`.env` is the single source of truth for local secrets (it is git-ignored). Docker Compose reads it,
and so does the API itself when it runs in Development (`dotnet run`, `dotnet watch`, `dotnet ef`):

```powershell
Copy-Item .env.example .env   # then change POSTGRES_PASSWORD, POSTGRES_APP_PASSWORD and JWT_KEY
```

| Variable | Used by |
| --- | --- |
| `POSTGRES_USER` / `POSTGRES_PASSWORD` | The database owner. The migrator runs as this user. |
| `POSTGRES_APP_PASSWORD` | The `risk_app` role the API runs as: it can read and write data, but not change the schema. Avoid `;` and `'` in it. |
| `JWT_KEY` | Signs the access tokens (HS256, at least 32 characters). |

Changes to `.env` take effect the next time the API starts.

> **`POSTGRES_APP_PASSWORD` is only applied to a new database.** `db/init/01-app-role.sql` creates
> `risk_app` with that password, and Postgres runs `db/init/` only when the `pgdata` volume is empty.
> With an older volume, the migration `AddAppRole` creates the role *without* a password, and the API
> fails with `password authentication failed for user "risk_app"`. Either start over with
> `docker compose down -v` (deletes the local data), or set the password on the existing role:
>
> ```bash
> printf '%s\n' '\getenv p POSTGRES_APP_PASSWORD' "ALTER ROLE risk_app PASSWORD :'p';" \
>   | docker compose exec -T db sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
> ```
>
> The same applies if you change `POSTGRES_APP_PASSWORD` later.

### 2. Start the Database and Apply Migrations
Same flow as on the server: `db` → `migrator` (one-off EF migration bundle) → `api`.

```bash
docker compose up -d --build migrator
```

### 3. Run the API
Either on the host with hot reload:

```bash
dotnet watch --project Risk.Api
```

or the whole backend in Docker (same image and hardening as production):

```bash
docker compose up -d --build
```

Both listen on `http://localhost:5081`, which is where the frontend's Vite proxy points by default
(`npm run dev` in the frontend repo needs no extra configuration). Don't run both at once — they share the port.

The API reference (Scalar) is at `http://localhost:5081/scalar/v1` (Development only).

### Emails (Mailpit)
Signup sends a confirmation link, and "forgot password" sends a reset link. A user can't log in until the
email is confirmed. Locally, every email goes to [Mailpit](https://mailpit.axllent.org/), which catches it
instead of sending it on:

```bash
docker compose up -d mailpit   # also started by "docker compose up -d --build"
```

Open `http://localhost:8025` to read the mails and click the links. They point to the frontend on
`http://localhost:5173` (`Email:PublicUrl` in `appsettings.Development.json`).

| Setting | Locally | On the server |
| --- | --- | --- |
| `Email:Provider` | `Smtp` (Mailpit) | `Brevo` (HTTP API on port 443) |
| `Email:FromAddress` | `noreply@risk.local` | A sender address verified in Brevo |
| `Email:PublicUrl` | `http://localhost:5173` | `PUBLIC_URL` |
| `Email:Brevo:ApiKey` | not used | The secret file `Email__Brevo__ApiKey` |
| `Email:CooldownSeconds` | `60` | `60`: at most one mail of each kind per address per minute |

The API refuses to start if the section is invalid, for example if the Brevo key is missing. The
integration tests replace the sender with `CapturingEmailSender` and read the links from it.

### 4. Day to Day
* **New migrations** (after `git pull` or `dotnet ef migrations add`): run `docker compose up -d --build migrator` again.
  `dotnet ef database update` (see below) works too.
* **Stop:** `docker compose down` — the database is kept in the `pgdata` volume.
* **Start over with an empty database:** `docker compose down -v`, then step 2 again.

---

## Common EF Core Commands

* Add a new migration:
  `dotnet ef migrations add <MigrationName> --project Risk.Infrastructure --startup-project Risk.Api`
* Update database:
  `dotnet ef database update --project Risk.Infrastructure --startup-project Risk.Api`

* Check if a migration is needed:
  `dotnet ef migrations has-pending-model-changes --project Risk.Infrastructure --startup-project Risk.Api`

CI runs the last one and fails if a model change has no migration.

---

## The API Contract (`openapi.json`)

`Risk.Api/openapi.json` is generated on every build (`OpenApiGenerateDocumentsOnBuild`) and is versioned.
The frontend generates its TypeScript types from it (`npm run gen:api` in the frontend repo), so it is the
contract between the two.

* **Commit it together with the change that caused it.** CI rebuilds it and fails if the committed file is
  different (`git diff --exit-code -- Risk.Api/openapi.json`).
* Controllers and OpenAPI share the same JSON rules (`ConfigureJson` in `Program.cs`): enums as strings and
  strict numbers. Keep them in one place, or the document describes something else than the API sends.
* A record parameter without a default value is *required* in the document. Give optional fields `= null`.
* SignalR messages are not part of the document. Their types are hand-written in the frontend and must match
  `GameHub` / `IGameClient`.

---

## Load Testing (k6)

`docker-compose.loadtest.yml` and `loadtest/` measure the API with [k6](https://k6.io), locally and never
against the servers (dev and prod share one VM). The setup runs as its own Compose project with its own
database, limits the containers to roughly the server's resources (1 vCPU and 512 MiB in total), and raises
the rate limit on login and registration, because every virtual user comes from the same IP.

```bash
docker compose stop    # frees ports 5081 and 5433; keeps your data
docker compose -p risk-loadtest -f docker-compose.yml -f docker-compose.loadtest.yml up -d --build
k6 run loadtest/smoke.js    # one user, checks that everything works
k6 run loadtest/lobby.js    # 10 → 50 users loading the lobby
k6 run loadtest/stress.js   # rising request rate until p95 passes 1 s
docker compose -p risk-loadtest -f docker-compose.yml -f docker-compose.loadtest.yml down -v
docker compose start
```

Set `K6_WEB_DASHBOARD=true` and `K6_WEB_DASHBOARD_EXPORT=report.html` to get an HTML report with graphs.
The results from 28 November 2026 are in the group's report notes.

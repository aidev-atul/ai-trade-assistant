# Trading Assistant — Project Plan and Handoff

## Goal

Build the first usable foundation of a trading assistant: ASP.NET Core Web API, React SPA, account registration and authentication, a profile, and an authenticated dashboard backed by Azure Database for PostgreSQL Flexible Server.

## Architecture and scope

- .NET 10 solution: `TradingAssistant.Api` (HTTP boundary), `TradingAssistant.Application` (use-case contracts), `TradingAssistant.Infrastructure` (Identity, PostgreSQL, persistence).
- React + TypeScript + Vite in `frontend/`.
- ASP.NET Core Identity persists user accounts. Short-lived JWT access tokens are returned to the SPA and retained in memory only. Rotating, revocable refresh tokens are stored hashed in PostgreSQL and delivered through an HttpOnly cookie. State-changing authentication requests require a CSRF token.
- Azure server/resource creation is outside this repository's scope. Supply connection strings and signing keys through user secrets or environment variables; never commit them.
- This initial release does not implement market feeds, news collection, strategy execution, broker integrations, trading recommendations, worker services, or hosting infrastructure.
- Future news/price ingestion and strategy processing should be separate worker processes that reuse application contracts and infrastructure services without depending on API controllers.

## Milestones and acceptance criteria

1. **Scaffold and conventions:** solution, API, SPA, tests, ignore rules, and this continuation document exist. .NET and npm commands are documented.
2. **Persistence/API foundation:** Npgsql EF Core + Identity context and migrations; liveness/readiness endpoints; documented Azure Flexible Server TLS/network/least-privilege configuration.
3. **Account lifecycle:** register, login, refresh, logout/revoke, and profile endpoints; JWT validation; exact-origin credentialed CORS; HttpOnly refresh/CSRF cookies; password policy and focused automated tests.
4. **React SPA:** accessible registration/login/logout/profile/dashboard views, protected routes, typed API client, in-memory access token, and clear error/expired-session handling.
5. **Integration and handoff:** builds/tests and lifecycle smoke test pass; setup, migrations, configuration, commands, external prerequisites, and future worker/data extension points are documented.

## Continue in another coding-agent session

1. Read this file, then check repository status and the first incomplete milestone above.
2. Do not regenerate existing projects. Continue from the existing package/project layout and preserve user changes.
3. Keep each milestone small; after it passes, update the milestone status and record exact validation commands/results below.
4. Never add real connection strings, signing keys, passwords, or other secrets to tracked files.

## Progress

- [x] Milestone 1: .NET solution, React SPA, tests, ignore rules, and continuation documentation created.
- [x] Milestone 2: Identity/PostgreSQL context, initial migration, health endpoints, and Azure connection guidance added.
- [x] Milestone 3: register/login/refresh/logout/profile API, JWT validation, CSRF, secure cookies, and lifecycle tests completed.
- [x] Milestone 4: React sign-up/sign-in/sign-out/profile/dashboard views and protected routing completed.
- [x] Milestone 5: local integration checks, production build, lint, dependency audits, and setup handoff completed.

## Validation and blockers

- `dotnet test TradingAssistant.sln` — passed (6 API, authentication, and health tests).
- `dotnet build TradingAssistant.sln --configuration Release` — passed with no warnings or errors.
- `frontend`: `npm ci`, `npm test`, `npm run build`, `npm run lint`, and `npm audit` — passed (3 UI/API-client tests, no npm audit findings).
- `dotnet tool run dotnet-ef migrations script --idempotent` — generated successfully; `migrations has-pending-model-changes` confirms the snapshot is current.
- `dotnet list TradingAssistant.sln package --vulnerable --include-transitive` — no vulnerable packages reported.
- Initial environment had .NET 10 but no Node.js/npm or Git in PATH. Node.js LTS was installed at `C:\Program Files\nodejs`; add that folder to PATH if a new terminal does not discover `node`/`npm`. Git is not required for builds or tests.
- No Azure server, credentials, or network access were supplied. Applying migrations and verifying TLS/connectivity against the actual Flexible Server remain operator setup steps; no Azure infrastructure is provisioned by this starter.

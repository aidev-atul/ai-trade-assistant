# Trading Assistant — Project Plan and Handoff

## Goal

Build the first usable foundation of a trading assistant: ASP.NET Core Web API, React SPA, account registration and authentication, a profile, and an authenticated dashboard backed by Azure Database for PostgreSQL Flexible Server.

## Architecture and scope

- .NET 10 solution: `TradingAssistant.Api` (HTTP boundary), `TradingAssistant.Application` (use-case contracts), `TradingAssistant.Infrastructure` (Identity, PostgreSQL, persistence).
- React + TypeScript + Vite in `frontend/`.
- ASP.NET Core Identity persists user accounts. Short-lived JWT access tokens are returned to the SPA and retained in memory only. Rotating, revocable refresh tokens are stored hashed in PostgreSQL and delivered through an HttpOnly cookie. State-changing authentication requests require a CSRF token.
- Azure server/resource creation is outside this repository's scope. Supply connection strings and signing keys through user secrets or environment variables; never commit them.
- Market feeds run in `TradingAssistant.MarketData.Worker`; news collection and optional impact analysis run in `TradingAssistant.News.Worker`. Both reuse infrastructure without depending on API controllers. Strategy execution, trading recommendations, and trade placement are outside current scope.

## Market Data Ingestion Service — completed milestone

The market-data feature builds on the existing API, shared EF Core/Npgsql context, and React SPA. It introduces normalized tick/candle storage, provider/instrument configuration, encrypted provider credentials, admin-only operational APIs, a separate worker host for ingestion/aggregation, and a dashboard. Streaming adapters own their provider protocol; webhook adapters use a provider-specific anonymous ingress endpoint with a stored verification token. Initial adapters target Binance WebSocket/REST polling, Zerodha WebSocket, and generic JSON webhooks.

Administrative access is granted only to user IDs explicitly configured under `MarketData:AdminUserIds`; never infer admin status from a publicly self-registered email. Provider secrets are protected with ASP.NET Core Data Protection before database storage and are never returned by configuration APIs. Production deployments must retain the Data Protection key ring across restarts/instances.

1. **Architecture and persistence:** normalized contracts, provider/instrument configuration, ticks, OHLCV candles, service logs, and an EF migration.
2. **Provider and worker implementation:** adapter registry, Binance and Zerodha WebSocket adapters, Binance REST polling, generic webhook parsing, resilient hosted ingestion, and candle aggregation.
3. **Operations and dashboard:** admin authorization, configuration/credential APIs, manual start/stop, metrics/log endpoints, and the React admin dashboard.
4. **Validation and handoff:** focused backend/frontend tests, build/lint, migration/model verification, setup/security documentation, and progress update.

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
- [x] Market Data milestone 1: architecture, five PostgreSQL tables, and migration.
- [x] Market Data milestone 2: Binance WebSocket/REST polling, Zerodha WebSocket, generic webhook adapters, separate worker host, and one-minute candle aggregation.
- [x] Market Data milestone 3: configured-admin APIs, protected credentials, webhook ingress, manual provider start/stop, market read APIs, and React administration dashboard.
- [x] Market Data milestone 4: focused tests, release build, frontend checks, migration verification, and setup documentation.

## News Ingestion Service — implementation plan

The news feature follows the existing shared EF Core/Npgsql persistence, configured-admin API policy, and separately hosted worker pattern. Provider adapters normalize Moneywise and ET Now website listings or JSON API responses into one article contract. Provider URLs are persisted by the admin API; adapters accept only HTTPS URLs on their provider's allowed host, and redirects are not followed. Article analysis is queued in PostgreSQL for an optional internal AI analysis API.

1. **Domain and persistence:** shared article and adapter contracts; provider configuration, deduplicated raw articles, analysis queue/results, service logs, and EF migration.
2. **Provider and worker implementation:** Moneywise and ET Now page adapters, resilient scheduled/manual ingestion, article persistence, and optional AI analysis worker.
3. **Operations and dashboard:** configured-admin APIs for provider URLs, manual run/stop, overview counts, recent logs, and React administration.
4. **Validation and handoff:** focused backend/frontend tests, build/lint, migration verification, deployment/configuration documentation.

- [x] Architecture inspection and staged implementation plan.
- [x] Milestone 1: news contracts, persistence entities, and migration.
- [x] Milestone 2: Moneywise and ETnow website/JSON adapters, scheduled/manual ingestion, and optional AI analysis worker.
- [x] Milestone 3: admin source configuration, operation/status APIs, metrics/log/article endpoints, and React dashboard.
- [x] Milestone 4: focused tests, builds/lint, migration verification, and setup documentation.

## Validation and blockers

- `dotnet test TradingAssistant.sln` — passed (6 API, authentication, and health tests).
- `dotnet build TradingAssistant.sln --configuration Release` — passed with no warnings or errors.
- `frontend`: `npm ci`, `npm test`, `npm run build`, `npm run lint`, and `npm audit` — passed (3 UI/API-client tests, no npm audit findings).
- `dotnet tool run dotnet-ef migrations script --idempotent` — generated successfully; `migrations has-pending-model-changes` confirms the snapshot is current.
- `dotnet list TradingAssistant.sln package --vulnerable --include-transitive` — no vulnerable packages reported.
- Initial environment had .NET 10 but no Node.js/npm or Git in PATH. Node.js LTS was installed at `C:\Program Files\nodejs`; add that folder to PATH if a new terminal does not discover `node`/`npm`. Git is not required for builds or tests.
- No Azure server, credentials, or network access were supplied. Applying migrations and verifying TLS/connectivity against the actual Flexible Server remain operator setup steps; no Azure infrastructure is provisioned by this starter.
- `dotnet build TradingAssistant.sln --configuration Release --no-restore` — passed with 0 warnings/errors, including the separate worker project.
- `dotnet test TradingAssistant.sln --configuration Release --no-build` — passed (10 API, authorization, webhook, normalization, and candle tests).
- `frontend`: `npm test` — passed (4 tests); `npm run build` and `npm run lint` — passed.
- `dotnet-ef migrations has-pending-model-changes` — no pending model changes; `migrations script --idempotent` generated successfully.
- PostgreSQL migration application and live Binance/Zerodha connection checks remain unverified because no database/provider credentials or network access were supplied. The worker must be deployed separately; operate one worker replica until distributed coordination is added.
- News milestone: `dotnet test TradingAssistant.sln --configuration Release` — passed (15 API and adapter tests, including malformed/untrusted provider inputs, URL deduplication, analysis queue creation, and admin operations).
- News milestone: frontend `npm test` — passed (5 tests); `npm run build` and `npm run lint` — passed.
- News milestone: EF migration `AddNewsIngestion` generated; `migrations has-pending-model-changes` reported no pending model changes and an idempotent migration script was generated. Apply it to PostgreSQL before deploying the worker.
- News provider live-page fetching and AI analysis API connectivity remain unverified without external service access and configured endpoints.

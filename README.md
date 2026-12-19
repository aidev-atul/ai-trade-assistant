# Trading Assistant

A trading-research workspace built with ASP.NET Core 10, React, TypeScript, and PostgreSQL. It provides account registration and sign-in/out, a protected dashboard, and a configurable market-data ingestion service. It does not run strategies, give investment advice, or place trades.

## Architecture




- `src/TradingAssistant.Api` — HTTP endpoints, JWT validation, CORS, and health endpoints.
- `src/TradingAssistant.Application` — account use-case contracts shared by HTTP and future worker hosts.
- `src/TradingAssistant.Infrastructure` — ASP.NET Core Identity, EF Core/Npgsql, and refresh-session persistence.
- `src/TradingAssistant.MarketData.Worker` — separately hosted provider streaming and candle-aggregation background services.
- `src/TradingAssistant.News.Worker` — separately hosted scheduled news ingestion and optional AI impact-analysis background services.
- `tests/TradingAssistant.Api.Tests` — API lifecycle tests using an isolated SQLite database.
- `frontend` — React + TypeScript + Vite single-page app.

Provider protocols are isolated in infrastructure adapters and emit a common tick contract. The API handles configuration, administration, webhooks, and market-data reads; the worker process maintains provider streams and creates one-minute OHLCV candles. Future data providers can be added without changing candle persistence or downstream API contracts. Strategy processing is not implemented.

News providers use provider-specific website/API adapters that map provider payloads to a common article contract. The API stores provider URLs, normalized articles, raw provider data, analysis queue/results, and operational logs in PostgreSQL. `TradingAssistant.News.Worker` polls enabled providers and can optionally call an internal AI analysis API. Moneywise and ET Now are supported initially; adapters only fetch HTTPS URLs on their configured provider domains and do not follow redirects.

## Prerequisites

- .NET 10 SDK
- Node.js LTS and npm
- An already-provisioned Azure Database for PostgreSQL Flexible Server and database
- Network/firewall access from the development host to the database

## Configure PostgreSQL and JWT secrets

The API requires a PostgreSQL connection string and a signing key. Keep these out of tracked files; use .NET user-secrets locally and managed secret storage/environment variables in hosted environments.

```powershell
dotnet user-secrets set --project src\TradingAssistant.Api "ConnectionStrings:TradingAssistant" "Host=<server>.postgres.database.azure.com;Port=5432;Database=<database>;Username=<app-user>;Password=<secret>;SSL Mode=VerifyFull"
dotnet user-secrets set --project src\TradingAssistant.Api "Jwt:SigningKey" "<random-secret-of-at-least-32-bytes>"
dotnet user-secrets set --project src\TradingAssistant.Api "Cors:AllowedOrigins:0" "http://localhost:5173"
```

Create a dedicated database role with only the permissions the app needs. Keep TLS certificate verification enabled. Configure the Flexible Server firewall/private networking so only trusted clients can connect. Do not use an administrator account as the application role.

The default issuer and audience are safe non-secret values in `appsettings.json`. Access tokens are short-lived and held in browser memory only. Refresh tokens are rotated, stored only as hashes in PostgreSQL, and sent to the browser in an HttpOnly cookie. Logout revokes the refresh token; an already-issued access token can remain valid for up to 10 minutes. State-changing authentication calls also require a CSRF token. Configure exact SPA origins; wildcard CORS origins are not supported with credentials.

For production, serve both apps over HTTPS. The default `Strict` cookie setting supports separate origins that remain same-site (for example, sibling subdomains). If the SPA and API must be cross-site, set `Auth__CookieSameSite=None`, keep HTTPS enforced, and continue to set the exact `Cors__AllowedOrigins__0` origin.

## Apply database migrations

Migrations are explicit; the API does not automatically alter the database at startup.

```powershell
dotnet tool restore
dotnet tool run dotnet-ef migrations add InitialIdentitySchema --project src\TradingAssistant.Infrastructure --startup-project src\TradingAssistant.Infrastructure --output-dir Identity\Migrations
dotnet tool run dotnet-ef database update --project src\TradingAssistant.Infrastructure --startup-project src\TradingAssistant.Infrastructure
```

The design-time context factory reads the connection string from user-secrets or environment configuration. Create migrations once and commit them; subsequent database setup uses `database update`.

The market-data migration adds provider configuration, instrument mappings, tick storage, one-minute candles, and service logs. The news migration adds news provider configuration, normalized/raw articles, an analysis queue/result table, and service logs. Apply migrations before running the API or workers against a new database.

## Configure market-data administration and provider access

1. Start the API and create the account that will administer market data. The account ID is shown on the Profile page.
2. Grant admin access to that exact ID (never grant access based on a public sign-up email), then restart the API and sign in again:

   ```powershell
   dotnet user-secrets set --project src\TradingAssistant.Api "MarketData:AdminUserIds:0" "<account-guid>"
   ```

   In hosted environments set `MarketData__AdminUserIds__0`. Admin identities are embedded in access tokens, so sign out and back in after changing the allowlist.
3. Configure provider connections and instrument mappings at `/market-data`. Provider credentials are encrypted with ASP.NET Core Data Protection before being stored in PostgreSQL and are never returned by the API. Binance supports public WebSocket trade streams or best-effort REST polling; use WebSocket when complete high-volume tick coverage is required. Zerodha uses its Kite WebSocket API and requires a current access token; GenericWebhook accepts authenticated JSON posts.
4. Run the separate worker process alongside the API:

   ```powershell
   dotnet run --project src\TradingAssistant.MarketData.Worker
   ```

   The local launch profile sets `DOTNET_ENVIRONMENT=Development`, so this worker loads the API's shared user-secrets (including `ConnectionStrings:TradingAssistant`). In hosted environments, set `ConnectionStrings__TradingAssistant` instead. Provider start/stop requests are persisted and the worker reconciles configuration every few seconds. Run one worker replica unless database-backed distributed coordination is added.

5. In production, configure `DataProtection__KeyRingPath` to a durable, access-controlled location shared by the API and worker. Back up the key ring; database-stored provider credentials cannot be decrypted without the matching key. Protect the key-ring storage with the host's supported key-management/encryption facilities.

Generic webhook requests use `POST /api/market-data/webhooks/GenericWebhook`, the `X-MarketData-Webhook-Token` header, and JSON fields `symbol`, `price`, optional `quantity`, `volume`, `id`, and `timestamp`. The configured provider symbol, canonical symbol, or provider instrument ID can identify the instrument.

Authenticated API clients can read normalized data through `GET /api/market-data/ticks?symbol=BTC` and `GET /api/market-data/candles?symbol=BTC&interval=1m`. The admin dashboard reports provider status, received ticks from the last hour, table/row counts, and recent operational logs.

## Configure news ingestion

1. Sign in as a configured market-data administrator and open `/news`.
2. Select **Moneywise** or **ETnow**, enter the provider's listing-page URL, select **Website page** or **JSON API**, choose a polling interval from 60 seconds to 24 hours, and save. Only HTTPS URLs on `moneywise.com` or `etnownews.com` (including their subdomains) are accepted; custom ports, URL credentials, query strings, and fragments are not. Redirects are intentionally not followed. Add a provider adapter and its allowed domain in code when integrating another source.
3. Run the separate news worker alongside the API:

   ```powershell
   dotnet run --project src\TradingAssistant.News.Worker
   ```

   The local launch profile sets `DOTNET_ENVIRONMENT=Development`, so this worker loads the API's shared user-secrets (including `ConnectionStrings:TradingAssistant`). In hosted environments, set `ConnectionStrings__TradingAssistant` instead. The worker checks enabled providers every five seconds and fetches each source on its configured interval. The dashboard's **Run now** action schedules an immediate fetch; **Stop service** disables polling. Deploy one news-worker replica unless distributed coordination is added.
4. The dashboard displays provider status, article/table counts, articles fetched in the last hour, recent articles, and service logs. Authenticated API clients can read normalized articles from `GET /api/news/articles`. Raw fetched markup/API records are retained in PostgreSQL but are not returned by the article read endpoint.
5. To enable AI impact analysis, configure the worker's `NewsAnalysis__Endpoint` to an HTTPS internal API URL. Optionally configure `NewsAnalysis__BearerToken` using secret storage; the worker sends provider, title, summary, URL, publication time, and raw data, and expects `{ "sentiment": "...", "impact": "...", "analysis": {} }`. New articles are queued in `news_analysis`; failures are logged and retried with backoff. The analysis worker remains disabled when no endpoint is configured. Keep the token in user-secrets or managed secret storage.

New accounts are not email-confirmed in this starter because no email-delivery flow is configured. Add email verification, recovery, and operational monitoring before making registration publicly available.

## Run locally

```powershell
dotnet dev-certs https --trust
dotnet run --project src\TradingAssistant.Api --launch-profile https
```

In another terminal:

```powershell
Copy-Item frontend\.env.example frontend\.env.local
Push-Location frontend
npm ci
npm run dev
Pop-Location
```

Open the Vite URL at `http://localhost:5173`. The development API is available at `https://localhost:5001`; opening its base URL redirects to the Swagger UI at `/swagger`. Trust the ASP.NET Core development certificate so the browser can connect to it. Local development uses `SameSite=None` with `Secure` auth cookies because the SPA and API use different schemes. Production should serve both apps over HTTPS and use the default `SameSite=Strict` cookie setting when they remain same-site. Liveness and PostgreSQL readiness are exposed at `/health/live` and `/health/ready`.

## Validate

```powershell
dotnet restore TradingAssistant.sln
dotnet test TradingAssistant.sln
Push-Location frontend
npm test
npm run build
Pop-Location
```

## Deploy to Azure

The GitHub Actions workflows in `.github/workflows` deploy the API and frontend independently whenever code is pushed to `main`:

- [deploy-api-app-service.yml](.github/workflows/deploy-api-app-service.yml) publishes `src/TradingAssistant.Api` to Azure App Service.
- [deploy-frontend-static-web-app.yml](.github/workflows/deploy-frontend-static-web-app.yml) builds `frontend` and deploys `frontend/dist` to Azure Static Web Apps.

Before enabling the workflows:

1. Create an App Service configured for .NET 10 and an Azure Static Web App connected to this repository. For the Static Web App, use the deployment token for its production environment.
2. Configure GitHub Actions OIDC trust for `repo:aidev-atul/ai-trade-assistant:ref:refs/heads/main` on a Microsoft Entra application or user-assigned managed identity. Grant that identity the Website Contributor role scoped to the App Service.
3. Add these repository **Actions secrets**:
   - `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, and `AZURE_SUBSCRIPTION_ID` for the OIDC identity.
   - `AZURE_STATIC_WEB_APPS_API_TOKEN` from the Static Web App deployment configuration.
4. Add these repository **Actions variables**:
   - `AZURE_WEBAPP_NAME`: the App Service resource name.
   - `VITE_API_BASE_URL`: the deployed API's HTTPS base URL, with no trailing slash (for example, `https://api.example.com`).
5. Configure the API App Service application settings `ConnectionStrings__TradingAssistant` (PostgreSQL connection string), `Jwt__SigningKey` (at least 32 UTF-8 bytes), and `Cors__AllowedOrigins__0` (the exact HTTPS frontend origin). Configure `Auth__CookieSameSite` as `None` when the frontend and API use different site domains; use HTTPS. Custom frontend and API domains under the same registrable domain are preferable so browser third-party-cookie restrictions do not interfere with refresh sessions.

The App Service workflow uses short-lived GitHub OIDC authentication rather than a publish-profile secret. For the identity setup and Static Web Apps workflow inputs, see the [Microsoft App Service GitHub Actions guide](https://learn.microsoft.com/azure/app-service/deploy-github-actions), [Azure OIDC guide](https://learn.microsoft.com/azure/developer/github/connect-from-azure-openid-connect), and [Static Web Apps build configuration](https://learn.microsoft.com/azure/static-web-apps/build-configuration).

The API and frontend workflows do not deploy the market-data or news worker. Host `TradingAssistant.MarketData.Worker` and `TradingAssistant.News.Worker` as separate always-on .NET processes with the same PostgreSQL connection string as the API; configure `NewsAnalysis__Endpoint` and its optional bearer token only on the News Worker. Market-data credentials require the API and market-data worker to share a durable Data Protection key ring.

## Next planned milestones

See [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md) for step-by-step checkpoints and continuation guidance. Future milestones can add retention/partitioning, more provider adapters, configurable candle intervals, and strategy processing.

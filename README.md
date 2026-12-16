# Trading Assistant

A first-step trading-research workspace built with ASP.NET Core 10, React, TypeScript, and Azure Database for PostgreSQL Flexible Server. The initial release provides account registration and sign-in/out, a profile, and a protected dashboard; it does not fetch market data, run strategies, give investment advice, or place trades.

## Architecture




- `src/TradingAssistant.Api` — HTTP endpoints, JWT validation, CORS, and health endpoints.
- `src/TradingAssistant.Application` — account use-case contracts shared by HTTP and future worker hosts.
- `src/TradingAssistant.Infrastructure` — ASP.NET Core Identity, EF Core/Npgsql, and refresh-session persistence.
- `tests/TradingAssistant.Api.Tests` — API lifecycle tests using an isolated SQLite database.
- `frontend` — React + TypeScript + Vite single-page app.

News/price ingestion and strategy processing are intentionally not implemented. Future workers should be independent processes that can reuse application contracts and infrastructure without referencing API controllers.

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

Open the Vite URL at `http://localhost:5173`. The development API is available at `https://localhost:5001`; trust the ASP.NET Core development certificate so the browser can connect to it. Local development uses `SameSite=None` with `Secure` auth cookies because the SPA and API use different schemes. Production should serve both apps over HTTPS and use the default `SameSite=Strict` cookie setting when they remain same-site. Liveness and PostgreSQL readiness are exposed at `/health/live` and `/health/ready`.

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

## Next planned milestones

See [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md) for the step-by-step checkpoints and continuation guidance. After the account foundation is stable, the next product milestone is to define market-data/news sources and storage requirements; then add ingestion and strategy workers as separate processes.

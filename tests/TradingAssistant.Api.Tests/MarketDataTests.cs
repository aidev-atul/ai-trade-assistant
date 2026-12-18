using System.Text.Json;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TradingAssistant.Application.MarketData;
using TradingAssistant.Infrastructure.Identity;
using TradingAssistant.Infrastructure.MarketData;
using TradingAssistant.Infrastructure.MarketData.Adapters;

namespace TradingAssistant.Api.Tests;

public sealed class MarketDataTests
{
    [Fact]
    public void Generic_webhook_maps_provider_symbol_to_canonical_tick()
    {
        using var payload = JsonDocument.Parse(
            """{"symbol":"BTCUSDT","price":"42123.50","quantity":"0.2","id":"trade-1","timestamp":1797566400}""");
        var adapter = new GenericWebhookMarketDataAdapter();
        MarketInstrument[] instruments = [new("BTC", "BTCUSDT", "BTCUSDT")];

        var parsed = adapter.TryParseWebhook(payload.RootElement, instruments, out var tick);

        Assert.True(parsed);
        Assert.NotNull(tick);
        Assert.Equal("BTC", tick.CanonicalSymbol);
        Assert.Equal("BTCUSDT", tick.ProviderInstrumentId);
        Assert.Equal(42123.50m, tick.Price);
        Assert.Equal(0.2m, tick.Quantity);
        Assert.Equal("trade-1", tick.ExternalId);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1797566400), tick.ObservedAt);
    }

    [Fact]
    public async Task Candle_aggregation_is_idempotent_and_orders_late_ticks_by_exchange_time()
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<TradingAssistantDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var dbContext = new TradingAssistantDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();

        var tickRepository = new TickRepository(dbContext);
        var candleRepository = new CandleRepository(dbContext);
        var ingestion = new MarketDataIngestionService(dbContext, tickRepository);
        var aggregation = new CandleAggregationService(tickRepository, dbContext, candleRepository);
        var laterTick = new DateTimeOffset(2026, 12, 17, 10, 0, 20, TimeSpan.Zero);
        await ingestion.IngestAsync(
            new MarketDataTick("Binance", "BTC", "BTCUSDT", laterTick, 102m, 2m, null, "trade-2"),
            CancellationToken.None);
        await ingestion.IngestAsync(
            new MarketDataTick("Binance", "BTC", "BTCUSDT", laterTick.AddSeconds(-10), 100m, 3m, null, "trade-1"),
            CancellationToken.None);
        await ingestion.IngestAsync(
            new MarketDataTick("Binance", "ETH", "ETHUSDT", laterTick, 50m, 1m, null, "trade-1"),
            CancellationToken.None);
        await ingestion.IngestAsync(
            new MarketDataTick("Binance", "BTC", "BTCUSDT", laterTick, 999m, 999m, null, "trade-2"),
            CancellationToken.None);

        var aggregated = await aggregation.AggregatePendingAsync(CancellationToken.None);
        var secondPass = await aggregation.AggregatePendingAsync(CancellationToken.None);
        var candle = await dbContext.MarketCandles.SingleAsync(item => item.CanonicalSymbol == "BTC");

        Assert.Equal(3, aggregated);
        Assert.Equal(0, secondPass);
        Assert.Equal(2, await dbContext.MarketCandles.CountAsync());
        Assert.Equal(100m, candle.Open);
        Assert.Equal(102m, candle.Close);
        Assert.Equal(102m, candle.High);
        Assert.Equal(100m, candle.Low);
        Assert.Equal(5m, candle.Volume);
        Assert.Equal(2, candle.TickCount);
    }

    [Fact]
    public async Task Market_data_admin_endpoints_reject_anonymous_and_non_admin_users()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var anonymousResponse = await client.GetAsync("/api/market-data/overview");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        using var csrfResponse = await client.GetAsync("/api/auth/csrf");
        var csrf = await csrfResponse.Content.ReadFromJsonAsync<CsrfResponse>();
        using var registerRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = System.Net.Http.Json.JsonContent.Create(new
            {
                email = "market-data-user@example.test",
                password = "MarketPass!2026"
            })
        };
        registerRequest.Headers.Add("X-CSRF-TOKEN", csrf!.Token);
        using var registration = await client.SendAsync(registerRequest);
        var account = await registration.Content.ReadFromJsonAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", account!.AccessToken);

        using var nonAdminResponse = await client.GetAsync("/api/market-data/overview");

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, nonAdminResponse.StatusCode);
    }

    [Fact]
    public async Task Configured_admin_can_store_encrypted_webhook_credentials_and_ingest_normalized_ticks()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var csrfResponse = await client.GetAsync("/api/auth/csrf");
        var csrf = await csrfResponse.Content.ReadFromJsonAsync<CsrfResponse>();
        using var registerRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = JsonContent.Create(new
            {
                email = "market-data-admin@example.test",
                password = "MarketPass!2026"
            })
        };
        registerRequest.Headers.Add("X-CSRF-TOKEN", csrf!.Token);
        using var registration = await client.SendAsync(registerRequest);
        var account = await registration.Content.ReadFromJsonAsync<AuthResponse>();
        factory.Services.GetRequiredService<IConfiguration>()["MarketData:AdminUserIds:0"] = account!.User.Id;

        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new
            {
                email = "market-data-admin@example.test",
                password = "MarketPass!2026"
            })
        };
        loginRequest.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        using var loginResponse = await client.SendAsync(loginRequest);
        var adminSession = await loginResponse.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.True(adminSession!.User.IsMarketDataAdmin);
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", adminSession.AccessToken);

        using var providerResponse = await client.PutAsJsonAsync(
            "/api/market-data/providers/GenericWebhook",
            new
            {
                transport = "Webhook",
                isEnabled = true,
                credentials = new { webhookToken = "test-webhook-secret" }
            });
        Assert.Equal(System.Net.HttpStatusCode.OK, providerResponse.StatusCode);
        var providerJson = await providerResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("test-webhook-secret", providerJson, StringComparison.Ordinal);

        using var instrumentResponse = await client.PutAsJsonAsync(
            "/api/market-data/instruments",
            new
            {
                provider = "GenericWebhook",
                canonicalSymbol = "BTC",
                providerSymbol = "BTCUSDT",
                providerInstrumentId = "BTCUSDT",
                isEnabled = true
            });
        Assert.Equal(System.Net.HttpStatusCode.OK, instrumentResponse.StatusCode);

        using var webhookRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/market-data/webhooks/GenericWebhook")
        {
            Content = JsonContent.Create(new
            {
                symbol = "BTCUSDT",
                price = "42123.50",
                quantity = "0.2",
                id = "test-trade-1",
                timestamp = 1797566400
            })
        };
        webhookRequest.Headers.Add("X-MarketData-Webhook-Token", "test-webhook-secret");
        using var webhookResponse = await client.SendAsync(webhookRequest);

        Assert.Equal(System.Net.HttpStatusCode.Accepted, webhookResponse.StatusCode);
        using var overviewResponse = await client.GetAsync("/api/market-data/overview");
        Assert.True(
            overviewResponse.IsSuccessStatusCode,
            $"Overview request failed with {(int)overviewResponse.StatusCode}: {await overviewResponse.Content.ReadAsStringAsync()}");
        var overview = await overviewResponse.Content.ReadFromJsonAsync<OverviewResponse>();
        Assert.Equal(5, overview!.TableCount);
        Assert.Equal(1, overview.TickCount);
        Assert.Equal(1, overview.TicksLastHour);
        Assert.Equal(1, overview.RunningProviderCount);
        using var ticksResponse = await client.GetAsync("/api/market-data/ticks?symbol=BTC");
        Assert.Equal(System.Net.HttpStatusCode.OK, ticksResponse.StatusCode);
        var ticks = await ticksResponse.Content.ReadFromJsonAsync<MarketTickResponse[]>();
        Assert.Single(ticks!);

        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>();
        var storedProvider = await dbContext.MarketDataProviders.SingleAsync();
        Assert.DoesNotContain("test-webhook-secret", storedProvider.EncryptedCredentials, StringComparison.Ordinal);
        var storedTick = await dbContext.MarketTicks.SingleAsync();
        Assert.Equal("BTC", storedTick.CanonicalSymbol);
        Assert.Equal(42123.50m, storedTick.Price);
    }

    private sealed record CsrfResponse(string Token);

    private sealed record AuthResponse(string AccessToken, ProfileResponse User);

    private sealed record ProfileResponse(
        string Id,
        string Email,
        string? DisplayName,
        bool IsMarketDataAdmin = false);

    private sealed record OverviewResponse(
        int TableCount,
        long TotalRows,
        long TickCount,
        long CandleCount,
        long ProviderCount,
        long InstrumentCount,
        long LogCount,
        long TicksLastHour,
        int EnabledProviderCount,
        int RunningProviderCount);

    private sealed record MarketTickResponse(
        string Provider,
        string Symbol,
        string ProviderInstrumentId,
        DateTimeOffset ObservedAt,
        decimal Price,
        decimal? Quantity,
        decimal? CumulativeVolume);
}

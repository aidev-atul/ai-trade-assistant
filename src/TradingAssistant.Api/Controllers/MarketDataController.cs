using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TradingAssistant.Application.MarketData;
using TradingAssistant.Infrastructure.Identity;
using TradingAssistant.Infrastructure.MarketData;

namespace TradingAssistant.Api.Controllers;

[ApiController]
[Route("api/market-data")]
[Authorize(Policy = "MarketDataAdmin")]
public sealed class MarketDataController(
    TradingAssistantDbContext dbContext,
    IProviderCredentialProtector credentialProtector,
    IEnumerable<IMarketDataAdapter> adapters,
    IMarketDataIngestionService ingestionService,
    ILogger<MarketDataController> logger) : ControllerBase
{
    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> ProviderTransports =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Binance"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "WebSocket", "RestPolling" },
            ["Zerodha"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "WebSocket" },
            ["GenericWebhook"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Webhook" }
        };

    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> ProviderCredentialKeys =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Binance"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            ["Zerodha"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ApiKey", "AccessToken" },
            ["GenericWebhook"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "WebhookToken" }
        };

    [HttpGet("overview")]
    public async Task<ActionResult<MarketDataOverviewResponse>> GetOverview(CancellationToken cancellationToken)
    {
        var tickCount = await dbContext.MarketTicks.LongCountAsync(cancellationToken);
        var candleCount = await dbContext.MarketCandles.LongCountAsync(cancellationToken);
        var providerCount = await dbContext.MarketDataProviders.LongCountAsync(cancellationToken);
        var instrumentCount = await dbContext.MarketInstruments.LongCountAsync(cancellationToken);
        var logCount = await dbContext.MarketDataServiceLogs.LongCountAsync(cancellationToken);
        var hourCutoff = DateTimeOffset.UtcNow.AddHours(-1);
        var recentTicks = dbContext.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
            ? (await dbContext.MarketTicks.AsNoTracking()
                .Select(tick => tick.ReceivedAt)
                .ToListAsync(cancellationToken))
                .LongCount(receivedAt => receivedAt >= hourCutoff)
            : await dbContext.MarketTicks.LongCountAsync(
                tick => tick.ReceivedAt >= hourCutoff,
                cancellationToken);
        var providers = await dbContext.MarketDataProviders.AsNoTracking().ToListAsync(cancellationToken);
        var enabledProviders = providers.Count(provider => provider.IsEnabled);
        var runningCutoff = DateTimeOffset.UtcNow.AddMinutes(-1);
        var runningProviders = providers.Count(provider =>
            provider.IsEnabled
            && (provider.Transport == "Webhook"
                || (provider.LastError is null
                    && provider.LastConnectedAt >= runningCutoff)));

        return Ok(new MarketDataOverviewResponse(
            5,
            tickCount + candleCount + providerCount + instrumentCount + logCount,
            tickCount,
            candleCount,
            providerCount,
            instrumentCount,
            logCount,
            recentTicks,
            enabledProviders,
            runningProviders));
    }

    [HttpGet("providers")]
    public async Task<ActionResult<IReadOnlyList<MarketDataProviderResponse>>> GetProviders(
        CancellationToken cancellationToken)
    {
        var providers = await dbContext.MarketDataProviders
            .AsNoTracking()
            .OrderBy(provider => provider.Provider)
            .ToListAsync(cancellationToken);
        var instruments = await dbContext.MarketInstruments
            .AsNoTracking()
            .OrderBy(instrument => instrument.CanonicalSymbol)
            .ToListAsync(cancellationToken);

        return Ok(providers.Select(provider => ToProviderResponse(
            provider,
            instruments.Where(instrument => instrument.Provider == provider.Provider))));
    }

    [HttpPut("providers/{providerName}")]
    public async Task<ActionResult<MarketDataProviderResponse>> SaveProvider(
        string providerName,
        SaveMarketDataProviderRequest request,
        CancellationToken cancellationToken)
    {
        var providerKey = ProviderTransports.Keys.FirstOrDefault(
            key => key.Equals(providerName, StringComparison.OrdinalIgnoreCase));
        if (providerKey is null
            || !ProviderTransports[providerKey].Contains(request.Transport))
        {
            return BadRequest(new { message = "The provider or transport is not supported." });
        }
        if (request.Credentials?.Any(pair =>
            !ProviderCredentialKeys[providerKey].Contains(pair.Key)
            || (pair.Value?.Length ?? 0) > 8192) == true)
        {
            return BadRequest(new { message = "One or more provider credentials are invalid." });
        }

        var provider = await dbContext.MarketDataProviders
            .SingleOrDefaultAsync(item => item.Provider == providerKey, cancellationToken);
        var mergedCredentials = provider is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : JsonSerializer.Deserialize<Dictionary<string, string>>(
                credentialProtector.Unprotect(provider.EncryptedCredentials))
                ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in request.Credentials ?? [])
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            var canonicalKey = ProviderCredentialKeys[providerKey].Single(
                item => item.Equals(key, StringComparison.OrdinalIgnoreCase));
            mergedCredentials[canonicalKey] = value.Trim();
        }
        if (request.IsEnabled
            && (providerKey == "Zerodha"
                && (!mergedCredentials.ContainsKey("ApiKey") || !mergedCredentials.ContainsKey("AccessToken"))
                || providerKey == "GenericWebhook" && !mergedCredentials.ContainsKey("WebhookToken")))
        {
            return BadRequest(new { message = "Required provider credentials must be saved before enabling this service." });
        }

        if (provider is null)
        {
            provider = new MarketDataProviderConfiguration
            {
                Id = Guid.NewGuid(),
                Provider = providerKey,
                Transport = ProviderTransports[providerKey].Single(
                    item => item.Equals(request.Transport, StringComparison.OrdinalIgnoreCase)),
                UpdatedAt = DateTimeOffset.UtcNow,
                EncryptedCredentials = credentialProtector.Protect(
                    JsonSerializer.Serialize(mergedCredentials))
            };
            dbContext.MarketDataProviders.Add(provider);
        }

        if (request.Credentials is { Count: > 0 })
        {
            provider.EncryptedCredentials = credentialProtector.Protect(
                JsonSerializer.Serialize(mergedCredentials));
        }

        provider.Transport = ProviderTransports[providerKey].Single(
            item => item.Equals(request.Transport, StringComparison.OrdinalIgnoreCase));
        provider.IsEnabled = request.IsEnabled;
        provider.UpdatedAt = DateTimeOffset.UtcNow;
        provider.LastError = null;
        dbContext.MarketDataServiceLogs.Add(NewLog(
            providerKey,
            "Information",
            "provider_configuration_updated",
            "Provider configuration was updated."));
        await dbContext.SaveChangesAsync(cancellationToken);

        var providerInstruments = await dbContext.MarketInstruments
            .AsNoTracking()
            .Where(instrument => instrument.Provider == providerKey)
            .ToListAsync(cancellationToken);
        return Ok(ToProviderResponse(provider, providerInstruments));
    }

    [HttpPut("instruments")]
    public async Task<ActionResult<MarketInstrumentResponse>> SaveInstrument(
        SaveMarketInstrumentRequest request,
        CancellationToken cancellationToken)
    {
        var provider = ProviderTransports.Keys.FirstOrDefault(
            key => key.Equals(request.Provider, StringComparison.OrdinalIgnoreCase));
        if (provider is null
            || string.IsNullOrWhiteSpace(request.CanonicalSymbol)
            || string.IsNullOrWhiteSpace(request.ProviderSymbol)
            || string.IsNullOrWhiteSpace(request.ProviderInstrumentId)
            || request.CanonicalSymbol.Length > 40
            || request.ProviderSymbol.Length > 80
            || request.ProviderInstrumentId.Length > 80)
        {
            return BadRequest(new { message = "A supported provider and valid instrument identifiers are required." });
        }

        var isConfigured = await dbContext.MarketDataProviders
            .AnyAsync(item => item.Provider == provider, cancellationToken);
        if (!isConfigured)
        {
            return BadRequest(new { message = "Configure the provider before adding instrument mappings." });
        }

        var instrument = await dbContext.MarketInstruments
            .SingleOrDefaultAsync(
                item => item.Provider == provider
                    && item.ProviderInstrumentId == request.ProviderInstrumentId,
                cancellationToken);
        if (instrument is null)
        {
            instrument = new MarketInstrumentConfiguration
            {
                Id = Guid.NewGuid(),
                Provider = provider,
                CanonicalSymbol = string.Empty,
                ProviderSymbol = string.Empty,
                ProviderInstrumentId = request.ProviderInstrumentId
            };
            dbContext.MarketInstruments.Add(instrument);
        }

        instrument.CanonicalSymbol = request.CanonicalSymbol.Trim().ToUpperInvariant();
        instrument.ProviderSymbol = request.ProviderSymbol.Trim();
        instrument.IsEnabled = request.IsEnabled;
        var hasProviderMapping = await dbContext.MarketDataProviders
            .AnyAsync(item => item.Provider == provider && item.IsEnabled, cancellationToken);
        if (hasProviderMapping)
        {
            var providerConfiguration = await dbContext.MarketDataProviders
                .SingleAsync(item => item.Provider == provider, cancellationToken);
            providerConfiguration.UpdatedAt = DateTimeOffset.UtcNow;
        }

        dbContext.MarketDataServiceLogs.Add(NewLog(
            provider,
            "Information",
            "instrument_mapping_updated",
            $"Instrument mapping for {instrument.CanonicalSymbol} was updated."));
        await dbContext.SaveChangesAsync(cancellationToken);
        return Ok(ToInstrumentResponse(instrument));
    }

    [HttpPost("providers/{providerName}/run")]
    public async Task<IActionResult> RunProvider(string providerName, CancellationToken cancellationToken)
    {
        var provider = await FindProviderAsync(providerName, cancellationToken);
        if (provider is null)
        {
            return NotFound();
        }

        var credentials = JsonSerializer.Deserialize<Dictionary<string, string>>(
            credentialProtector.Unprotect(provider.EncryptedCredentials)) ?? [];
        if ((provider.Provider == "Zerodha"
                && (!credentials.ContainsKey("ApiKey") || !credentials.ContainsKey("AccessToken")))
            || (provider.Provider == "GenericWebhook" && !credentials.ContainsKey("WebhookToken")))
        {
            return BadRequest(new { message = "Required provider credentials must be saved before starting the service." });
        }

        if (!await dbContext.MarketInstruments.AnyAsync(
            instrument => instrument.Provider == provider.Provider && instrument.IsEnabled,
            cancellationToken))
        {
            return BadRequest(new { message = "At least one enabled instrument mapping is required before starting the service." });
        }

        provider.IsEnabled = true;
        provider.UpdatedAt = DateTimeOffset.UtcNow;
        provider.LastError = null;
        dbContext.MarketDataServiceLogs.Add(NewLog(
            provider.Provider,
            "Information",
            "manual_run_requested",
            "Manual provider run was requested."));
        await dbContext.SaveChangesAsync(cancellationToken);
        return Accepted();
    }

    [HttpPost("providers/{providerName}/stop")]
    public async Task<IActionResult> StopProvider(string providerName, CancellationToken cancellationToken)
    {
        var provider = await FindProviderAsync(providerName, cancellationToken);
        if (provider is null)
        {
            return NotFound();
        }

        provider.IsEnabled = false;
        provider.UpdatedAt = DateTimeOffset.UtcNow;
        dbContext.MarketDataServiceLogs.Add(NewLog(
            provider.Provider,
            "Information",
            "provider_stop_requested",
            "Provider stop was requested."));
        await dbContext.SaveChangesAsync(cancellationToken);
        return Accepted();
    }

    [HttpGet("logs")]
    public async Task<ActionResult<IReadOnlyList<MarketDataLogResponse>>> GetLogs(
        [FromQuery] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 500);
        var logs = await dbContext.MarketDataServiceLogs
            .AsNoTracking()
            .OrderByDescending(log => log.OccurredAt)
            .Take(safeLimit)
            .Select(log => new MarketDataLogResponse(
                log.Id,
                log.OccurredAt,
                log.Provider,
                log.Level,
                log.Event,
                log.Message))
            .ToListAsync(cancellationToken);
        return Ok(logs);
    }

    [AllowAnonymous]
    [HttpPost("webhooks/{providerName}")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> ReceiveWebhook(
        string providerName,
        CancellationToken cancellationToken)
    {
        var provider = await FindProviderAsync(providerName, cancellationToken);
        if (provider is null
            || !provider.IsEnabled
            || !provider.Transport.Equals("Webhook", StringComparison.OrdinalIgnoreCase))
        {
            return NotFound();
        }

        var credentials = JsonSerializer.Deserialize<Dictionary<string, string>>(
            credentialProtector.Unprotect(provider.EncryptedCredentials)) ?? [];
        if (!credentials.TryGetValue("WebhookToken", out var expectedToken)
            || !Request.Headers.TryGetValue("X-MarketData-Webhook-Token", out var providedValues)
            || providedValues.Count != 1
            || !TokensMatch(expectedToken, providedValues[0] ?? string.Empty))
        {
            logger.LogWarning("Rejected market data webhook for {Provider}: authentication failed.", provider.Provider);
            return Unauthorized();
        }

        JsonDocument payload;
        try
        {
            payload = await JsonDocument.ParseAsync(Request.Body, cancellationToken: cancellationToken);
        }
        catch (JsonException)
        {
            logger.LogWarning("Rejected market data webhook for {Provider}: request body is not valid JSON.", provider.Provider);
            return BadRequest(new { message = "The webhook body must contain valid JSON." });
        }

        using (payload)
        {
            var instruments = await dbContext.MarketInstruments
                .AsNoTracking()
                .Where(instrument => instrument.Provider == provider.Provider && instrument.IsEnabled)
                .Select(instrument => new MarketInstrument(
                    instrument.CanonicalSymbol,
                    instrument.ProviderSymbol,
                    instrument.ProviderInstrumentId))
                .ToArrayAsync(cancellationToken);
            var adapter = adapters.Single(item => item.ProviderName == provider.Provider);
            if (!adapter.TryParseWebhook(payload.RootElement, instruments, out var tick) || tick is null)
            {
                logger.LogWarning(
                    "Rejected market data webhook for {Provider}: payload was malformed or unmapped.",
                    provider.Provider);
                dbContext.MarketDataServiceLogs.Add(NewLog(
                    provider.Provider,
                    "Warning",
                    "invalid_webhook_payload",
                    "A webhook payload was malformed or referenced an unmapped instrument."));
                await dbContext.SaveChangesAsync(cancellationToken);
                return BadRequest(new { message = "The webhook payload is malformed or references an unknown instrument." });
            }

            await ingestionService.IngestAsync(tick, cancellationToken);
            return Accepted();
        }
    }

    private Task<MarketDataProviderConfiguration?> FindProviderAsync(
        string providerName,
        CancellationToken cancellationToken)
    {
        var provider = ProviderTransports.Keys.FirstOrDefault(
            key => key.Equals(providerName, StringComparison.OrdinalIgnoreCase));
        return provider is null
            ? Task.FromResult<MarketDataProviderConfiguration?>(null)
            : dbContext.MarketDataProviders.SingleOrDefaultAsync(
                item => item.Provider == provider,
                cancellationToken);
    }

    private MarketDataProviderResponse ToProviderResponse(
        MarketDataProviderConfiguration provider,
        IEnumerable<MarketInstrumentConfiguration> instruments) =>
        new(
            provider.Id,
            provider.Provider,
            provider.Transport,
            provider.IsEnabled,
            GetRuntimeStatus(provider),
            HasConfiguredCredentials(provider),
            provider.LastConnectedAt,
            provider.LastTickAt,
            provider.LastError,
            instruments.Select(ToInstrumentResponse).ToArray());

    private bool HasConfiguredCredentials(MarketDataProviderConfiguration provider)
    {
        var credentials = JsonSerializer.Deserialize<Dictionary<string, string>>(
            credentialProtector.Unprotect(provider.EncryptedCredentials));
        return credentials?.Count > 0;
    }

    private static string GetRuntimeStatus(MarketDataProviderConfiguration provider)
    {
        if (!provider.IsEnabled)
        {
            return "Stopped";
        }
        if (provider.Transport.Equals("Webhook", StringComparison.OrdinalIgnoreCase))
        {
            return "Listening";
        }
        if (provider.LastError is not null)
        {
            return "Error";
        }
        return provider.LastConnectedAt >= DateTimeOffset.UtcNow.AddMinutes(-1)
            ? "Running"
            : "Starting";
    }

    private static MarketInstrumentResponse ToInstrumentResponse(MarketInstrumentConfiguration instrument) =>
        new(
            instrument.Id,
            instrument.Provider,
            instrument.CanonicalSymbol,
            instrument.ProviderSymbol,
            instrument.ProviderInstrumentId,
            instrument.IsEnabled);

    private static MarketDataServiceLog NewLog(
        string provider,
        string level,
        string eventName,
        string message) =>
        new()
        {
            OccurredAt = DateTimeOffset.UtcNow,
            Provider = provider,
            Level = level,
            Event = eventName,
            Message = message
        };

    private static bool TokensMatch(string expected, string provided)
    {
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        return CryptographicOperations.FixedTimeEquals(expectedHash, providedHash);
    }
}

public sealed record SaveMarketDataProviderRequest(
    string Transport,
    bool IsEnabled,
    Dictionary<string, string?>? Credentials);

public sealed record SaveMarketInstrumentRequest(
    string Provider,
    string CanonicalSymbol,
    string ProviderSymbol,
    string ProviderInstrumentId,
    bool IsEnabled);

public sealed record MarketDataOverviewResponse(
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

public sealed record MarketDataProviderResponse(
    Guid Id,
    string Provider,
    string Transport,
    bool IsEnabled,
    string Status,
    bool HasCredentials,
    DateTimeOffset? LastConnectedAt,
    DateTimeOffset? LastTickAt,
    string? LastError,
    IReadOnlyList<MarketInstrumentResponse> Instruments);

public sealed record MarketInstrumentResponse(
    Guid Id,
    string Provider,
    string CanonicalSymbol,
    string ProviderSymbol,
    string ProviderInstrumentId,
    bool IsEnabled);

public sealed record MarketDataLogResponse(
    long Id,
    DateTimeOffset OccurredAt,
    string? Provider,
    string Level,
    string Event,
    string Message);

using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TradingAssistant.Application.MarketData;
using TradingAssistant.Infrastructure.Identity;

namespace TradingAssistant.Infrastructure.MarketData;

public sealed class MarketDataStreamingWorker(
    IServiceScopeFactory scopeFactory,
    IEnumerable<IMarketDataAdapter> adapters,
    IProviderCredentialProtector credentialProtector,
    ILogger<MarketDataStreamingWorker> logger) : BackgroundService
{
    private readonly IReadOnlyDictionary<string, IMarketDataAdapter> _adapters =
        adapters.ToDictionary(adapter => adapter.ProviderName, StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Guid, ProviderRunner> _runners = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ReconcileAsync(stoppingToken);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Market data provider reconciliation failed.");
            }
        }

        foreach (var runner in _runners.Values)
        {
            runner.Cancellation.Cancel();
        }
        await Task.WhenAll(_runners.Values.Select(runner => runner.Task));
        _runners.Clear();
    }

    private async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>();
        var configuredProviders = await dbContext.MarketDataProviders
            .AsNoTracking()
            .Where(provider => provider.IsEnabled && provider.Transport != "Webhook")
            .ToListAsync(cancellationToken);
        var providersWithInstruments = await dbContext.MarketInstruments
            .AsNoTracking()
            .Where(instrument => instrument.IsEnabled)
            .Select(instrument => instrument.Provider)
            .Distinct()
            .ToListAsync(cancellationToken);
        var providersWithEnabledInstruments = providersWithInstruments.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var configuredIds = configuredProviders.Select(provider => provider.Id).ToHashSet();

        foreach (var stale in _runners.Where(pair => !configuredIds.Contains(pair.Key)).ToArray())
        {
            if (_runners.TryRemove(stale.Key, out var runner))
            {
                runner.Cancellation.Cancel();
            }
        }

        foreach (var provider in configuredProviders)
        {
            if (!_adapters.ContainsKey(provider.Provider))
            {
                await WriteLogAsync(
                    provider.Provider,
                    "Error",
                    "unsupported_provider",
                    "No adapter is registered for this provider.",
                    cancellationToken);
                continue;
            }

            if (!providersWithEnabledInstruments.Contains(provider.Provider))
            {
                if (_runners.TryRemove(provider.Id, out var runner))
                {
                    runner.Cancellation.Cancel();
                }
                continue;
            }

            if (_runners.TryGetValue(provider.Id, out var active)
                && active.ConfigurationUpdatedAt == provider.UpdatedAt
                && !active.Task.IsCompleted)
            {
                continue;
            }

            if (_runners.TryRemove(provider.Id, out active))
            {
                active.Cancellation.Cancel();
            }

            var runnerCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var runnerTask = RunProviderAsync(provider.Id, runnerCancellation.Token);
            _runners[provider.Id] = new ProviderRunner(provider.UpdatedAt, runnerCancellation, runnerTask);
        }
    }

    private async Task RunProviderAsync(Guid providerId, CancellationToken cancellationToken)
    {
        var retryDelay = TimeSpan.FromSeconds(1);
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await RunProviderSessionAsync(providerId, cancellationToken);
                retryDelay = TimeSpan.FromSeconds(1);
                if (!cancellationToken.IsCancellationRequested)
                {
                    throw new InvalidOperationException("The provider stream ended unexpectedly.");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(
                    "Market data provider session failed ({ExceptionType}); retrying after {RetryDelaySeconds} seconds.",
                    exception.GetType().Name,
                    retryDelay.TotalSeconds);
                await WriteProviderErrorAsync(providerId, exception.GetType().Name, cancellationToken);
                try
                {
                    await Task.Delay(retryDelay, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                retryDelay = TimeSpan.FromSeconds(Math.Min(retryDelay.TotalSeconds * 2, 60));
            }
        }
    }

    private async Task RunProviderSessionAsync(Guid providerId, CancellationToken cancellationToken)
    {
        MarketDataProviderConfiguration provider;
        MarketInstrument[] instruments;
        using (var scope = scopeFactory.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>();
            provider = await dbContext.MarketDataProviders
                .AsNoTracking()
                .SingleAsync(item => item.Id == providerId && item.IsEnabled, cancellationToken);
            instruments = await dbContext.MarketInstruments
                .AsNoTracking()
                .Where(instrument => instrument.Provider == provider.Provider && instrument.IsEnabled)
                .Select(instrument => new MarketInstrument(
                    instrument.CanonicalSymbol,
                    instrument.ProviderSymbol,
                    instrument.ProviderInstrumentId))
                .ToArrayAsync(cancellationToken);
        }

        if (instruments.Length == 0)
        {
            throw new InvalidOperationException("No enabled instrument mappings are configured.");
        }

        var credentials = JsonSerializer.Deserialize<Dictionary<string, string>>(
            credentialProtector.Unprotect(provider.EncryptedCredentials)) ?? [];
        var adapter = _adapters[provider.Provider];
        using (var scope = scopeFactory.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>();
            var current = await dbContext.MarketDataProviders.SingleAsync(
                item => item.Id == providerId,
                cancellationToken);
            current.LastConnectedAt = DateTimeOffset.UtcNow;
            current.LastError = null;
            dbContext.MarketDataServiceLogs.Add(new MarketDataServiceLog
            {
                OccurredAt = DateTimeOffset.UtcNow,
                Provider = provider.Provider,
                Level = "Information",
                Event = "provider_connected",
                Message = $"Connected using {provider.Transport}."
            });
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var connection = new MarketDataConnection(provider.Provider, provider.Transport, credentials);
        using var heartbeatCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var heartbeatTask = UpdateProviderHeartbeatAsync(providerId, heartbeatCancellation.Token);
        try
        {
            await foreach (var tick in adapter.StreamAsync(connection, instruments, cancellationToken)
                .WithCancellation(cancellationToken))
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var ingestion = scope.ServiceProvider.GetRequiredService<IMarketDataIngestionService>();
                await ingestion.IngestAsync(tick, cancellationToken);
            }
        }
        finally
        {
            heartbeatCancellation.Cancel();
            await heartbeatTask;
        }
    }

    private async Task UpdateProviderHeartbeatAsync(Guid providerId, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>();
                var provider = await dbContext.MarketDataProviders.FindAsync([providerId], cancellationToken);
                if (provider is null || !provider.IsEnabled)
                {
                    return;
                }

                provider.LastConnectedAt = DateTimeOffset.UtcNow;
                provider.LastError = null;
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to update market data provider heartbeat.");
        }
    }

    private async Task WriteProviderErrorAsync(
        Guid providerId,
        string exceptionType,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>();
            var provider = await dbContext.MarketDataProviders.FindAsync([providerId], cancellationToken);
            if (provider is null)
            {
                return;
            }

            provider.LastError = $"Provider stream failed ({exceptionType}).";
            dbContext.MarketDataServiceLogs.Add(new MarketDataServiceLog
            {
                OccurredAt = DateTimeOffset.UtcNow,
                Provider = provider.Provider,
                Level = "Error",
                Event = "provider_error",
                Message = $"Provider stream failed ({exceptionType}); reconnecting."
            });
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to persist market data provider error status.");
        }
    }

    private async Task WriteLogAsync(
        string provider,
        string level,
        string eventName,
        string message,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>();
        dbContext.MarketDataServiceLogs.Add(new MarketDataServiceLog
        {
            OccurredAt = DateTimeOffset.UtcNow,
            Provider = provider,
            Level = level,
            Event = eventName,
            Message = message
        });
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private sealed record ProviderRunner(
        DateTimeOffset ConfigurationUpdatedAt,
        CancellationTokenSource Cancellation,
        Task Task);
}

public sealed class CandleAggregationWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<CandleAggregationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await timer.WaitForNextTickAsync(stoppingToken);
                await using var scope = scopeFactory.CreateAsyncScope();
                var aggregation = scope.ServiceProvider.GetRequiredService<ICandleAggregationService>();
                await aggregation.AggregatePendingAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Market candle aggregation failed.");
                await WriteErrorLogAsync(exception.GetType().Name, stoppingToken);
            }
        }
    }

    private async Task WriteErrorLogAsync(string exceptionType, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>();
            dbContext.MarketDataServiceLogs.Add(new MarketDataServiceLog
            {
                OccurredAt = DateTimeOffset.UtcNow,
                Level = "Error",
                Event = "candle_aggregation_error",
                Message = $"Candle aggregation failed ({exceptionType})."
            });
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to persist candle aggregation error status.");
        }
    }
}

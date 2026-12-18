using Microsoft.EntityFrameworkCore;
using Npgsql;
using TradingAssistant.Application.MarketData;
using TradingAssistant.Infrastructure.Identity;

namespace TradingAssistant.Infrastructure.MarketData;

public sealed class TickRepository(TradingAssistantDbContext dbContext) : ITickRepository
{
    public async Task AddAsync(MarketDataTick tick, CancellationToken cancellationToken)
    {
        if (tick.ExternalId is not null
            && await dbContext.MarketTicks.AnyAsync(
                existing => existing.Provider == tick.Provider
                    && existing.ProviderInstrumentId == tick.ProviderInstrumentId
                    && existing.ExternalId == tick.ExternalId,
                cancellationToken))
        {
            return;
        }

        var entity = new MarketTickEntity
        {
            Provider = tick.Provider,
            CanonicalSymbol = tick.CanonicalSymbol,
            ProviderInstrumentId = tick.ProviderInstrumentId,
            ObservedAt = tick.ObservedAt.ToUniversalTime(),
            ReceivedAt = DateTimeOffset.UtcNow,
            Price = tick.Price,
            Quantity = tick.Quantity,
            CumulativeVolume = tick.CumulativeVolume,
            ExternalId = tick.ExternalId
        };
        dbContext.MarketTicks.Add(entity);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: "IX_market_ticks_Provider_ProviderInstrumentId_ExternalId"
            })
        {
            dbContext.Entry(entity).State = EntityState.Detached;
        }
    }

    public async Task<IReadOnlyList<MarketDataTick>> GetUnaggregatedAsync(
        int batchSize,
        CancellationToken cancellationToken) =>
        await dbContext.MarketTicks
            .AsNoTracking()
            .Where(tick => !tick.IsAggregated)
            .OrderBy(tick => tick.Id)
            .Take(batchSize)
            .Select(tick => new MarketDataTick(
                tick.Provider,
                tick.CanonicalSymbol,
                tick.ProviderInstrumentId,
                tick.ObservedAt,
                tick.Price,
                tick.Quantity,
                tick.CumulativeVolume,
                tick.ExternalId,
                tick.Id))
            .ToListAsync(cancellationToken);

    public async Task MarkAggregatedAsync(
        IReadOnlyCollection<long> tickIds,
        CancellationToken cancellationToken)
    {
        if (tickIds.Count == 0)
        {
            return;
        }

        await dbContext.MarketTicks
            .Where(tick => tickIds.Contains(tick.Id))
            .ExecuteUpdateAsync(updates => updates.SetProperty(tick => tick.IsAggregated, true), cancellationToken);
    }
}

public sealed class CandleRepository(TradingAssistantDbContext dbContext) : ICandleRepository
{
    public async Task AddOrUpdateAsync(
        string symbol,
        string interval,
        DateTimeOffset openTime,
        DateTimeOffset firstTickAt,
        DateTimeOffset lastTickAt,
        decimal open,
        decimal high,
        decimal low,
        decimal close,
        decimal volume,
        long tickCount,
        CancellationToken cancellationToken)
    {
        var candle = await dbContext.MarketCandles.SingleOrDefaultAsync(
            item => item.CanonicalSymbol == symbol
                && item.Interval == interval
                && item.OpenTime == openTime,
            cancellationToken);

        if (candle is null)
        {
            dbContext.MarketCandles.Add(new MarketCandleEntity
            {
                CanonicalSymbol = symbol,
                Interval = interval,
                OpenTime = openTime,
                CloseTime = openTime.AddMinutes(1).AddTicks(-1),
                FirstTickAt = firstTickAt,
                LastTickAt = lastTickAt,
                Open = open,
                High = high,
                Low = low,
                Close = close,
                Volume = volume,
                TickCount = tickCount,
                UpdatedAt = DateTimeOffset.UtcNow
            });
        }
        else
        {
            if (firstTickAt < candle.FirstTickAt)
            {
                candle.FirstTickAt = firstTickAt;
                candle.Open = open;
            }

            if (lastTickAt >= candle.LastTickAt)
            {
                candle.LastTickAt = lastTickAt;
                candle.Close = close;
            }

            candle.High = Math.Max(candle.High, high);
            candle.Low = Math.Min(candle.Low, low);
            candle.Volume += volume;
            candle.TickCount += tickCount;
            candle.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}

public sealed class MarketDataIngestionService(
    TradingAssistantDbContext dbContext,
    ITickRepository tickRepository) : IMarketDataIngestionService
{
    public async Task IngestAsync(MarketDataTick tick, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(tick.Provider)
            || string.IsNullOrWhiteSpace(tick.CanonicalSymbol)
            || string.IsNullOrWhiteSpace(tick.ProviderInstrumentId)
            || tick.Provider.Length > 40
            || tick.CanonicalSymbol.Length > 40
            || tick.ProviderInstrumentId.Length > 80
            || tick.ExternalId?.Length > 120
            || tick.Price <= 0
            || tick.Quantity < 0
            || tick.CumulativeVolume < 0
            || tick.ObservedAt == default)
        {
            throw new ArgumentException("The market tick is missing required values or has a non-positive price.", nameof(tick));
        }

        await tickRepository.AddAsync(tick, cancellationToken);
        var provider = await dbContext.MarketDataProviders
            .SingleOrDefaultAsync(item => item.Provider == tick.Provider, cancellationToken);
        if (provider is not null)
        {
            provider.LastTickAt = DateTimeOffset.UtcNow;
            provider.LastError = null;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }
}

public sealed class CandleAggregationService(
    ITickRepository tickRepository,
    TradingAssistantDbContext dbContext,
    ICandleRepository candleRepository) : ICandleAggregationService
{
    public async Task<int> AggregatePendingAsync(CancellationToken cancellationToken)
    {
        var storedTicks = await tickRepository.GetUnaggregatedAsync(5000, cancellationToken);
        if (storedTicks.Count == 0)
        {
            return 0;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var ticks = storedTicks
            .GroupBy(tick => new
            {
                tick.CanonicalSymbol,
                OpenTime = new DateTimeOffset(
                    tick.ObservedAt.UtcDateTime.Year,
                    tick.ObservedAt.UtcDateTime.Month,
                    tick.ObservedAt.UtcDateTime.Day,
                    tick.ObservedAt.UtcDateTime.Hour,
                    tick.ObservedAt.UtcDateTime.Minute,
                    0,
                    TimeSpan.Zero)
            })
            .OrderBy(group => group.Key.OpenTime)
            .ToArray();

        foreach (var group in ticks)
        {
            var ordered = group.OrderBy(tick => tick.ObservedAt).ThenBy(tick => tick.Id).ToArray();
            var volumes = ordered.Select(tick => tick.Quantity ?? 0m).ToArray();
            await candleRepository.AddOrUpdateAsync(
                group.Key.CanonicalSymbol,
                "1m",
                group.Key.OpenTime,
                ordered[0].ObservedAt,
                ordered[^1].ObservedAt,
                ordered[0].Price,
                ordered.Max(tick => tick.Price),
                ordered.Min(tick => tick.Price),
                ordered[^1].Price,
                volumes.Sum(),
                ordered.LongLength,
                cancellationToken);
        }

        await tickRepository.MarkAggregatedAsync(
            storedTicks.Select(tick => tick.Id!.Value).ToArray(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return storedTicks.Count;
    }
}

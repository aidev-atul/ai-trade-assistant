using System.Text.Json;

namespace TradingAssistant.Application.MarketData;

public sealed record MarketDataTick(
    string Provider,
    string CanonicalSymbol,
    string ProviderInstrumentId,
    DateTimeOffset ObservedAt,
    decimal Price,
    decimal? Quantity,
    decimal? CumulativeVolume,
    string? ExternalId,
    long? Id = null);

public sealed record MarketInstrument(
    string CanonicalSymbol,
    string ProviderSymbol,
    string ProviderInstrumentId);

public sealed record MarketDataConnection(
    string Provider,
    string Transport,
    IReadOnlyDictionary<string, string> Credentials);

public interface IMarketDataAdapter
{
    string ProviderName { get; }

    IAsyncEnumerable<MarketDataTick> StreamAsync(
        MarketDataConnection connection,
        IReadOnlyList<MarketInstrument> instruments,
        CancellationToken cancellationToken);

    bool TryParseWebhook(
        JsonElement payload,
        IReadOnlyList<MarketInstrument> instruments,
        out MarketDataTick? tick);
}

public interface IMarketDataIngestionService
{
    Task IngestAsync(MarketDataTick tick, CancellationToken cancellationToken);
}

public interface ITickRepository
{
    Task AddAsync(MarketDataTick tick, CancellationToken cancellationToken);

    Task<IReadOnlyList<MarketDataTick>> GetUnaggregatedAsync(
        int batchSize,
        CancellationToken cancellationToken);

    Task MarkAggregatedAsync(IReadOnlyCollection<long> tickIds, CancellationToken cancellationToken);
}

public interface ICandleRepository
{
    Task AddOrUpdateAsync(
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
        CancellationToken cancellationToken);
}

public interface ICandleAggregationService
{
    Task<int> AggregatePendingAsync(CancellationToken cancellationToken);
}

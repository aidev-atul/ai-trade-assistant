namespace TradingAssistant.Infrastructure.MarketData;

public sealed class MarketDataProviderConfiguration
{
    public Guid Id { get; set; }

    public required string Provider { get; set; }

    public required string Transport { get; set; }

    public bool IsEnabled { get; set; }

    public string EncryptedCredentials { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? LastConnectedAt { get; set; }

    public DateTimeOffset? LastTickAt { get; set; }

    public string? LastError { get; set; }
}

public sealed class MarketInstrumentConfiguration
{
    public Guid Id { get; set; }

    public required string Provider { get; set; }

    public required string CanonicalSymbol { get; set; }

    public required string ProviderSymbol { get; set; }

    public required string ProviderInstrumentId { get; set; }

    public bool IsEnabled { get; set; }
}

public sealed class MarketTickEntity
{
    public long Id { get; set; }

    public required string Provider { get; set; }

    public required string CanonicalSymbol { get; set; }

    public required string ProviderInstrumentId { get; set; }

    public required DateTimeOffset ObservedAt { get; set; }

    public DateTimeOffset ReceivedAt { get; set; }

    public decimal Price { get; set; }

    public decimal? Quantity { get; set; }

    public decimal? CumulativeVolume { get; set; }

    public string? ExternalId { get; set; }

    public bool IsAggregated { get; set; }
}

public sealed class MarketCandleEntity
{
    public long Id { get; set; }

    public required string CanonicalSymbol { get; set; }

    public required string Interval { get; set; }

    public DateTimeOffset OpenTime { get; set; }

    public DateTimeOffset CloseTime { get; set; }

    public DateTimeOffset FirstTickAt { get; set; }

    public DateTimeOffset LastTickAt { get; set; }

    public decimal Open { get; set; }

    public decimal High { get; set; }

    public decimal Low { get; set; }

    public decimal Close { get; set; }

    public decimal Volume { get; set; }

    public long TickCount { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class MarketDataServiceLog
{
    public long Id { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public string? Provider { get; set; }

    public required string Level { get; set; }

    public required string Event { get; set; }

    public required string Message { get; set; }
}

namespace TradingAssistant.Infrastructure.News;

public sealed class NewsProviderConfiguration
{
    public Guid Id { get; set; }

    public required string Provider { get; set; }

    public required string SourceUrl { get; set; }

    public required string IntegrationType { get; set; }

    public int PollIntervalSeconds { get; set; }

    public bool IsEnabled { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? NextRunAt { get; set; }

    public DateTimeOffset? LastRunAt { get; set; }

    public DateTimeOffset? LastSuccessfulRunAt { get; set; }

    public DateTimeOffset? LastWorkerHeartbeatAt { get; set; }

    public DateTimeOffset? LastArticleAt { get; set; }

    public string? LastError { get; set; }
}

public sealed class NewsArticleEntity
{
    public long Id { get; set; }

    public required string Provider { get; set; }

    public required string Fingerprint { get; set; }

    public string? ExternalId { get; set; }

    public required string Title { get; set; }

    public string? Summary { get; set; }

    public required string Url { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public DateTimeOffset FetchedAt { get; set; }

    public required string RawData { get; set; }
}

public sealed class NewsAnalysisEntity
{
    public long Id { get; set; }

    public long NewsArticleId { get; set; }

    public required string Status { get; set; }

    public string? Sentiment { get; set; }

    public string? Impact { get; set; }

    public string? AnalysisJson { get; set; }

    public string? LastError { get; set; }

    public int AttemptCount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }
}

public sealed class NewsServiceLog
{
    public long Id { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public string? Provider { get; set; }

    public required string Level { get; set; }

    public required string Event { get; set; }

    public required string Message { get; set; }
}

namespace TradingAssistant.Application.News;

public sealed record NewsArticle(
    string Provider,
    string? ExternalId,
    string Title,
    string? Summary,
    string Url,
    DateTimeOffset? PublishedAt,
    DateTimeOffset FetchedAt,
    string RawData);

public sealed record NewsProviderSource(
    string Provider,
    string SourceUrl,
    string IntegrationType);

public interface INewsProviderAdapter
{
    string ProviderName { get; }

    bool IsSourceUrlAllowed(Uri sourceUrl);

    Task<IReadOnlyList<NewsArticle>> FetchAsync(
        NewsProviderSource source,
        CancellationToken cancellationToken);
}

public interface INewsIngestionService
{
    Task<int> IngestAsync(
        NewsProviderSource source,
        CancellationToken cancellationToken);
}

using System.Security.Cryptography;
using System.Text;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TradingAssistant.Application.News;
using TradingAssistant.Infrastructure.Identity;

namespace TradingAssistant.Infrastructure.News;

public sealed class NewsIngestionService(
    TradingAssistantDbContext dbContext,
    IEnumerable<INewsProviderAdapter> adapters,
    ILogger<NewsIngestionService> logger) : INewsIngestionService
{
    private readonly IReadOnlyDictionary<string, INewsProviderAdapter> _adapters =
        adapters.ToDictionary(adapter => adapter.ProviderName, StringComparer.OrdinalIgnoreCase);

    public async Task<int> IngestAsync(
        NewsProviderSource source,
        CancellationToken cancellationToken)
    {
        if (!_adapters.TryGetValue(source.Provider, out var adapter)
            || !Uri.TryCreate(source.SourceUrl, UriKind.Absolute, out var sourceUri)
            || !adapter.IsSourceUrlAllowed(sourceUri))
        {
            throw new InvalidOperationException("The configured news provider or source URL is not supported.");
        }

        var articles = await adapter.FetchAsync(source, cancellationToken);
        var inserted = 0;
        foreach (var article in articles)
        {
            if (!IsValidArticle(article, source.Provider, adapter))
            {
                logger.LogWarning("Ignored a malformed article from {Provider}.", source.Provider);
                continue;
            }

            var fingerprint = Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(NormalizeUrl(article.Url))));
            var exists = await dbContext.NewsArticles.AnyAsync(
                item => item.Provider == source.Provider && item.Fingerprint == fingerprint,
                cancellationToken);
            if (exists)
            {
                continue;
            }

            var fetchedAt = article.FetchedAt == default
                ? DateTimeOffset.UtcNow
                : article.FetchedAt.ToUniversalTime();
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            var entity = new NewsArticleEntity
            {
                Provider = source.Provider,
                Fingerprint = fingerprint,
                ExternalId = article.ExternalId,
                Title = article.Title.Trim(),
                Summary = article.Summary?.Trim(),
                Url = article.Url,
                PublishedAt = article.PublishedAt?.ToUniversalTime(),
                FetchedAt = fetchedAt,
                RawData = article.RawData
            };
            dbContext.NewsArticles.Add(entity);
            await dbContext.SaveChangesAsync(cancellationToken);
            dbContext.NewsAnalyses.Add(new NewsAnalysisEntity
            {
                NewsArticleId = entity.Id,
                Status = "Pending",
                CreatedAt = fetchedAt,
                UpdatedAt = fetchedAt,
                NextAttemptAt = fetchedAt
            });
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            inserted++;
        }

        logger.LogInformation(
            "Fetched {ArticleCount} articles from {Provider}; stored {InsertedCount} new articles.",
            articles.Count,
            source.Provider,
            inserted);
        return inserted;
    }

    private static bool IsValidArticle(
        NewsArticle article,
        string provider,
        INewsProviderAdapter adapter) =>
        string.Equals(article.Provider, provider, StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(article.Title)
        && article.Title.Length <= 500
        && (article.Summary is null || article.Summary.Length <= 4000)
        && (article.ExternalId is null || article.ExternalId.Length <= 200)
        && !string.IsNullOrEmpty(article.RawData)
        && article.RawData.Length <= 200_000
        && Uri.TryCreate(article.Url, UriKind.Absolute, out var url)
        && url.Scheme == Uri.UriSchemeHttps
        && adapter.IsSourceUrlAllowed(url)
        && article.Url.Length <= 2048;

    private static string NormalizeUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? uri.GetLeftPart(UriPartial.Path).TrimEnd('/')
            : url.Trim();
}

public sealed class NewsImpactAnalysisClient(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration)
{
    public async Task<NewsImpactAnalysisResult> AnalyzeAsync(
        NewsArticleEntity article,
        CancellationToken cancellationToken)
    {
        var endpoint = configuration["NewsAnalysis:Endpoint"];
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var endpointUri)
            || endpointUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                "Configure NewsAnalysis:Endpoint as an HTTPS internal analysis API URL.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, endpointUri)
        {
            Content = System.Net.Http.Json.JsonContent.Create(new
            {
                article.Provider,
                article.Title,
                article.Summary,
                article.Url,
                article.PublishedAt,
                article.RawData
            })
        };
        // Add internal-service authentication here when the analysis API requires it.
        var token = configuration["NewsAnalysis:BearerToken"];
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await httpClientFactory.CreateClient("NewsAnalysis")
            .SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<NewsImpactAnalysisResult>(
            cancellationToken: cancellationToken);
        return result ?? throw new InvalidDataException("The news analysis API returned an empty response.");
    }
}

public sealed record NewsImpactAnalysisResult(
    string Sentiment,
    string Impact,
    System.Text.Json.JsonElement Analysis);

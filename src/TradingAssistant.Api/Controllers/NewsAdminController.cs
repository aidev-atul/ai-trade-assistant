using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TradingAssistant.Application.News;
using TradingAssistant.Infrastructure.Identity;
using TradingAssistant.Infrastructure.News;

namespace TradingAssistant.Api.Controllers;

[ApiController]
[Route("api/news/admin")]
[Authorize(Policy = "MarketDataAdmin")]
public sealed class NewsAdminController(
    TradingAssistantDbContext dbContext,
    IEnumerable<INewsProviderAdapter> adapters) : ControllerBase
{
    [HttpGet("overview")]
    public async Task<ActionResult<NewsOverviewResponse>> GetOverview(CancellationToken cancellationToken)
    {
        var articleCount = await dbContext.NewsArticles.LongCountAsync(cancellationToken);
        var analysisCount = await dbContext.NewsAnalyses.LongCountAsync(cancellationToken);
        var providerCount = await dbContext.NewsProviders.LongCountAsync(cancellationToken);
        var logCount = await dbContext.NewsServiceLogs.LongCountAsync(cancellationToken);
        var hourCutoff = DateTimeOffset.UtcNow.AddHours(-1);
        var recentArticles = dbContext.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
            ? (await dbContext.NewsArticles.AsNoTracking()
                .Select(article => article.FetchedAt)
                .ToListAsync(cancellationToken))
                .LongCount(fetchedAt => fetchedAt >= hourCutoff)
            : await dbContext.NewsArticles.LongCountAsync(
                item => item.FetchedAt >= hourCutoff,
                cancellationToken);
        var providers = await dbContext.NewsProviders.AsNoTracking().ToListAsync(cancellationToken);
        var runningProviders = providers.Count(provider =>
            provider.IsEnabled
            && provider.LastError is null
            && provider.LastWorkerHeartbeatAt >= DateTimeOffset.UtcNow.AddMinutes(-1));

        return Ok(new NewsOverviewResponse(
            4,
            articleCount + analysisCount + providerCount + logCount,
            articleCount,
            analysisCount,
            providerCount,
            logCount,
            recentArticles,
            providers.Count(provider => provider.IsEnabled),
            runningProviders));
    }

    [HttpGet("providers")]
    public async Task<ActionResult<IReadOnlyList<NewsProviderResponse>>> GetProviders(
        CancellationToken cancellationToken)
    {
        var providers = await dbContext.NewsProviders
            .AsNoTracking()
            .OrderBy(provider => provider.Provider)
            .ToListAsync(cancellationToken);
        return Ok(providers.Select(ToResponse).ToArray());
    }

    [HttpPut("providers/{providerName}")]
    public async Task<ActionResult<NewsProviderResponse>> SaveProvider(
        string providerName,
        SaveNewsProviderRequest request,
        CancellationToken cancellationToken)
    {
        var adapter = adapters.FirstOrDefault(item =>
            item.ProviderName.Equals(providerName, StringComparison.OrdinalIgnoreCase));
        if (adapter is null
            || string.IsNullOrWhiteSpace(request.SourceUrl)
            || request.SourceUrl.Length > 2048
            || !Uri.TryCreate(request.SourceUrl, UriKind.Absolute, out var sourceUri)
            || !adapter.IsSourceUrlAllowed(sourceUri)
            || !string.IsNullOrEmpty(sourceUri.Query)
            || !string.IsNullOrEmpty(sourceUri.Fragment)
            || string.IsNullOrWhiteSpace(request.IntegrationType)
            || !request.IntegrationType.Equals("Website", StringComparison.OrdinalIgnoreCase)
                && !request.IntegrationType.Equals("Api", StringComparison.OrdinalIgnoreCase)
            || request.PollIntervalSeconds is < 60 or > 86_400)
        {
            return BadRequest(new
            {
                message = "Use a supported provider, its HTTPS website URL without query/fragment, Website or Api integration, and a poll interval from 60 to 86400 seconds."
            });
        }

        var provider = await dbContext.NewsProviders.SingleOrDefaultAsync(
            item => item.Provider == adapter.ProviderName,
            cancellationToken);
        if (provider is null)
        {
            provider = new NewsProviderConfiguration
            {
                Id = Guid.NewGuid(),
                Provider = adapter.ProviderName,
                SourceUrl = sourceUri.AbsoluteUri,
                IntegrationType = request.IntegrationType.Equals("Api", StringComparison.OrdinalIgnoreCase)
                    ? "Api"
                    : "Website",
                PollIntervalSeconds = request.PollIntervalSeconds,
                IsEnabled = request.IsEnabled,
                UpdatedAt = DateTimeOffset.UtcNow,
                NextRunAt = request.IsEnabled ? DateTimeOffset.UtcNow : null
            };
            dbContext.NewsProviders.Add(provider);
        }
        else
        {
            provider.SourceUrl = sourceUri.AbsoluteUri;
            provider.IntegrationType = request.IntegrationType.Equals("Api", StringComparison.OrdinalIgnoreCase)
                ? "Api"
                : "Website";
            provider.PollIntervalSeconds = request.PollIntervalSeconds;
            provider.IsEnabled = request.IsEnabled;
            provider.UpdatedAt = DateTimeOffset.UtcNow;
            provider.NextRunAt = request.IsEnabled ? DateTimeOffset.UtcNow : null;
            provider.LastError = null;
        }

        dbContext.NewsServiceLogs.Add(NewLog(
            adapter.ProviderName,
            "Information",
            "provider_configuration_updated",
            "Provider URL and polling configuration were updated."));
        await dbContext.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(provider));
    }

    [HttpPost("providers/{providerName}/run")]
    public async Task<IActionResult> RunProvider(string providerName, CancellationToken cancellationToken)
    {
        var provider = await FindProviderAsync(providerName, cancellationToken);
        if (provider is null)
        {
            return NotFound();
        }

        provider.IsEnabled = true;
        provider.NextRunAt = DateTimeOffset.UtcNow;
        provider.LastError = null;
        provider.UpdatedAt = DateTimeOffset.UtcNow;
        dbContext.NewsServiceLogs.Add(NewLog(
            provider.Provider,
            "Information",
            "manual_run_requested",
            "A manual provider fetch was requested."));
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
        provider.NextRunAt = null;
        provider.UpdatedAt = DateTimeOffset.UtcNow;
        dbContext.NewsServiceLogs.Add(NewLog(
            provider.Provider,
            "Information",
            "provider_stop_requested",
            "Provider polling was stopped."));
        await dbContext.SaveChangesAsync(cancellationToken);
        return Accepted();
    }

    [HttpGet("logs")]
    public async Task<ActionResult<IReadOnlyList<NewsServiceLogResponse>>> GetLogs(
        [FromQuery] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 500);
        var logQuery = dbContext.NewsServiceLogs.AsNoTracking();
        var sqliteStore = dbContext.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite";
        var logEntities = sqliteStore
            ? await logQuery.OrderByDescending(log => log.Id).Take(safeLimit).ToListAsync(cancellationToken)
            : await logQuery.OrderByDescending(log => log.OccurredAt)
                .Take(safeLimit)
                .ToListAsync(cancellationToken);
        var logs = logEntities
            .OrderByDescending(log => log.OccurredAt)
            .Select(log => new NewsServiceLogResponse(
                log.Id,
                log.OccurredAt,
                log.Provider,
                log.Level,
                log.Event,
                log.Message))
            .ToList();
        return Ok(logs);
    }

    private Task<NewsProviderConfiguration?> FindProviderAsync(
        string providerName,
        CancellationToken cancellationToken)
    {
        var adapter = adapters.FirstOrDefault(item =>
            item.ProviderName.Equals(providerName, StringComparison.OrdinalIgnoreCase));
        return adapter is null
            ? Task.FromResult<NewsProviderConfiguration?>(null)
            : dbContext.NewsProviders.SingleOrDefaultAsync(
                item => item.Provider == adapter.ProviderName,
                cancellationToken);
    }

    private static NewsProviderResponse ToResponse(NewsProviderConfiguration provider)
    {
        var running = provider.IsEnabled
            && provider.LastError is null
            && provider.LastWorkerHeartbeatAt >= DateTimeOffset.UtcNow.AddMinutes(-1);
        return new NewsProviderResponse(
            provider.Id,
            provider.Provider,
            provider.SourceUrl,
            provider.IntegrationType,
            provider.PollIntervalSeconds,
            provider.IsEnabled,
            !provider.IsEnabled ? "Stopped" : provider.LastError is not null ? "Error" : running ? "Running" : "Starting",
            provider.LastRunAt,
            provider.LastSuccessfulRunAt,
            provider.LastArticleAt,
            provider.LastError);
    }

    private static NewsServiceLog NewLog(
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
}

[ApiController]
[Route("api/news")]
[Authorize]
public sealed class NewsReadController(TradingAssistantDbContext dbContext) : ControllerBase
{
    [HttpGet("articles")]
    public async Task<ActionResult<IReadOnlyList<NewsArticleResponse>>> GetArticles(
        [FromQuery] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 500);
        var articleQuery = dbContext.NewsArticles.AsNoTracking();
        var sqliteStore = dbContext.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite";
        var articleEntities = sqliteStore
            ? await articleQuery.OrderByDescending(article => article.Id)
                .Take(safeLimit)
                .ToListAsync(cancellationToken)
            : await articleQuery.OrderByDescending(article => article.PublishedAt ?? article.FetchedAt)
                .Take(safeLimit)
                .ToListAsync(cancellationToken);
        var articles = articleEntities
            .OrderByDescending(article => article.PublishedAt ?? article.FetchedAt)
            .Select(article => new NewsArticleResponse(
                article.Id,
                article.Provider,
                article.ExternalId,
                article.Title,
                article.Summary,
                article.Url,
                article.PublishedAt,
                article.FetchedAt))
            .ToList();
        return Ok(articles);
    }
}

public sealed record SaveNewsProviderRequest(
    string SourceUrl,
    string IntegrationType,
    int PollIntervalSeconds,
    bool IsEnabled);

public sealed record NewsOverviewResponse(
    int TableCount,
    long TotalRows,
    long ArticleCount,
    long AnalysisCount,
    long ProviderCount,
    long LogCount,
    long ArticlesLastHour,
    int EnabledProviderCount,
    int RunningProviderCount);

public sealed record NewsProviderResponse(
    Guid Id,
    string Provider,
    string SourceUrl,
    string IntegrationType,
    int PollIntervalSeconds,
    bool IsEnabled,
    string Status,
    DateTimeOffset? LastRunAt,
    DateTimeOffset? LastSuccessfulRunAt,
    DateTimeOffset? LastArticleAt,
    string? LastError);

public sealed record NewsServiceLogResponse(
    long Id,
    DateTimeOffset OccurredAt,
    string? Provider,
    string Level,
    string Event,
    string Message);

public sealed record NewsArticleResponse(
    long Id,
    string Provider,
    string? ExternalId,
    string Title,
    string? Summary,
    string Url,
    DateTimeOffset? PublishedAt,
    DateTimeOffset FetchedAt);

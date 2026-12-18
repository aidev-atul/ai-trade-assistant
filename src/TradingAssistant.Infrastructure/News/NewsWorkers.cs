using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TradingAssistant.Application.News;
using TradingAssistant.Infrastructure.Identity;

namespace TradingAssistant.Infrastructure.News;

public sealed class NewsIngestionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<NewsIngestionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessDueProvidersAsync(stoppingToken);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "News provider reconciliation failed.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task ProcessDueProvidersAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>();
        var now = DateTimeOffset.UtcNow;
        var providers = await dbContext.NewsProviders
            .Where(provider => provider.IsEnabled)
            .ToListAsync(cancellationToken);

        foreach (var provider in providers)
        {
            if (provider.LastWorkerHeartbeatAt is null
                || provider.LastWorkerHeartbeatAt < now.AddSeconds(-30))
            {
                provider.LastWorkerHeartbeatAt = now;
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            if (provider.NextRunAt is not null && provider.NextRunAt > now)
            {
                continue;
            }

            var providerId = provider.Id;
            var source = new NewsProviderSource(
                provider.Provider,
                provider.SourceUrl,
                provider.IntegrationType);
            provider.LastRunAt = now;
            provider.NextRunAt = now.AddSeconds(provider.PollIntervalSeconds);
            await dbContext.SaveChangesAsync(cancellationToken);

            await using var runScope = scopeFactory.CreateAsyncScope();
            var runContext = runScope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>();
            try
            {
                var ingestion = runScope.ServiceProvider.GetRequiredService<INewsIngestionService>();
                var inserted = await ingestion.IngestAsync(source, cancellationToken);
                var current = await runContext.NewsProviders.SingleAsync(
                    item => item.Id == providerId,
                    cancellationToken);
                current.LastSuccessfulRunAt = DateTimeOffset.UtcNow;
                current.LastArticleAt = inserted > 0 ? DateTimeOffset.UtcNow : current.LastArticleAt;
                current.LastError = null;
                runContext.NewsServiceLogs.Add(NewLog(
                    current.Provider,
                    "Information",
                    "provider_fetch_completed",
                    $"Provider fetch completed; {inserted} new article(s) stored."));
                await runContext.SaveChangesAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError(
                    exception,
                    "News provider fetch failed for {Provider}.",
                    source.Provider);
                var current = await runContext.NewsProviders.SingleAsync(
                    item => item.Id == providerId,
                    cancellationToken);
                current.LastError = $"Provider fetch failed ({exception.GetType().Name}).";
                current.NextRunAt = DateTimeOffset.UtcNow.AddSeconds(
                    Math.Max(current.PollIntervalSeconds, 60));
                runContext.NewsServiceLogs.Add(NewLog(
                    current.Provider,
                    "Error",
                    "provider_fetch_failed",
                    current.LastError));
                await runContext.SaveChangesAsync(cancellationToken);
            }
        }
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

public sealed class NewsImpactAnalysisWorker(
    IServiceScopeFactory scopeFactory,
    NewsImpactAnalysisClient analysisClient,
    ILogger<NewsImpactAnalysisWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var analyzed = await AnalyzeNextAsync(stoppingToken);
                if (!analyzed)
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "News impact analysis queue processing failed.");
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
        }
    }

    private async Task<bool> AnalyzeNextAsync(CancellationToken cancellationToken)
    {
        NewsAnalysisEntity? analysis;
        NewsArticleEntity? article;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>();
            var now = DateTimeOffset.UtcNow;
            analysis = await dbContext.NewsAnalyses
                .Where(item => item.Status == "Pending"
                    || item.Status == "Failed" && (item.NextAttemptAt == null || item.NextAttemptAt <= now)
                    || item.Status == "Running" && item.UpdatedAt < now.AddMinutes(-10))
                .OrderBy(item => item.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);
            if (analysis is null)
            {
                return false;
            }

            analysis.Status = "Running";
            analysis.AttemptCount++;
            analysis.UpdatedAt = now;
            analysis.LastError = null;
            article = await dbContext.NewsArticles
                .AsNoTracking()
                .SingleAsync(item => item.Id == analysis.NewsArticleId, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        try
        {
            var result = await analysisClient.AnalyzeAsync(article!, cancellationToken);
            if (string.IsNullOrWhiteSpace(result.Sentiment)
                || result.Sentiment.Length > 32
                || string.IsNullOrWhiteSpace(result.Impact)
                || result.Impact.Length > 32
                || result.Analysis.ValueKind == JsonValueKind.Undefined)
            {
                throw new InvalidDataException("The news analysis API returned an invalid result.");
            }

            await using var scope = scopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>();
            var current = await dbContext.NewsAnalyses.SingleAsync(
                item => item.Id == analysis!.Id,
                cancellationToken);
            current.Status = "Completed";
            current.Sentiment = result.Sentiment;
            current.Impact = result.Impact;
            current.AnalysisJson = result.Analysis.GetRawText();
            current.UpdatedAt = DateTimeOffset.UtcNow;
            current.NextAttemptAt = null;
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "News analysis failed for article {ArticleId}.", article!.Id);
            await using var scope = scopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>();
            var current = await dbContext.NewsAnalyses.SingleAsync(
                item => item.Id == analysis!.Id,
                cancellationToken);
            current.Status = "Failed";
            current.LastError = $"Analysis failed ({exception.GetType().Name}).";
            current.UpdatedAt = DateTimeOffset.UtcNow;
            current.NextAttemptAt = DateTimeOffset.UtcNow.AddMinutes(
                Math.Min(current.AttemptCount * 5, 60));
            dbContext.NewsServiceLogs.Add(new NewsServiceLog
            {
                OccurredAt = DateTimeOffset.UtcNow,
                Provider = article!.Provider,
                Level = "Error",
                Event = "analysis_failed",
                Message = current.LastError
            });
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
    }
}

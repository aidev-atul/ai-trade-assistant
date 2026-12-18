using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TradingAssistant.Application.News;
using TradingAssistant.Api.Controllers;
using TradingAssistant.Infrastructure.Identity;
using TradingAssistant.Infrastructure.News;
using TradingAssistant.Infrastructure.News.Adapters;

namespace TradingAssistant.Api.Tests;

public sealed class NewsTests
{
    [Fact]
    public async Task Moneywise_adapter_normalizes_article_metadata_and_rejects_untrusted_hosts()
    {
        const string page = """
            <article>
              <a href="/news/market-update">Market rally follows strong company earnings</a>
              <p>Major shares moved higher in early trading.</p>
              <time datetime="2026-12-17T10:15:00Z">Today</time>
            </article>
            """;
        var adapter = new MoneywiseNewsAdapter(
            new StubHttpClientFactory(page),
            NullLogger<MoneywiseNewsAdapter>.Instance);

        var articles = await adapter.FetchAsync(
            new NewsProviderSource("Moneywise", "https://www.moneywise.com/news/", "Website"),
            CancellationToken.None);

        var article = Assert.Single(articles);
        Assert.Equal("Moneywise", article.Provider);
        Assert.Equal("Market rally follows strong company earnings", article.Title);
        Assert.Equal("Major shares moved higher in early trading.", article.Summary);
        Assert.Equal("https://www.moneywise.com/news/market-update", article.Url);
        Assert.Equal(DateTimeOffset.Parse("2026-12-17T10:15:00Z"), article.PublishedAt);
        Assert.Contains("<article>", article.RawData, StringComparison.Ordinal);
        Assert.False(adapter.IsSourceUrlAllowed(new Uri("http://www.moneywise.com/news/")));
        Assert.False(adapter.IsSourceUrlAllowed(new Uri("https://moneywise.com.attacker.test/news/")));
    }

    [Fact]
    public async Task Provider_api_mode_parses_common_json_contract_and_skips_malformed_items()
    {
        const string json = """
            {"articles":[
              {"id":"story-1","title":"ET Now markets report with important developments","url":"/markets/story","description":"Market summary","publishedAt":"2026-12-17T10:00:00Z"},
              {"title":"Invalid link","url":"https://attacker.test/story"}
            ]}
            """;
        var adapter = new EtnowNewsAdapter(
            new StubHttpClientFactory(json, "application/json"),
            NullLogger<EtnowNewsAdapter>.Instance);

        var articles = await adapter.FetchAsync(
            new NewsProviderSource("ETnow", "https://www.etnownews.com/api/news", "Api"),
            CancellationToken.None);

        var article = Assert.Single(articles);
        Assert.Equal("story-1", article.ExternalId);
        Assert.Equal("https://www.etnownews.com/markets/story", article.Url);
        Assert.Equal("Market summary", article.Summary);
    }

    [Fact]
    public async Task Ingestion_deduplicates_by_article_url_and_queues_one_analysis()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<TradingAssistantDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var dbContext = new TradingAssistantDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();
        var article = new NewsArticle(
            "Moneywise",
            "external-1",
            "Market rally follows strong company earnings",
            "Shares moved higher.",
            "https://www.moneywise.com/news/market-update",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            "<article>raw listing</article>");
        var ingestion = new NewsIngestionService(
            dbContext,
            [new StubNewsAdapter(article)],
            NullLogger<NewsIngestionService>.Instance);
        var source = new NewsProviderSource("Moneywise", "https://www.moneywise.com/news/", "Website");

        Assert.Equal(1, await ingestion.IngestAsync(source, CancellationToken.None));
        Assert.Equal(0, await ingestion.IngestAsync(source, CancellationToken.None));

        var storedArticle = await dbContext.NewsArticles.SingleAsync();
        var queuedAnalysis = await dbContext.NewsAnalyses.SingleAsync();
        Assert.Equal("Pending", queuedAnalysis.Status);
        Assert.Equal(storedArticle.Id, queuedAnalysis.NewsArticleId);
        Assert.Equal("<article>raw listing</article>", storedArticle.RawData);
    }

    [Fact]
    public async Task Analysis_client_posts_normalized_news_and_parses_internal_api_result()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["NewsAnalysis:Endpoint"] = "https://analysis.internal/api/analyze",
                ["NewsAnalysis:BearerToken"] = "test-token"
            })
            .Build();
        var client = new NewsImpactAnalysisClient(
            new StubHttpClientFactory(
                """{"sentiment":"Negative","impact":"High","analysis":{"reason":"earnings warning"}}""",
                "application/json"),
            configuration);
        var article = new NewsArticleEntity
        {
            Provider = "Moneywise",
            Fingerprint = "fingerprint",
            Title = "Company issues earnings warning",
            Url = "https://www.moneywise.com/news/earnings",
            FetchedAt = DateTimeOffset.UtcNow,
            RawData = "<article>source text</article>"
        };

        var result = await client.AnalyzeAsync(article, CancellationToken.None);

        Assert.Equal("Negative", result.Sentiment);
        Assert.Equal("High", result.Impact);
        Assert.Equal("earnings warning", result.Analysis.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Configured_admin_can_manage_sources_and_see_news_operations()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var anonymousResponse = await client.GetAsync("/api/news/admin/overview");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);
        using var csrfResponse = await client.GetAsync("/api/auth/csrf");
        var csrf = await csrfResponse.Content.ReadFromJsonAsync<CsrfResponse>();
        using var registerRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = JsonContent.Create(new
            {
                email = "news-admin@example.test",
                password = "MarketPass!2026"
            })
        };
        registerRequest.Headers.Add("X-CSRF-TOKEN", csrf!.Token);
        using var registration = await client.SendAsync(registerRequest);
        var account = await registration.Content.ReadFromJsonAsync<AuthResponse>();
        factory.Services.GetRequiredService<IConfiguration>()["MarketData:AdminUserIds:0"] = account!.User.Id;

        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new
            {
                email = "news-admin@example.test",
                password = "MarketPass!2026"
            })
        };
        loginRequest.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        using var loginResponse = await client.SendAsync(loginRequest);
        var session = await loginResponse.Content.ReadFromJsonAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", session!.AccessToken);

        using var invalidResponse = await client.PutAsJsonAsync(
            "/api/news/admin/providers/Moneywise",
            new
            {
                sourceUrl = "http://127.0.0.1/admin",
                integrationType = "Website",
                pollIntervalSeconds = 300,
                isEnabled = true
            });
        Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);

        using var saveResponse = await client.PutAsJsonAsync(
            "/api/news/admin/providers/Moneywise",
            new
            {
                sourceUrl = "https://www.moneywise.com/news/",
                integrationType = "Website",
                pollIntervalSeconds = 300,
                isEnabled = true
            });
        Assert.Equal(HttpStatusCode.OK, saveResponse.StatusCode);

        using var runResponse = await client.PostAsync("/api/news/admin/providers/Moneywise/run", null);
        Assert.Equal(HttpStatusCode.Accepted, runResponse.StatusCode);
        using var stopResponse = await client.PostAsync("/api/news/admin/providers/Moneywise/stop", null);
        Assert.Equal(HttpStatusCode.Accepted, stopResponse.StatusCode);
        using var overviewResponse = await client.GetAsync("/api/news/admin/overview");
        var overview = await overviewResponse.Content.ReadFromJsonAsync<NewsOverviewResponse>();
        using var providersResponse = await client.GetAsync("/api/news/admin/providers");
        var providers = await providersResponse.Content.ReadFromJsonAsync<NewsProviderResponse[]>();
        using var logsResponse = await client.GetAsync("/api/news/admin/logs");
        Assert.True(
            logsResponse.IsSuccessStatusCode,
            $"News logs request failed with {(int)logsResponse.StatusCode}: {await logsResponse.Content.ReadAsStringAsync()}");
        var logs = await logsResponse.Content.ReadFromJsonAsync<NewsServiceLogResponse[]>();
        using var articlesResponse = await client.GetAsync("/api/news/articles");
        var articles = await articlesResponse.Content.ReadFromJsonAsync<NewsArticleResponse[]>();

        Assert.Equal(HttpStatusCode.OK, overviewResponse.StatusCode);
        Assert.Equal(4, overview!.TableCount);
        Assert.Equal(1, overview.ProviderCount);
        var savedProvider = Assert.Single(providers!);
        Assert.False(savedProvider.IsEnabled);
        Assert.Equal(3, logs!.Length);
        Assert.Empty(articles!);
    }

    private sealed class StubHttpClientFactory(string response, string mediaType = "text/html") : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(new StubHandler(response, mediaType), disposeHandler: true);
    }

    private sealed class StubHandler(string response, string mediaType) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response, System.Text.Encoding.UTF8, mediaType)
            });
    }

    private sealed class StubNewsAdapter(NewsArticle article) : INewsProviderAdapter
    {
        public string ProviderName => article.Provider;

        public bool IsSourceUrlAllowed(Uri sourceUrl) => sourceUrl.Host == "www.moneywise.com";

        public Task<IReadOnlyList<NewsArticle>> FetchAsync(
            NewsProviderSource source,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<NewsArticle>>([article]);
    }

    private sealed record CsrfResponse(string Token);

    private sealed record AuthResponse(string AccessToken, ProfileResponse User);

    private sealed record ProfileResponse(string Id, string Email, string? DisplayName);
}

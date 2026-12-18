using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using TradingAssistant.Application.News;

namespace TradingAssistant.Infrastructure.News.Adapters;

public abstract partial class WebsiteNewsProviderAdapter(
    IHttpClientFactory httpClientFactory,
    ILogger logger,
    string providerName,
    string allowedDomain) : INewsProviderAdapter
{
    private const int MaximumResponseCharacters = 2_000_000;

    public string ProviderName { get; } = providerName;

    public bool IsSourceUrlAllowed(Uri sourceUrl) =>
        sourceUrl.Scheme == Uri.UriSchemeHttps
        && sourceUrl.IsDefaultPort
        && string.IsNullOrEmpty(sourceUrl.UserInfo)
        && IsAllowedHost(sourceUrl.Host);

    public async Task<IReadOnlyList<NewsArticle>> FetchAsync(
        NewsProviderSource source,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(source.SourceUrl, UriKind.Absolute, out var sourceUri)
            || !IsSourceUrlAllowed(sourceUri))
        {
            throw new InvalidOperationException($"The configured {ProviderName} URL is not allowed.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, sourceUri);
        request.Headers.UserAgent.ParseAdd("TradingAssistantNewsBot/1.0 (+news ingestion)");
        // Provider authentication can be added here without changing the ingestion contract.
        using var response = await httpClientFactory.CreateClient("NewsProvider")
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        var rawContent = await ReadLimitedAsync(response.Content, cancellationToken);
        var articles = source.IntegrationType.Equals("Api", StringComparison.OrdinalIgnoreCase)
            ? ParseJson(rawContent, sourceUri)
            : ParseHtml(rawContent, sourceUri);
        logger.LogInformation(
            "Parsed {ArticleCount} {Provider} news items from host {SourceHost}.",
            articles.Count,
            ProviderName,
            sourceUri.Host);
        return articles;
    }

    private bool IsAllowedHost(string host) =>
        host.Equals(allowedDomain, StringComparison.OrdinalIgnoreCase)
        || host.EndsWith($".{allowedDomain}", StringComparison.OrdinalIgnoreCase);

    private IReadOnlyList<NewsArticle> ParseHtml(string content, Uri sourceUri)
    {
        var blocks = ArticleBlockRegex().Matches(content)
            .Select(match => match.Value)
            .ToArray();
        if (blocks.Length == 0)
        {
            blocks = AnchorRegex().Matches(content)
                .Select(match => match.Value)
                .ToArray();
        }

        var results = new List<NewsArticle>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var block in blocks)
        {
            var anchor = AnchorRegex().Match(block);
            if (!anchor.Success
                || !anchor.Groups["href"].Success
                || !Uri.TryCreate(sourceUri, WebUtility.HtmlDecode(anchor.Groups["href"].Value), out var articleUri)
                || !IsSourceUrlAllowed(articleUri)
                || articleUri.GetLeftPart(UriPartial.Path).Equals(
                    sourceUri.GetLeftPart(UriPartial.Path),
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var title = CleanText(anchor.Groups["text"].Value);
            if (title.Length is < 8 or > 500 || !seenUrls.Add(articleUri.AbsoluteUri))
            {
                continue;
            }

            var summaryMatch = ParagraphRegex().Match(block);
            var timeMatch = TimeRegex().Match(block);
            DateTimeOffset? publishedAt = null;
            if (timeMatch.Success
                && DateTimeOffset.TryParse(
                    timeMatch.Groups["datetime"].Value,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out var parsedTime))
            {
                publishedAt = parsedTime.ToUniversalTime();
            }

            results.Add(new NewsArticle(
                ProviderName,
                null,
                title,
                summaryMatch.Success ? CleanText(summaryMatch.Groups["text"].Value) : null,
                articleUri.AbsoluteUri,
                publishedAt,
                DateTimeOffset.UtcNow,
                block.Length <= 200_000 ? block : block[..200_000]));
        }

        if (results.Count == 0)
        {
            logger.LogWarning("No valid news items were found on {Provider} page at host {SourceHost}.", ProviderName, sourceUri.Host);
        }
        return results;
    }

    private IReadOnlyList<NewsArticle> ParseJson(string content, Uri sourceUri)
    {
        using var document = JsonDocument.Parse(content);
        var items = document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement
            : TryGetArray(document.RootElement, "articles", out var articles)
                ? articles
                : TryGetArray(document.RootElement, "data", out var data)
                    ? data
                    : default;
        if (items.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"The {ProviderName} API response did not contain an article array.");
        }

        var results = new List<NewsArticle>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !TryGetString(item, "title", out var title)
                || !TryGetString(item, "url", out var urlText)
                || !Uri.TryCreate(sourceUri, urlText, out var articleUri)
                || !IsSourceUrlAllowed(articleUri))
            {
                logger.LogWarning("Ignored a malformed {Provider} API article.", ProviderName);
                continue;
            }

            TryGetString(item, "publishedAt", out var publishedText);
            DateTimeOffset? publishedAt = DateTimeOffset.TryParse(
                publishedText,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var parsedTime)
                    ? parsedTime.ToUniversalTime()
                    : null;
            TryGetString(item, "description", out var summary);
            TryGetString(item, "id", out var externalId);
            results.Add(new NewsArticle(
                ProviderName,
                string.IsNullOrWhiteSpace(externalId) ? null : externalId,
                title,
                string.IsNullOrWhiteSpace(summary) ? null : summary,
                articleUri.AbsoluteUri,
                publishedAt,
                DateTimeOffset.UtcNow,
                item.GetRawText()));
        }

        return results;
    }

    private static bool TryGetArray(JsonElement element, string propertyName, out JsonElement value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName, out value)
            && value.ValueKind == JsonValueKind.Array;
    }

    private static bool TryGetString(JsonElement element, string propertyName, out string value)
    {
        value = string.Empty;
        if (!element.TryGetProperty(propertyName, out var property)
            || property.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return false;
        }

        value = property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? string.Empty
            : property.ToString();
        return !string.IsNullOrWhiteSpace(value);
    }

    private static string CleanText(string html) =>
        WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]*>", " "))
            .Replace('\u00a0', ' ')
            .Trim();

    private static async Task<string> ReadLimitedAsync(
        HttpContent content,
        CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var buffer = new char[8192];
        var builder = new System.Text.StringBuilder();
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0)
            {
                return builder.ToString();
            }
            if (builder.Length + read > MaximumResponseCharacters)
            {
                throw new InvalidDataException("The news provider response exceeded the maximum supported size.");
            }
            builder.Append(buffer, 0, read);
        }
    }

    [GeneratedRegex(@"(?is)<article\b[^>]*>.*?</article>")]
    private static partial Regex ArticleBlockRegex();

    [GeneratedRegex(@"(?is)<a\b[^>]*href\s*=\s*['""](?<href>[^'""]+)['""][^>]*>(?<text>.*?)</a>")]
    private static partial Regex AnchorRegex();

    [GeneratedRegex(@"(?is)<p\b[^>]*>(?<text>.*?)</p>")]
    private static partial Regex ParagraphRegex();

    [GeneratedRegex(@"(?is)<time\b[^>]*datetime\s*=\s*['""](?<datetime>[^'""]+)['""][^>]*>")]
    private static partial Regex TimeRegex();
}

public sealed class MoneywiseNewsAdapter(
    IHttpClientFactory httpClientFactory,
    ILogger<MoneywiseNewsAdapter> logger)
    : WebsiteNewsProviderAdapter(httpClientFactory, logger, "Moneywise", "moneywise.com");

public sealed class EtnowNewsAdapter(
    IHttpClientFactory httpClientFactory,
    ILogger<EtnowNewsAdapter> logger)
    : WebsiteNewsProviderAdapter(httpClientFactory, logger, "ETnow", "etnownews.com");

using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TradingAssistant.Application.News;
using TradingAssistant.Infrastructure.News.Adapters;

namespace TradingAssistant.Infrastructure.News;

public static class NewsRegistration
{
    public static IServiceCollection AddNewsIngestion(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddHttpClient("NewsProvider", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/json");
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        });
        services.AddHttpClient("NewsAnalysis", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(45);
        });
        services.AddScoped<INewsIngestionService, NewsIngestionService>();
        services.AddSingleton<NewsImpactAnalysisClient>();
        services.AddSingleton<INewsProviderAdapter, MoneywiseNewsAdapter>();
        services.AddSingleton<INewsProviderAdapter, EtnowNewsAdapter>();
        return services;
    }

    public static IServiceCollection AddNewsWorkers(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddHostedService<NewsIngestionWorker>();
        if (!string.IsNullOrWhiteSpace(configuration["NewsAnalysis:Endpoint"]))
        {
            services.AddHostedService<NewsImpactAnalysisWorker>();
        }
        return services;
    }
}

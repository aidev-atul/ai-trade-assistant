using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TradingAssistant.Application.MarketData;
using TradingAssistant.Infrastructure.MarketData.Adapters;

namespace TradingAssistant.Infrastructure.MarketData;

public static class MarketDataRegistration
{
    public static IServiceCollection AddMarketData(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var dataProtection = services.AddDataProtection().SetApplicationName("TradingAssistant");
        var keyRingPath = configuration["DataProtection:KeyRingPath"];
        if (!string.IsNullOrWhiteSpace(keyRingPath))
        {
            Directory.CreateDirectory(keyRingPath);
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyRingPath));
        }
        services.AddHttpClient("Binance", client =>
        {
            client.BaseAddress = new Uri("https://api.binance.com/");
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton<IProviderCredentialProtector, ProviderCredentialProtector>();
        services.AddScoped<ITickRepository, TickRepository>();
        services.AddScoped<ICandleRepository, CandleRepository>();
        services.AddScoped<IMarketDataIngestionService, MarketDataIngestionService>();
        services.AddScoped<ICandleAggregationService, CandleAggregationService>();
        services.AddSingleton<IMarketDataAdapter, BinanceMarketDataAdapter>();
        services.AddSingleton<IMarketDataAdapter, ZerodhaMarketDataAdapter>();
        services.AddSingleton<IMarketDataAdapter, GenericWebhookMarketDataAdapter>();
        return services;
    }

    public static IServiceCollection AddMarketDataWorkers(this IServiceCollection services)
    {
        services.AddHostedService<MarketDataStreamingWorker>();
        services.AddHostedService<CandleAggregationWorker>();
        return services;
    }
}

public interface IProviderCredentialProtector
{
    string Protect(string credentials);

    string Unprotect(string protectedCredentials);
}

public sealed class ProviderCredentialProtector(IDataProtectionProvider provider)
    : IProviderCredentialProtector
{
    private readonly IDataProtector _protector =
        provider.CreateProtector("TradingAssistant.MarketData.ProviderCredentials.v1");

    public string Protect(string credentials) => _protector.Protect(credentials);

    public string Unprotect(string protectedCredentials) => _protector.Unprotect(protectedCredentials);
}

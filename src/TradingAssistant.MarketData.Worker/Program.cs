using Microsoft.Extensions.Hosting;
using TradingAssistant.Infrastructure.Identity;
using TradingAssistant.Infrastructure.MarketData;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddTradingAssistantDatabase(builder.Configuration);
builder.Services.AddMarketData(builder.Configuration);
builder.Services.AddMarketDataWorkers();

await builder.Build().RunAsync();

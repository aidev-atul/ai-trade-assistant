using TradingAssistant.Infrastructure.Identity;
using TradingAssistant.Infrastructure.News;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddTradingAssistantDatabase(builder.Configuration);
builder.Services.AddNewsIngestion(builder.Configuration);
builder.Services.AddNewsWorkers(builder.Configuration);

await builder.Build().RunAsync();

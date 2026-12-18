using TradingAssistant.Infrastructure.Identity;
using TradingAssistant.Infrastructure.News;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddTradingAssistantInfrastructure(builder.Configuration);
builder.Services.AddNewsWorkers(builder.Configuration);

await builder.Build().RunAsync();

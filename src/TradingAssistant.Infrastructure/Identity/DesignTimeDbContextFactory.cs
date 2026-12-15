using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace TradingAssistant.Infrastructure.Identity;

public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<TradingAssistantDbContext>
{
    public TradingAssistantDbContext CreateDbContext(string[] args)
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile(
                Path.Combine("src", "TradingAssistant.Api", "appsettings.json"),
                optional: true)
            .AddUserSecrets<DesignTimeDbContextFactory>(optional: true)
            .AddEnvironmentVariables()
            .Build();
        var connectionString = configuration.GetConnectionString("TradingAssistant");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Set ConnectionStrings__TradingAssistant before running Entity Framework migration commands.");
        }

        var options = new DbContextOptionsBuilder<TradingAssistantDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new TradingAssistantDbContext(options);
    }
}

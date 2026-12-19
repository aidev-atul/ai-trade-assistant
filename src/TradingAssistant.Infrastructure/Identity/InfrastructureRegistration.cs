using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TradingAssistant.Application.Accounts;
using TradingAssistant.Infrastructure.MarketData;
using TradingAssistant.Infrastructure.News;

namespace TradingAssistant.Infrastructure.Identity;

public static class InfrastructureRegistration
{
    public static IServiceCollection AddTradingAssistantDatabase(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<TradingAssistantDbContext>(options =>
        {
            var connectionString = configuration.GetConnectionString("TradingAssistant");
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "Configure ConnectionStrings:TradingAssistant using user secrets or an environment variable.");
            }

            options.UseNpgsql(connectionString);
        });

        return services;
    }

    public static IServiceCollection AddTradingAssistantIdentity(
        this IServiceCollection services)
    {
        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.User.AllowedUserNameCharacters =
                    "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._@+";
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddSignInManager()
            .AddEntityFrameworkStores<TradingAssistantDbContext>();

        services.AddScoped<IAccountService, AccountService>();
        return services;
    }

    public static IServiceCollection AddTradingAssistantInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddTradingAssistantDatabase(configuration);
        services.AddTradingAssistantIdentity();
        services.AddMarketData(configuration);
        services.AddNewsIngestion(configuration);
        return services;
    }
}

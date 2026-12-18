using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using TradingAssistant.Infrastructure.Identity;

namespace TradingAssistant.Api.Tests;

public sealed class AccountFlowTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public AccountFlowTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Registration_profile_and_logout_complete_account_lifecycle()
    {
        using var client = _factory.CreateClient();
        using var csrfResponse = await client.GetAsync("/api/auth/csrf");
        csrfResponse.EnsureSuccessStatusCode();
        var csrf = await csrfResponse.Content.ReadFromJsonAsync<CsrfResponse>();

        using var registerRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = JsonContent.Create(new
            {
                email = "trader@example.test",
                password = "MarketPass!2026",
                displayName = "Demo Trader"
            })
        };
        registerRequest.Headers.Add("X-CSRF-TOKEN", csrf!.Token);
        using var registerResponse = await client.SendAsync(registerRequest);

        Assert.Equal(HttpStatusCode.OK, registerResponse.StatusCode);
        var session = await registerResponse.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(session);
        Assert.Equal("trader@example.test", session.User.Email);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        using var profileResponse = await client.GetAsync("/api/auth/profile");
        Assert.Equal(HttpStatusCode.OK, profileResponse.StatusCode);
        var profile = await profileResponse.Content.ReadFromJsonAsync<ProfileResponse>();
        Assert.Equal("Demo Trader", profile!.DisplayName);

        using var logoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logoutRequest.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        using var logoutResponse = await client.SendAsync(logoutRequest);
        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);

        using var refreshRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        refreshRequest.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        using var refreshResponse = await client.SendAsync(refreshRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, refreshResponse.StatusCode);
    }

    [Fact]
    public async Task Profile_requires_an_access_token()
    {
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync("/api/auth/profile");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_accepts_valid_credentials_and_returns_generic_error_for_invalid_credentials()
    {
        using var client = _factory.CreateClient();
        using var csrfResponse = await client.GetAsync("/api/auth/csrf");
        var csrf = await csrfResponse.Content.ReadFromJsonAsync<CsrfResponse>();
        await Register(client, csrf!.Token, "login@example.test");

        using var invalidLoginRequest = CreateLoginRequest(csrf.Token, "wrong-password");
        using var invalidLoginResponse = await client.SendAsync(invalidLoginRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, invalidLoginResponse.StatusCode);
        var invalidLoginError = await invalidLoginResponse.Content.ReadFromJsonAsync<AccountErrorResponse>();
        Assert.Equal("invalid_credentials", invalidLoginError!.Code);

        using var validLoginRequest = CreateLoginRequest(csrf.Token, "MarketPass!2026");
        using var validLoginResponse = await client.SendAsync(validLoginRequest);
        Assert.Equal(HttpStatusCode.OK, validLoginResponse.StatusCode);
        var session = await validLoginResponse.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.Equal("login@example.test", session!.User.Email);
    }

    [Fact]
    public async Task State_changing_auth_request_requires_csrf_header()
    {
        using var client = _factory.CreateClient();
        using var csrfResponse = await client.GetAsync("/api/auth/csrf");
        csrfResponse.EnsureSuccessStatusCode();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = JsonContent.Create(new
            {
                email = "csrf@example.test",
                password = "MarketPass!2026"
            })
        };

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_rejects_reuse_of_the_previous_token()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false
        });
        using var csrfResponse = await client.GetAsync("/api/auth/csrf");
        csrfResponse.EnsureSuccessStatusCode();
        var csrf = await csrfResponse.Content.ReadFromJsonAsync<CsrfResponse>();
        var csrfCookie = ReadCookie(csrfResponse, "trading_assistant_csrf");

        using var registerRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = JsonContent.Create(new
            {
                email = "rotation@example.test",
                password = "MarketPass!2026"
            })
        };
        registerRequest.Headers.Add("X-CSRF-TOKEN", csrf!.Token);
        registerRequest.Headers.Add("Cookie", $"trading_assistant_csrf={csrfCookie}");
        using var registerResponse = await client.SendAsync(registerRequest);
        Assert.Equal(HttpStatusCode.OK, registerResponse.StatusCode);
        var firstRefreshToken = ReadCookie(registerResponse, "trading_assistant_refresh");

        using var refreshRequest = CreateRefreshRequest(csrf.Token, csrfCookie, firstRefreshToken);
        using var refreshResponse = await client.SendAsync(refreshRequest);
        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);
        var secondRefreshToken = ReadCookie(refreshResponse, "trading_assistant_refresh");
        Assert.NotEqual(firstRefreshToken, secondRefreshToken);

        using var replayRequest = CreateRefreshRequest(csrf.Token, csrfCookie, firstRefreshToken);
        using var replayResponse = await client.SendAsync(replayRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, replayResponse.StatusCode);
    }

    [Fact]
    public async Task Health_endpoints_report_liveness_and_database_readiness()
    {
        using var client = _factory.CreateClient();

        using var liveness = await client.GetAsync("/health/live");
        using var readiness = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
        Assert.Equal(HttpStatusCode.OK, readiness.StatusCode);
    }

    [Fact]
    public async Task Api_root_redirects_to_swagger_ui()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        using var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/swagger", response.Headers.Location?.OriginalString);
    }

    private static async Task Register(HttpClient client, string csrfToken, string email)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = JsonContent.Create(new { email, password = "MarketPass!2026" })
        };
        request.Headers.Add("X-CSRF-TOKEN", csrfToken);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static HttpRequestMessage CreateLoginRequest(string csrfToken, string password)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = "login@example.test", password })
        };
        request.Headers.Add("X-CSRF-TOKEN", csrfToken);
        return request;
    }

    private static HttpRequestMessage CreateRefreshRequest(string csrfToken, string csrfCookie, string refreshToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("X-CSRF-TOKEN", csrfToken);
        request.Headers.Add(
            "Cookie",
            $"trading_assistant_csrf={csrfCookie}; trading_assistant_refresh={refreshToken}");
        return request;
    }

    private static string ReadCookie(HttpResponseMessage response, string name)
    {
        var setCookie = response.Headers.GetValues("Set-Cookie")
            .Single(value => value.StartsWith($"{name}=", StringComparison.Ordinal));
        return setCookie.Split(';', 2)[0][(name.Length + 1)..];
    }

    private sealed record CsrfResponse(string Token);
    private sealed record AuthResponse(string AccessToken, ProfileResponse User);
    private sealed record ProfileResponse(string Id, string Email, string? DisplayName);
    private sealed record AccountErrorResponse(string Code);
}

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly Microsoft.Data.Sqlite.SqliteConnection _connection = new("Data Source=:memory:");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:TradingAssistant"] = "Host=localhost;Database=ignored;Username=ignored;Password=ignored",
                ["Jwt:SigningKey"] = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                ["Cors:AllowedOrigins:0"] = "http://localhost:5173"
            });
        });
        builder.ConfigureTestServices(services =>
        {
            _connection.Open();
            services.RemoveAll<TradingAssistantDbContext>();
            services.RemoveAll<DbContextOptions<TradingAssistantDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<TradingAssistantDbContext>>();
            services.AddDbContext<TradingAssistantDbContext>(options => options.UseSqlite(_connection));
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<TradingAssistantDbContext>()
            .Database.EnsureCreated();
        return host;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _connection.Dispose();
        }
        base.Dispose(disposing);
    }
}

using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using TradingAssistant.Application.Accounts;
using TradingAssistant.Infrastructure.Identity;

namespace TradingAssistant.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    IAccountService accountService,
    IConfiguration configuration,
    IHostEnvironment environment,
    IOptions<JwtOptions> jwtOptions) : ControllerBase
{
    private const string CsrfHeaderName = "X-CSRF-TOKEN";
    private readonly string _refreshCookieName =
        configuration["Auth:RefreshCookieName"] ?? "trading_assistant_refresh";
    private readonly string _csrfCookieName =
        configuration["Auth:CsrfCookieName"] ?? "trading_assistant_csrf";
    private readonly SameSiteMode _sameSiteMode = ParseSameSiteMode(configuration["Auth:CookieSameSite"]);

    [AllowAnonymous]
    [HttpGet("csrf")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public ActionResult<CsrfTokenResponse> GetCsrfToken()
    {
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        Response.Cookies.Append(_csrfCookieName, token, CreateCookieOptions(httpOnly: true));
        return Ok(new CsrfTokenResponse(token));
    }

    [AllowAnonymous]
    [HttpPost("register")]
    public async Task<IActionResult> Register(
        RegisterRequest request,
        CancellationToken cancellationToken)
    {
        if (!HasValidCsrfToken())
        {
            return InvalidCsrfToken();
        }

        var result = await accountService.RegisterAsync(
            new RegisterAccountCommand(request.Email, request.Password, request.DisplayName),
            cancellationToken);
        if (!result.Succeeded)
        {
            return BadRequest(new AccountErrorResponse(result.ErrorCode!, result.Errors));
        }

        return Ok(CreateAuthResponse(result.Account!));
    }

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<IActionResult> Login(
        LoginRequest request,
        CancellationToken cancellationToken)
    {
        if (!HasValidCsrfToken())
        {
            return InvalidCsrfToken();
        }

        var result = await accountService.LoginAsync(
            new LoginCommand(request.Email, request.Password),
            cancellationToken);
        if (!result.Succeeded)
        {
            return Unauthorized(new AccountErrorResponse(result.ErrorCode!, result.Errors));
        }

        return Ok(CreateAuthResponse(result.Account!));
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        if (!HasValidCsrfToken())
        {
            return InvalidCsrfToken();
        }

        if (!Request.Cookies.TryGetValue(_refreshCookieName, out var refreshToken))
        {
            return Unauthorized(new AccountErrorResponse("invalid_refresh_token", []));
        }

        var account = await accountService.RefreshAsync(refreshToken, cancellationToken);
        if (account is null)
        {
            return Unauthorized(new AccountErrorResponse("invalid_refresh_token", []));
        }

        return Ok(CreateAuthResponse(account));
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (!HasValidCsrfToken())
        {
            return InvalidCsrfToken();
        }

        Request.Cookies.TryGetValue(_refreshCookieName, out var refreshToken);
        await accountService.RevokeRefreshTokenAsync(refreshToken, cancellationToken);
        ClearRefreshCookie();
        return NoContent();
    }

    [Authorize]
    [HttpGet("profile")]
    public async Task<IActionResult> GetProfile(CancellationToken cancellationToken)
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (userId is null)
        {
            return Unauthorized();
        }

        var profile = await accountService.GetProfileAsync(userId, cancellationToken);
        return profile is null ? NotFound() : Ok(profile);
    }

    private bool HasValidCsrfToken()
    {
        if (!Request.Cookies.TryGetValue(_csrfCookieName, out var cookieToken)
            || !Request.Headers.TryGetValue(CsrfHeaderName, out var headerToken)
            || headerToken.Count != 1)
        {
            return false;
        }

        var cookieBytes = Encoding.UTF8.GetBytes(cookieToken);
        var headerBytes = Encoding.UTF8.GetBytes(headerToken[0] ?? string.Empty);
        return CryptographicOperations.FixedTimeEquals(cookieBytes, headerBytes);
    }

    private IActionResult InvalidCsrfToken() =>
        BadRequest(new AccountErrorResponse("invalid_csrf_token", []));

    private AuthResponse CreateAuthResponse(AuthenticatedAccount account)
    {
        Response.Cookies.Append(
            _refreshCookieName,
            account.RefreshToken,
            CreateCookieOptions(httpOnly: true, jwtOptions.Value.RefreshTokenDays));
        return new AuthResponse(account.AccessToken, account.AccessTokenExpiresAt, account.User);
    }

    private void ClearRefreshCookie() =>
        Response.Cookies.Delete(_refreshCookieName, CreateCookieOptions(httpOnly: true));

    private CookieOptions CreateCookieOptions(bool httpOnly, int? maxAgeDays = null) =>
        new()
        {
            HttpOnly = httpOnly,
            Secure = Request.IsHttps || !environment.IsDevelopment(),
            SameSite = _sameSiteMode,
            IsEssential = true,
            Path = "/api/auth",
            MaxAge = maxAgeDays is null ? null : TimeSpan.FromDays(maxAgeDays.Value)
        };

    private static SameSiteMode ParseSameSiteMode(string? configuredValue)
    {
        if (string.IsNullOrWhiteSpace(configuredValue))
        {
            return SameSiteMode.Strict;
        }

        if (Enum.TryParse<SameSiteMode>(configuredValue, ignoreCase: true, out var sameSiteMode)
            && sameSiteMode is SameSiteMode.Strict or SameSiteMode.Lax or SameSiteMode.None)
        {
            return sameSiteMode;
        }

        throw new InvalidOperationException("Auth:CookieSameSite must be Strict, Lax, or None.");
    }
}

public sealed record RegisterRequest(
    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.EmailAddress]
    string Email,
    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.MinLength(12)]
    string Password,
    [System.ComponentModel.DataAnnotations.MaxLength(100)]
    string? DisplayName);

public sealed record LoginRequest(
    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.EmailAddress]
    string Email,
    [System.ComponentModel.DataAnnotations.Required]
    string Password);

public sealed record CsrfTokenResponse(string Token);

public sealed record AuthResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    UserProfile User);

public sealed record AccountErrorResponse(string Code, IReadOnlyList<string> Errors);

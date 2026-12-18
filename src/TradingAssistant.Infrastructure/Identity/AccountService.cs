using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TradingAssistant.Application.Accounts;

namespace TradingAssistant.Infrastructure.Identity;

public sealed class AccountService(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    TradingAssistantDbContext dbContext,
    IOptions<JwtOptions> jwtOptions,
    IConfiguration configuration) : IAccountService
{
    private readonly JwtOptions _jwt = jwtOptions.Value;
    private readonly HashSet<Guid> _marketDataAdminIds =
        configuration.GetSection("MarketData:AdminUserIds").Get<HashSet<Guid>>() ?? [];

    public async Task<AccountOperationResult> RegisterAsync(
        RegisterAccountCommand command,
        CancellationToken cancellationToken)
    {
        var user = new ApplicationUser
        {
            UserName = command.Email.Trim(),
            Email = command.Email.Trim(),
            DisplayName = string.IsNullOrWhiteSpace(command.DisplayName)
                ? null
                : command.DisplayName.Trim()
        };

        var result = await userManager.CreateAsync(user, command.Password);
        if (!result.Succeeded)
        {
            return AccountOperationResult.Failure(
                "registration_failed",
                result.Errors.Select(error => error.Description).ToArray());
        }

        return AccountOperationResult.Success(await CreateSessionAsync(user, cancellationToken));
    }

    public async Task<AccountOperationResult> LoginAsync(
        LoginCommand command,
        CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(command.Email.Trim());
        if (user is null)
        {
            return AccountOperationResult.Failure("invalid_credentials");
        }

        var result = await signInManager.CheckPasswordSignInAsync(
            user,
            command.Password,
            lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            return AccountOperationResult.Failure("invalid_credentials");
        }

        return AccountOperationResult.Success(await CreateSessionAsync(user, cancellationToken));
    }

    public async Task<AuthenticatedAccount?> RefreshAsync(
        string refreshToken,
        CancellationToken cancellationToken)
    {
        var tokenHash = HashToken(refreshToken);
        var now = DateTime.UtcNow;
        var existingToken = await dbContext.RefreshTokens
            .AsNoTracking()
            .Where(token => token.TokenHash == tokenHash
                && token.RevokedAt == null
                && token.ExpiresAt > now)
            .Select(token => new { token.UserId })
            .SingleOrDefaultAsync(cancellationToken);

        if (existingToken is null)
        {
            return null;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var consumed = await dbContext.RefreshTokens
            .Where(token => token.TokenHash == tokenHash
                && token.RevokedAt == null
                && token.ExpiresAt > now)
            .ExecuteUpdateAsync(
                updates => updates.SetProperty(token => token.RevokedAt, now),
                cancellationToken);

        if (consumed != 1)
        {
            await transaction.RollbackAsync(cancellationToken);
            return null;
        }

        var user = await userManager.FindByIdAsync(existingToken.UserId.ToString());
        if (user is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        var account = await CreateSessionAsync(user, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return account;
    }

    public async Task RevokeRefreshTokenAsync(
        string? refreshToken,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return;
        }

        var tokenHash = HashToken(refreshToken);
        var now = DateTime.UtcNow;
        await dbContext.RefreshTokens
            .Where(token => token.TokenHash == tokenHash && token.RevokedAt == null)
            .ExecuteUpdateAsync(
                updates => updates.SetProperty(token => token.RevokedAt, now),
                cancellationToken);
    }

    public async Task<UserProfile?> GetProfileAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(userId, out var parsedUserId))
        {
            return null;
        }

        var user = await userManager.FindByIdAsync(parsedUserId.ToString());
        return user is null ? null : ToProfile(user);
    }

    private async Task<AuthenticatedAccount> CreateSessionAsync(
        ApplicationUser user,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var accessTokenExpiresAt = new DateTimeOffset(
            now.AddMinutes(_jwt.AccessTokenMinutes),
            TimeSpan.Zero);
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, user.Email!),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        if (_marketDataAdminIds.Contains(user.Id))
        {
            claims = [.. claims, new Claim("market_data_admin", "true")];
        }
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.SigningKey));
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(
            issuer: _jwt.Issuer,
            audience: _jwt.Audience,
            claims: claims,
            notBefore: now,
            expires: accessTokenExpiresAt.UtcDateTime,
            signingCredentials: credentials);
        var rawRefreshToken = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(64));

        dbContext.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = HashToken(rawRefreshToken),
            CreatedAt = now,
            ExpiresAt = now.AddDays(_jwt.RefreshTokenDays)
        });
        await dbContext.SaveChangesAsync(cancellationToken);

        return new AuthenticatedAccount(
            new JwtSecurityTokenHandler().WriteToken(jwt),
            accessTokenExpiresAt,
            rawRefreshToken,
            ToProfile(user));
    }

    private UserProfile ToProfile(ApplicationUser user) =>
        new(user.Id.ToString(), user.Email!, user.DisplayName, _marketDataAdminIds.Contains(user.Id));

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

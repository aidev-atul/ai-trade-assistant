namespace TradingAssistant.Application.Accounts;

public sealed record RegisterAccountCommand(string Email, string Password, string? DisplayName);

public sealed record LoginCommand(string Email, string Password);

public sealed record UserProfile(
    string Id,
    string Email,
    string? DisplayName,
    bool IsMarketDataAdmin = false);

public sealed record AuthenticatedAccount(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    UserProfile User);

public sealed record AccountOperationResult(
    bool Succeeded,
    string? ErrorCode,
    IReadOnlyList<string> Errors,
    AuthenticatedAccount? Account)
{
    public static AccountOperationResult Success(AuthenticatedAccount account) =>
        new(true, null, [], account);

    public static AccountOperationResult Failure(string errorCode, IReadOnlyList<string>? errors = null) =>
        new(false, errorCode, errors ?? [], null);
}

public interface IAccountService
{
    Task<AccountOperationResult> RegisterAsync(RegisterAccountCommand command, CancellationToken cancellationToken);

    Task<AccountOperationResult> LoginAsync(LoginCommand command, CancellationToken cancellationToken);

    Task<AuthenticatedAccount?> RefreshAsync(string refreshToken, CancellationToken cancellationToken);

    Task RevokeRefreshTokenAsync(string? refreshToken, CancellationToken cancellationToken);

    Task<UserProfile?> GetProfileAsync(string userId, CancellationToken cancellationToken);
}

using Microsoft.AspNetCore.Identity;

namespace TradingAssistant.Infrastructure.Identity;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    public string? DisplayName { get; set; }
}

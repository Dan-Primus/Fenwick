using Microsoft.AspNetCore.Identity;

namespace Fenwick.Api.Data;

/// <summary>
/// The application user. In-house auth via ASP.NET Core Identity (no external auth service).
/// Extend with profile/subscription fields as later phases require.
/// </summary>
public class ApplicationUser : IdentityUser
{
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

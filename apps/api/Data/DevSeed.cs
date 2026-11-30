using Fenwick.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Data;

/// <summary>
/// Development-only seeding. Ensures a placeholder owner exists so the P0 "hello session"
/// round-trip satisfies the real Session → AspNetUsers foreign key without weakening the schema.
/// Replaced by Identity-backed auth in P1.
/// </summary>
public static class DevSeed
{
    /// <summary>The placeholder session owner used until auth lands in P1.</summary>
    public const string PlaceholderOwnerUserId = "hello-session-user";

    public static async Task EnsurePlaceholderUserAsync(FenwickDbContext db)
    {
        var exists = await db.Users.AnyAsync(u => u.Id == PlaceholderOwnerUserId);
        if (exists)
        {
            return;
        }

        db.Users.Add(new ApplicationUser
        {
            Id = PlaceholderOwnerUserId,
            UserName = PlaceholderOwnerUserId,
            NormalizedUserName = PlaceholderOwnerUserId.ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString()
        });

        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Seeds the demo town (defined in <see cref="World.DemoWorld"/>): a store, three adult NPCs
    /// with time-varying schedules, and Alice — a ReferenceOnly minor the safety gate protects.
    /// Idempotent per character, so new demo characters are added on restart without duplicating.
    /// </summary>
    public static async Task EnsureDemoWorldAsync(FenwickDbContext db)
    {
        var existingIds = await db.Characters.Select(c => c.CharacterId).ToListAsync();
        var missing = World.DemoWorld.BuildCharacters(DateTimeOffset.UtcNow)
            .Where(c => !existingIds.Contains(c.CharacterId))
            .ToList();

        if (missing.Count == 0)
        {
            return;
        }

        db.Characters.AddRange(missing);
        await db.SaveChangesAsync();
    }
}

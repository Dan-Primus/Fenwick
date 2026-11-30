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

    // Stable ids so re-seeding is idempotent and the demo NPC keeps the same id across restarts.
    public static readonly Guid MabelId = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    public static readonly Guid AliceId = Guid.Parse("a0000000-0000-0000-0000-000000000002");

    /// <summary>
    /// Seeds a tiny demo town for the P1 slice: Mabel, an adult general-store clerk the player can
    /// talk to, and Alice, a ReferenceOnly minor the safety gate must protect (never interactive).
    /// </summary>
    public static async Task EnsureDemoWorldAsync(FenwickDbContext db)
    {
        if (await db.Characters.AnyAsync(c => c.CharacterId == MabelId))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;

        db.Characters.Add(new Character
        {
            CharacterId = MabelId,
            Name = "Mabel",
            CharacterType = CharacterType.Npc,
            LockedDescription =
                "Mabel Thornbury, the warm but sharp-tongued clerk who has run the Fenwick general " +
                "store for forty years. She knows everyone's business, dispenses unsolicited advice, " +
                "and speaks in short, folksy sentences.",
            Age = 68,
            CreatedAt = now,
            UpdatedAt = now
        });

        db.Characters.Add(new Character
        {
            CharacterId = AliceId,
            Name = "Alice",
            CharacterType = CharacterType.Npc,
            LockedDescription = "Alice, a ten-year-old who lives up the lane. She appears only in conversation.",
            Age = 10,
            CreatedAt = now,
            UpdatedAt = now,
            RatingRules = new CharacterRatingRules
            {
                CharacterRatingRulesId = Guid.NewGuid(),
                MinAge = 0,
                InteractionFloor = InteractionFloor.G,
                ReferenceOnly = true
            }
        });

        await db.SaveChangesAsync();
    }
}

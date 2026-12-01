using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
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
    /// with time-varying schedules, and Alice — a minor the rule-derivation pipeline locks down to
    /// reference-only. Idempotent per character; new demo characters are added on restart without
    /// duplicating, and every character's rating rules are (re-)derived from its age so the DB always
    /// reflects the current derivation policy.
    /// </summary>
    public static async Task EnsureDemoWorldAsync(FenwickDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        var definitions = World.DemoWorld.BuildCharacters(now);

        var existing = await db.Characters.Include(c => c.RatingRules).ToListAsync();
        var existingById = existing.ToDictionary(c => c.CharacterId);

        var missing = definitions
            .Where(d => !existingById.ContainsKey(d.CharacterId))
            .ToList();

        db.Characters.AddRange(missing);

        // DemoWorld is the source of truth for these ids: keep an existing row's identity fields in
        // sync with its definition, so a rename (e.g. the store) lands on the next startup. Change
        // tracking skips the write when nothing differs.
        foreach (var def in definitions)
        {
            if (existingById.TryGetValue(def.CharacterId, out var row) &&
                (row.Name != def.Name
                 || row.LockedDescription != def.LockedDescription
                 || row.Birthday != def.Birthday
                 || row.OriginatesAsMinor != def.OriginatesAsMinor))
            {
                row.Name = def.Name;
                row.LockedDescription = def.LockedDescription;
                row.Birthday = def.Birthday;
                row.OriginatesAsMinor = def.OriginatesAsMinor;
                row.UpdatedAt = now;
            }
        }

        // The deterministic pipeline is the single writer of rating rules. Deriving for every
        // character (new and existing) keeps hand-authored rules out and backfills any that are
        // missing; unchanged rules produce no write thanks to change tracking.
        foreach (var character in missing.Concat(existing))
        {
            RatingRuleDeriver.Apply(character);
        }

        await db.SaveChangesAsync();
    }
}

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
using Fenwick.Api.World;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Data;

/// <summary>
/// Development-only seeding of the full Halden Cove world from an embedded JSON file: two towns, the
/// 25 locations, ~100 background characters, and their people&#8594;place (<see cref="Affiliation"/>) and
/// people&#8596;people (<see cref="Relationship"/>) edges.
///
/// Everything is keyed by a <see cref="DeterministicGuid"/> derived from the entity's slug (or an
/// explicit id, for the handful of legacy demo rows), so seeding is idempotent and additive: it only
/// inserts rows that are missing and never mutates existing identity. It runs after
/// <see cref="DevSeed.EnsureDemoWorldAsync"/>, reusing the legacy demo ids for Mabel/Walt/Opal/Alice
/// and the general store so the in-code presence schedules keep resolving. Rating rules are (re-)derived
/// for every character by the single-writer pipeline, which locks every minor to reference-only.
/// </summary>
public static class WorldSeeder
{
    private const string ResourceName = "Fenwick.Api.Data.Seed.HaldenCoveWorld.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task SeedAsync(FenwickDbContext db)
    {
        var data = Load();
        var now = DateTimeOffset.UtcNow;

        // Resolve a stable id for every town, location, and person up front (explicit id wins).
        var townId = data.Towns.ToDictionary(t => t.Slug, t => t.Id ?? DeterministicGuid.From($"town:{t.Slug}"));
        var placeId = data.Places.ToDictionary(p => p.Slug, p => p.Id ?? DeterministicGuid.From($"place:{p.Slug}"));
        var charId = data.Characters.ToDictionary(c => c.Slug, c => c.Id ?? DeterministicGuid.From($"char:{c.Slug}"));

        await SeedTownsAndCharactersAsync(db, data, townId, placeId, charId, now);
        await DeriveRatingRulesAsync(db);
        await SeedPlaceFacetsAsync(db, data, townId, placeId);
        await SeedAffiliationsAsync(db, data, placeId, charId);
        await SeedRelationshipsAsync(db, data, charId);
    }

    private static async Task SeedTownsAndCharactersAsync(
        FenwickDbContext db, WorldData data,
        IReadOnlyDictionary<string, Guid> townId,
        IReadOnlyDictionary<string, Guid> placeId,
        IReadOnlyDictionary<string, Guid> charId,
        DateTimeOffset now)
    {
        var haveTown = (await db.Towns.Select(t => t.TownId).ToListAsync()).ToHashSet();
        foreach (var t in data.Towns.Where(t => !haveTown.Contains(townId[t.Slug])))
        {
            // Neighbor is wired in a second pass to avoid a circular FK on insert.
            db.Towns.Add(new Town
            {
                TownId = townId[t.Slug],
                Name = t.Name,
                LockedDescription = t.Description,
                CreatedAt = now,
                UpdatedAt = now
            });
        }

        var haveChar = (await db.Characters.Select(c => c.CharacterId).ToListAsync()).ToHashSet();

        foreach (var p in data.Places.Where(p => !haveChar.Contains(placeId[p.Slug])))
        {
            db.Characters.Add(new Character
            {
                CharacterId = placeId[p.Slug],
                Name = p.Name,
                CharacterType = CharacterType.Location,
                LockedDescription = p.Description,
                CreatedAt = now,
                UpdatedAt = now
            });
        }

        foreach (var c in data.Characters.Where(c => !haveChar.Contains(charId[c.Slug])))
        {
            db.Characters.Add(new Character
            {
                CharacterId = charId[c.Slug],
                Name = c.Name,
                CharacterType = CharacterType.Npc,
                // The seed authors an age for convenience; it is stored as a birthday anchored at the
                // world epoch, with the intrinsic calendar-immune minor marker set from it. An absent
                // age → unknown birthday, which the gate locks down fail-safe.
                Birthday = c.Age is int age ? World.WorldCalendar.BirthdayForAge(age) : null,
                OriginatesAsMinor = c.Age is int a && a < Rating.RatingRuleDeriver.AdultAge,
                LockedDescription = c.Description,
                Personality = BuildPersonality(c),
                CreatedAt = now,
                UpdatedAt = now
            });
        }

        await db.SaveChangesAsync();

        // Second pass: wire "one town over" now that both town rows exist.
        var towns = await db.Towns.ToListAsync();
        foreach (var t in data.Towns)
        {
            if (t.Neighbor is null || !townId.TryGetValue(t.Neighbor, out var neighborId))
            {
                continue;
            }

            var town = towns.First(x => x.TownId == townId[t.Slug]);
            if (town.NeighborTownId != neighborId)
            {
                town.NeighborTownId = neighborId;
            }
        }

        await db.SaveChangesAsync();
    }

    // The rule-derivation pipeline is the single writer of rating rules. Deriving for every character
    // (new and existing) backfills any that are missing and locks every minor to reference-only.
    private static async Task DeriveRatingRulesAsync(FenwickDbContext db)
    {
        var all = await db.Characters.Include(c => c.RatingRules).ToListAsync();
        foreach (var character in all)
        {
            RatingRuleDeriver.Apply(character);
        }

        await db.SaveChangesAsync();
    }

    private static async Task SeedPlaceFacetsAsync(
        FenwickDbContext db, WorldData data,
        IReadOnlyDictionary<string, Guid> townId,
        IReadOnlyDictionary<string, Guid> placeId)
    {
        var havePlace = (await db.Places.Select(p => p.CharacterId).ToListAsync()).ToHashSet();
        foreach (var p in data.Places.Where(p => !havePlace.Contains(placeId[p.Slug])))
        {
            db.Places.Add(new Place
            {
                CharacterId = placeId[p.Slug],
                TownId = p.Town is not null && townId.TryGetValue(p.Town, out var tId) ? tId : null,
                Category = p.Category,
                ParentLocationId = p.Parent is not null && placeId.TryGetValue(p.Parent, out var parentId) ? parentId : null
            });
        }

        await db.SaveChangesAsync();
    }

    private static async Task SeedAffiliationsAsync(
        FenwickDbContext db, WorldData data,
        IReadOnlyDictionary<string, Guid> placeId,
        IReadOnlyDictionary<string, Guid> charId)
    {
        var have = (await db.Affiliations.Select(a => a.AffiliationId).ToListAsync()).ToHashSet();
        foreach (var a in data.Affiliations)
        {
            // Skip (rather than crash) an edge that names an unknown slug — a seed-data typo should
            // not take down dev startup.
            if (!charId.TryGetValue(a.Character, out var cId) || !placeId.TryGetValue(a.Place, out var pId))
            {
                continue;
            }

            var id = DeterministicGuid.From($"aff:{a.Character}:{a.Place}:{a.Kind}");
            if (!have.Add(id))
            {
                continue;
            }

            db.Affiliations.Add(new Affiliation
            {
                AffiliationId = id,
                CharacterId = cId,
                LocationId = pId,
                Kind = a.Kind
            });
        }

        await db.SaveChangesAsync();
    }

    private static async Task SeedRelationshipsAsync(
        FenwickDbContext db, WorldData data,
        IReadOnlyDictionary<string, Guid> charId)
    {
        var have = (await db.Relationships.Select(r => r.RelationshipId).ToListAsync()).ToHashSet();

        void Add(string fromSlug, string toSlug, RelationshipKind kind)
        {
            if (!charId.TryGetValue(fromSlug, out var fId) || !charId.TryGetValue(toSlug, out var tId))
            {
                return;
            }

            var id = DeterministicGuid.From($"rel:{fromSlug}:{toSlug}:{kind}");
            if (!have.Add(id))
            {
                return;
            }

            db.Relationships.Add(new Relationship
            {
                RelationshipId = id,
                FromCharacterId = fId,
                ToCharacterId = tId,
                Kind = kind
            });
        }

        foreach (var r in data.Relationships)
        {
            Add(r.From, r.To, r.Kind);

            // Store the reciprocal so a relationship reads naturally from either character.
            var inverse = Inverse(r.Kind);
            if (inverse is { } inv)
            {
                Add(r.To, r.From, inv);
            }
        }

        await db.SaveChangesAsync();
    }

    /// <summary>The reciprocal of a relationship kind, or null when it has none to store (Mentor).</summary>
    private static RelationshipKind? Inverse(RelationshipKind kind) => kind switch
    {
        RelationshipKind.Parent => RelationshipKind.Child,
        RelationshipKind.Child => RelationshipKind.Parent,
        RelationshipKind.Grandparent => RelationshipKind.Grandchild,
        RelationshipKind.Grandchild => RelationshipKind.Grandparent,
        RelationshipKind.Spouse => RelationshipKind.Spouse,
        RelationshipKind.Sibling => RelationshipKind.Sibling,
        RelationshipKind.Friend => RelationshipKind.Friend,
        RelationshipKind.Rival => RelationshipKind.Rival,
        RelationshipKind.Colleague => RelationshipKind.Colleague,
        _ => null
    };

    private static string BuildPersonality(CharacterDto c) =>
        JsonSerializer.Serialize(new
        {
            politics = c.Politics,
            education = c.Education,
            household = c.Household,
            heritage = c.Heritage
        });

    private static WorldData Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded seed resource '{ResourceName}' not found.");

        return JsonSerializer.Deserialize<WorldData>(stream, JsonOptions)
            ?? throw new InvalidOperationException("World seed data deserialized to null.");
    }

    // --- JSON shapes ---

    private sealed class WorldData
    {
        public List<TownDto> Towns { get; init; } = [];
        public List<PlaceDto> Places { get; init; } = [];
        public List<CharacterDto> Characters { get; init; } = [];
        public List<AffiliationDto> Affiliations { get; init; } = [];
        public List<RelationshipDto> Relationships { get; init; } = [];
    }

    private sealed class TownDto
    {
        public string Slug { get; init; } = "";
        public string Name { get; init; } = "";
        public string Description { get; init; } = "";
        public string? Neighbor { get; init; }
        public Guid? Id { get; init; }
    }

    private sealed class PlaceDto
    {
        public string Slug { get; init; } = "";
        public string Name { get; init; } = "";
        public string? Town { get; init; }
        public PlaceCategory Category { get; init; }
        public string Description { get; init; } = "";
        public string? Parent { get; init; }
        public Guid? Id { get; init; }
    }

    private sealed class CharacterDto
    {
        public string Slug { get; init; } = "";
        public string Name { get; init; } = "";
        public int? Age { get; init; }
        public string Description { get; init; } = "";
        public string? Politics { get; init; }
        public string? Education { get; init; }
        public string? Household { get; init; }
        public string? Heritage { get; init; }
        public Guid? Id { get; init; }
    }

    private sealed class AffiliationDto
    {
        public string Character { get; init; } = "";
        public string Place { get; init; } = "";
        public AffiliationKind Kind { get; init; }
    }

    private sealed class RelationshipDto
    {
        public string From { get; init; } = "";
        public string To { get; init; } = "";
        public RelationshipKind Kind { get; init; }
    }
}

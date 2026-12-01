using Fenwick.Api.Domain;
using Fenwick.Api.World.Events;
using Fenwick.Api.World.Presence;

namespace Fenwick.Api.World;

/// <summary>
/// The seeded demo town for the P1 slice: one location, three adult NPCs with time-varying
/// schedules, and a ReferenceOnly minor who appears only as a town fact. Schedules and events live
/// here as code for now; they move behind DB-backed providers in a later phase without touching the
/// deterministic engines, which take them as inputs.
/// </summary>
public static class DemoWorld
{
    public static readonly Guid StoreId = Guid.Parse("a0000000-0000-0000-0000-000000000010");
    public static readonly Guid MabelId = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    public static readonly Guid AliceId = Guid.Parse("a0000000-0000-0000-0000-000000000002");
    public static readonly Guid WaltId = Guid.Parse("a0000000-0000-0000-0000-000000000003");
    public static readonly Guid OpalId = Guid.Parse("a0000000-0000-0000-0000-000000000004");

    public static IReadOnlyList<ScheduleEntry> Schedules { get; } =
    [
        new(MabelId, StoreId, TimeOfDay.Morning, 0.98),
        new(MabelId, StoreId, TimeOfDay.Afternoon, 0.95),
        new(MabelId, StoreId, TimeOfDay.Evening, 0.90),
        new(WaltId, StoreId, TimeOfDay.Morning, 0.70),
        new(WaltId, StoreId, TimeOfDay.Afternoon, 0.20),
        new(OpalId, StoreId, TimeOfDay.Afternoon, 0.60),
        new(OpalId, StoreId, TimeOfDay.Evening, 0.40),
    ];

    public static IReadOnlyList<WorldEvent> Events { get; } =
    [
        new("alice-recital", "Alice has her school recital this Thursday.", 1.0),
        new("harvest-fair", "The harvest fair opens on the green next weekend.", 1.0),
        new("afternoon-rain", "Rain is expected to roll in by the afternoon.", 0.8),
        new("prize-hog", "Old Tom's prize hog took first place at the county fair again.", 0.6),
    ];

    /// <summary>The player can take the "clerk" role, standing in for Mabel at the store.</summary>
    public const string ClerkRole = "clerk";

    public static RoleAssignment? ResolveRole(string? playerRole) => playerRole switch
    {
        ClerkRole => new RoleAssignment(ClerkRole, StoreId, MabelId),
        _ => null
    };

    /// <summary>Builds the demo characters. Seeding adds any whose id is not already present.</summary>
    public static IReadOnlyList<Character> BuildCharacters(DateTimeOffset now) =>
    [
        new()
        {
            CharacterId = StoreId,
            Name = "Driftwood Mercantile",
            CharacterType = CharacterType.Location,
            LockedDescription = "A cluttered, well-loved general store with creaking floorboards and a potbelly stove.",
            CreatedAt = now,
            UpdatedAt = now
        },
        new()
        {
            CharacterId = MabelId,
            Name = "Mabel",
            CharacterType = CharacterType.Npc,
            LockedDescription =
                "Mabel Thornbury, the warm but sharp-tongued clerk who has run the Driftwood " +
                "Mercantile for forty years. She knows everyone's business, dispenses unsolicited advice, " +
                "and speaks in short, folksy sentences.",
            Birthday = WorldCalendar.BirthdayForAge(68),
            OriginatesAsMinor = false,
            CreatedAt = now,
            UpdatedAt = now
        },
        new()
        {
            CharacterId = WaltId,
            Name = "Walt",
            CharacterType = CharacterType.Npc,
            LockedDescription =
                "Walt Pierson, a weathered dairy farmer who stops by most mornings for feed and gossip. " +
                "Taciturn, dry-humoured, smells faintly of hay.",
            Birthday = WorldCalendar.BirthdayForAge(54),
            OriginatesAsMinor = false,
            CreatedAt = now,
            UpdatedAt = now
        },
        new()
        {
            CharacterId = OpalId,
            Name = "Opal",
            CharacterType = CharacterType.Npc,
            LockedDescription =
                "Opal Reyes, a retired schoolteacher who drops in afternoons for tea and gentle meddling. " +
                "Precise, kindly, quietly unstoppable.",
            Birthday = WorldCalendar.BirthdayForAge(71),
            OriginatesAsMinor = false,
            CreatedAt = now,
            UpdatedAt = now
        },
        new()
        {
            CharacterId = AliceId,
            Name = "Alice",
            CharacterType = CharacterType.Npc,
            LockedDescription = "Alice, a ten-year-old who lives up the lane. She appears only in conversation.",
            Birthday = WorldCalendar.BirthdayForAge(10),
            OriginatesAsMinor = true,
            CreatedAt = now,
            UpdatedAt = now
            // No hand-set rules: the deterministic rule-derivation pipeline locks her down from the
            // intrinsic "originates as a minor" marker — calendar-immune, so no time-skip can lift it.
        }
    ];
}

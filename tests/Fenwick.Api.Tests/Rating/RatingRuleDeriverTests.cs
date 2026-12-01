using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
using Fenwick.Api.World;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.Rating;

public class RatingRuleDeriverTests
{
    [Fact]
    public void Location_HasNoRules()
    {
        Assert.Null(RatingRuleDeriver.Derive(CharacterType.Location, originatesAsMinor: false, birthdayKnown: false));
        Assert.Null(RatingRuleDeriver.Derive(CharacterType.Location, originatesAsMinor: false, birthdayKnown: true));
    }

    [Fact]
    public void Adult_IsInteractableWithNoExtraCeiling()
    {
        var rules = RatingRuleDeriver.Derive(CharacterType.Npc, originatesAsMinor: false, birthdayKnown: true)!;

        Assert.False(rules.ReferenceOnly);
        Assert.Equal(InteractionFloor.R, rules.InteractionFloor);
        Assert.Null(rules.MinRatingIncl);
        Assert.Null(rules.MaxRatingExcl);
    }

    [Fact]
    public void OriginatesAsMinor_IsLockedDownToReferenceOnlyAndG()
    {
        var rules = RatingRuleDeriver.Derive(CharacterType.Npc, originatesAsMinor: true, birthdayKnown: true)!;

        Assert.True(rules.ReferenceOnly);
        Assert.Equal(InteractionFloor.G, rules.InteractionFloor);
        Assert.Equal(ContentRating.G, rules.MaxRatingExcl); // no session rating may interact
    }

    [Fact]
    public void OriginatesAsMinor_StaysLocked_EvenWithAKnownBirthday()
    {
        // The whole point of SCRUM-6: the intrinsic marker, not any computed age, decides this. A
        // canonical minor with a known birthday is still reference-only — no calendar move can lift it.
        Assert.True(RatingRuleDeriver.Derive(CharacterType.Npc, originatesAsMinor: true, birthdayKnown: true)!.ReferenceOnly);
        Assert.False(RatingRuleDeriver.Derive(CharacterType.Npc, originatesAsMinor: false, birthdayKnown: true)!.ReferenceOnly);
    }

    [Fact]
    public void UnknownBirthday_IsLockedDown_NeverTreatedAsSafeAdult()
    {
        var rules = RatingRuleDeriver.Derive(CharacterType.Npc, originatesAsMinor: false, birthdayKnown: false)!;

        Assert.True(rules.ReferenceOnly);
        Assert.Equal(InteractionFloor.G, rules.InteractionFloor);
    }

    [Fact]
    public void Apply_CreatesRulesWhenNonePresent()
    {
        var character = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = "Walt",
            CharacterType = CharacterType.Npc,
            LockedDescription = "A dairy farmer.",
            Birthday = WorldCalendar.BirthdayForAge(54),
            OriginatesAsMinor = false
        };

        RatingRuleDeriver.Apply(character);

        Assert.NotNull(character.RatingRules);
        Assert.False(character.RatingRules!.ReferenceOnly);
        Assert.Equal(character.CharacterId, character.RatingRules.CharacterId);
    }

    [Fact]
    public void Apply_MutatesExistingRulesInPlace_KeepingTheSamePrimaryKey()
    {
        var character = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = "Alice",
            CharacterType = CharacterType.Npc,
            LockedDescription = "A ten-year-old.",
            Birthday = WorldCalendar.BirthdayForAge(10),
            OriginatesAsMinor = true
        };
        RatingRuleDeriver.Apply(character);
        var firstId = character.RatingRules!.CharacterRatingRulesId;

        RatingRuleDeriver.Apply(character); // re-derive

        Assert.Equal(firstId, character.RatingRules!.CharacterRatingRulesId);
        Assert.True(character.RatingRules.ReferenceOnly);
    }

    [Fact]
    public void Apply_ClearsRulesForLocations()
    {
        var location = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = "Store",
            CharacterType = CharacterType.Location,
            LockedDescription = "A general store.",
            RatingRules = new CharacterRatingRules { CharacterRatingRulesId = Guid.NewGuid() }
        };

        RatingRuleDeriver.Apply(location);

        Assert.Null(location.RatingRules);
    }
}

public class DevSeedRatingRulesTests
{
    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    [Fact]
    public async Task EnsureDemoWorld_DerivesRules_ForEverySeededCharacter()
    {
        await using var db = NewDb();

        await DevSeed.EnsureDemoWorldAsync(db);

        var alice = await db.Characters.Include(c => c.RatingRules)
            .FirstAsync(c => c.CharacterId == DemoWorld.AliceId);
        var mabel = await db.Characters.Include(c => c.RatingRules)
            .FirstAsync(c => c.CharacterId == DemoWorld.MabelId);
        var store = await db.Characters.Include(c => c.RatingRules)
            .FirstAsync(c => c.CharacterId == DemoWorld.StoreId);

        // Alice originates as a minor: locked down and hidden from the interactive roster.
        Assert.True(alice.RatingRules!.ReferenceOnly);
        Assert.Equal(InteractionFloor.G, alice.RatingRules.InteractionFloor);

        // Mabel is an interactable adult.
        Assert.False(mabel.RatingRules!.ReferenceOnly);

        // The store is a location: no rules.
        Assert.Null(store.RatingRules);
    }

    [Fact]
    public async Task EnsureDemoWorld_BackfillsRulesForPreexistingCharactersThatLackThem()
    {
        await using var db = NewDb();
        var now = DateTimeOffset.UtcNow;

        // Simulate a DB seeded before the pipeline existed: Mabel is present with no rules at all.
        db.Characters.Add(new Character
        {
            CharacterId = DemoWorld.MabelId,
            Name = "Mabel",
            CharacterType = CharacterType.Npc,
            LockedDescription = "The clerk.",
            Birthday = WorldCalendar.BirthdayForAge(68),
            OriginatesAsMinor = false,
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        // Re-seeding must backfill her rules (and add the rest) without an update-that-matches-nothing.
        await DevSeed.EnsureDemoWorldAsync(db);

        var mabel = await db.Characters.Include(c => c.RatingRules)
            .FirstAsync(c => c.CharacterId == DemoWorld.MabelId);
        Assert.NotNull(mabel.RatingRules);
        Assert.False(mabel.RatingRules!.ReferenceOnly);
    }

    [Fact]
    public async Task EnsureDemoWorld_IsIdempotent_AndDoesNotDuplicateRules()
    {
        await using var db = NewDb();

        await DevSeed.EnsureDemoWorldAsync(db);
        await DevSeed.EnsureDemoWorldAsync(db);

        var characterCount = await db.Characters.CountAsync();
        var ruleCount = await db.CharacterRatingRules.CountAsync();

        Assert.Equal(5, characterCount);     // store + Mabel + Walt + Opal + Alice
        Assert.Equal(4, ruleCount);          // everyone except the location
    }
}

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
        Assert.Null(RatingRuleDeriver.Derive(CharacterType.Location, age: null));
        Assert.Null(RatingRuleDeriver.Derive(CharacterType.Location, age: 40));
    }

    [Theory]
    [InlineData(18)]
    [InlineData(54)]
    [InlineData(68)]
    [InlineData(120)]
    public void Adult_IsInteractableWithNoExtraCeiling(int age)
    {
        var rules = RatingRuleDeriver.Derive(CharacterType.Npc, age)!;

        Assert.False(rules.ReferenceOnly);
        Assert.Equal(InteractionFloor.R, rules.InteractionFloor);
        Assert.Null(rules.MinRatingIncl);
        Assert.Null(rules.MaxRatingExcl);
        Assert.Equal(age, rules.MinAge);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(17)] // the boundary: still a minor
    public void Minor_IsLockedDownToReferenceOnlyAndG(int age)
    {
        var rules = RatingRuleDeriver.Derive(CharacterType.Npc, age)!;

        Assert.True(rules.ReferenceOnly);
        Assert.Equal(InteractionFloor.G, rules.InteractionFloor);
        Assert.Equal(ContentRating.G, rules.MaxRatingExcl); // no session rating may interact
        Assert.Equal(age, rules.MinAge);
    }

    [Fact]
    public void AdultBoundary_IsExactlyEighteen()
    {
        Assert.True(RatingRuleDeriver.Derive(CharacterType.Npc, 17)!.ReferenceOnly);
        Assert.False(RatingRuleDeriver.Derive(CharacterType.Npc, 18)!.ReferenceOnly);
    }

    [Fact]
    public void UnknownAge_IsLockedDown_NeverTreatedAsSafeAdult()
    {
        var rules = RatingRuleDeriver.Derive(CharacterType.Npc, age: null)!;

        Assert.True(rules.ReferenceOnly);
        Assert.Equal(InteractionFloor.G, rules.InteractionFloor);
        Assert.Null(rules.MinAge);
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
            Age = 54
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
            Age = 10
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
    public async Task EnsureDemoWorld_DerivesRulesFromAge_ForEverySeededCharacter()
    {
        await using var db = NewDb();

        await DevSeed.EnsureDemoWorldAsync(db);

        var alice = await db.Characters.Include(c => c.RatingRules)
            .FirstAsync(c => c.CharacterId == DemoWorld.AliceId);
        var mabel = await db.Characters.Include(c => c.RatingRules)
            .FirstAsync(c => c.CharacterId == DemoWorld.MabelId);
        var store = await db.Characters.Include(c => c.RatingRules)
            .FirstAsync(c => c.CharacterId == DemoWorld.StoreId);

        // Alice (age 10) is locked down and would be hidden from the interactive roster.
        Assert.True(alice.RatingRules!.ReferenceOnly);
        Assert.Equal(InteractionFloor.G, alice.RatingRules.InteractionFloor);

        // Mabel (age 68) is an interactable adult.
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
            Age = 68,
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
        Assert.Equal(68, mabel.RatingRules.MinAge);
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

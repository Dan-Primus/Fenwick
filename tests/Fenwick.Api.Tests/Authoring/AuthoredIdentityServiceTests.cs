using Fenwick.Api.Authoring;
using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Media;
using Fenwick.Api.Rating;
using Fenwick.Api.World;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.Authoring;

public class AuthoredIdentityServiceTests
{
    private const string AdultDescription =
        "Alice Thornbury, now thirty, a wry harbourmaster who grew up in Halden Cove.";

    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static Character Seed(FenwickDbContext db, CharacterType type, int ageAtEpoch, bool originatesAsMinor,
        string description = "Alice, a ten-year-old who lives up the lane.")
    {
        var c = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = "Alice",
            CharacterType = type,
            LockedDescription = description,
            Birthday = type == CharacterType.Location ? null : WorldCalendar.BirthdayForAge(ageAtEpoch),
            OriginatesAsMinor = originatesAsMinor,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        RatingRuleDeriver.Apply(c);
        db.Characters.Add(c);
        db.SaveChanges();
        return c;
    }

    private static Task<Character> Author(FenwickDbContext db, Guid originId,
        string name = "Alice Thornbury", string description = AdultDescription, int age = 30) =>
        new AuthoredIdentityService(db).CreateAdultIdentityAsync(originId, name, description, age, note: null,
            authoredByUserId: "author-1");

    [Fact]
    public async Task AuthorsADistinctAdult_AndNeverTouchesTheMinor()
    {
        var db = NewDb();
        var minor = Seed(db, CharacterType.Npc, ageAtEpoch: 10, originatesAsMinor: true);

        var adult = await Author(db, minor.CharacterId);

        // The adult is a new, distinct, interactable row.
        Assert.NotEqual(minor.CharacterId, adult.CharacterId);
        Assert.False(adult.OriginatesAsMinor);
        Assert.Equal(CharacterType.Npc, adult.CharacterType);
        Assert.NotNull(adult.RatingRules);
        Assert.False(adult.RatingRules!.ReferenceOnly);
        Assert.Equal(AdultDescription, adult.LockedDescription);

        // The origin minor is completely unchanged — still a canonical, reference-only minor.
        var reloadedMinor = await db.Characters.Include(c => c.RatingRules)
            .FirstAsync(c => c.CharacterId == minor.CharacterId);
        Assert.True(reloadedMinor.OriginatesAsMinor);
        Assert.True(reloadedMinor.RatingRules!.ReferenceOnly);
        Assert.Equal("Alice, a ten-year-old who lives up the lane.", reloadedMinor.LockedDescription);

        // Provenance links the two.
        var link = await db.AuthoredIdentities.SingleAsync();
        Assert.Equal(minor.CharacterId, link.OriginCharacterId);
        Assert.Equal(adult.CharacterId, link.AdultCharacterId);
    }

    [Fact]
    public async Task TheAdultRenders_WhileTheMinorIsStillRefused()
    {
        var db = NewDb();
        var minor = Seed(db, CharacterType.Npc, 10, originatesAsMinor: true);
        var adult = await Author(db, minor.CharacterId);

        // The whole point: the authored adult is renderable, the canonical minor never is.
        Assert.True(RenderPolicy.Evaluate(RenderSubject.From(adult)).Allowed);
        Assert.False(RenderPolicy.Evaluate(RenderSubject.From(minor)).Allowed);
    }

    [Fact]
    public async Task RejectsWhenSourceIsAnAdult()
    {
        var db = NewDb();
        var adultSource = Seed(db, CharacterType.Npc, ageAtEpoch: 40, originatesAsMinor: false,
            description: "A grown resident.");

        await Assert.ThrowsAsync<AuthoredIdentityException>(() => Author(db, adultSource.CharacterId));
        Assert.Empty(db.AuthoredIdentities);
    }

    [Fact]
    public async Task RejectsWhenSourceIsALocation()
    {
        var db = NewDb();
        var location = Seed(db, CharacterType.Location, ageAtEpoch: 0, originatesAsMinor: false,
            description: "A general store.");

        await Assert.ThrowsAsync<AuthoredIdentityException>(() => Author(db, location.CharacterId));
    }

    [Fact]
    public async Task RejectsAMinorTargetAge()
    {
        var db = NewDb();
        var minor = Seed(db, CharacterType.Npc, 10, originatesAsMinor: true);

        await Assert.ThrowsAsync<AuthoredIdentityException>(() => Author(db, minor.CharacterId, age: 17));
        Assert.Empty(db.Characters.Where(c => c.CharacterId != minor.CharacterId));
    }

    [Fact]
    public async Task RejectsReusingTheMinorsOwnDescription()
    {
        var db = NewDb();
        var minor = Seed(db, CharacterType.Npc, 10, originatesAsMinor: true);

        await Assert.ThrowsAsync<AuthoredIdentityException>(
            () => Author(db, minor.CharacterId, description: minor.LockedDescription));
    }

    [Fact]
    public async Task RejectsEmptyNameOrDescription()
    {
        var db = NewDb();
        var minor = Seed(db, CharacterType.Npc, 10, originatesAsMinor: true);

        await Assert.ThrowsAsync<AuthoredIdentityException>(() => Author(db, minor.CharacterId, name: "  "));
        await Assert.ThrowsAsync<AuthoredIdentityException>(() => Author(db, minor.CharacterId, description: "   "));
    }

    [Fact]
    public async Task RejectsASecondIdentityForTheSameMinor()
    {
        var db = NewDb();
        var minor = Seed(db, CharacterType.Npc, 10, originatesAsMinor: true);
        await Author(db, minor.CharacterId);

        await Assert.ThrowsAsync<AuthoredIdentityException>(
            () => Author(db, minor.CharacterId, description: "A different adult description entirely."));
        Assert.Single(db.AuthoredIdentities);
    }

    [Fact]
    public async Task ThrowsWhenOriginDoesNotExist()
    {
        var db = NewDb();
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Author(db, Guid.NewGuid()));
    }
}

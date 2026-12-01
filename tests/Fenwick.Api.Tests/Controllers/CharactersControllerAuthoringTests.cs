using Fenwick.Api.Authoring;
using Fenwick.Api.Controllers;
using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
using Fenwick.Api.World;
using Fenwick.Api.Tests.TestSupport;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.Controllers;

public class CharactersControllerAuthoringTests
{
    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static CharactersController NewController(FenwickDbContext db) =>
        new(db, TestWorld.AllPresent(db), new AuthoredIdentityService(db));

    private static Character SeedMinor(FenwickDbContext db)
    {
        var c = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = "Alice",
            CharacterType = CharacterType.Npc,
            LockedDescription = "Alice, a ten-year-old who lives up the lane.",
            Birthday = WorldCalendar.BirthdayForAge(10),
            OriginatesAsMinor = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        RatingRuleDeriver.Apply(c);
        db.Characters.Add(c);
        db.SaveChanges();
        return c;
    }

    private static AuthorAdultIdentityRequest ValidRequest() =>
        new("Alice Thornbury", "Alice Thornbury, now thirty, the wry harbourmaster of Halden Cove.", 30, null);

    [Fact]
    public async Task AuthorAdultIdentity_Succeeds_AndReturnsTheNewAdult()
    {
        var db = NewDb();
        var minor = SeedMinor(db);

        var result = await NewController(db).AuthorAdultIdentity(minor.CharacterId, ValidRequest(), default);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        var summary = Assert.IsType<CharacterSummary>(created.Value);
        Assert.Equal("Alice Thornbury", summary.Name);
        Assert.NotEqual(minor.CharacterId, summary.CharacterId);

        // The adult really exists and is interactable; the minor is untouched.
        var adult = await db.Characters.Include(c => c.RatingRules).FirstAsync(c => c.CharacterId == summary.CharacterId);
        Assert.False(adult.OriginatesAsMinor);
        Assert.False(adult.RatingRules!.ReferenceOnly);
    }

    [Fact]
    public async Task AuthorAdultIdentity_OnAnAdultSource_IsBadRequest()
    {
        var db = NewDb();
        var adult = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = "Walt",
            CharacterType = CharacterType.Npc,
            LockedDescription = "A grown dairy farmer.",
            Birthday = WorldCalendar.BirthdayForAge(54),
            OriginatesAsMinor = false,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        RatingRuleDeriver.Apply(adult);
        db.Characters.Add(adult);
        await db.SaveChangesAsync();

        var result = await NewController(db).AuthorAdultIdentity(adult.CharacterId, ValidRequest(), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task AuthorAdultIdentity_ForUnknownCharacter_IsNotFound()
    {
        var db = NewDb();

        var result = await NewController(db).AuthorAdultIdentity(Guid.NewGuid(), ValidRequest(), default);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }
}

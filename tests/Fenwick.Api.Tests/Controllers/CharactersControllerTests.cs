using Fenwick.Api.Authoring;
using Fenwick.Api.Controllers;
using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.World;
using Fenwick.Api.Tests.TestSupport;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.Controllers;

public class CharactersControllerTests
{
    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static async Task<(FenwickDbContext Db, Guid SessionId)> SeedWorldAndSessionAsync(
        ContentRating rating = ContentRating.PG)
    {
        var db = NewDb();
        await DevSeed.EnsureDemoWorldAsync(db);

        var sessionId = Guid.NewGuid();
        db.Sessions.Add(new Session
        {
            SessionId = sessionId,
            OwnerUserId = "u1",
            CreatedAt = DateTimeOffset.UtcNow,
            LastActiveAt = DateTimeOffset.UtcNow,
            Modes = new SessionModes { SessionId = sessionId, ContentRating = rating }
        });
        await db.SaveChangesAsync();
        return (db, sessionId);
    }

    private static IReadOnlyList<CharacterSummary> Value(ActionResult<IEnumerable<CharacterSummary>> result) =>
        (result.Value ?? ((OkObjectResult)result.Result!).Value as IEnumerable<CharacterSummary>)!.ToList();

    [Fact]
    public async Task List_WithSession_HidesTheMinorAndTheLocation_AndShowsAdults()
    {
        var (db, sessionId) = await SeedWorldAndSessionAsync();

        var result = await new CharactersController(db, TestWorld.AllPresent(db), new AuthoredIdentityService(db)).List(sessionId, default);
        var names = Value(result).Select(c => c.Name).ToList();

        Assert.Contains("Mabel", names);
        Assert.Contains("Walt", names);
        Assert.DoesNotContain("Alice", names);                 // reference-only minor
        Assert.DoesNotContain("Driftwood Mercantile", names); // a location
    }

    [Fact]
    public async Task List_WithSession_ExcludesCharactersNotPresent()
    {
        var (db, sessionId) = await SeedWorldAndSessionAsync();

        // No one is scheduled here, so the addressable roster is empty even though adults exist.
        var result = await new CharactersController(db, TestWorld.NoOnePresent(db), new AuthoredIdentityService(db)).List(sessionId, default);

        Assert.Empty(Value(result));
    }

    [Fact]
    public async Task List_WithUnknownSession_IsNotFound()
    {
        var (db, _) = await SeedWorldAndSessionAsync();

        var result = await new CharactersController(db, TestWorld.AllPresent(db), new AuthoredIdentityService(db)).List(Guid.NewGuid(), default);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [Fact]
    public async Task List_WithoutSession_StillExcludesReferenceOnlyAndLocations()
    {
        var (db, _) = await SeedWorldAndSessionAsync();

        var result = await new CharactersController(db, TestWorld.AllPresent(db), new AuthoredIdentityService(db)).List(sessionId: null, default);
        var names = Value(result).Select(c => c.Name).ToList();

        Assert.Contains("Mabel", names);
        Assert.DoesNotContain("Alice", names);
        Assert.DoesNotContain("Driftwood Mercantile", names);
    }
}

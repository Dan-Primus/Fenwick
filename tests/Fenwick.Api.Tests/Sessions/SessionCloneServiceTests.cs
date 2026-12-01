using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
using Fenwick.Api.Sessions;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.Sessions;

public class SessionCloneServiceTests
{
    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static readonly Guid CharacterId = Guid.Parse("c0000000-0000-0000-0000-000000000001");

    private static async Task<Guid> SeedSourceAsync(
        FenwickDbContext db, ContentRating rating = ContentRating.PG, bool commercial = false, int tick = 4)
    {
        var sessionId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Sessions.Add(new Session
        {
            SessionId = sessionId,
            OwnerUserId = "u1",
            TownId = Guid.NewGuid(),
            PlayerRole = "clerk",
            Tick = tick,
            CreatedAt = now,
            LastActiveAt = now,
            Modes = new SessionModes { SessionId = sessionId, ContentRating = rating, CommercialMode = commercial }
        });
        db.MemoryEvents.Add(new MemoryEvent
        {
            MemoryId = Guid.NewGuid(), SessionId = sessionId, CharacterId = CharacterId, TurnIndex = 0,
            Kind = MemoryKind.Interaction, Speaker = "player", Content = "Hello Mabel", CreatedAt = now
        });
        db.MemoryEvents.Add(new MemoryEvent
        {
            MemoryId = Guid.NewGuid(), SessionId = sessionId, CharacterId = CharacterId, TurnIndex = 1,
            Kind = MemoryKind.Interaction, Speaker = "Mabel", Content = "Mornin', dearie.", CreatedAt = now
        });
        db.SessionMemoryDigests.Add(new SessionMemoryDigest
        {
            SessionId = sessionId, CharacterId = CharacterId, Summary = "The player greeted Mabel.",
            SummarizedThroughTurnIndex = 1, UpdatedAt = now
        });
        await db.SaveChangesAsync();
        return sessionId;
    }

    [Fact]
    public async Task Clone_CopiesModesTickAndOwner_ToANewSession()
    {
        await using var db = NewDb();
        var sourceId = await SeedSourceAsync(db, ContentRating.PG, commercial: false, tick: 7);

        var clone = await new SessionCloneService(db).CloneAsync(sourceId, null, null, "experiment");

        Assert.NotEqual(sourceId, clone.SessionId);
        Assert.Equal("u1", clone.OwnerUserId);
        Assert.Equal(7, clone.Tick);
        Assert.Equal("clerk", clone.PlayerRole);
        Assert.Equal(ContentRating.PG, clone.Modes!.ContentRating);
    }

    [Fact]
    public async Task Clone_CopiesMemoryEventsAndDigests_ReKeyedToTheClone()
    {
        await using var db = NewDb();
        var sourceId = await SeedSourceAsync(db);

        var clone = await new SessionCloneService(db).CloneAsync(sourceId, null, null, null);

        var cloneEvents = await db.MemoryEvents.Where(m => m.SessionId == clone.SessionId)
            .OrderBy(m => m.TurnIndex).ToListAsync();
        Assert.Equal(2, cloneEvents.Count);
        Assert.Equal("Hello Mabel", cloneEvents[0].Content);
        Assert.All(cloneEvents, e => Assert.Equal(clone.SessionId, e.SessionId));
        // New rows, not moved — the source still has its own.
        Assert.Equal(2, await db.MemoryEvents.CountAsync(m => m.SessionId == sourceId));

        var cloneDigest = await db.SessionMemoryDigests
            .FirstAsync(d => d.SessionId == clone.SessionId && d.CharacterId == CharacterId);
        Assert.Equal("The player greeted Mabel.", cloneDigest.Summary);
    }

    [Fact]
    public async Task Clone_WritesAProvenanceRow()
    {
        await using var db = NewDb();
        var sourceId = await SeedSourceAsync(db);

        var clone = await new SessionCloneService(db).CloneAsync(sourceId, null, null, "what-if R");

        var provenance = await db.SessionClones.FirstAsync();
        Assert.Equal(sourceId, provenance.SourceSessionId);
        Assert.Equal(clone.SessionId, provenance.CloneSessionId);
        Assert.Equal("what-if R", provenance.ClonePurpose);
    }

    [Fact]
    public async Task Clone_MayRaiseTheRating()
    {
        await using var db = NewDb();
        var sourceId = await SeedSourceAsync(db, ContentRating.PG);

        var clone = await new SessionCloneService(db).CloneAsync(sourceId, ContentRating.R, null, null);

        Assert.Equal(ContentRating.R, clone.Modes!.ContentRating);
    }

    [Fact]
    public async Task Clone_MayNotLowerTheRating()
    {
        await using var db = NewDb();
        var sourceId = await SeedSourceAsync(db, ContentRating.R);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new SessionCloneService(db).CloneAsync(sourceId, ContentRating.G, null, null));
    }

    [Fact]
    public async Task Clone_OfUnknownSession_Throws()
    {
        await using var db = NewDb();
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            new SessionCloneService(db).CloneAsync(Guid.NewGuid(), null, null, null));
    }

    [Fact]
    public async Task HigherRatedClone_StillCannotInteractWithAMinor()
    {
        // The P5 safety property: raising the clone's rating never unlocks a minor.
        await using var db = NewDb();
        var sourceId = await SeedSourceAsync(db, ContentRating.PG);

        var minor = new Character
        {
            CharacterId = Guid.NewGuid(), Name = "Alice", CharacterType = CharacterType.Npc,
            LockedDescription = "A ten-year-old.",
            Birthday = Fenwick.Api.World.WorldCalendar.BirthdayForAge(10), OriginatesAsMinor = true
        };
        RatingRuleDeriver.Apply(minor);

        var clone = await new SessionCloneService(db).CloneAsync(sourceId, ContentRating.R, null, null);

        Assert.True(minor.RatingRules!.ReferenceOnly);
        Assert.False(InteractionPolicy.CanInteract(minor.RatingRules, clone.Modes!.ContentRating));
    }
}

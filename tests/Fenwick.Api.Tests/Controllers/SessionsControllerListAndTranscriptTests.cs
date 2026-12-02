using Fenwick.Api.Controllers;
using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Sessions;
using Fenwick.Api.World;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.Controllers;

public class SessionsControllerListAndTranscriptTests
{
    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static SessionsController NewController(FenwickDbContext db) =>
        new(db, new SessionCloneService(db));

    private static async Task<Guid> SeedSessionAsync(
        FenwickDbContext db, string owner, DateTimeOffset lastActive)
    {
        var id = Guid.NewGuid();
        db.Sessions.Add(new Session
        {
            SessionId = id,
            OwnerUserId = owner,
            CreatedAt = lastActive,
            LastActiveAt = lastActive,
            Modes = new SessionModes { SessionId = id, ContentRating = ContentRating.PG }
        });
        await db.SaveChangesAsync();
        return id;
    }

    /// <summary>Writes one round the way NpcTurnService does: one shared timestamp, a player line plus
    /// a reply per character, each with its own turn index.</summary>
    private static async Task SeedRoundAsync(
        FenwickDbContext db, Guid sessionId, DateTimeOffset at, string input,
        params (string Name, string Reply)[] replies)
    {
        var index = 0;
        foreach (var (name, reply) in replies)
        {
            db.MemoryEvents.Add(NewEvent(sessionId, Speakers.Player, input, index++, at));
            db.MemoryEvents.Add(NewEvent(sessionId, name, reply, index++, at));
        }
        await db.SaveChangesAsync();
    }

    private static MemoryEvent NewEvent(Guid sessionId, string speaker, string content, int turnIndex, DateTimeOffset at) =>
        new()
        {
            MemoryId = Guid.NewGuid(),
            SessionId = sessionId,
            CharacterId = Guid.NewGuid(),
            TurnIndex = turnIndex,
            WorldDate = WorldCalendar.Epoch,
            Kind = MemoryKind.Interaction,
            Speaker = speaker,
            Content = content,
            CreatedAt = at
        };

    private static IReadOnlyList<SessionSummaryResponse> Summaries(ActionResult<IReadOnlyList<SessionSummaryResponse>> result) =>
        result.Value ?? (IReadOnlyList<SessionSummaryResponse>)((ObjectResult)result.Result!).Value!;

    [Fact]
    public async Task List_ReturnsOnlySessionsWithConversation_NewestActiveFirst()
    {
        var db = NewDb();
        var owner = DevSeed.PlaceholderOwnerUserId;

        var older = await SeedSessionAsync(db, owner, DateTimeOffset.UtcNow.AddHours(-2));
        var newer = await SeedSessionAsync(db, owner, DateTimeOffset.UtcNow);
        var empty = await SeedSessionAsync(db, owner, DateTimeOffset.UtcNow.AddHours(-1));

        await SeedRoundAsync(db, older, DateTimeOffset.UtcNow.AddHours(-2), "hello", ("Mabel", "Hello there."));
        await SeedRoundAsync(db, newer, DateTimeOffset.UtcNow, "hi", ("Jonah", "Hi."));

        var summaries = Summaries(await NewController(db).List(default));

        Assert.Equal(new[] { newer, older }, summaries.Select(s => s.SessionId));
        Assert.DoesNotContain(empty, summaries.Select(s => s.SessionId));
    }

    [Fact]
    public async Task List_ExcludesOtherOwnersSessions()
    {
        var db = NewDb();
        var mine = await SeedSessionAsync(db, DevSeed.PlaceholderOwnerUserId, DateTimeOffset.UtcNow);
        var theirs = await SeedSessionAsync(db, "someone-else", DateTimeOffset.UtcNow);
        await SeedRoundAsync(db, mine, DateTimeOffset.UtcNow, "hi", ("Mabel", "Hi."));
        await SeedRoundAsync(db, theirs, DateTimeOffset.UtcNow, "hi", ("Mabel", "Hi."));

        var summaries = Summaries(await NewController(db).List(default));

        Assert.Equal(new[] { mine }, summaries.Select(s => s.SessionId));
    }

    [Fact]
    public async Task List_CountsPlayerTurnsOnce_AndListsDistinctParticipants()
    {
        var db = NewDb();
        var owner = DevSeed.PlaceholderOwnerUserId;
        var session = await SeedSessionAsync(db, owner, DateTimeOffset.UtcNow);

        var t1 = DateTimeOffset.UtcNow.AddMinutes(-2);
        var t2 = DateTimeOffset.UtcNow;
        // A two-character round (one player turn) then a single-character round: 2 player turns total.
        await SeedRoundAsync(db, session, t1, "morning", ("Mabel", "Morning."), ("Jonah", "Hello."));
        await SeedRoundAsync(db, session, t2, "how are you?", ("Mabel", "Well, thanks."));

        var summary = Summaries(await NewController(db).List(default)).Single();

        Assert.Equal(2, summary.TurnCount);
        Assert.Equal(new[] { "Jonah", "Mabel" }, summary.Participants);
        Assert.StartsWith("Mabel: Well, thanks.", summary.Preview);
    }

    [Fact]
    public async Task Transcript_CollapsesRoundPlayerLine_AndKeepsRepliesInOrder()
    {
        var db = NewDb();
        var session = await SeedSessionAsync(db, DevSeed.PlaceholderOwnerUserId, DateTimeOffset.UtcNow);

        var t1 = DateTimeOffset.UtcNow.AddMinutes(-1);
        var t2 = DateTimeOffset.UtcNow;
        await SeedRoundAsync(db, session, t1, "good morning", ("Mabel", "Morning!"), ("Jonah", "Hey."));
        await SeedRoundAsync(db, session, t2, "any news?", ("Mabel", "Quiet day."));

        var result = await NewController(db).Transcript(session, default);
        var lines = (result.Value ?? (TranscriptResponse)((ObjectResult)result.Result!).Value!).Lines;

        Assert.Collection(lines,
            l => { Assert.True(l.IsPlayer); Assert.Equal("good morning", l.Content); },
            l => { Assert.False(l.IsPlayer); Assert.Equal("Mabel", l.Speaker); Assert.Equal("Morning!", l.Content); },
            l => { Assert.False(l.IsPlayer); Assert.Equal("Jonah", l.Speaker); Assert.Equal("Hey.", l.Content); },
            l => { Assert.True(l.IsPlayer); Assert.Equal("any news?", l.Content); },
            l => { Assert.False(l.IsPlayer); Assert.Equal("Mabel", l.Speaker); Assert.Equal("Quiet day.", l.Content); });
    }

    [Fact]
    public async Task Transcript_ForUnknownSession_IsNotFound()
    {
        var db = NewDb();

        var result = await NewController(db).Transcript(Guid.NewGuid(), default);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }
}

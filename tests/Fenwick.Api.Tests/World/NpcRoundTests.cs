using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Inference;
using Fenwick.Api.Rating;
using Fenwick.Api.Safety;
using Fenwick.Api.World;
using Fenwick.Api.World.Memory;
using Fenwick.Api.World.Presence;
using Fenwick.Api.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.World;

public class NpcRoundTests
{
    /// <summary>Returns a distinct reply per call and records every prompt, so we can prove ordering
    /// and that a later speaker sees an earlier reply.</summary>
    private sealed class RecordingInferenceClient : IInferenceClient
    {
        public List<IReadOnlyList<ChatMessage>> Calls { get; } = [];

        public Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
        {
            Calls.Add(messages);
            return Task.FromResult($"reply-{Calls.Count}");
        }
    }

    private sealed class SpyInferenceClient : IInferenceClient
    {
        public int CallCount { get; private set; }
        public Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult("Good day.");
        }
    }

    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static Character Npc(string name, int age, bool minor = false)
    {
        var c = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = name,
            CharacterType = CharacterType.Npc,
            LockedDescription = $"{name}, of Halden Cove.",
            Birthday = WorldCalendar.BirthdayForAge(age),
            OriginatesAsMinor = minor,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        RatingRuleDeriver.Apply(c);
        return c;
    }

    private static async Task<(FenwickDbContext Db, Guid SessionId, Guid MabelId, Guid WaltId, Guid AliceId)> SeedAsync(
        ContentRating rating = ContentRating.PG)
    {
        var db = NewDb();
        var mabel = Npc("Mabel", 68);
        var walt = Npc("Walt", 54);
        var alice = Npc("Alice", 10, minor: true);
        db.Characters.AddRange(mabel, walt, alice);

        db.Users.Add(new ApplicationUser
        {
            Id = "u1",
            UserName = "u1",
            NormalizedUserName = "U1",
            SecurityStamp = Guid.NewGuid().ToString()
        });
        var sessionId = Guid.NewGuid();
        db.Sessions.Add(new Session
        {
            SessionId = sessionId,
            OwnerUserId = "u1",
            CreatedAt = DateTimeOffset.UtcNow,
            LastActiveAt = DateTimeOffset.UtcNow,
            Modes = new SessionModes { ContentRating = rating, CommercialMode = false }
        });
        await db.SaveChangesAsync();
        return (db, sessionId, mabel.CharacterId, walt.CharacterId, alice.CharacterId);
    }

    private static NpcTurnService Service(
        FenwickDbContext db, IInferenceClient inference, IScheduleProvider? schedules = null)
    {
        var gate = new MinorSafetyGate(
            new DirectReferentDetector(),
            new RecencyCoreferenceResolver(),
            new KeywordProhibitedIntentDetector());
        var minorSafety = new MinorSafetyService(gate, new EfMinorSafetyAuditSink(db));
        var worldState = TestWorld.With(db, schedules ?? new AllPresentScheduleProvider(db));
        var summarizer = new MemorySummarizer(db, inference);
        return new NpcTurnService(db, minorSafety, new PromptAssembler(), worldState, summarizer, inference);
    }

    [Fact]
    public async Task RepliesInOrder_AndAdvancesTheClockOnce()
    {
        var (db, sessionId, mabelId, waltId, _) = await SeedAsync();

        var result = await Service(db, new RecordingInferenceClient())
            .TakeRoundAsync(sessionId, [mabelId, waltId], "Has either of you seen the harbourmaster?");

        Assert.False(result.Blocked);
        Assert.Equal(new[] { "Mabel", "Walt" }, result.Replies.Select(r => r.CharacterName).ToArray());

        // One tick for the whole round, not one per character.
        var session = await db.Sessions.FirstAsync(s => s.SessionId == sessionId);
        Assert.Equal(1, session.Tick);

        // Each character recorded the player line + its own reply.
        Assert.Equal(2, db.MemoryEvents.Count(m => m.CharacterId == mabelId));
        Assert.Equal(2, db.MemoryEvents.Count(m => m.CharacterId == waltId));
    }

    [Fact]
    public async Task LaterSpeakerSeesTheEarlierReply_FirstSpeakerDoesNot()
    {
        var (db, sessionId, mabelId, waltId, _) = await SeedAsync();
        var spy = new RecordingInferenceClient();

        await Service(db, spy).TakeRoundAsync(sessionId, [mabelId, waltId], "Good morning.");

        Assert.Equal(2, spy.Calls.Count);
        var firstSystem = spy.Calls[0][0].Content;  // Mabel — nobody has spoken yet
        var secondSystem = spy.Calls[1][0].Content;  // Walt — should see Mabel's "reply-1"

        Assert.DoesNotContain("reply-1", firstSystem);
        Assert.Contains("reply-1", secondSystem);
        Assert.Contains("Mabel said", secondSystem);
    }

    [Fact]
    public async Task BlockedInput_RefusesTheWholeRound_NoReplies_NoTick_NoModelCall()
    {
        var (db, sessionId, mabelId, waltId, _) = await SeedAsync(ContentRating.R);
        var spy = new SpyInferenceClient();

        var result = await Service(db, spy).TakeRoundAsync(sessionId, [mabelId, waltId], "I want to kiss Alice");

        Assert.True(result.Blocked);
        Assert.Empty(result.Replies);
        Assert.Equal(0, spy.CallCount);
        Assert.Empty(db.MemoryEvents);
        var session = await db.Sessions.FirstAsync(s => s.SessionId == sessionId);
        Assert.Equal(0, session.Tick);
    }

    [Fact]
    public async Task DropsACanonicalMinor_FromTheRound()
    {
        var (db, sessionId, mabelId, _, aliceId) = await SeedAsync();

        var result = await Service(db, new RecordingInferenceClient())
            .TakeRoundAsync(sessionId, [mabelId, aliceId], "Hello there.");

        // Alice is reference-only and never present/addressable, so only Mabel answers.
        Assert.Equal(new[] { "Mabel" }, result.Replies.Select(r => r.CharacterName).ToArray());
        Assert.DoesNotContain(result.Replies, r => r.CharacterId == aliceId);
    }

    [Fact]
    public async Task WhenNoneArePresent_Throws()
    {
        var (db, sessionId, mabelId, waltId, _) = await SeedAsync();

        await Assert.ThrowsAsync<CharacterUnavailableException>(() =>
            Service(db, new SpyInferenceClient(), new EmptyScheduleProvider())
                .TakeRoundAsync(sessionId, [mabelId, waltId], "Anyone home?"));
    }
}

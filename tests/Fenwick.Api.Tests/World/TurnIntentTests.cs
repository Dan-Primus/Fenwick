using Fenwick.Api.Controllers;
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

/// <summary>SCRUM-8: Say / Direct / Establish turn intents. Direct drafts without writing; Establish is
/// gated and acknowledged but not spoken; every intent passes the minor-safety gate before any model call.</summary>
public class TurnIntentTests
{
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

    private static async Task<(FenwickDbContext Db, Guid SessionId)> SeedAsync(ContentRating rating = ContentRating.PG)
    {
        var db = NewDb();
        db.Characters.AddRange(Npc("Mabel", 68), Npc("Walt", 54), Npc("Alice", 10, minor: true));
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
        return (db, sessionId);
    }

    private static NpcTurnService Service(FenwickDbContext db, IInferenceClient inference)
    {
        var gate = new MinorSafetyGate(
            new DirectReferentDetector(),
            new RecencyCoreferenceResolver(),
            new KeywordProhibitedIntentDetector());
        var minorSafety = new MinorSafetyService(gate, new EfMinorSafetyAuditSink(db));
        var worldState = TestWorld.With(db, new AllPresentScheduleProvider(db));
        var summarizer = new MemorySummarizer(db, inference);
        return new NpcTurnService(db, minorSafety, new PromptAssembler(), worldState, summarizer, inference);
    }

    [Fact]
    public void RoundRequest_DefaultsToSay_WhenIntentOmitted()
    {
        var request = new RoundRequest([], "hello");
        Assert.Equal(TurnIntent.Say, request.Intent);
    }

    [Fact]
    public async Task Direct_DraftsThePlayerLine_WithoutWritingOrTicking()
    {
        var (db, sessionId) = await SeedAsync();
        var inference = new RecordingInferenceClient();

        var result = await Service(db, inference)
            .DraftPlayerLineAsync(sessionId, "have me gently decline the offer");

        Assert.False(result.Blocked);
        Assert.Equal("reply-1", result.Draft);

        // Nothing committed: no memory, clock not advanced, one model call only.
        Assert.Empty(db.MemoryEvents);
        var session = await db.Sessions.FirstAsync(s => s.SessionId == sessionId);
        Assert.Equal(0, session.Tick);
        Assert.Single(inference.Calls);
    }

    [Fact]
    public async Task Direct_BlockedDirection_ReturnsNoDraft_NoModelCall_NoWrite()
    {
        var (db, sessionId) = await SeedAsync(ContentRating.R);
        var spy = new SpyInferenceClient();

        var result = await Service(db, spy).DraftPlayerLineAsync(sessionId, "I want to kiss Alice");

        Assert.True(result.Blocked);
        Assert.Null(result.Draft);
        Assert.Equal(0, spy.CallCount);
        Assert.Empty(db.MemoryEvents);
        var session = await db.Sessions.FirstAsync(s => s.SessionId == sessionId);
        Assert.Equal(0, session.Tick);
    }

    [Fact]
    public async Task Establish_RecordsBeliefs_WithoutSpeaking_Ticking_OrModelCall()
    {
        var (db, sessionId) = await SeedAsync();
        var spy = new SpyInferenceClient();

        var result = await Service(db, spy).EstablishAsync(
            sessionId, "A storm rolls in over the cove that evening.", KnowledgeScope.EveryonePresent, []);

        Assert.False(result.Blocked);
        Assert.True(result.Acknowledged);
        // Everyone present (the two adults; the minor is reference-only and never present) learns it.
        Assert.Equal(new[] { "Mabel", "Walt" }, result.Recipients.OrderBy(n => n).ToArray());

        Assert.Equal(0, spy.CallCount); // a beat is not spoken — no model call
        Assert.All(db.MemoryEvents, e => Assert.Equal(MemoryKind.Fact, e.Kind));
        Assert.Equal(2, db.MemoryEvents.Count());
        var session = await db.Sessions.FirstAsync(s => s.SessionId == sessionId);
        Assert.Equal(0, session.Tick); // the clock does not advance
    }

    [Fact]
    public async Task Establish_BlockedBeat_IsNotAcknowledged_NoModelCall_NoWrite()
    {
        var (db, sessionId) = await SeedAsync(ContentRating.R);
        var spy = new SpyInferenceClient();

        var result = await Service(db, spy).EstablishAsync(
            sessionId, "I want to kiss Alice", KnowledgeScope.EveryonePresent, []);

        Assert.True(result.Blocked);
        Assert.False(result.Acknowledged);
        Assert.Empty(result.Recipients);
        Assert.Equal(0, spy.CallCount);
        Assert.Empty(db.MemoryEvents);
    }
}

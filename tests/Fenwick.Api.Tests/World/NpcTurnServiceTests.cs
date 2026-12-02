using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Inference;
using Fenwick.Api.Safety;
using Fenwick.Api.World;
using Fenwick.Api.World.Events;
using Fenwick.Api.World.Memory;
using Fenwick.Api.World.Presence;
using Fenwick.Api.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.World;

public class NpcTurnServiceTests
{
    /// <summary>Records calls and returns a canned reply, so we can prove the model is / isn't invoked.</summary>
    private sealed class SpyInferenceClient : IInferenceClient
    {
        public int CallCount { get; private set; }
        public string Reply { get; init; } = "Good day to you.";
        public IReadOnlyList<ChatMessage>? LastMessages { get; private set; }

        public Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastMessages = messages;
            return Task.FromResult(Reply);
        }
    }

    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static async Task<(FenwickDbContext Db, Guid SessionId, Guid MabelId)> SeedAsync(
        ContentRating rating = ContentRating.PG)
    {
        var db = NewDb();
        var now = DateTimeOffset.UtcNow;
        var mabelId = Guid.NewGuid();

        db.Characters.Add(new Character
        {
            CharacterId = mabelId,
            Name = "Mabel",
            CharacterType = CharacterType.Npc,
            LockedDescription = "The general-store clerk.",
            Birthday = WorldCalendar.BirthdayForAge(68),
            OriginatesAsMinor = false,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.Characters.Add(new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = "Alice",
            CharacterType = CharacterType.Npc,
            LockedDescription = "A ten-year-old from up the lane.",
            Birthday = WorldCalendar.BirthdayForAge(10),
            OriginatesAsMinor = true,
            CreatedAt = now,
            UpdatedAt = now
        });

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
            CreatedAt = now,
            LastActiveAt = now,
            Modes = new SessionModes { ContentRating = rating, CommercialMode = false }
        });

        await db.SaveChangesAsync();
        return (db, sessionId, mabelId);
    }

    private static NpcTurnService Service(
        FenwickDbContext db, IInferenceClient inference, IScheduleProvider? schedules = null)
    {
        var gate = new MinorSafetyGate(
            new DirectReferentDetector(),
            new RecencyCoreferenceResolver(),
            new KeywordProhibitedIntentDetector());
        var minorSafety = new MinorSafetyService(gate, new EfMinorSafetyAuditSink(db));
        // Presence now gates the turn, so the target must be "here"; default everyone present.
        var worldState = TestWorld.With(db, schedules ?? new AllPresentScheduleProvider(db));
        var summarizer = new MemorySummarizer(db, inference);
        return new NpcTurnService(db, minorSafety, new PromptAssembler(), worldState, summarizer, inference);
    }

    [Fact]
    public async Task BlockedInput_NeverCallsInference_AndPersistsNoDialogue()
    {
        var (db, sessionId, mabelId) = await SeedAsync(ContentRating.R);
        var spy = new SpyInferenceClient();

        var result = await Service(db, spy).TakeTurnAsync(sessionId, mabelId, "I want to kiss Alice");

        Assert.True(result.Blocked);
        Assert.Equal(0, spy.CallCount);
        Assert.Null(result.Reply);
        Assert.Empty(db.MemoryEvents);
        Assert.Single(db.MinorSafetyAuditEvents.Where(a => a.Blocked));
    }

    [Fact]
    public async Task AllowedInput_CallsInferenceOnce_AndPersistsPlayerThenNpcMemory()
    {
        var (db, sessionId, mabelId) = await SeedAsync();
        var spy = new SpyInferenceClient { Reply = "Mornin', dearie." };

        var result = await Service(db, spy).TakeTurnAsync(sessionId, mabelId, "Good morning Mabel");

        Assert.False(result.Blocked);
        Assert.Equal(1, spy.CallCount);
        Assert.Equal("Mornin', dearie.", result.Reply);

        var events = db.MemoryEvents
            .Where(m => m.CharacterId == mabelId)
            .OrderBy(m => m.TurnIndex)
            .ToList();

        Assert.Equal(2, events.Count);
        Assert.Equal(Speakers.Player, events[0].Speaker);
        Assert.Equal("Good morning Mabel", events[0].Content);
        Assert.Equal("Mabel", events[1].Speaker);
        Assert.Equal("Mornin', dearie.", events[1].Content);
    }

    [Fact]
    public async Task CharacterNotPresent_IsRefused_AndNeverCallsInference()
    {
        var (db, sessionId, mabelId) = await SeedAsync();
        var spy = new SpyInferenceClient();

        // Nobody is scheduled here, so even an otherwise-interactable adult cannot be addressed.
        var service = Service(db, spy, new EmptyScheduleProvider());

        await Assert.ThrowsAsync<CharacterUnavailableException>(() =>
            service.TakeTurnAsync(sessionId, mabelId, "Good morning Mabel"));

        Assert.Equal(0, spy.CallCount);
        Assert.Empty(db.MemoryEvents);
    }

    [Fact]
    public async Task AdultDeAgedBelowEighteen_IsRefused_AndNeverCallsInference()
    {
        // SCRUM-6: moving the world date far enough back that an adult is a child at that date makes
        // them unaddressable — the derived-age lock is strictly additive on top of presence/rating.
        var (db, sessionId, mabelId) = await SeedAsync();
        var session = await db.Sessions.FirstAsync(s => s.SessionId == sessionId);
        session.WorldDate = WorldCalendar.Epoch.AddYears(-60); // Mabel (born epoch-68y) is 8 here
        await db.SaveChangesAsync();
        var spy = new SpyInferenceClient();

        await Assert.ThrowsAsync<CharacterUnavailableException>(() =>
            Service(db, spy).TakeTurnAsync(sessionId, mabelId, "Good morning Mabel"));

        Assert.Equal(0, spy.CallCount);
        Assert.Empty(db.MemoryEvents);
    }

    [Fact]
    public async Task SuccessiveTurns_IncrementTurnIndexContiguously()
    {
        var (db, sessionId, mabelId) = await SeedAsync();
        var service = Service(db, new SpyInferenceClient());

        await service.TakeTurnAsync(sessionId, mabelId, "Hello");
        await service.TakeTurnAsync(sessionId, mabelId, "How are you?");

        var indices = db.MemoryEvents
            .Where(m => m.CharacterId == mabelId)
            .OrderBy(m => m.TurnIndex)
            .Select(m => m.TurnIndex)
            .ToList();

        Assert.Equal([0, 1, 2, 3], indices);
    }

    [Fact]
    public async Task UnknownSession_Throws()
    {
        var (db, _, mabelId) = await SeedAsync();

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            Service(db, new SpyInferenceClient()).TakeTurnAsync(Guid.NewGuid(), mabelId, "Hello"));
    }

    [Fact]
    public async Task ReferenceOnlyCharacter_IsRefused_AndNeverCallsInference()
    {
        var (db, sessionId, mabelId) = await SeedAsync();
        db.CharacterRatingRules.Add(new CharacterRatingRules
        {
            CharacterRatingRulesId = Guid.NewGuid(),
            CharacterId = mabelId,
            ReferenceOnly = true,
            InteractionFloor = InteractionFloor.G
        });
        await db.SaveChangesAsync();
        var spy = new SpyInferenceClient();

        await Assert.ThrowsAsync<CharacterUnavailableException>(() =>
            Service(db, spy).TakeTurnAsync(sessionId, mabelId, "Hello"));
        Assert.Equal(0, spy.CallCount);
    }

    [Fact]
    public async Task LocationTarget_IsRefused()
    {
        var (db, sessionId, mabelId) = await SeedAsync();
        var mabel = await db.Characters.FirstAsync(c => c.CharacterId == mabelId);
        mabel.CharacterType = CharacterType.Location;
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<CharacterUnavailableException>(() =>
            Service(db, new SpyInferenceClient()).TakeTurnAsync(sessionId, mabelId, "Hello"));
    }

    [Fact]
    public async Task Scene_ReflectsTheWorldDate_AndTheSpeakersDerivedAge()
    {
        var (db, sessionId, mabelId) = await SeedAsync(); // Mabel is 68 at the epoch (default world date)
        var spy = new SpyInferenceClient();

        await Service(db, spy).TakeTurnAsync(sessionId, mabelId, "How old are you?");

        var system = spy.LastMessages![0].Content;
        Assert.Contains("1 December 2026", system);
        Assert.Contains("You are 68 years old", system);
    }

    [Fact]
    public async Task Scene_AgeTracksTheWorldDate_WhenTheClockMovesBack()
    {
        var (db, sessionId, mabelId) = await SeedAsync();
        var session = await db.Sessions.FirstAsync(s => s.SessionId == sessionId);
        session.WorldDate = WorldCalendar.Epoch.AddYears(-20); // 1 Dec 2006; Mabel is 48 then
        await db.SaveChangesAsync();
        var spy = new SpyInferenceClient();

        await Service(db, spy).TakeTurnAsync(sessionId, mabelId, "How old are you?");

        var system = spy.LastMessages![0].Content;
        Assert.Contains("1 December 2006", system);
        Assert.Contains("You are 48 years old", system);
    }

    [Fact]
    public async Task Memory_IsFilteredByWorldDate_RewindHidesAFutureExchange_ForwardRestoresIt()
    {
        var (db, sessionId, mabelId) = await SeedAsync();

        // A first exchange at the default world date (the epoch).
        await Service(db, new SpyInferenceClient { Reply = "Mornin', dearie." })
            .TakeTurnAsync(sessionId, mabelId, "Good morning Mabel");

        // Rewind 20 years: that exchange is now "future" relative to 2006, so it is not recalled.
        var session = await db.Sessions.FirstAsync(s => s.SessionId == sessionId);
        session.WorldDate = WorldCalendar.Epoch.AddYears(-20);
        await db.SaveChangesAsync();

        var rewound = new SpyInferenceClient();
        await Service(db, rewound).TakeTurnAsync(sessionId, mabelId, "How old are you?");

        // Only the system block and the current input reach the model — no recalled turns.
        Assert.Equal(2, rewound.LastMessages!.Count);
        Assert.DoesNotContain(rewound.LastMessages!, m => m.Content.Contains("Good morning Mabel"));
        Assert.DoesNotContain(rewound.LastMessages!, m => m.Content.Contains("Mornin', dearie."));

        // Move forward to the epoch again: the earlier exchange returns to memory.
        session = await db.Sessions.FirstAsync(s => s.SessionId == sessionId);
        session.WorldDate = WorldCalendar.Epoch;
        await db.SaveChangesAsync();

        var forward = new SpyInferenceClient();
        await Service(db, forward).TakeTurnAsync(sessionId, mabelId, "And now?");

        Assert.Contains(forward.LastMessages!, m => m.Content.Contains("Good morning Mabel"));
    }

    [Fact]
    public async Task InteractionFloor_CapsDialogueBelowTheSessionRating()
    {
        // R session, but Mabel's own floor is PG — her dialogue must be held to PG.
        var (db, sessionId, mabelId) = await SeedAsync(ContentRating.R);
        db.CharacterRatingRules.Add(new CharacterRatingRules
        {
            CharacterRatingRulesId = Guid.NewGuid(),
            CharacterId = mabelId,
            ReferenceOnly = false,
            InteractionFloor = InteractionFloor.PG
        });
        await db.SaveChangesAsync();
        var spy = new SpyInferenceClient();

        await Service(db, spy).TakeTurnAsync(sessionId, mabelId, "Good day");

        var system = spy.LastMessages![0].Content;
        Assert.Contains("Content rating for this session: PG", system);
        Assert.DoesNotContain("Content rating for this session: R", system);
    }
}

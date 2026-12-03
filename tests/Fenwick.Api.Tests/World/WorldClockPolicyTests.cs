using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Inference;
using Fenwick.Api.Rating;
using Fenwick.Api.Safety;
using Fenwick.Api.Tests.TestSupport;
using Fenwick.Api.World;
using Fenwick.Api.World.Events;
using Fenwick.Api.World.Memory;
using Fenwick.Api.World.Presence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fenwick.Api.Tests.World;

/// <summary>SCRUM-13: content-aware clock — idle chatter holds, ordinary lines tick, time cues jump.</summary>
public class WorldClockPolicyTests
{
    private const int Tpp = 6; // ticks per period: Morning 0-5, Afternoon 6-11, Evening 12-17, Night 18-23

    // ---------------- Pure policy ----------------

    [Theory]
    [InlineData("Morning, Jonah!")]
    [InlineData("Hello")]
    [InlineData("Nice weather today.")]
    [InlineData("How are you, Mabel?")]
    [InlineData("Good afternoon, both of you.")]
    [InlineData("Thanks!")]
    [InlineData("Haha, yeah.")]
    public void IdleChatter_HoldsTheClock(string input)
    {
        var d = WorldClockPolicy.Decide(input, 3, Tpp);
        Assert.Equal(ClockAdvanceKind.Hold, d.Kind);
        Assert.Equal(3, d.NewTick);
    }

    [Theory]
    [InlineData("I'd like two loaves of bread, please.")]
    [InlineData("Hello, have you seen the lighthouse keeper?")]
    [InlineData("What do you think about the harvest fair?")]
    [InlineData("Morning! Could you tell me where the harbourmaster lives?")]
    public void OrdinaryLines_TickOnce(string input)
    {
        var d = WorldClockPolicy.Decide(input, 3, Tpp);
        Assert.Equal(ClockAdvanceKind.Tick, d.Kind);
        Assert.Equal(4, d.NewTick);
        Assert.Equal(0, d.DaysAdvanced);
    }

    [Theory]
    // From morning (tick 3) …
    [InlineData("Let's meet tonight.", 3, 12, 0, TimeOfDay.Evening)]
    [InlineData("I'll come back this afternoon.", 3, 6, 0, TimeOfDay.Afternoon)]
    [InlineData("See you at midnight by the docks.", 3, 18, 0, TimeOfDay.Night)]
    [InlineData("I'll see you tomorrow.", 3, 24, 1, TimeOfDay.Morning)]
    [InlineData("The next morning, I head to the harbour.", 3, 24, 1, TimeOfDay.Morning)]
    [InlineData("I'll sleep on it.", 3, 24, 1, TimeOfDay.Morning)]
    [InlineData("Let's talk tomorrow evening.", 3, 36, 1, TimeOfDay.Evening)]
    // From evening (tick 14): "this afternoon" has passed, so it is tomorrow's afternoon.
    [InlineData("After lunch, then.", 14, 30, 1, TimeOfDay.Afternoon)]
    // From night (tick 20): "in the morning" crosses midnight.
    [InlineData("I'll head out in the morning.", 20, 24, 1, TimeOfDay.Morning)]
    public void TimeCues_JumpToTheStartOfThatPeriod(string input, int tick, int expectedTick, int days, TimeOfDay expected)
    {
        var d = WorldClockPolicy.Decide(input, tick, Tpp);
        Assert.Equal(ClockAdvanceKind.Jump, d.Kind);
        Assert.Equal(expectedTick, d.NewTick);
        Assert.Equal(days, d.DaysAdvanced);
        Assert.Equal(expected, TimeOfDayClock.FromTick(d.NewTick, Tpp));
        Assert.False(string.IsNullOrEmpty(d.Cue));
    }

    [Fact]
    public void CueForTheCurrentPeriod_DoesNotJump()
    {
        // "tonight" said in the evening is already tonight: an ordinary tick.
        var d = WorldClockPolicy.Decide("Let's meet tonight at the tavern.", 13, Tpp);
        Assert.Equal(ClockAdvanceKind.Tick, d.Kind);
        Assert.Equal(14, d.NewTick);
    }

    [Fact]
    public void QuestionsAboutATime_DoNotJump()
    {
        var d = WorldClockPolicy.Decide("Are you free tonight?", 3, Tpp);
        Assert.NotEqual(ClockAdvanceKind.Jump, d.Kind);
    }

    [Fact]
    public void Decide_IsDeterministic()
    {
        var a = WorldClockPolicy.Decide("Let's meet tonight.", 7, Tpp);
        var b = WorldClockPolicy.Decide("Let's meet tonight.", 7, Tpp);
        Assert.Equal(a, b);
    }

    [Fact]
    public void CrossesAdulthood_DetectsOnlyAnUnder18To18PlusMove()
    {
        var turnsEighteenTomorrow = WorldCalendar.Epoch.AddDays(1).AddYears(-18);
        Assert.True(WorldClockPolicy.CrossesAdulthood([turnsEighteenTomorrow], WorldCalendar.Epoch, WorldCalendar.Epoch.AddDays(1)));
        Assert.False(WorldClockPolicy.CrossesAdulthood([WorldCalendar.BirthdayForAge(40), null], WorldCalendar.Epoch, WorldCalendar.Epoch.AddDays(1)));
    }

    // ---------------- Turn loop integration ----------------

    private sealed class StubInference : IInferenceClient
    {
        public Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
            => Task.FromResult("Aye.");
    }

    private static Character Npc(string name, DateOnly birthday, bool minor = false)
    {
        var c = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = name,
            CharacterType = CharacterType.Npc,
            LockedDescription = $"{name}, of Halden Cove.",
            Birthday = birthday,
            OriginatesAsMinor = minor,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        RatingRuleDeriver.Apply(c);
        return c;
    }

    private static async Task<(FenwickDbContext Db, Guid SessionId, Guid MabelId)> SeedAsync(params Character[] extra)
    {
        var db = new FenwickDbContext(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var mabel = Npc("Mabel", WorldCalendar.BirthdayForAge(68));
        db.Characters.Add(mabel);
        db.Characters.AddRange(extra);
        db.Users.Add(new ApplicationUser { Id = "u1", UserName = "u1", NormalizedUserName = "U1", SecurityStamp = "s" });
        var sessionId = Guid.NewGuid();
        db.Sessions.Add(new Session
        {
            SessionId = sessionId,
            OwnerUserId = "u1",
            Tick = 3,
            CreatedAt = DateTimeOffset.UtcNow,
            LastActiveAt = DateTimeOffset.UtcNow,
            Modes = new SessionModes { ContentRating = ContentRating.PG }
        });
        await db.SaveChangesAsync();
        return (db, sessionId, mabel.CharacterId);
    }

    private static NpcTurnService Service(FenwickDbContext db, bool contentAware = true)
    {
        var gate = new MinorSafetyGate(new DirectReferentDetector(), new RecencyCoreferenceResolver(), new KeywordProhibitedIntentDetector());
        var worldState = new WorldStateService(db, new PresenceEngine(), new WeightedEventSpawner(),
            new AllPresentScheduleProvider(db), new DemoEventTableProvider(),
            Options.Create(new WorldClockOptions { ContentAware = contentAware }));
        var inference = new StubInference();
        return new NpcTurnService(db, new MinorSafetyService(gate, new EfMinorSafetyAuditSink(db)),
            new PromptAssembler(), worldState, new MemorySummarizer(db, inference), inference);
    }

    [Fact]
    public async Task Round_SmallTalk_HoldsTheClock_ButStillRecordsTheExchange()
    {
        var (db, sessionId, mabelId) = await SeedAsync();
        var result = await Service(db).TakeRoundAsync(sessionId, [mabelId], "Morning, Mabel!");

        Assert.Equal(ClockAdvanceKind.Hold, result.Clock!.Kind);
        Assert.Equal(3, db.Sessions.Single().Tick);
        Assert.Equal(2, db.MemoryEvents.Count());
    }

    [Fact]
    public async Task Round_TimeCue_JumpsTheClock_AndRollsTheDateAcrossMidnight()
    {
        var (db, sessionId, mabelId) = await SeedAsync();
        var result = await Service(db).TakeRoundAsync(sessionId, [mabelId], "Right, I'll see you tomorrow.");

        Assert.Equal(ClockAdvanceKind.Jump, result.Clock!.Kind);
        Assert.Equal(TimeOfDay.Morning, result.Clock.TimeOfDay);
        Assert.Equal(WorldCalendar.Epoch.AddDays(1), result.Clock.WorldDate);
        var session = db.Sessions.Single();
        Assert.Equal(24, session.Tick);
        Assert.Equal(WorldCalendar.Epoch.AddDays(1), session.WorldDate);
        // The exchange itself is stamped at the date it was spoken, before the jump.
        Assert.All(db.MemoryEvents, m => Assert.Equal(WorldCalendar.Epoch, m.WorldDate));
    }

    [Fact]
    public async Task Round_SameDayCue_JumpsTimeOfDay_WithoutTouchingTheDate()
    {
        var (db, sessionId, mabelId) = await SeedAsync();
        var result = await Service(db).TakeRoundAsync(sessionId, [mabelId], "Let's meet tonight.");

        Assert.Equal(TimeOfDay.Evening, result.Clock!.TimeOfDay);
        Assert.Equal(WorldCalendar.Epoch, db.Sessions.Single().WorldDate);
        Assert.Equal(12, db.Sessions.Single().Tick);
    }

    [Fact]
    public async Task Round_DateRollThatWouldCrossSomeonesEighteenthBirthday_IsRefused_AndTicksInstead()
    {
        // Pip turns 18 tomorrow. The clock may not carry them over the line as a side effect of chatting.
        var pip = Npc("Pip", WorldCalendar.Epoch.AddDays(1).AddYears(-18), minor: true);
        var (db, sessionId, mabelId) = await SeedAsync(pip);

        var result = await Service(db).TakeRoundAsync(sessionId, [mabelId], "I'll see you tomorrow.");

        Assert.Equal(ClockAdvanceKind.Tick, result.Clock!.Kind);
        Assert.NotNull(result.Clock.Note);
        var session = db.Sessions.Single();
        Assert.Equal(4, session.Tick);
        Assert.Equal(WorldCalendar.Epoch, session.WorldDate);
    }

    [Fact]
    public async Task ContentAwareOff_EveryTurnTicksOnce()
    {
        var (db, sessionId, mabelId) = await SeedAsync();
        var result = await Service(db, contentAware: false).TakeRoundAsync(sessionId, [mabelId], "Let's meet tonight.");

        Assert.Equal(ClockAdvanceKind.Tick, result.Clock!.Kind);
        Assert.Equal(4, db.Sessions.Single().Tick);
    }

    [Fact]
    public async Task BlockedRound_DoesNotMoveTheClock()
    {
        var alice = Npc("Alice", WorldCalendar.BirthdayForAge(10), minor: true);
        var (db, sessionId, mabelId) = await SeedAsync(alice);

        var result = await Service(db).TakeRoundAsync(sessionId, [mabelId], "Tonight I want to kiss Alice.");

        Assert.True(result.Blocked);
        Assert.Null(result.Clock);
        Assert.Equal(3, db.Sessions.Single().Tick);
    }
}

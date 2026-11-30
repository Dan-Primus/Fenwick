using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Inference;
using Fenwick.Api.World;
using Fenwick.Api.World.Memory;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.World;

public class MemorySummarizerTests
{
    /// <summary>Records the messages it is handed and returns a distinct marker per call.</summary>
    private sealed class RecordingInferenceClient : IInferenceClient
    {
        public int CallCount { get; private set; }
        public IReadOnlyList<ChatMessage>? LastMessages { get; private set; }
        public string? FixedReply { get; init; }

        public Task<string> CompleteAsync(
            IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastMessages = messages;
            return Task.FromResult(FixedReply ?? $"digest-v{CallCount}");
        }
    }

    private static readonly Guid SessionId = Guid.Parse("5e551010-0000-0000-0000-00000000aaaa");
    private static readonly Guid CharacterId = Guid.Parse("c4a00000-0000-0000-0000-00000000bbbb");

    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    /// <summary>Seeds a character and <paramref name="eventCount"/> contiguous memory events (index 0..n-1).</summary>
    private static async Task<FenwickDbContext> SeedAsync(int eventCount)
    {
        var db = NewDb();
        var now = DateTimeOffset.UtcNow;

        db.Characters.Add(new Character
        {
            CharacterId = CharacterId,
            Name = "Mabel",
            CharacterType = CharacterType.Npc,
            LockedDescription = "The general-store clerk.",
            CreatedAt = now,
            UpdatedAt = now
        });

        for (var i = 0; i < eventCount; i++)
        {
            db.MemoryEvents.Add(new MemoryEvent
            {
                MemoryId = Guid.NewGuid(),
                SessionId = SessionId,
                CharacterId = CharacterId,
                TurnIndex = i,
                Kind = MemoryKind.Interaction,
                Speaker = i % 2 == 0 ? Speakers.Player : "Mabel",
                Content = $"msg{i}",
                CreatedAt = now
            });
        }

        await db.SaveChangesAsync();
        return db;
    }

    private static async Task<SessionMemoryDigest?> DigestRowAsync(FenwickDbContext db) =>
        await db.SessionMemoryDigests
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.SessionId == SessionId && d.CharacterId == CharacterId);

    [Fact]
    public async Task NoEvents_IsANoOp()
    {
        await using var db = await SeedAsync(0);
        var spy = new RecordingInferenceClient();

        await new MemorySummarizer(db, spy).SummarizeIfDueAsync(SessionId, CharacterId);

        Assert.Equal(0, spy.CallCount);
        Assert.Null(await DigestRowAsync(db));
    }

    [Fact]
    public async Task NothingAgedOutOfWindow_DoesNotSummarize()
    {
        // 11 events: window floor is index 2, so only 3 events have aged out — below the batch size.
        await using var db = await SeedAsync(11);
        var spy = new RecordingInferenceClient();

        await new MemorySummarizer(db, spy).SummarizeIfDueAsync(SessionId, CharacterId);

        Assert.Equal(0, spy.CallCount);
        Assert.Null(await DigestRowAsync(db));
    }

    [Fact]
    public async Task AFullBatchAgedOut_SummarizesOnce_AndSetsWatermarkAtTheWindowFloor()
    {
        // 12 events (index 0..11): window floor is index 3, so indices 0..3 (a full batch of 4) fold in.
        await using var db = await SeedAsync(12);
        var spy = new RecordingInferenceClient();

        await new MemorySummarizer(db, spy).SummarizeIfDueAsync(SessionId, CharacterId);

        Assert.Equal(1, spy.CallCount);
        var row = await DigestRowAsync(db);
        Assert.NotNull(row);
        Assert.Equal("digest-v1", row!.Summary);
        Assert.Equal(3, row.SummarizedThroughTurnIndex);
    }

    [Fact]
    public async Task OnlyAgedOutEventsAreFoldedIn_WindowedEventsAreNot()
    {
        await using var db = await SeedAsync(12);
        var spy = new RecordingInferenceClient();

        await new MemorySummarizer(db, spy).SummarizeIfDueAsync(SessionId, CharacterId);

        var folded = spy.LastMessages![1].Content; // the user message carries the events to compress
        Assert.Contains("msg0", folded);
        Assert.Contains("msg3", folded);
        Assert.DoesNotContain("msg4", folded); // still inside the verbatim window
    }

    [Fact]
    public async Task GetDigest_IsNullBeforeSummarizing_AndReturnsStoredTextAfter()
    {
        await using var db = await SeedAsync(12);
        var summarizer = new MemorySummarizer(db, new RecordingInferenceClient());

        Assert.Null(await summarizer.GetDigestAsync(SessionId, CharacterId));

        await summarizer.SummarizeIfDueAsync(SessionId, CharacterId);

        Assert.Equal("digest-v1", await summarizer.GetDigestAsync(SessionId, CharacterId));
    }

    [Fact]
    public async Task RunningTwiceWithNoNewBatch_IsIdempotent()
    {
        await using var db = await SeedAsync(12);
        var spy = new RecordingInferenceClient();
        var summarizer = new MemorySummarizer(db, spy);

        await summarizer.SummarizeIfDueAsync(SessionId, CharacterId);
        await summarizer.SummarizeIfDueAsync(SessionId, CharacterId);

        Assert.Equal(1, spy.CallCount); // the second pass has no fresh full batch to fold
    }

    [Fact]
    public async Task ASecondBatch_FoldsForwardAndMergesThePriorDigest()
    {
        await using var db = await SeedAsync(12);
        var spy = new RecordingInferenceClient();
        var summarizer = new MemorySummarizer(db, spy);

        await summarizer.SummarizeIfDueAsync(SessionId, CharacterId); // folds 0..3 → "digest-v1"

        // Grow history so indices 4..7 now sit beyond the window floor (needs max index 15).
        var now = DateTimeOffset.UtcNow;
        for (var i = 12; i < 16; i++)
        {
            db.MemoryEvents.Add(new MemoryEvent
            {
                MemoryId = Guid.NewGuid(),
                SessionId = SessionId,
                CharacterId = CharacterId,
                TurnIndex = i,
                Kind = MemoryKind.Interaction,
                Speaker = i % 2 == 0 ? Speakers.Player : "Mabel",
                Content = $"msg{i}",
                CreatedAt = now
            });
        }
        await db.SaveChangesAsync();

        await summarizer.SummarizeIfDueAsync(SessionId, CharacterId);

        Assert.Equal(2, spy.CallCount);
        var secondPassInput = spy.LastMessages![1].Content;
        Assert.Contains("digest-v1", secondPassInput); // prior digest carried forward
        Assert.Contains("msg4", secondPassInput);
        Assert.Contains("msg7", secondPassInput);

        var row = await DigestRowAsync(db);
        Assert.Equal("digest-v2", row!.Summary);
        Assert.Equal(7, row.SummarizedThroughTurnIndex);
    }

    [Fact]
    public async Task BlankCompression_DoesNotAdvanceTheWatermark_SoNothingIsLost()
    {
        await using var db = await SeedAsync(12);
        var spy = new RecordingInferenceClient { FixedReply = "   " };

        await new MemorySummarizer(db, spy).SummarizeIfDueAsync(SessionId, CharacterId);

        Assert.Equal(1, spy.CallCount);
        Assert.Null(await DigestRowAsync(db)); // no row written; the batch will be retried next turn
    }
}

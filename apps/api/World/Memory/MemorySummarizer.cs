using System.Text;
using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Inference;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.World.Memory;

/// <summary>
/// Keeps each (session, character) memory digest current (§4.4, P1 exit: "NPCs remember after the
/// context window would drop them"). This is an orchestrator, not an oracle: the <em>policy</em> —
/// which raw events have aged out of the verbatim window, whether enough have accrued to fold in,
/// and where the watermark lands — is deterministic code. The model is used only to compress the
/// selected events into prose. The window and digest never overlap and never leave a gap, so no
/// exchange is double-counted or lost.
/// </summary>
public sealed class MemorySummarizer(FenwickDbContext db, IInferenceClient inference)
{
    /// <summary>How many most-recent memory events are replayed verbatim into each prompt.</summary>
    public const int RecentTurnWindow = 8;

    /// <summary>Fold aged-out events into the digest once at least this many are waiting.</summary>
    public const int SummarizeBatchSize = 4;

    /// <summary>Returns the stored digest text for a (session, character), or null if none yet.</summary>
    public async Task<string?> GetDigestAsync(Guid sessionId, Guid characterId, CancellationToken ct = default)
    {
        var digest = await db.SessionMemoryDigests
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.SessionId == sessionId && d.CharacterId == characterId, ct);
        return string.IsNullOrWhiteSpace(digest?.Summary) ? null : digest!.Summary;
    }

    /// <summary>
    /// Folds events that have aged out of the verbatim window into the rolling digest, when enough
    /// have accrued. A no-op until there is a full batch beyond the window. Call it after a turn is
    /// persisted; it is idempotent and safe to call every turn.
    /// </summary>
    public async Task SummarizeIfDueAsync(Guid sessionId, Guid characterId, CancellationToken ct = default)
    {
        // Only conversation turns are summarized here. Told beliefs (Kind == Fact, SCRUM-9) are injected
        // into the prompt on their own channel, so they never enter the digest or shift its window.
        var maxTurnIndex = await db.MemoryEvents
            .Where(m => m.SessionId == sessionId && m.CharacterId == characterId
                        && m.Kind == MemoryKind.Interaction)
            .Select(m => (int?)m.TurnIndex)
            .MaxAsync(ct) ?? -1;
        if (maxTurnIndex < 0)
        {
            return;
        }

        // Events at or below this index have dropped out of the verbatim recent-turn window and so
        // are the only ones eligible to be folded into the digest. Keeping the ceiling exactly here
        // guarantees the window and the digest tile the history with no overlap and no gap.
        var windowFloorIndex = maxTurnIndex - RecentTurnWindow;
        if (windowFloorIndex < 0)
        {
            return; // nothing has aged out of the window yet
        }

        var digest = await db.SessionMemoryDigests
            .FirstOrDefaultAsync(d => d.SessionId == sessionId && d.CharacterId == characterId, ct);
        var watermark = digest?.SummarizedThroughTurnIndex ?? -1;

        var pending = await db.MemoryEvents
            .Where(m => m.SessionId == sessionId && m.CharacterId == characterId
                        && m.Kind == MemoryKind.Interaction
                        && m.TurnIndex > watermark && m.TurnIndex <= windowFloorIndex)
            .OrderBy(m => m.TurnIndex)
            .ToListAsync(ct);

        if (pending.Count < SummarizeBatchSize)
        {
            return;
        }

        var character = await db.Characters
            .FirstOrDefaultAsync(c => c.CharacterId == characterId, ct)
            ?? throw new KeyNotFoundException($"Character {characterId} not found.");

        var compressed = await CompressAsync(character.Name, digest?.Summary, pending, ct);

        // If the model gave us nothing usable, leave the watermark where it is and try again next
        // turn rather than advancing it — advancing without capturing content would silently lose
        // those exchanges from memory entirely.
        if (string.IsNullOrWhiteSpace(compressed))
        {
            return;
        }

        if (digest is null)
        {
            digest = new SessionMemoryDigest { SessionId = sessionId, CharacterId = characterId };
            db.SessionMemoryDigests.Add(digest);
        }

        digest.Summary = compressed.Trim();
        digest.SummarizedThroughTurnIndex = pending[^1].TurnIndex;
        digest.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private async Task<string> CompressAsync(
        string characterName,
        string? priorDigest,
        IReadOnlyList<MemoryEvent> events,
        CancellationToken ct)
    {
        var system =
            $"You maintain {characterName}'s long-term memory as a terse digest of the durable facts " +
            $"worth remembering from their conversations: who {characterName} spoke with, what was " +
            "decided, promises and plans made, feelings expressed, and recurring topics. Write in the " +
            $"third person about {characterName}. Keep it under about 150 words. Merge the new exchanges " +
            "into the existing memory, dropping greetings and small talk. Record only what actually " +
            "happened in the text given to you; invent nothing and add no commentary. This is a memory " +
            "record, not a story.";

        var user = new StringBuilder();
        user.AppendLine("Existing memory:");
        user.AppendLine(string.IsNullOrWhiteSpace(priorDigest) ? "(none yet)" : priorDigest);
        user.AppendLine();
        user.AppendLine("New exchanges to fold in (oldest first):");
        foreach (var ev in events)
        {
            user.AppendLine($"{ev.Speaker ?? characterName}: {ev.Content}");
        }

        var messages = new ChatMessage[]
        {
            new(ChatRole.System, system),
            new(ChatRole.User, user.ToString())
        };

        return await inference.CompleteAsync(messages, ct);
    }
}

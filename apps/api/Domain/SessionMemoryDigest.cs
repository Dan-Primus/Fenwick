namespace Fenwick.Api.Domain;

/// <summary>
/// A character's rolling, compressed long-term memory <em>for one session</em>. Characters are
/// shared across the world, but what a character remembers is private to each player's session, so
/// the digest is keyed by (session, character) — never on the global <see cref="Character"/> row.
///
/// The digest lets an NPC remember earlier exchanges after they have dropped out of the verbatim
/// recent-turn window that goes into the prompt. The decision of <em>what</em> and <em>when</em> to
/// fold in is deterministic code (<see cref="World.Memory.MemorySummarizer"/>); only the language
/// of the summary itself comes from the model.
/// </summary>
public class SessionMemoryDigest
{
    public Guid SessionId { get; set; }

    public Guid CharacterId { get; set; }

    /// <summary>The compressed memory text injected into prompts. Grows and is rewritten over time.</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>
    /// Watermark: the highest <see cref="MemoryEvent.TurnIndex"/> already folded into
    /// <see cref="Summary"/>. Events above it are either still in the verbatim window or waiting to
    /// be summarized. Nothing is ever folded in twice, and no event is ever lost between the two.
    /// </summary>
    public int SummarizedThroughTurnIndex { get; set; } = -1;

    public DateTimeOffset UpdatedAt { get; set; }
}

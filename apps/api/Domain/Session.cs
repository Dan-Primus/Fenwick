using Fenwick.Api.Data;

namespace Fenwick.Api.Domain;

/// <summary>
/// A play session owned by a single user. Every session is mode-tracked via
/// <see cref="Modes"/>; there are no un-moded sessions.
/// </summary>
public class Session
{
    public Guid SessionId { get; set; }

    /// <summary>FK to the ASP.NET Core Identity user (string key).</summary>
    public required string OwnerUserId { get; set; }
    public ApplicationUser? Owner { get; set; }

    public Guid? TownId { get; set; }

    /// <summary>Supports role inversion (§4.2): the player can become e.g. the clerk.</summary>
    public string? PlayerRole { get; set; }

    /// <summary>Monotonic world clock. Advances each turn; drives time-of-day and presence.</summary>
    public int Tick { get; set; }

    /// <summary>
    /// The session's calendar day (SCRUM-6), independent of <see cref="Tick"/> (time-of-day). It is a
    /// trusted world input: it drives derived ages, and later events/relationships, but is never a
    /// safety override. Defaults to the world epoch; a calendar control advances it in a later slice.
    /// </summary>
    public DateOnly WorldDate { get; set; } = Fenwick.Api.World.WorldCalendar.Epoch;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastActiveAt { get; set; }

    public SessionModes? Modes { get; set; }
}

/// <summary>
/// The mode record every session carries, read at prompt assembly, input review, and any
/// render/voice decision. Shares its primary key with <see cref="Session"/> (one-to-one).
/// </summary>
public class SessionModes
{
    public Guid SessionId { get; set; }
    public Session Session { get; set; } = default!;

    public bool CommercialMode { get; set; }

    public ContentRating ContentRating { get; set; }
}

/// <summary>
/// Append-only record of an interaction, fact, or summary. Raw events are never overwritten;
/// summarization compresses them into a character's rolling <see cref="Character.MemoryDigest"/>.
/// </summary>
public class MemoryEvent
{
    public Guid MemoryId { get; set; }

    public Guid SessionId { get; set; }
    public Session Session { get; set; } = default!;

    public Guid CharacterId { get; set; }
    public Character Character { get; set; } = default!;

    public int TurnIndex { get; set; }

    /// <summary>
    /// The session's world date (SCRUM-6) when this event happened. Memory is a filtered view over
    /// these timestamped events: a character's recalled turns are only those at or before the session's
    /// current world date, so rewinding the clock hides events that are "future" relative to it (and
    /// moving forward again brings them back). Defaults to the world epoch for events written before
    /// this field existed.
    /// </summary>
    public DateOnly WorldDate { get; set; } = Fenwick.Api.World.WorldCalendar.Epoch;

    public MemoryKind Kind { get; set; }

    /// <summary>Who produced this event: <see cref="World.Speakers.Player"/> or a character name.</summary>
    public string? Speaker { get; set; }

    public required string Content { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    // ---- Belief provenance (SCRUM-11 gossip). Meaningful only for Kind == Fact. ----

    /// <summary>
    /// Groups every copy of one belief, however it travelled: all recipients of a single Establish beat and
    /// every gossiped (possibly drifted) retelling share it, so a character never "hears" what they already
    /// know. Null on facts written before SCRUM-11 — those fall back to their own <see cref="MemoryId"/>.
    /// </summary>
    public Guid? RumorId { get; set; }

    /// <summary>Who passed this belief on (gossip). Null when the player told the character directly.</summary>
    public Guid? HeardFromCharacterId { get; set; }

    /// <summary>Distance from the source: 0 = told first-hand by the player, 1 = heard from someone who was
    /// told, and so on. Spread decays with it and stops at a configured cap.</summary>
    public int Hops { get; set; }
}

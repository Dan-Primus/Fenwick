namespace Fenwick.Api.Domain;

/// <summary>
/// An objective, environmental fact that holds at a location within a session (SCRUM-10): actual weather,
/// a town-wide event, and the like. Unlike a told belief (<see cref="MemoryKind.Fact"/>, held per
/// character and framed as hearsay), it is self-evident and has no per-character copy — any character
/// present at the location perceives it through the deterministic scene. It is world-date stamped, so a
/// time-skip hides a fact that was set later, consistent with the rest of memory (SCRUM-6).
/// </summary>
public class WorldFact
{
    public Guid WorldFactId { get; set; }

    public Guid SessionId { get; set; }
    public Session Session { get; set; } = default!;

    /// <summary>The location the fact holds at — a location Character's id (e.g. the mercantile).</summary>
    public Guid LocationId { get; set; }

    /// <summary>The session's world date when the fact became true. Perceived only at/after this date.</summary>
    public DateOnly WorldDate { get; set; } = Fenwick.Api.World.WorldCalendar.Epoch;

    public required string Content { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

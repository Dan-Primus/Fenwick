using Fenwick.Api.World.Presence;

namespace Fenwick.Api.World;

/// <summary>
/// Tunable world-clock settings (config section "WorldClock"). Governs how coarse the time-of-day
/// clock is — how many session ticks (player turns) pass within one time-of-day period. Raising it
/// slows the visible clock so ordinary exchanges no longer skip hours. It stays deterministic: the
/// presence engine still takes the raw tick; only the tick->time-of-day mapping changes.
/// </summary>
public sealed class WorldClockOptions
{
    public const string SectionName = "WorldClock";

    /// <summary>Ticks (player turns) within one time-of-day period. Four periods make a day.</summary>
    public int TicksPerPeriod { get; set; } = TimeOfDayClock.DefaultTicksPerPeriod;

    /// <summary>
    /// SCRUM-13: when on, the player's words decide how the clock moves — idle chatter holds it, time cues
    /// ("tonight", "the next morning") jump it. When off, every turn advances exactly one tick (SCRUM-12).
    /// </summary>
    public bool ContentAware { get; set; } = true;
}

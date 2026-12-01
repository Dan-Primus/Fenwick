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
}

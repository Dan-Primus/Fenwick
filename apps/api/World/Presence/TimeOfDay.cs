using System.Text.Json.Serialization;

namespace Fenwick.Api.World.Presence;

/// <summary>Coarse time-of-day that drives NPC schedules. Derived deterministically from a session tick.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TimeOfDay>))]
public enum TimeOfDay
{
    Morning,
    Afternoon,
    Evening,
    Night
}

/// <summary>Maps a session's monotonically increasing tick to a time-of-day. Pure and deterministic.</summary>
public static class TimeOfDayClock
{
    /// <summary>
    /// Default ticks (player turns) within one time-of-day period, used when no resolution is
    /// supplied. Four periods make a day, so this is a quarter-day of turns.
    /// </summary>
    public const int DefaultTicksPerPeriod = 6;

    /// <summary>Maps a tick to a time-of-day at the default resolution.</summary>
    public static TimeOfDay FromTick(int tick) => FromTick(tick, DefaultTicksPerPeriod);

    /// <summary>
    /// Maps a tick to a time-of-day at the given resolution (ticks per period). Pure and
    /// deterministic; a resolution below 1 is treated as 1 so the clock always advances.
    /// </summary>
    public static TimeOfDay FromTick(int tick, int ticksPerPeriod)
    {
        var resolution = Math.Max(1, ticksPerPeriod);
        var periods = Math.Max(0, tick) / resolution;
        return (TimeOfDay)(periods % 4);
    }
}

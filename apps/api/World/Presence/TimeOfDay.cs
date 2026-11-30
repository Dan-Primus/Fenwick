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
    /// <summary>How many ticks (player turns) pass within one time-of-day period.</summary>
    public const int TicksPerPeriod = 2;

    public static TimeOfDay FromTick(int tick)
    {
        var periods = Math.Max(0, tick) / TicksPerPeriod;
        return (TimeOfDay)(periods % 4);
    }
}

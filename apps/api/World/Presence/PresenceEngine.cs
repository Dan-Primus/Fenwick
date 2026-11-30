namespace Fenwick.Api.World.Presence;

/// <summary>
/// A scheduled tendency for a character to be at a location during a time-of-day, with a weight in
/// [0, 1] interpreted as the probability they are present then.
/// </summary>
public sealed record ScheduleEntry(Guid CharacterId, Guid LocationId, TimeOfDay TimeOfDay, double Weight);

/// <summary>Everything the presence query needs. Pure input — no DB, no clock, no randomness source.</summary>
public sealed record PresenceQuery(
    Guid SessionId,
    Guid LocationId,
    TimeOfDay TimeOfDay,
    int Tick,
    IReadOnlyList<ScheduleEntry> Schedules);

public interface IPresenceEngine
{
    /// <summary>Returns the characters present at the queried location/time — a query, never a generation.</summary>
    IReadOnlyList<Guid> WhoIsAt(PresenceQuery query);
}

/// <summary>
/// Deterministic occupancy (§4.2): schedules + stable weighted randomness. The same session at the
/// same tick and location always yields the same roster, so presence is reproducible and testable.
/// Weight 1.0 is always present, 0.0 never; anything between is decided by a stable per-(session,
/// tick, location, character) roll.
/// </summary>
public sealed class PresenceEngine : IPresenceEngine
{
    public IReadOnlyList<Guid> WhoIsAt(PresenceQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        var present = new List<Guid>();

        foreach (var entry in query.Schedules)
        {
            if (entry.LocationId != query.LocationId || entry.TimeOfDay != query.TimeOfDay)
            {
                continue;
            }

            if (entry.Weight >= 1.0)
            {
                present.Add(entry.CharacterId);
                continue;
            }

            if (entry.Weight <= 0.0)
            {
                continue;
            }

            var roll = DeterministicRandom.Unit(query.SessionId, query.LocationId, query.Tick, entry.CharacterId);
            if (roll < entry.Weight)
            {
                present.Add(entry.CharacterId);
            }
        }

        return present;
    }
}

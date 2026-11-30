namespace Fenwick.Api.World.Events;

/// <summary>
/// A weighted town happening. These include ReferenceOnly facts (e.g. "Alice has a recital
/// Thursday") that colour NPC dialogue and the town calendar without ever being a live character.
/// </summary>
public sealed record WorldEvent(string Id, string Description, double Weight);

public interface IEventSpawner
{
    /// <summary>Deterministically draws one event from the weighted table for a session/tick, or null.</summary>
    WorldEvent? Draw(Guid sessionId, int tick, IReadOnlyList<WorldEvent> table);
}

/// <summary>
/// Deterministic weighted draw: a stable roll over the cumulative weight picks one event, so the
/// "current happening" is a reproducible query of (session, tick), never a generation.
/// </summary>
public sealed class WeightedEventSpawner : IEventSpawner
{
    public WorldEvent? Draw(Guid sessionId, int tick, IReadOnlyList<WorldEvent> table)
    {
        ArgumentNullException.ThrowIfNull(table);

        var positive = table.Where(e => e.Weight > 0).ToList();
        if (positive.Count == 0)
        {
            return null;
        }

        var total = positive.Sum(e => e.Weight);
        var target = DeterministicRandom.Unit(sessionId, tick) * total;

        var cumulative = 0.0;
        foreach (var e in positive)
        {
            cumulative += e.Weight;
            if (target < cumulative)
            {
                return e;
            }
        }

        return positive[^1]; // guard against floating-point edge at the top of the range
    }
}

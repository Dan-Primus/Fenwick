using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.World.Presence;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.World;

/// <summary>
/// Builds NPC presence schedules from the seeded <see cref="Affiliation"/> rows: a character tends to
/// be at a place they own, work at, live at, or frequent, with a weight that varies by affiliation
/// kind and time-of-day. This is the DB-backed schedule provider the presence seam anticipated — it
/// replaces the hardcoded demo schedules so the whole seeded town has presence, not just three NPCs.
/// The output is a pure input to the presence engine, which still does the stable per-tick roll.
/// </summary>
public sealed class AffiliationScheduleProvider(FenwickDbContext db) : IScheduleProvider
{
    public async Task<IReadOnlyList<ScheduleEntry>> GetSchedulesAsync(CancellationToken cancellationToken = default)
    {
        var affiliations = await db.Affiliations
            .Select(a => new { a.CharacterId, a.LocationId, a.Kind })
            .ToListAsync(cancellationToken);

        var entries = new List<ScheduleEntry>(affiliations.Count * 3);
        foreach (var a in affiliations)
        {
            foreach (var (period, weight) in Weights(a.Kind))
            {
                if (weight > 0.0)
                {
                    entries.Add(new ScheduleEntry(a.CharacterId, a.LocationId, period, weight));
                }
            }
        }

        return entries;
    }

    // Owners anchor their place through the working day; workers keep hours; residents are there at
    // night; regulars drift through afternoons and evenings. Weight 1.0 means always present.
    private static (TimeOfDay Period, double Weight)[] Weights(AffiliationKind kind) => kind switch
    {
        AffiliationKind.Owner =>
            [(TimeOfDay.Morning, 1.0), (TimeOfDay.Afternoon, 1.0), (TimeOfDay.Evening, 0.85), (TimeOfDay.Night, 0.1)],
        AffiliationKind.Works =>
            [(TimeOfDay.Morning, 0.85), (TimeOfDay.Afternoon, 0.9), (TimeOfDay.Evening, 0.6), (TimeOfDay.Night, 0.0)],
        AffiliationKind.Lives =>
            [(TimeOfDay.Morning, 0.5), (TimeOfDay.Afternoon, 0.2), (TimeOfDay.Evening, 0.7), (TimeOfDay.Night, 0.9)],
        AffiliationKind.Regular =>
            [(TimeOfDay.Morning, 0.2), (TimeOfDay.Afternoon, 0.45), (TimeOfDay.Evening, 0.5), (TimeOfDay.Night, 0.1)],
        _ => []
    };
}

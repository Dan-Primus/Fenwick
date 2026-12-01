using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.World;
using Fenwick.Api.World.Events;
using Fenwick.Api.World.Presence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fenwick.Api.Tests.TestSupport;

/// <summary>Builds a <see cref="WorldStateService"/> with a chosen presence, for tests that now have
/// to exercise the presence-gated turn and listing paths deterministically.</summary>
public static class TestWorld
{
    public static WorldStateService With(FenwickDbContext db, IScheduleProvider schedules) =>
        new(db, new PresenceEngine(), new WeightedEventSpawner(), schedules,
            new DemoEventTableProvider(), Options.Create(new WorldClockOptions()));

    public static WorldStateService AllPresent(FenwickDbContext db) => With(db, new AllPresentScheduleProvider(db));

    public static WorldStateService NoOnePresent(FenwickDbContext db) => With(db, new EmptyScheduleProvider());
}

/// <summary>Every NPC in the db is present at the demo store, every period, weight 1.0 — so presence
/// is deterministic and any addressed NPC is "here".</summary>
public sealed class AllPresentScheduleProvider(FenwickDbContext db) : IScheduleProvider
{
    public async Task<IReadOnlyList<ScheduleEntry>> GetSchedulesAsync(CancellationToken cancellationToken = default)
    {
        var ids = await db.Characters
            .Where(c => c.CharacterType == CharacterType.Npc)
            .Select(c => c.CharacterId)
            .ToListAsync(cancellationToken);

        var periods = new[] { TimeOfDay.Morning, TimeOfDay.Afternoon, TimeOfDay.Evening, TimeOfDay.Night };
        return ids
            .SelectMany(id => periods.Select(p => new ScheduleEntry(id, DemoWorld.StoreId, p, 1.0)))
            .ToList();
    }
}

/// <summary>Nobody is scheduled anywhere — presence is empty.</summary>
public sealed class EmptyScheduleProvider : IScheduleProvider
{
    public Task<IReadOnlyList<ScheduleEntry>> GetSchedulesAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ScheduleEntry>>([]);
}

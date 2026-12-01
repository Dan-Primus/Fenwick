using Fenwick.Api.Data;
using Fenwick.Api.World.Events;
using Fenwick.Api.World.Presence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fenwick.Api.World;

/// <summary>Source of NPC schedules. Code-backed for the demo; DB-backed via affiliations behind this seam.</summary>
public interface IScheduleProvider
{
    Task<IReadOnlyList<ScheduleEntry>> GetSchedulesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Source of the weighted town-event table.</summary>
public interface IEventTableProvider
{
    IReadOnlyList<WorldEvent> GetEvents();
}

public sealed class DemoScheduleProvider : IScheduleProvider
{
    public Task<IReadOnlyList<ScheduleEntry>> GetSchedulesAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(DemoWorld.Schedules);
}

public sealed class DemoEventTableProvider : IEventTableProvider
{
    public IReadOnlyList<WorldEvent> GetEvents() => DemoWorld.Events;
}

public sealed record PresentCharacter(Guid CharacterId, string Name);

/// <summary>A deterministic snapshot of the world at a session's current tick/location.</summary>
public sealed record WorldSnapshot(
    Guid LocationId,
    string LocationName,
    TimeOfDay TimeOfDay,
    int Tick,
    IReadOnlyList<PresentCharacter> Present,
    string? CurrentHappening,
    string? PlayerRole);

/// <summary>
/// Composes the deterministic engines over a session's persisted tick: time-of-day, who is present
/// (with role inversion applied), and the current town happening. Everything here is a query.
/// </summary>
public sealed class WorldStateService(
    FenwickDbContext db,
    IPresenceEngine presence,
    IEventSpawner spawner,
    IScheduleProvider schedules,
    IEventTableProvider events,
    IOptions<WorldClockOptions> clockOptions)
{
    public async Task<WorldSnapshot> GetSnapshotAsync(
        Guid sessionId,
        Guid? locationId = null,
        CancellationToken cancellationToken = default)
    {
        var session = await db.Sessions
            .FirstOrDefaultAsync(s => s.SessionId == sessionId, cancellationToken)
            ?? throw new KeyNotFoundException($"Session {sessionId} not found.");

        var location = locationId ?? DemoWorld.StoreId;
        var tick = session.Tick;
        var timeOfDay = TimeOfDayClock.FromTick(tick, clockOptions.Value.TicksPerPeriod);

        var scheduleEntries = await schedules.GetSchedulesAsync(cancellationToken);
        var presentIds = presence.WhoIsAt(
            new PresenceQuery(sessionId, location, timeOfDay, tick, scheduleEntries));

        // Role inversion: if the player holds a role, the NPC they stand in for is not present.
        presentIds = RoleInversion.ApplyToPresence(presentIds, DemoWorld.ResolveRole(session.PlayerRole));

        var happening = spawner.Draw(sessionId, tick, events.GetEvents())?.Description;

        var locationName = await db.Characters
            .Where(c => c.CharacterId == location)
            .Select(c => c.Name)
            .FirstOrDefaultAsync(cancellationToken) ?? "an unknown place";

        var present = await db.Characters
            .Where(c => presentIds.Contains(c.CharacterId))
            .Select(c => new PresentCharacter(c.CharacterId, c.Name))
            .ToListAsync(cancellationToken);

        return new WorldSnapshot(location, locationName, timeOfDay, tick, present, happening, session.PlayerRole);
    }
}

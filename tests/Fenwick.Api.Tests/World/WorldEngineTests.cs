using Fenwick.Api.World;
using Fenwick.Api.World.Events;
using Fenwick.Api.World.Presence;

namespace Fenwick.Api.Tests.World;

public class TimeOfDayClockTests
{
    [Theory]
    [InlineData(0, TimeOfDay.Morning)]
    [InlineData(5, TimeOfDay.Morning)]
    [InlineData(6, TimeOfDay.Afternoon)]
    [InlineData(12, TimeOfDay.Evening)]
    [InlineData(18, TimeOfDay.Night)]
    [InlineData(24, TimeOfDay.Morning)] // wraps after four periods
    [InlineData(-5, TimeOfDay.Morning)] // clamps negatives
    public void FromTick_MapsDeterministically_AtDefaultResolution(int tick, TimeOfDay expected)
    {
        Assert.Equal(expected, TimeOfDayClock.FromTick(tick));
    }

    [Theory]
    [InlineData(1, 2, TimeOfDay.Morning)]
    [InlineData(2, 2, TimeOfDay.Afternoon)]
    [InlineData(5, 6, TimeOfDay.Morning)]
    [InlineData(6, 6, TimeOfDay.Afternoon)]
    [InlineData(3, 0, TimeOfDay.Night)] // a resolution below 1 is treated as 1
    public void FromTick_RespectsTicksPerPeriod(int tick, int ticksPerPeriod, TimeOfDay expected)
    {
        Assert.Equal(expected, TimeOfDayClock.FromTick(tick, ticksPerPeriod));
    }
}

public class PresenceEngineTests
{
    private static readonly Guid Session = Guid.Parse("5e551010-0000-0000-0000-000000000001");
    private static readonly Guid Store = Guid.Parse("10ca7100-0000-0000-0000-000000000001");
    private static readonly Guid Clerk = Guid.Parse("c1e40000-0000-0000-0000-000000000001");

    private static PresenceQuery Query(IReadOnlyList<ScheduleEntry> schedules, int tick = 0) =>
        new(Session, Store, TimeOfDay.Morning, tick, schedules);

    [Fact]
    public void Weight1_IsAlwaysPresent()
    {
        var present = new PresenceEngine().WhoIsAt(
            Query([new ScheduleEntry(Clerk, Store, TimeOfDay.Morning, 1.0)]));

        Assert.Contains(Clerk, present);
    }

    [Fact]
    public void Weight0_IsNeverPresent()
    {
        var present = new PresenceEngine().WhoIsAt(
            Query([new ScheduleEntry(Clerk, Store, TimeOfDay.Morning, 0.0)]));

        Assert.DoesNotContain(Clerk, present);
    }

    [Fact]
    public void EntriesForOtherLocationsOrTimes_AreIgnored()
    {
        var otherLocation = Guid.NewGuid();
        var present = new PresenceEngine().WhoIsAt(Query(
        [
            new ScheduleEntry(Clerk, otherLocation, TimeOfDay.Morning, 1.0),
            new ScheduleEntry(Clerk, Store, TimeOfDay.Evening, 1.0)
        ]));

        Assert.Empty(present);
    }

    [Fact]
    public void SameQuery_IsReproducible()
    {
        var schedules = new[] { new ScheduleEntry(Clerk, Store, TimeOfDay.Morning, 0.5) };
        var engine = new PresenceEngine();

        var first = engine.WhoIsAt(Query(schedules, tick: 3));
        var second = engine.WhoIsAt(Query(schedules, tick: 3));

        Assert.Equal(first, second);
    }

    [Fact]
    public void MidWeight_ApproximatesTheWeightOverManyTicks()
    {
        var schedules = new[] { new ScheduleEntry(Clerk, Store, TimeOfDay.Morning, 0.7) };
        var engine = new PresenceEngine();

        const int samples = 3000;
        var presentCount = Enumerable.Range(0, samples)
            .Count(tick => engine.WhoIsAt(Query(schedules, tick)).Contains(Clerk));

        var fraction = presentCount / (double)samples;
        Assert.InRange(fraction, 0.65, 0.75);
    }
}

public class EventSpawnerTests
{
    private static readonly Guid Session = Guid.Parse("5e551010-0000-0000-0000-000000000002");

    [Fact]
    public void EmptyTable_ReturnsNull()
    {
        Assert.Null(new WeightedEventSpawner().Draw(Session, 0, []));
    }

    [Fact]
    public void SingleEvent_IsAlwaysDrawn()
    {
        var table = new[] { new WorldEvent("only", "The only thing happening.", 1.0) };
        Assert.Equal("only", new WeightedEventSpawner().Draw(Session, 7, table)!.Id);
    }

    [Fact]
    public void SameSessionAndTick_IsReproducible()
    {
        var table = new[]
        {
            new WorldEvent("a", "A", 1.0),
            new WorldEvent("b", "B", 1.0),
            new WorldEvent("c", "C", 1.0)
        };
        var spawner = new WeightedEventSpawner();

        Assert.Equal(spawner.Draw(Session, 42, table)!.Id, spawner.Draw(Session, 42, table)!.Id);
    }

    [Fact]
    public void ZeroWeightEvents_AreNeverDrawn()
    {
        var table = new[]
        {
            new WorldEvent("never", "Never.", 0.0),
            new WorldEvent("always", "Always.", 1.0)
        };
        var spawner = new WeightedEventSpawner();

        for (var tick = 0; tick < 200; tick++)
        {
            Assert.Equal("always", spawner.Draw(Session, tick, table)!.Id);
        }
    }

    [Fact]
    public void Weighting_ProducesMoreThanOneOutcomeAcrossTicks()
    {
        var table = new[]
        {
            new WorldEvent("a", "A", 1.0),
            new WorldEvent("b", "B", 1.0)
        };
        var spawner = new WeightedEventSpawner();

        var distinct = Enumerable.Range(0, 100)
            .Select(tick => spawner.Draw(Session, tick, table)!.Id)
            .Distinct()
            .Count();

        Assert.Equal(2, distinct);
    }
}

public class RoleInversionTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("clerk", true)]
    public void IsActive_ReflectsWhetherARoleIsHeld(string? role, bool expected)
    {
        Assert.Equal(expected, RoleInversion.IsActive(role));
    }

    [Fact]
    public void ApplyToPresence_RemovesTheCharacterThePlayerStandsIn()
    {
        var mabel = DemoWorld.MabelId;
        var walt = DemoWorld.WaltId;
        var assignment = DemoWorld.ResolveRole(DemoWorld.ClerkRole);

        var result = RoleInversion.ApplyToPresence([mabel, walt], assignment);

        Assert.DoesNotContain(mabel, result);
        Assert.Contains(walt, result);
    }

    [Fact]
    public void ApplyToPresence_WithNoAssignment_IsUnchanged()
    {
        var present = new[] { DemoWorld.MabelId, DemoWorld.WaltId };
        Assert.Equal(present, RoleInversion.ApplyToPresence(present, assignment: null));
    }

    [Fact]
    public void ResolveRole_MapsClerkToMabel_AndUnknownToNull()
    {
        Assert.Equal(DemoWorld.MabelId, DemoWorld.ResolveRole(DemoWorld.ClerkRole)!.ReplacedCharacterId);
        Assert.Null(DemoWorld.ResolveRole("mayor"));
    }
}

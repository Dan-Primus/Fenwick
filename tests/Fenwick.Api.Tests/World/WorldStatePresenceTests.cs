using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
using Fenwick.Api.World;
using Fenwick.Api.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.World;

/// <summary>
/// The world snapshot's <c>Present</c> list is the single addressable set shared by the picker, the
/// "who's here" panel, and the turn endpoint (SCRUM-5). These cover the SCRUM-6 property: the world
/// date can only shrink that set (a de-aged adult drops out), never unlock a canonical minor.
/// </summary>
public class WorldStatePresenceTests
{
    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static Character Npc(string name, int ageAtEpoch, bool originatesAsMinor)
    {
        var c = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = name,
            CharacterType = CharacterType.Npc,
            LockedDescription = $"{name}, of Halden Cove.",
            Birthday = WorldCalendar.BirthdayForAge(ageAtEpoch),
            OriginatesAsMinor = originatesAsMinor,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        RatingRuleDeriver.Apply(c);
        return c;
    }

    private static async Task<(FenwickDbContext Db, Guid SessionId, Guid AdultId, Guid MinorId)> SeedAsync(DateOnly worldDate)
    {
        var db = NewDb();
        var adult = Npc("Walt", ageAtEpoch: 54, originatesAsMinor: false);
        var minor = Npc("Alice", ageAtEpoch: 10, originatesAsMinor: true);
        db.Characters.AddRange(adult, minor);

        var sessionId = Guid.NewGuid();
        db.Sessions.Add(new Session
        {
            SessionId = sessionId,
            OwnerUserId = "u1",
            WorldDate = worldDate,
            CreatedAt = DateTimeOffset.UtcNow,
            LastActiveAt = DateTimeOffset.UtcNow,
            Modes = new SessionModes { SessionId = sessionId, ContentRating = ContentRating.PG }
        });
        await db.SaveChangesAsync();
        return (db, sessionId, adult.CharacterId, minor.CharacterId);
    }

    [Fact]
    public async Task AtTheEpoch_TheAdultIsPresent_AndTheCanonicalMinorIsNot()
    {
        var (db, sessionId, adultId, minorId) = await SeedAsync(WorldCalendar.Epoch);

        var snapshot = await TestWorld.With(db, new AllPresentScheduleProvider(db)).GetSnapshotAsync(sessionId);
        var ids = snapshot.Present.Select(p => p.CharacterId).ToHashSet();

        Assert.Contains(adultId, ids);
        Assert.DoesNotContain(minorId, ids); // originates as a minor — never addressable
    }

    [Fact]
    public async Task RewindingBeforeTheAdultTurnedEighteen_DropsThemFromPresence()
    {
        // Walt is 54 at the epoch, so 50 years earlier he is 4 — a minor at this world date.
        var (db, sessionId, adultId, _) = await SeedAsync(WorldCalendar.Epoch.AddYears(-50));

        var snapshot = await TestWorld.With(db, new AllPresentScheduleProvider(db)).GetSnapshotAsync(sessionId);

        Assert.DoesNotContain(adultId, snapshot.Present.Select(p => p.CharacterId));
        Assert.Empty(snapshot.Present); // both NPCs are minors at this date
    }
}

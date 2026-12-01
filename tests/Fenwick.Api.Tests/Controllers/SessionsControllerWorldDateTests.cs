using Fenwick.Api.Controllers;
using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Sessions;
using Fenwick.Api.World;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.Controllers;

public class SessionsControllerWorldDateTests
{
    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static SessionsController NewController(FenwickDbContext db) =>
        new(db, new SessionCloneService(db));

    private static async Task<Guid> SeedSessionAsync(FenwickDbContext db)
    {
        var id = Guid.NewGuid();
        db.Sessions.Add(new Session
        {
            SessionId = id,
            OwnerUserId = "u1",
            CreatedAt = DateTimeOffset.UtcNow,
            LastActiveAt = DateTimeOffset.UtcNow,
            Modes = new SessionModes { SessionId = id, ContentRating = ContentRating.PG }
        });
        await db.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task SetWorldDate_UpdatesTheSession_AndReturnsIt()
    {
        var db = NewDb();
        var sessionId = await SeedSessionAsync(db);
        var target = WorldCalendar.Epoch.AddYears(20);

        var result = await NewController(db).SetWorldDate(sessionId, new SetWorldDateRequest(target), default);

        var response = result.Value ?? ((OkObjectResult)result.Result!).Value as SessionResponse;
        Assert.Equal(target, response!.WorldDate);

        var persisted = await db.Sessions.FirstAsync(s => s.SessionId == sessionId);
        Assert.Equal(target, persisted.WorldDate);
    }

    [Fact]
    public async Task SetWorldDate_ForUnknownSession_IsNotFound()
    {
        var db = NewDb();

        var result = await NewController(db).SetWorldDate(
            Guid.NewGuid(), new SetWorldDateRequest(WorldCalendar.Epoch), default);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }
}

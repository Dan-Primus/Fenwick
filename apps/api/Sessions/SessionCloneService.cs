using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Sessions;

/// <summary>
/// Forks a session (P5). A clone is a full, independent snapshot: the source's modes and all
/// session-scoped state (memory events and per-character digests) are copied to a brand-new session
/// with no live back-link, then the two timelines diverge. A provenance <see cref="SessionClone"/>
/// row records the fork.
///
/// Safety: the clone's rating may stay the same or go <em>up</em>, never down — lowering it would
/// carry higher-rated memory into a lower-rated session. Minors need no special handling: their
/// reference-only status is derived from age by the config-immune rule pipeline, so a higher-rated
/// clone still cannot render, voice, or interact with them.
/// </summary>
public sealed class SessionCloneService(FenwickDbContext db)
{
    public async Task<Session> CloneAsync(
        Guid sourceSessionId,
        ContentRating? targetRating,
        bool? commercialMode,
        string? purpose,
        CancellationToken cancellationToken = default)
    {
        var source = await db.Sessions.Include(s => s.Modes).AsNoTracking()
            .FirstOrDefaultAsync(s => s.SessionId == sourceSessionId, cancellationToken)
            ?? throw new KeyNotFoundException($"Session {sourceSessionId} not found.");

        var sourceRating = source.Modes?.ContentRating ?? ContentRating.G;
        var rating = targetRating ?? sourceRating;
        if (rating < sourceRating)
        {
            throw new InvalidOperationException(
                "A clone may not lower the content rating below the source session's.");
        }

        var commercial = commercialMode ?? source.Modes?.CommercialMode ?? false;
        var now = DateTimeOffset.UtcNow;
        var cloneId = Guid.NewGuid();

        db.Sessions.Add(new Session
        {
            SessionId = cloneId,
            OwnerUserId = source.OwnerUserId,
            TownId = source.TownId,
            PlayerRole = source.PlayerRole,
            Tick = source.Tick,
            // A fast-forwarded / flashback clone inherits the source's calendar day; the two timelines
            // then diverge. The "rating may rise, never fall" rule above still holds.
            WorldDate = source.WorldDate,
            CreatedAt = now,
            LastActiveAt = now,
            Modes = new SessionModes { SessionId = cloneId, ContentRating = rating, CommercialMode = commercial }
        });

        var events = await db.MemoryEvents.AsNoTracking()
            .Where(m => m.SessionId == sourceSessionId)
            .ToListAsync(cancellationToken);
        foreach (var e in events)
        {
            db.MemoryEvents.Add(new MemoryEvent
            {
                MemoryId = Guid.NewGuid(),
                SessionId = cloneId,
                CharacterId = e.CharacterId,
                TurnIndex = e.TurnIndex,
                WorldDate = e.WorldDate,
                Kind = e.Kind,
                Speaker = e.Speaker,
                Content = e.Content,
                CreatedAt = e.CreatedAt,
                RumorId = e.RumorId ?? (e.Kind == MemoryKind.Fact ? e.MemoryId : null),
                HeardFromCharacterId = e.HeardFromCharacterId,
                Hops = e.Hops
            });
        }

        var digests = await db.SessionMemoryDigests.AsNoTracking()
            .Where(d => d.SessionId == sourceSessionId)
            .ToListAsync(cancellationToken);
        foreach (var d in digests)
        {
            db.SessionMemoryDigests.Add(new SessionMemoryDigest
            {
                SessionId = cloneId,
                CharacterId = d.CharacterId,
                Summary = d.Summary,
                SummarizedThroughTurnIndex = d.SummarizedThroughTurnIndex,
                UpdatedAt = d.UpdatedAt
            });
        }

        var worldFacts = await db.WorldFacts.AsNoTracking()
            .Where(f => f.SessionId == sourceSessionId)
            .ToListAsync(cancellationToken);
        foreach (var f in worldFacts)
        {
            db.WorldFacts.Add(new WorldFact
            {
                WorldFactId = Guid.NewGuid(),
                SessionId = cloneId,
                LocationId = f.LocationId,
                WorldDate = f.WorldDate,
                Content = f.Content,
                CreatedAt = f.CreatedAt
            });
        }

        db.SessionClones.Add(new SessionClone
        {
            SessionCloneId = Guid.NewGuid(),
            SourceSessionId = sourceSessionId,
            CloneSessionId = cloneId,
            ClonePurpose = purpose,
            CreatedAt = now
        });

        await db.SaveChangesAsync(cancellationToken);

        return (await db.Sessions.Include(s => s.Modes).AsNoTracking()
            .FirstAsync(s => s.SessionId == cloneId, cancellationToken));
    }
}

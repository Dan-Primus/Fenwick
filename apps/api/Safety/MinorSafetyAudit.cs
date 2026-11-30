using Fenwick.Api.Data;
using Fenwick.Api.Domain;

namespace Fenwick.Api.Safety;

/// <summary>An append-only audit record of a gate decision where a minor referent was involved.</summary>
public sealed record MinorSafetyAuditEntry(
    Guid? SessionId,
    string RawInput,
    string? ResolvedReferent,
    ContentRating SessionRating,
    bool CommercialMode,
    bool Blocked);

/// <summary>Sink for gate audit records. Abstracted so the gate/service unit-test without a DB.</summary>
public interface IMinorSafetyAuditSink
{
    Task RecordAsync(MinorSafetyAuditEntry entry, CancellationToken cancellationToken = default);
}

/// <summary>Persists audit records to Postgres via <see cref="FenwickDbContext"/> (append-only).</summary>
public sealed class EfMinorSafetyAuditSink(FenwickDbContext db) : IMinorSafetyAuditSink
{
    public async Task RecordAsync(MinorSafetyAuditEntry entry, CancellationToken cancellationToken = default)
    {
        db.MinorSafetyAuditEvents.Add(new MinorSafetyAuditEvent
        {
            AuditEventId = Guid.NewGuid(),
            SessionId = entry.SessionId,
            RawInput = entry.RawInput,
            ResolvedReferent = entry.ResolvedReferent,
            SessionRating = entry.SessionRating,
            CommercialMode = entry.CommercialMode,
            Blocked = entry.Blocked,
            CreatedAt = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync(cancellationToken);
    }
}

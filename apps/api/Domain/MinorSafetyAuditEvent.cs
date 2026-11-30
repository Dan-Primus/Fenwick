namespace Fenwick.Api.Domain;

/// <summary>
/// Append-only audit record for the minor-safety input gate (§4.5). Every positive match is a
/// hard block and is logged here with the resolved referent and the session mode at the time.
/// The gate logic itself is P1 code and lives outside the tunable mode matrix; this table only
/// records its decisions and is never overwritten.
/// </summary>
public class MinorSafetyAuditEvent
{
    public Guid AuditEventId { get; set; }

    /// <summary>Nullable: the gate runs on every input, including before a session is established.</summary>
    public Guid? SessionId { get; set; }

    public required string RawInput { get; set; }

    /// <summary>The coreference-resolved referent that triggered the match, if any.</summary>
    public string? ResolvedReferent { get; set; }

    public ContentRating SessionRating { get; set; }

    public bool CommercialMode { get; set; }

    /// <summary>True when the gate hard-blocked the input.</summary>
    public bool Blocked { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

namespace Fenwick.Api.Domain;

/// <summary>
/// Provenance record for a forked session (P5). A clone is a full snapshot that diverges with no
/// live back-link to the source timeline. Minor characters from the source may appear in a
/// higher-rated clone only as ReferenceOnly narrative facts — never rendered, voiced, or interactive.
/// Stub table now; logic lands in P5.
/// </summary>
public class SessionClone
{
    public Guid SessionCloneId { get; set; }

    public Guid SourceSessionId { get; set; }

    public Guid CloneSessionId { get; set; }

    public string? ClonePurpose { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

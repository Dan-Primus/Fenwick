namespace Fenwick.Api.Domain;

/// <summary>
/// An asynchronous portrait-render request (P4). Enqueued by the portrait endpoint and processed by a
/// background worker so generation never blocks the request. Durable: a job left Queued/Running when
/// the process stops is still in the table to be picked up again.
/// </summary>
public class RenderJob
{
    public Guid RenderJobId { get; set; }

    public Guid SessionId { get; set; }

    public Guid CharacterId { get; set; }

    public RenderJobStatus Status { get; set; }

    /// <summary>The approved image asset produced on success.</summary>
    public Guid? ImageAssetId { get; set; }

    /// <summary>A short failure reason when <see cref="Status"/> is <see cref="RenderJobStatus.Failed"/>.</summary>
    public string? Error { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

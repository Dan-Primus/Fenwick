namespace Fenwick.Api.Domain;

// -------------------------------------------------------------------------------------------------
// Media entities. These are created now so the schema shape is settled, but they carry no logic
// until the image pipeline (P3) and async media delivery (P4).
// -------------------------------------------------------------------------------------------------

/// <summary>A generated or uploaded image. Only <see cref="ImageStatus.Approved"/> is trusted.</summary>
public class ImageAsset
{
    public Guid ImageAssetId { get; set; }

    public ImageSource Source { get; set; }

    /// <summary>The character this image depicts, if any (null for scene-only or unattached images).</summary>
    public Guid? CharacterId { get; set; }

    /// <summary>Backend provenance, e.g. the generation prompt id + filename.</summary>
    public string? SourceReference { get; set; }

    /// <summary>Key into the approved store; set only once the asset is <see cref="ImageStatus.Approved"/>.</summary>
    public string? FilePath { get; set; }

    public ImageStatus Status { get; set; }

    /// <summary>Quarantine/staging location before an asset is promoted to the store.</summary>
    public string? StoragePathStaging { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// Versioned moderation score. New scores add rows and flip <see cref="IsCurrent"/>; originals
/// are never overwritten — this is an audit trail.
/// </summary>
public class ImageScore
{
    public Guid ImageScoreId { get; set; }

    public Guid ImageAssetId { get; set; }

    public ScoredBy ScoredBy { get; set; }

    /// <summary>JSONB per-category severity scores.</summary>
    public string? Categories { get; set; }

    public bool IsCurrent { get; set; }

    public string? ReviewerId { get; set; }

    public string? ReviewNotes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// A LoRA asset with license governance. <see cref="CommercialSafe"/> is a human-reviewed bit,
/// deliberately separate from parsed license text, and gates use in commercial-mode sessions.
/// </summary>
public class LoraAsset
{
    public Guid LoraId { get; set; }

    public LoraSource Source { get; set; }

    public string? SourceRef { get; set; }

    /// <summary>Must match the inference backend (flux/sdxl/pony).</summary>
    public string? BaseModel { get; set; }

    public string? FilePath { get; set; }

    public string? LicenseType { get; set; }

    /// <summary>Human-reviewed commercial-use flag; enforced server-side.</summary>
    public bool CommercialSafe { get; set; }

    public string? ReviewedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

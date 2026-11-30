namespace Fenwick.Api.Media;

/// <summary>
/// Where image bytes live on disk. Staged (untrusted) bytes and approved (served) bytes are kept in
/// separate roots so an asset is physically moved across the trust boundary only on approval.
/// </summary>
public sealed class MediaStorageOptions
{
    public const string SectionName = "MediaStorage";

    /// <summary>Quarantine root for freshly generated/uploaded bytes awaiting a decision.</summary>
    public string StagingPath { get; set; } = "media-store/staging";

    /// <summary>Served root; a file lands here only once its asset is approved.</summary>
    public string ApprovedPath { get; set; } = "media-store/approved";
}

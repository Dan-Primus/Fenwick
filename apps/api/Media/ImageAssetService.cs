using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Media;

/// <summary>Approved image bytes ready to serve.</summary>
public sealed record ImageBytes(byte[] Bytes, string MediaType);

/// <summary>
/// The <see cref="ImageAsset"/> lifecycle (P3), fail-closed throughout. A new image is <b>staged</b>
/// as <see cref="ImageStatus.Pending"/> with its bytes in the quarantine root — never served. Only an
/// explicit <see cref="ApproveAsync"/> (driven by the scoring step) moves the bytes into the approved
/// root and flips the status; rejection discards the staged bytes. <see cref="GetApprovedAsync"/> — the
/// one read path a request handler uses — returns bytes only for an approved asset, so anything not
/// positively approved is simply not serveable.
/// </summary>
public sealed class ImageAssetService(FenwickDbContext db, IImageStore store)
{
    /// <summary>Stages freshly generated/uploaded bytes as a Pending asset. Not yet serveable.</summary>
    public async Task<ImageAsset> StageAsync(
        GeneratedImage image, ImageSource source, Guid? characterId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);

        var stagingKey = await store.SaveToStagingAsync(
            image.Bytes, ExtensionFor(image.MediaType), cancellationToken);

        var asset = new ImageAsset
        {
            ImageAssetId = Guid.NewGuid(),
            Source = source,
            CharacterId = characterId,
            SourceReference = image.SourceReference,
            Status = ImageStatus.Pending,
            StoragePathStaging = stagingKey,
            FilePath = null,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.ImageAssets.Add(asset);
        await db.SaveChangesAsync(cancellationToken);
        return asset;
    }

    /// <summary>
    /// Promotes a staged asset into the approved store. Driven by the scoring step — never by a
    /// request handler directly. Idempotent for an already-approved asset; a rejected asset cannot
    /// be approved.
    /// </summary>
    public async Task<ImageAsset> ApproveAsync(Guid assetId, CancellationToken cancellationToken = default)
    {
        var asset = await FindAsync(assetId, cancellationToken);

        if (asset.Status == ImageStatus.Approved)
        {
            return asset;
        }
        if (asset.Status == ImageStatus.Rejected)
        {
            throw new InvalidOperationException("A rejected image asset cannot be approved.");
        }
        if (string.IsNullOrEmpty(asset.StoragePathStaging))
        {
            throw new InvalidOperationException("The asset has no staged bytes to promote.");
        }

        asset.FilePath = await store.PromoteAsync(asset.StoragePathStaging, cancellationToken);
        asset.StoragePathStaging = null;
        asset.Status = ImageStatus.Approved;
        await db.SaveChangesAsync(cancellationToken);
        return asset;
    }

    /// <summary>Rejects an asset and discards its staged bytes. An approved asset cannot be rejected.</summary>
    public async Task<ImageAsset> RejectAsync(Guid assetId, CancellationToken cancellationToken = default)
    {
        var asset = await FindAsync(assetId, cancellationToken);

        if (asset.Status == ImageStatus.Approved)
        {
            throw new InvalidOperationException("An approved image asset cannot be rejected.");
        }

        await DiscardStagedAsync(asset, cancellationToken);
        asset.Status = ImageStatus.Rejected;
        await db.SaveChangesAsync(cancellationToken);
        return asset;
    }

    /// <summary>Quarantines an asset for human review, keeping its staged bytes available.</summary>
    public async Task<ImageAsset> QuarantineAsync(Guid assetId, CancellationToken cancellationToken = default)
    {
        var asset = await FindAsync(assetId, cancellationToken);

        if (asset.Status == ImageStatus.Approved)
        {
            throw new InvalidOperationException("An approved image asset cannot be quarantined.");
        }

        asset.Status = ImageStatus.Quarantined;
        await db.SaveChangesAsync(cancellationToken);
        return asset;
    }

    /// <summary>
    /// The only serve path: returns bytes for an approved asset, or null for anything else. This is
    /// the fail-closed gate — a pending, quarantined, or rejected asset is never returned.
    /// </summary>
    public async Task<ImageBytes?> GetApprovedAsync(Guid assetId, CancellationToken cancellationToken = default)
    {
        var asset = await db.ImageAssets.AsNoTracking()
            .FirstOrDefaultAsync(a => a.ImageAssetId == assetId, cancellationToken);

        if (asset is null || asset.Status != ImageStatus.Approved || string.IsNullOrEmpty(asset.FilePath))
        {
            return null;
        }

        var bytes = await store.ReadApprovedAsync(asset.FilePath, cancellationToken);
        return bytes is null ? null : new ImageBytes(bytes, MediaTypeFor(asset.FilePath));
    }

    private async Task<ImageAsset> FindAsync(Guid assetId, CancellationToken cancellationToken) =>
        await db.ImageAssets.FirstOrDefaultAsync(a => a.ImageAssetId == assetId, cancellationToken)
        ?? throw new KeyNotFoundException($"Image asset {assetId} not found.");

    private async Task DiscardStagedAsync(ImageAsset asset, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(asset.StoragePathStaging))
        {
            await store.DeleteStagingAsync(asset.StoragePathStaging, cancellationToken);
            asset.StoragePathStaging = null;
        }
    }

    private static string ExtensionFor(string mediaType) => mediaType switch
    {
        "image/jpeg" => ".jpg",
        "image/webp" => ".webp",
        _ => ".png"
    };

    private static string MediaTypeFor(string key) => Path.GetExtension(key).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        _ => "image/png"
    };
}

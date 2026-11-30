using System.Text.Json;
using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Media;

/// <summary>
/// Runs moderation on a staged asset and drives the lifecycle from the verdict (P3). It records a
/// versioned <see cref="ImageScore"/> (audit trail — prior scores stay, only <c>IsCurrent</c> moves)
/// and then approves, quarantines, or rejects via <see cref="ImageAssetService"/>. The verdict is the
/// <em>only</em> thing that promotes an asset, so nothing reaches the approved store unscored.
/// </summary>
public sealed class ImageModerationService(
    FenwickDbContext db,
    IImageStore store,
    IImageModerationScorer scorer,
    ImageAssetService assets)
{
    public async Task<ImageAsset> ScoreAndApplyAsync(Guid assetId, CancellationToken cancellationToken = default)
    {
        var asset = await db.ImageAssets.FirstOrDefaultAsync(a => a.ImageAssetId == assetId, cancellationToken)
            ?? throw new KeyNotFoundException($"Image asset {assetId} not found.");

        if (string.IsNullOrEmpty(asset.StoragePathStaging))
        {
            throw new InvalidOperationException("The asset has no staged bytes to score.");
        }

        var bytes = await store.ReadStagingAsync(asset.StoragePathStaging, cancellationToken)
            ?? throw new InvalidOperationException("Staged bytes for the asset are missing.");

        var verdict = await scorer.ScoreAsync(bytes, asset.Source, cancellationToken);
        await RecordScoreAsync(assetId, verdict, cancellationToken);

        return verdict.Outcome switch
        {
            ModerationOutcome.Approve => await assets.ApproveAsync(assetId, cancellationToken),
            ModerationOutcome.Reject => await assets.RejectAsync(assetId, cancellationToken),
            // Fail-closed default: anything not a clear pass is held, never served.
            _ => await assets.QuarantineAsync(assetId, cancellationToken)
        };
    }

    private async Task RecordScoreAsync(Guid assetId, ModerationVerdict verdict, CancellationToken cancellationToken)
    {
        // Append-only audit: demote any prior current score, then add the new current one.
        var priorCurrent = await db.ImageScores
            .Where(s => s.ImageAssetId == assetId && s.IsCurrent)
            .ToListAsync(cancellationToken);
        foreach (var prior in priorCurrent)
        {
            prior.IsCurrent = false;
        }

        db.ImageScores.Add(new ImageScore
        {
            ImageScoreId = Guid.NewGuid(),
            ImageAssetId = assetId,
            ScoredBy = ScoredBy.Auto,
            Categories = JsonSerializer.Serialize(verdict.Categories),
            IsCurrent = true,
            ReviewNotes = verdict.Notes,
            CreatedAt = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync(cancellationToken);
    }
}

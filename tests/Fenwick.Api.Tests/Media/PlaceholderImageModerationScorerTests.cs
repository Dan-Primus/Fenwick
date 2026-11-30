using Fenwick.Api.Domain;
using Fenwick.Api.Media;

namespace Fenwick.Api.Tests.Media;

public class PlaceholderImageModerationScorerTests
{
    private static readonly byte[] SomeBytes = [1, 2, 3];

    [Fact]
    public async Task GeneratedImage_IsApproved()
    {
        var verdict = await new PlaceholderImageModerationScorer().ScoreAsync(SomeBytes, ImageSource.Generated);
        Assert.Equal(ModerationOutcome.Approve, verdict.Outcome);
    }

    [Fact]
    public async Task UploadedImage_IsQuarantinedNeverAutoApproved()
    {
        var verdict = await new PlaceholderImageModerationScorer().ScoreAsync(SomeBytes, ImageSource.Uploaded);
        Assert.Equal(ModerationOutcome.Quarantine, verdict.Outcome);
    }

    [Fact]
    public async Task EmptyBytes_AreRejected()
    {
        var verdict = await new PlaceholderImageModerationScorer().ScoreAsync([], ImageSource.Generated);
        Assert.Equal(ModerationOutcome.Reject, verdict.Outcome);
    }
}

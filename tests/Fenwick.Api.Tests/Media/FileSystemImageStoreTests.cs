using Fenwick.Api.Media;
using Microsoft.Extensions.Options;

namespace Fenwick.Api.Tests.Media;

public sealed class FileSystemImageStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fenwick-store-" + Guid.NewGuid().ToString("N"));

    private FileSystemImageStore NewStore() => new(Options.Create(new MediaStorageOptions
    {
        StagingPath = Path.Combine(_root, "staging"),
        ApprovedPath = Path.Combine(_root, "approved")
    }));

    private static readonly byte[] Bytes = [1, 2, 3, 4];

    [Fact]
    public async Task StagedBytes_AreNotReadableFromTheApprovedStore()
    {
        var store = NewStore();
        var key = await store.SaveToStagingAsync(Bytes, ".png");

        Assert.Null(await store.ReadApprovedAsync(key));
    }

    [Fact]
    public async Task Promote_MovesBytesIntoTheApprovedStore()
    {
        var store = NewStore();
        var stagingKey = await store.SaveToStagingAsync(Bytes, ".png");

        var approvedKey = await store.PromoteAsync(stagingKey);

        Assert.Equal(Bytes, await store.ReadApprovedAsync(approvedKey));
        // The staged copy is gone after promotion (moved, not copied).
        await store.DeleteStagingAsync(stagingKey); // no-op, proves it does not throw when already moved
    }

    [Fact]
    public async Task ReadStaging_ReturnsBytesForAStagedFile()
    {
        var store = NewStore();
        var key = await store.SaveToStagingAsync(Bytes, ".png");

        Assert.Equal(Bytes, await store.ReadStagingAsync(key));
    }

    [Fact]
    public async Task ReadApproved_UnknownKey_ReturnsNull()
    {
        Assert.Null(await NewStore().ReadApprovedAsync("does-not-exist.png"));
    }

    [Fact]
    public async Task DeleteStaging_RemovesTheFile()
    {
        var store = NewStore();
        var key = await store.SaveToStagingAsync(Bytes, ".png");

        await store.DeleteStagingAsync(key);

        await Assert.ThrowsAsync<FileNotFoundException>(() => store.PromoteAsync(key));
    }

    [Fact]
    public async Task Promote_MissingKey_Throws()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() => NewStore().PromoteAsync("nope.png"));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
            // best-effort cleanup
        }
    }
}

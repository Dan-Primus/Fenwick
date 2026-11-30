using Microsoft.Extensions.Options;

namespace Fenwick.Api.Media;

/// <summary>
/// Stores image bytes across the staging → approved trust boundary. Keys are opaque, server-generated
/// filenames; a file is physically moved from staging to approved only when its asset is promoted.
/// </summary>
public interface IImageStore
{
    /// <summary>Writes bytes to the staging root. Returns an opaque storage key.</summary>
    Task<string> SaveToStagingAsync(byte[] bytes, string extension, CancellationToken cancellationToken = default);

    /// <summary>Moves a staged file into the approved root. Returns the approved key.</summary>
    Task<string> PromoteAsync(string stagingKey, CancellationToken cancellationToken = default);

    /// <summary>Reads a staged file's bytes (for scoring or human review), or null if gone.</summary>
    Task<byte[]?> ReadStagingAsync(string stagingKey, CancellationToken cancellationToken = default);

    /// <summary>Reads an approved file's bytes, or null if the key resolves to nothing.</summary>
    Task<byte[]?> ReadApprovedAsync(string approvedKey, CancellationToken cancellationToken = default);

    /// <summary>Deletes a staged file (e.g. on rejection). No-op if already gone.</summary>
    Task DeleteStagingAsync(string stagingKey, CancellationToken cancellationToken = default);
}

/// <summary>
/// Filesystem-backed <see cref="IImageStore"/>. Keys are bare GUID filenames, so path traversal is
/// impossible; every resolve still reduces the key with <see cref="Path.GetFileName(string)"/> as a
/// belt-and-suspenders guard before combining it with a root.
/// </summary>
public sealed class FileSystemImageStore : IImageStore
{
    private readonly string _stagingRoot;
    private readonly string _approvedRoot;

    public FileSystemImageStore(IOptions<MediaStorageOptions> options)
    {
        var o = options.Value;
        _stagingRoot = Path.GetFullPath(o.StagingPath);
        _approvedRoot = Path.GetFullPath(o.ApprovedPath);
        Directory.CreateDirectory(_stagingRoot);
        Directory.CreateDirectory(_approvedRoot);
    }

    public async Task<string> SaveToStagingAsync(
        byte[] bytes, string extension, CancellationToken cancellationToken = default)
    {
        var key = Guid.NewGuid().ToString("N") + Normalize(extension);
        await File.WriteAllBytesAsync(Path.Combine(_stagingRoot, key), bytes, cancellationToken);
        return key;
    }

    public async Task<string> PromoteAsync(string stagingKey, CancellationToken cancellationToken = default)
    {
        var source = Resolve(_stagingRoot, stagingKey);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException($"No staged image for key '{stagingKey}'.", source);
        }

        var approvedKey = Path.GetFileName(stagingKey);
        var destination = Path.Combine(_approvedRoot, approvedKey);
        File.Move(source, destination, overwrite: true);
        await Task.CompletedTask;
        return approvedKey;
    }

    public async Task<byte[]?> ReadStagingAsync(string stagingKey, CancellationToken cancellationToken = default)
    {
        var path = Resolve(_stagingRoot, stagingKey);
        if (!File.Exists(path))
        {
            return null;
        }
        return await File.ReadAllBytesAsync(path, cancellationToken);
    }

    public async Task<byte[]?> ReadApprovedAsync(string approvedKey, CancellationToken cancellationToken = default)
    {
        var path = Resolve(_approvedRoot, approvedKey);
        if (!File.Exists(path))
        {
            return null;
        }
        return await File.ReadAllBytesAsync(path, cancellationToken);
    }

    public Task DeleteStagingAsync(string stagingKey, CancellationToken cancellationToken = default)
    {
        var path = Resolve(_stagingRoot, stagingKey);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
        return Task.CompletedTask;
    }

    private static string Resolve(string root, string key) => Path.Combine(root, Path.GetFileName(key));

    private static string Normalize(string extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return ".png";
        }
        return extension.StartsWith('.') ? extension : "." + extension;
    }
}

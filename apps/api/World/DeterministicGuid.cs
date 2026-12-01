using System.Security.Cryptography;
using System.Text;

namespace Fenwick.Api.World;

/// <summary>
/// Stable slug&#8594;Guid mapping. Seed data references entities by human-readable slug; this turns a
/// slug into the same Guid on every run (SHA-256 over a fixed namespace, stamped with the RFC 4122
/// version-5 and variant bits), so re-seeding is idempotent without writing generated keys back into
/// the source data.
/// </summary>
public static class DeterministicGuid
{
    // A fixed prefix that namespaces Fenwick world-seed keys. Never change it: doing so would repoint
    // every slug at a new Guid and orphan previously seeded rows.
    private const string Namespace = "fenwick-world:";

    public static Guid From(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Namespace + key));

        Span<byte> guid = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(guid);

        // Stamp a well-formed UUID: version 5 (name-based) and the RFC 4122 variant.
        guid[6] = (byte)((guid[6] & 0x0F) | 0x50);
        guid[8] = (byte)((guid[8] & 0x3F) | 0x80);

        return new Guid(guid);
    }
}

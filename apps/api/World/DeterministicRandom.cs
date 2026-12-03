namespace Fenwick.Api.World;

/// <summary>
/// Stable, process-independent pseudo-randomness for the world engine. Unlike <see cref="HashCode"/>
/// (randomized per run), these rolls are reproducible: the same inputs always yield the same value,
/// which is what makes "who is at the store" a deterministic query rather than a generation.
/// </summary>
public static class DeterministicRandom
{
    /// <summary>Returns a stable value in [0, 1) derived from the given seed components.</summary>
    public static double Unit(Guid a, Guid b, int tick, Guid c)
    {
        Span<byte> buffer = stackalloc byte[52];
        a.TryWriteBytes(buffer[..16]);
        b.TryWriteBytes(buffer.Slice(16, 16));
        BitConverter.TryWriteBytes(buffer.Slice(32, 4), tick);
        c.TryWriteBytes(buffer.Slice(36, 16));
        return ToUnit(Fnv1a64(buffer));
    }

    /// <summary>Returns a stable value in [0, 1) derived from four ids and a tick (e.g. session, rumor,
    /// teller, receiver at a tick — a single gossip edge roll). Argument order matters.</summary>
    public static double Unit(Guid a, Guid b, Guid c, Guid d, int tick)
    {
        Span<byte> buffer = stackalloc byte[68];
        a.TryWriteBytes(buffer[..16]);
        b.TryWriteBytes(buffer.Slice(16, 16));
        c.TryWriteBytes(buffer.Slice(32, 16));
        d.TryWriteBytes(buffer.Slice(48, 16));
        BitConverter.TryWriteBytes(buffer.Slice(64, 4), tick);
        return ToUnit(Fnv1a64(buffer));
    }

    /// <summary>Returns a stable value in [0, 1) derived from a session and tick.</summary>
    public static double Unit(Guid session, int tick)
    {
        Span<byte> buffer = stackalloc byte[20];
        session.TryWriteBytes(buffer[..16]);
        BitConverter.TryWriteBytes(buffer.Slice(16, 4), tick);
        return ToUnit(Fnv1a64(buffer));
    }

    private static ulong Fnv1a64(ReadOnlySpan<byte> data)
    {
        const ulong offset = 1469598103934665603UL;
        const ulong prime = 1099511628211UL;

        var hash = offset;
        foreach (var b in data)
        {
            hash ^= b;
            hash *= prime;
        }

        return hash;
    }

    // Top 53 bits → a double in [0, 1), the standard stable mapping.
    private static double ToUnit(ulong hash) => (hash >> 11) * (1.0 / (1UL << 53));
}

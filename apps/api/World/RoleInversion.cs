using Fenwick.Api.World.Presence;

namespace Fenwick.Api.World;

/// <summary>
/// Role inversion (§4.2): the player can take over a role (e.g. become the clerk). When they do,
/// the NPC whose role they assumed is no longer a separate presence, and NPCs are routed to the
/// player's location with the player initiating. Modelled off <c>Session.PlayerRole</c>.
/// </summary>
public sealed record RoleAssignment(string Role, Guid LocationId, Guid ReplacedCharacterId);

public static class RoleInversion
{
    /// <summary>True when the player currently occupies a role (has flipped from guest to resident).</summary>
    public static bool IsActive(string? playerRole) => !string.IsNullOrWhiteSpace(playerRole);

    /// <summary>
    /// Removes the NPC the player is standing in for from a presence roster — the player is that
    /// character now, so the NPC is not independently present.
    /// </summary>
    public static IReadOnlyList<Guid> ApplyToPresence(
        IReadOnlyList<Guid> present,
        RoleAssignment? assignment)
    {
        if (assignment is null)
        {
            return present;
        }

        return present.Where(id => id != assignment.ReplacedCharacterId).ToList();
    }

    /// <summary>
    /// When the player holds a location role, NPCs scheduled elsewhere are drawn to the player's
    /// location — who initiates flips from the player visiting to NPCs arriving.
    /// </summary>
    public static bool NpcsInitiate(string? playerRole) => IsActive(playerRole);
}

namespace Fenwick.Api.Domain;

/// <summary>
/// A town in the world. The seeded world has two: Halden Cove and its neighbor Cairn's Reach.
/// <see cref="Session.TownId"/> scopes a play session to a town, and <see cref="Place.TownId"/>
/// places locations within one.
/// </summary>
public class Town
{
    public Guid TownId { get; set; }

    public required string Name { get; set; }

    /// <summary>
    /// Immutable scene-setting description, analogous to <see cref="Character.LockedDescription"/>
    /// and composable into generation prompts.
    /// </summary>
    public required string LockedDescription { get; set; }

    /// <summary>Optional "one town over" neighbor, for travel and flavor. Self-reference.</summary>
    public Guid? NeighborTownId { get; set; }
    public Town? NeighborTown { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

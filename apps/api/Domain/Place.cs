namespace Fenwick.Api.Domain;

/// <summary>
/// Location-specific facet of a <see cref="Character"/> whose <see cref="Character.CharacterType"/>
/// is <see cref="CharacterType.Location"/>. It shares its primary key with that character row (1:1),
/// keeping place-only fields off the shared character table — mirroring how <see cref="SessionModes"/>
/// hangs off <see cref="Session"/> and <see cref="CharacterRatingRules"/> off <see cref="Character"/>.
/// </summary>
public class Place
{
    /// <summary>PK and FK to the owning <see cref="Character"/> (the location row).</summary>
    public Guid CharacterId { get; set; }
    public Character Character { get; set; } = default!;

    /// <summary>The town this location sits in; null until assigned.</summary>
    public Guid? TownId { get; set; }
    public Town? Town { get; set; }

    public PlaceCategory Category { get; set; }

    /// <summary>
    /// Optional containing location (e.g. the bandstand within The Commons). Self-reference to the
    /// character of another <see cref="CharacterType.Location"/>.
    /// </summary>
    public Guid? ParentLocationId { get; set; }
    public Character? ParentLocation { get; set; }
}

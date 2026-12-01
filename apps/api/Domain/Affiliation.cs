namespace Fenwick.Api.Domain;

/// <summary>
/// A durable person&#8594;place bond: who owns, works at, lives at, or regularly frequents a location.
/// Distinct from presence/schedule (<c>ScheduleEntry</c>), which says <em>when</em> a character is
/// actually there. <see cref="LocationId"/> references a <see cref="CharacterType.Location"/> character;
/// <see cref="CharacterId"/> references the person.
/// </summary>
public class Affiliation
{
    public Guid AffiliationId { get; set; }

    public Guid CharacterId { get; set; }
    public Character Character { get; set; } = default!;

    public Guid LocationId { get; set; }
    public Character Location { get; set; } = default!;

    public AffiliationKind Kind { get; set; }
}

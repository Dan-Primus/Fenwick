namespace Fenwick.Api.Domain;

/// <summary>
/// Provenance for a deliberately authored adult identity (SCRUM-6). When an author chooses to carry a
/// canonical minor forward into adulthood, the result is a <em>new</em> adult <see cref="Character"/>
/// with its own locked description and seed image — never a mutation of the minor row. This record ties
/// the two together for audit and display.
///
/// It is audit-only: it carries <strong>no</strong> gate meaning. The origin stays
/// <see cref="Character.OriginatesAsMinor"/> and reference-only forever, and nothing about this link
/// can make the origin renderable, voiceable, or interactable. The config-immune minor-safety gate
/// never reads this table.
/// </summary>
public class AuthoredIdentity
{
    public Guid AuthoredIdentityId { get; set; }

    /// <summary>The canonical minor the adult identity was authored from. Never modified.</summary>
    public Guid OriginCharacterId { get; set; }
    public Character OriginCharacter { get; set; } = default!;

    /// <summary>The newly created adult character.</summary>
    public Guid AdultCharacterId { get; set; }
    public Character AdultCharacter { get; set; } = default!;

    /// <summary>Who authored it (placeholder owner until real auth lands). Audit only.</summary>
    public string? AuthoredByUserId { get; set; }

    /// <summary>Optional authoring note.</summary>
    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

namespace Fenwick.Api.Domain;

/// <summary>
/// A directed person&#8596;person edge (kinship or social), read as "<see cref="FromCharacterId"/> is
/// <see cref="Kind"/> of <see cref="ToCharacterId"/>" — e.g. From is the <see cref="RelationshipKind.Parent"/>
/// of To. Reciprocal relations (Parent/Child, Grandparent/Grandchild) are stored as two rows so each
/// direction reads naturally; symmetric ones (Spouse, Sibling, Friend, Rival) may likewise be stored
/// both ways by the seeding layer.
/// </summary>
public class Relationship
{
    public Guid RelationshipId { get; set; }

    public Guid FromCharacterId { get; set; }
    public Character FromCharacter { get; set; } = default!;

    public Guid ToCharacterId { get; set; }
    public Character ToCharacter { get; set; } = default!;

    public RelationshipKind Kind { get; set; }
}

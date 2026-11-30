namespace Fenwick.Api.Domain;

/// <summary>
/// A character, NPC, or location. Locations reuse this row with mood/memory left null.
/// The <see cref="LockedDescription"/> is the immutable identity anchor and is always
/// composed into any generation prompt alongside the LoRA (never replaced by player input).
/// </summary>
public class Character
{
    public Guid CharacterId { get; set; }

    public required string Name { get; set; }

    public CharacterType CharacterType { get; set; }

    /// <summary>Optional LoRA used for high-fidelity rendering of primary characters (P3).</summary>
    public Guid? LoraId { get; set; }

    /// <summary>Seed image for reference-conditioned variants (Pipeline B, P3).</summary>
    public string? SeedImagePath { get; set; }

    public required string LockedDescription { get; set; }

    /// <summary>JSONB personality traits.</summary>
    public string? Personality { get; set; }

    /// <summary>JSONB mood state; null for locations.</summary>
    public string? Mood { get; set; }

    /// <summary>Rolling compressed memory digest injected into prompts; null for locations.</summary>
    public string? MemoryDigest { get; set; }

    public int? Age { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public CharacterRatingRules? RatingRules { get; set; }
}

/// <summary>
/// Rating rules derived from a character's age. These are produced by the deterministic
/// rule-derivation pipeline (P2), never set freely, and enforce the minor interaction floor.
/// </summary>
public class CharacterRatingRules
{
    public Guid CharacterRatingRulesId { get; set; }

    public Guid CharacterId { get; set; }
    public Character Character { get; set; } = default!;

    public int? MinAge { get; set; }

    /// <summary>Session ratings at or above this value may not interact with the character.</summary>
    public ContentRating? MaxRatingExcl { get; set; }

    /// <summary>Minimum session rating at which the character may appear.</summary>
    public ContentRating? MinRatingIncl { get; set; }

    /// <summary>Hard ceiling on the character's own dialogue, outside the tunable mode matrix.</summary>
    public InteractionFloor InteractionFloor { get; set; }

    /// <summary>When true the character is narrative-only: never live, rendered, or voiced.</summary>
    public bool ReferenceOnly { get; set; }
}

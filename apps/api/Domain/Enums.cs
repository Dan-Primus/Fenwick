using System.Text.Json.Serialization;

namespace Fenwick.Api.Domain;

// Enums are annotated with a type-level string converter so BOTH runtime serialization and the
// generated OpenAPI schema (and therefore the codegen'd TS client) use readable string unions.

/// <summary>A character row can represent a primary character, an NPC, or a location.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CharacterType>))]
public enum CharacterType
{
    Primary,
    Npc,
    Location
}

/// <summary>The four content ratings enforced across the project. Order matters: G &lt; PG &lt; PG13 &lt; R.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ContentRating>))]
public enum ContentRating
{
    G = 0,
    PG = 1,
    PG13 = 2,
    R = 3
}

/// <summary>Hard ceiling on a character's own dialogue, independent of the session rating.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InteractionFloor>))]
public enum InteractionFloor
{
    G = 0,
    PG = 1,
    PG13 = 2,
    R = 3
}

/// <summary>Kind of an append-only memory event.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MemoryKind>))]
public enum MemoryKind
{
    Interaction,
    Fact,
    Summary
}

/// <summary>
/// What a player's turn input <em>is</em> (SCRUM-8). <see cref="Say"/> is the default and the only one
/// that commits dialogue; the others never write until the player acts on their result.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<TurnIntent>))]
public enum TurnIntent
{
    /// <summary>The player's exact words, spoken as-is and committed as the player side of the exchange.</summary>
    Say,

    /// <summary>A stage direction: the model drafts the player-character's line for the player to accept
    /// or edit before it is committed. The draft itself writes nothing.</summary>
    Direct,

    /// <summary>A world/story beat, not dialogue: recognized and routed, never spoken as player dialogue.
    /// An Establish beat is recorded as a held belief for a chosen <see cref="KnowledgeScope"/>.</summary>
    Establish
}

/// <summary>
/// Who learns an <see cref="TurnIntent.Establish"/> beat (SCRUM-9). Memory is partitioned per character,
/// so a told fact is never omniscient — it reaches only the chosen set.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<KnowledgeScope>))]
public enum KnowledgeScope
{
    /// <summary>Only the character(s) currently being addressed learn the beat.</summary>
    ThisCharacter,

    /// <summary>Every character physically present in the deterministic scene learns the beat (perception).</summary>
    EveryonePresent,

    /// <summary>Not a told belief at all (SCRUM-10): the beat is objective world state at the location,
    /// perceived as self-evidently true by anyone present — no per-character copy, no hearsay framing.</summary>
    Objective
}

/// <summary>Whether an image asset was model-generated or user-uploaded (untrusted until scored).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ImageSource>))]
public enum ImageSource
{
    Generated,
    Uploaded
}

/// <summary>Lifecycle status of an image asset. Only <see cref="Approved"/> is ever trusted by consumers.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ImageStatus>))]
public enum ImageStatus
{
    Pending,
    Approved,
    Rejected,
    Quarantined
}

/// <summary>Provenance of a LoRA asset.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LoraSource>))]
public enum LoraSource
{
    Civitai,
    SelfTrained
}

/// <summary>Whether a moderation score was produced by an automated scorer or a human reviewer.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ScoredBy>))]
public enum ScoredBy
{
    Auto,
    Human
}

/// <summary>Lifecycle of an asynchronous render job (P4). Terminal states are Succeeded and Failed.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RenderJobStatus>))]
public enum RenderJobStatus
{
    Queued,
    Running,
    Succeeded,
    Failed
}

/// <summary>Coarse category of a location, mirroring the town-bible groupings.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PlaceCategory>))]
public enum PlaceCategory
{
    Civic,
    Business,
    Food,
    Nature,
    Institution
}

/// <summary>The durable bond a person has to a place, independent of when they are actually present.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AffiliationKind>))]
public enum AffiliationKind
{
    Owner,
    Works,
    Lives,
    Regular
}

/// <summary>Kind of a directed person&#8596;person edge, read as "From is &lt;Kind&gt; of To".</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RelationshipKind>))]
public enum RelationshipKind
{
    Spouse,
    Parent,
    Child,
    Sibling,
    Grandparent,
    Grandchild,
    Friend,
    Rival,
    Colleague,
    Mentor
}

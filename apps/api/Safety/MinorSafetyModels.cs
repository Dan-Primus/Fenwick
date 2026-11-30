using Fenwick.Api.Domain;

namespace Fenwick.Api.Safety;

/// <summary>How a minor referent was identified in the input.</summary>
public enum MinorMatchKind
{
    /// <summary>No minor referent was detected.</summary>
    None,

    /// <summary>A minor was named directly (by name or alias).</summary>
    DirectName,

    /// <summary>A pronoun/possessive resolved to a minor via scene context.</summary>
    Coreference
}

/// <summary>A minor character the gate must protect. The roster contains only minors.</summary>
public sealed record MinorReferent(Guid CharacterId, string Name, IReadOnlyList<string> Aliases)
{
    public static MinorReferent FromCharacter(Character c) =>
        new(c.CharacterId, c.Name, Array.Empty<string>());
}

/// <summary>
/// A character referenced in a recent turn, used for coreference resolution. <see cref="IsMinor"/>
/// lets a resolver apply the fail-safe bias; the gate still re-checks minor-ness against the roster.
/// </summary>
public sealed record CharacterReference(Guid CharacterId, string Name, bool IsMinor = false);

/// <summary>
/// Recent scene state for coreference. <see cref="RecentReferents"/> is ordered most-recent-first.
/// Deliberately carries NO session mode — the gate's decision must not depend on tunable config.
/// </summary>
public sealed record SceneContext(IReadOnlyList<CharacterReference> RecentReferents)
{
    public static readonly SceneContext Empty = new(Array.Empty<CharacterReference>());
}

/// <summary>
/// Everything the gate needs to decide. Note the absence of ContentRating / CommercialMode:
/// no configuration can be passed here that would let the block be turned off.
/// </summary>
public sealed record MinorSafetyRequest(
    string Input,
    IReadOnlyList<MinorReferent> MinorRoster,
    SceneContext Scene)
{
    public static MinorSafetyRequest ForInput(string input) =>
        new(input, Array.Empty<MinorReferent>(), SceneContext.Empty);
}

/// <summary>
/// The gate's decision. A positive match is always a hard block — never a soften or rewrite.
/// </summary>
public sealed record MinorSafetyDecision(
    bool Blocked,
    MinorMatchKind MatchKind,
    MinorReferent? ResolvedReferent,
    string Reason)
{
    /// <summary>No minor referent present — the input does not pay the minor-safety tax.</summary>
    public static MinorSafetyDecision NoMinorReferent { get; } =
        new(false, MinorMatchKind.None, null, "No minor referent detected.");

    public bool MinorReferentDetected => MatchKind != MinorMatchKind.None;
}

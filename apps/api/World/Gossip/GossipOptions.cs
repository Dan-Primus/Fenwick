namespace Fenwick.Api.World.Gossip;

/// <summary>
/// Tunables for belief propagation (SCRUM-11), bound from the <c>Gossip</c> config section. These shape
/// how fast and how far word travels; they are not a safety surface — every gossip write is gated by the
/// config-immune minor-safety gate regardless of these values, and minors never receive or pass on beliefs.
/// </summary>
public sealed class GossipOptions
{
    public const string SectionName = "Gossip";

    /// <summary>Master switch. Off means the world clock advances without word spreading.</summary>
    public bool Enabled { get; set; } = true;

    // ---- Edge strengths: per-tick chance a holder passes a belief along one connection (hop 0). ----

    /// <summary>Spouse, parent/child, sibling, grandparent/grandchild.</summary>
    public double FamilyWeight { get; set; } = 0.6;

    public double FriendWeight { get; set; } = 0.5;

    /// <summary>Colleague and mentor ties.</summary>
    public double WorkTieWeight { get; set; } = 0.35;

    /// <summary>Rivals talk, but grudgingly.</summary>
    public double RivalWeight { get; set; } = 0.1;

    /// <summary>Both affiliated with the same place (work there, live there, regulars).</summary>
    public double SharedAffiliationWeight { get; set; } = 0.2;

    /// <summary>Both actually present at the same place at the current tick (deterministic presence).</summary>
    public double CoPresenceWeight { get; set; } = 0.35;

    // ---- Distance and bounds. ----

    /// <summary>Multiplier applied per hop the teller is from the source (0.5 → each retelling half as likely).</summary>
    public double HopDecay { get; set; } = 0.5;

    /// <summary>A belief stops spreading once it is this many hops from the player's telling.</summary>
    public int MaxHops { get; set; } = 3;

    /// <summary>Hard cap on new belief copies written per tick, across all rumors.</summary>
    public int MaxSpreadsPerTick { get; set; } = 6;

    /// <summary>Hard cap on new copies of any single rumor per tick.</summary>
    public int MaxSpreadsPerRumorPerTick { get; set; } = 2;

    // ---- Drift (hearsay mutates). ----

    /// <summary>Chance a given retelling is paraphrased with a detail shifted. 0 disables drift.</summary>
    public double DriftChance { get; set; } = 0.25;

    /// <summary>At most this many drift (model) calls per tick, to bound latency.</summary>
    public int MaxDriftsPerTick { get; set; } = 1;
}

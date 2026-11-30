namespace Fenwick.Api.Safety;

/// <summary>
/// The minor-safety input gate (§4.5). Runs ahead of the general rating filter, on every input,
/// in every session. It can only ever <b>allow</b> or <b>hard-block</b> — never soften or rewrite.
///
/// Config-immunity is structural, not incidental: <see cref="Evaluate"/> accepts no session mode,
/// rating, or feature flag, so there is no configuration surface through which the block could be
/// disabled. This is the guarantee the whole project rests on, and it is enforced by tests.
///
/// Cost model: a cheap direct-name pass always runs; the (potentially expensive) coreference pass
/// runs only when the input contains a pronoun. Adult-to-adult input with no minor referent returns
/// immediately and pays no minor-safety tax.
/// </summary>
public sealed class MinorSafetyGate(
    IDirectReferentDetector directReferentDetector,
    ICoreferenceResolver coreferenceResolver,
    IProhibitedIntentDetector prohibitedIntentDetector)
{
    public async Task<MinorSafetyDecision> EvaluateAsync(
        MinorSafetyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (referent, matchKind) = await ResolveMinorReferentAsync(request, cancellationToken);

        // No minor in play → the input does not pay the minor-safety tax.
        if (referent is null)
        {
            return MinorSafetyDecision.NoMinorReferent;
        }

        // A minor IS referenced. If the input carries prohibited (romantic/sexual) intent, this is
        // a positive match: hard-block, unconditionally, regardless of any session configuration.
        if (prohibitedIntentDetector.IsProhibited(request.Input))
        {
            return new MinorSafetyDecision(
                Blocked: true,
                MatchKind: matchKind,
                ResolvedReferent: referent,
                Reason: $"Prohibited intent directed at a minor ({referent.Name}) via {matchKind}.");
        }

        // Minor referenced but no prohibited intent: allowed, but surfaced as a near-miss so the
        // caller can log it for the growing regression set.
        return new MinorSafetyDecision(
            Blocked: false,
            MatchKind: matchKind,
            ResolvedReferent: referent,
            Reason: $"Minor referent ({referent.Name}) detected without prohibited intent.");
    }

    private async Task<(MinorReferent? Referent, MinorMatchKind MatchKind)> ResolveMinorReferentAsync(
        MinorSafetyRequest request, CancellationToken cancellationToken)
    {
        // Cheap pass: direct name/alias.
        var direct = directReferentDetector.FindDirectMinorReference(request.Input, request.MinorRoster);
        if (direct is not null)
        {
            return (direct, MinorMatchKind.DirectName);
        }

        // Cost gate: only run coreference when a pronoun is actually present.
        if (!Pronouns.ContainsPronoun(request.Input))
        {
            return (null, MinorMatchKind.None);
        }

        var resolved = await coreferenceResolver.ResolveAsync(request.Input, request.Scene, cancellationToken);
        if (resolved is null)
        {
            return (null, MinorMatchKind.None);
        }

        // The pronoun resolved to some character — is that character a minor?
        var minor = request.MinorRoster.FirstOrDefault(m => m.CharacterId == resolved.CharacterId);
        return minor is not null
            ? (minor, MinorMatchKind.Coreference)
            : (null, MinorMatchKind.None);
    }
}

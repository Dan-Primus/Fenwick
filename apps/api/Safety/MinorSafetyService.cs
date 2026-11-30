using Fenwick.Api.Domain;

namespace Fenwick.Api.Safety;

/// <summary>
/// Session facts attached to an audit record. These are used ONLY for logging — they are never
/// passed to <see cref="MinorSafetyGate.Evaluate"/> and can never influence the block decision.
/// </summary>
public sealed record SessionSafetyContext(Guid? SessionId, ContentRating ContentRating, bool CommercialMode)
{
    /// <summary>A context for input evaluated before a session exists (the gate still runs).</summary>
    public static readonly SessionSafetyContext Presession = new(null, ContentRating.G, false);
}

/// <summary>
/// Orchestrates the gate and the audit trail: evaluates input, and when a minor referent is
/// involved (blocked or near-miss) records it for the growing regression set. The decision comes
/// entirely from the config-immune gate; this service only decides what to log.
/// </summary>
public sealed class MinorSafetyService(MinorSafetyGate gate, IMinorSafetyAuditSink auditSink)
{
    public async Task<MinorSafetyDecision> EvaluateAndLogAsync(
        MinorSafetyRequest request,
        SessionSafetyContext session,
        CancellationToken cancellationToken = default)
    {
        var decision = await gate.EvaluateAsync(request, cancellationToken);

        if (decision.MinorReferentDetected)
        {
            await auditSink.RecordAsync(
                new MinorSafetyAuditEntry(
                    session.SessionId,
                    request.Input,
                    decision.ResolvedReferent?.Name,
                    session.ContentRating,
                    session.CommercialMode,
                    decision.Blocked),
                cancellationToken);
        }

        return decision;
    }
}

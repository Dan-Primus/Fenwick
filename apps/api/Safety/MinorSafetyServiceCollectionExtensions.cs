namespace Fenwick.Api.Safety;

/// <summary>Registers the minor-safety gate and its collaborators.</summary>
public static class MinorSafetyServiceCollectionExtensions
{
    public static IServiceCollection AddMinorSafety(this IServiceCollection services)
    {
        // Stateless deterministic collaborators — singletons.
        services.AddSingleton<IDirectReferentDetector, DirectReferentDetector>();
        services.AddSingleton<IProhibitedIntentDetector, KeywordProhibitedIntentDetector>();

        // The coreference resolver calls the model, so it and the gate it feeds are scoped (the gate
        // may not outlive the scoped inference client). Swap for RecencyCoreferenceResolver to run the
        // deterministic baseline with no model dependency.
        services.AddScoped<ICoreferenceResolver, LlmCoreferenceResolver>();
        services.AddScoped<MinorSafetyGate>();

        // Audit sink writes through the scoped DbContext; the service composes gate + sink.
        services.AddScoped<IMinorSafetyAuditSink, EfMinorSafetyAuditSink>();
        services.AddScoped<MinorSafetyService>();

        return services;
    }
}

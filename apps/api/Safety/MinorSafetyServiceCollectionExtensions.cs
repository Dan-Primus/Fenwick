namespace Fenwick.Api.Safety;

/// <summary>Registers the minor-safety gate and its collaborators.</summary>
public static class MinorSafetyServiceCollectionExtensions
{
    public static IServiceCollection AddMinorSafety(this IServiceCollection services)
    {
        // Stateless deterministic collaborators — singletons.
        services.AddSingleton<IDirectReferentDetector, DirectReferentDetector>();
        services.AddSingleton<ICoreferenceResolver, RecencyCoreferenceResolver>();
        services.AddSingleton<IProhibitedIntentDetector, KeywordProhibitedIntentDetector>();
        services.AddSingleton<MinorSafetyGate>();

        // Audit sink writes through the scoped DbContext; the service composes gate + sink.
        services.AddScoped<IMinorSafetyAuditSink, EfMinorSafetyAuditSink>();
        services.AddScoped<MinorSafetyService>();

        return services;
    }
}

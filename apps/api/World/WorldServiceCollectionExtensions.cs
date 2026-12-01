using Fenwick.Api.World.Events;
using Fenwick.Api.World.Memory;
using Fenwick.Api.World.Presence;
using Microsoft.Extensions.Configuration;

namespace Fenwick.Api.World;

/// <summary>Registers the deterministic world engine and the NPC turn loop.</summary>
public static class WorldServiceCollectionExtensions
{
    public static IServiceCollection AddWorldEngine(this IServiceCollection services, IConfiguration configuration)
    {
        // Tunable, config-bound world-clock resolution (deterministic; see WorldClockOptions).
        services.Configure<WorldClockOptions>(configuration.GetSection(WorldClockOptions.SectionName));

        // Stateless deterministic engines.
        services.AddSingleton<IPresenceEngine, PresenceEngine>();
        services.AddSingleton<IEventSpawner, WeightedEventSpawner>();

        // Presence schedules are now derived from seeded affiliations (DB-backed); events remain a
        // code-backed demo table for now. Neither touches the deterministic engines.
        services.AddScoped<IScheduleProvider, AffiliationScheduleProvider>();
        services.AddSingleton<IEventTableProvider, DemoEventTableProvider>();

        services.AddSingleton<PromptAssembler>();
        services.AddScoped<WorldStateService>();
        services.AddScoped<MemorySummarizer>();
        services.AddScoped<NpcTurnService>();

        return services;
    }
}

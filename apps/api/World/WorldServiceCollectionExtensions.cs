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

        // Demo data providers — swap for DB-backed ones later without touching the engines.
        services.AddSingleton<IScheduleProvider, DemoScheduleProvider>();
        services.AddSingleton<IEventTableProvider, DemoEventTableProvider>();

        services.AddSingleton<PromptAssembler>();
        services.AddScoped<WorldStateService>();
        services.AddScoped<MemorySummarizer>();
        services.AddScoped<NpcTurnService>();

        return services;
    }
}

namespace Fenwick.Api.Media;

/// <summary>Registers image-prompt assembly and the ComfyUI generation client.</summary>
public static class MediaServiceCollectionExtensions
{
    public static IServiceCollection AddImageGeneration(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<ImageGenerationOptions>(config.GetSection(ImageGenerationOptions.SectionName));
        services.PostConfigure<ImageGenerationOptions>(options =>
        {
            var envBaseUrl = Environment.GetEnvironmentVariable("COMFYUI_BASE_URL");
            if (!string.IsNullOrWhiteSpace(envBaseUrl))
            {
                options.BaseUrl = envBaseUrl;
            }
        });

        // Stateless deterministic collaborators.
        services.AddSingleton<ImagePromptAssembler>();
        services.AddSingleton<ComfyWorkflowBuilder>();

        // Image byte store + the fail-closed asset lifecycle.
        services.Configure<MediaStorageOptions>(config.GetSection(MediaStorageOptions.SectionName));
        services.AddSingleton<IImageStore, FileSystemImageStore>();
        services.AddScoped<ImageAssetService>();

        // Moderation: a conservative placeholder scorer (real classifier deferred behind the
        // interface) that drives approve/quarantine/reject.
        services.AddSingleton<IImageModerationScorer, PlaceholderImageModerationScorer>();
        services.AddScoped<ImageModerationService>();

        // LoRA governance: base-model + commercial-clearance gating for Pipeline A.
        services.AddScoped<LoraGovernanceService>();

        // The on-demand portrait orchestrator chaining the whole pipeline.
        services.AddScoped<CharacterRenderService>();
        services.AddScoped<IPortraitRenderer>(sp => sp.GetRequiredService<CharacterRenderService>());

        // Async render jobs (P4): a durable queue drained by an in-process background worker.
        services.AddScoped<RenderJobService>();
        services.AddScoped<RenderJobProcessor>();
        services.AddHostedService<PortraitRenderWorker>();

        var baseUrl = (Environment.GetEnvironmentVariable("COMFYUI_BASE_URL")
            ?? config[$"{ImageGenerationOptions.SectionName}:BaseUrl"]
            ?? "http://127.0.0.1:8188").TrimEnd('/') + "/";

        services.AddHttpClient<IImageGenerationClient, ComfyUiImageGenerationClient>(client =>
        {
            client.BaseAddress = new Uri(baseUrl);
            // Generous ceiling; a single generation can take a while. The client polls within its
            // own configured deadline, so this is only a hard backstop.
            client.Timeout = TimeSpan.FromMinutes(5);
        });

        return services;
    }
}

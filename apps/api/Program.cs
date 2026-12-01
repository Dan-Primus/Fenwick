using System.Text.Json.Serialization;
using Fenwick.Api.Data;
using Fenwick.Api.Inference;
using Fenwick.Api.Media;
using Fenwick.Api.Safety;
using Fenwick.Api.Sessions;
using Fenwick.Api.World;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services
    .AddControllers()
    // Serialize/accept enums as strings so the API contract (and the generated TS client) use
    // readable string unions instead of magic integers.
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

// Connection string resolution: prefer Railway's DATABASE_URL (a postgres:// URL, which Npgsql
// does not accept directly), then fall back to the configured ConnectionStrings:FenwickDb.
var connectionString = ConnectionStringHelper.Resolve(builder.Configuration);
builder.Services.AddDbContext<FenwickDbContext>(options =>
    options.UseNpgsql(connectionString));

// In-house auth via ASP.NET Core Identity. Endpoints are wired in a later phase; registering
// the stores now ensures the Identity schema is included in the first migration.
builder.Services
    .AddIdentityCore<ApplicationUser>()
    .AddEntityFrameworkStores<FenwickDbContext>();

// The minor-safety input gate (§4.5) — config-immune, runs ahead of any rating filter.
builder.Services.AddMinorSafety();

// Inference (Ollama in dev → OpenRouter in prod) + the NPC turn loop.
builder.Services.Configure<InferenceOptions>(
    builder.Configuration.GetSection(InferenceOptions.SectionName));
builder.Services.PostConfigure<InferenceOptions>(options =>
{
    var envBaseUrl = Environment.GetEnvironmentVariable("INFERENCE_BASE_URL");
    if (!string.IsNullOrWhiteSpace(envBaseUrl))
    {
        options.BaseUrl = envBaseUrl;
    }

    options.ApiKey ??= Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
});

var inferenceBaseUrl = (Environment.GetEnvironmentVariable("INFERENCE_BASE_URL")
    ?? builder.Configuration[$"{InferenceOptions.SectionName}:BaseUrl"]
    ?? "http://localhost:11434/v1").TrimEnd('/') + "/";
var inferenceApiKey = builder.Configuration[$"{InferenceOptions.SectionName}:ApiKey"]
    ?? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");

builder.Services.AddHttpClient<IInferenceClient, OllamaInferenceClient>(client =>
{
    client.BaseAddress = new Uri(inferenceBaseUrl);
    client.Timeout = TimeSpan.FromSeconds(120);
    if (!string.IsNullOrWhiteSpace(inferenceApiKey))
    {
        client.DefaultRequestHeaders.Authorization = new("Bearer", inferenceApiKey);
    }
});

// Deterministic world engine (presence, events, role inversion) + the NPC turn loop.
builder.Services.AddWorldEngine(builder.Configuration);

// Image generation (ComfyUI in dev → hosted backend in prod). Render gate + prompt assembly are
// deterministic; only the generation call leaves the process.
builder.Services.AddImageGeneration(builder.Configuration);

// Session forking (P5).
builder.Services.AddScoped<SessionCloneService>();

// Authoring: deliberate adult identities for canonical minors (SCRUM-6).
builder.Services.AddScoped<Fenwick.Api.Authoring.AuthoredIdentityService>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    // In development, apply migrations and seed the placeholder owner so the app is runnable
    // straight after `docker compose up`. Production applies migrations as a deploy step.
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<FenwickDbContext>();
    await db.Database.MigrateAsync();
    await DevSeed.EnsurePlaceholderUserAsync(db);
    await DevSeed.EnsureDemoWorldAsync(db);
    await WorldSeeder.SeedAsync(db);
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.Run();

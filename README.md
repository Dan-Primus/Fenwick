# Fenwick

**Palefox Labs** · _Orchestrators, not oracles._

An orchestrated, safety-first interactive world. World logic, rating enforcement, and
minor-safety checks are deterministic code; the LLM is used only for language and intent.
The **C# tier is the security boundary** — every write, generation request, and safety
decision happens server-side.

## Stack

| Tier | Tech |
|---|---|
| Web | Next.js 16 (React 19, App Router, Tailwind v4) |
| API | ASP.NET Core (net10.0) + EF Core 10 + Npgsql, ASP.NET Core Identity |
| DB | PostgreSQL 17 |
| Inference | Ollama (local dev) → OpenRouter (prod) |
| Media | Replicate · Cloudflare R2 (planned) |
| Safety | Azure AI Content Safety (planned) |
| Hosting | Railway |

## Monorepo layout

```
apps/
  web/        Next.js app (rendering surface; calls the API server-side)
  api/        ASP.NET Core API + EF Core data model + migrations
packages/
  shared/     Typed API client, codegen'd from the C# OpenAPI spec (openapi-typescript + openapi-fetch)
db/
  migrations/ (reserved — EF migrations currently live in apps/api/Migrations)
infra/
  docker-compose.yml   Local Postgres
```

npm workspaces (`apps/web`, `packages/shared`) link the web app to `@fenwick/shared`.

## Prerequisites

- .NET SDK 10
- Node 20.19+ (20.18 works with an engine warning)
- Docker (for local Postgres)
- `dotnet-ef` global tool: `dotnet tool install --global dotnet-ef`

## Run it locally

1. **Start Postgres**
   ```bash
   docker compose -f infra/docker-compose.yml up -d
   ```
2. **Run the API** (applies migrations + seeds a dev placeholder user automatically in Development)
   ```bash
   cd apps/api
   dotnet run --launch-profile http    # http://localhost:5087  (OpenAPI at /openapi/v1.json)
   ```
3. **Install web deps + run the web app** (from the repo root)
   ```bash
   npm install
   npm run dev:web                     # http://localhost:3000
   ```
   The home page has a **"Create a session"** button that round-trips
   React → ASP.NET Core → Postgres via the generated client.

## Regenerating the API client

The typed client is derived entirely from the C# OpenAPI spec. After changing the API, with it
running:

```bash
npm run gen:api     # writes packages/shared/src/generated/api.ts
```

## Database migrations

EF migrations are the source of truth, reviewed like code.

```bash
cd apps/api
dotnet ef migrations add <Name>
dotnet ef database update
```

## Build phases

See `docs/` / the build plan. P0 (this scaffold) proves the skeleton round-trip; P1 adds the
core loop and the non-negotiable minor-safety input gate before any media or monetization work.

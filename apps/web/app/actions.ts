"use server";

import { createFenwickClient } from "@fenwick/shared";

// The C# tier is the security boundary: the Next server calls it, never the browser directly.
const API_BASE_URL = process.env.FENWICK_API_BASE_URL ?? "http://localhost:5087";

export type HelloSessionResult =
  | { ok: true; created: unknown; readBack: unknown }
  | { ok: false; error: string };

/**
 * P0 smoke test: create a session via the API, then read it back — the full
 * React → ASP.NET Core → Postgres round-trip, exercised through the spec-derived client.
 */
export async function createHelloSession(): Promise<HelloSessionResult> {
  const client = createFenwickClient(API_BASE_URL);

  const created = await client.POST("/api/Sessions", {
    body: { townId: null, contentRating: "PG13", commercialMode: false },
  });

  if (created.error || !created.data) {
    return { ok: false, error: `Create failed (HTTP ${created.response.status})` };
  }

  const readBack = await client.GET("/api/Sessions/{sessionId}", {
    params: { path: { sessionId: created.data.sessionId! } },
  });

  if (readBack.error || !readBack.data) {
    return { ok: false, error: `Read-back failed (HTTP ${readBack.response.status})` };
  }

  return { ok: true, created: created.data, readBack: readBack.data };
}

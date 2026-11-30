"use server";

import { createFenwickClient } from "@fenwick/shared";

// The C# tier is the security boundary: the Next server calls it, never the browser directly.
const API_BASE_URL = process.env.FENWICK_API_BASE_URL ?? "http://localhost:5087";

export type NpcInfo = { id: string; name: string; description: string };

export type StartChatResult =
  | { ok: true; sessionId: string; character: NpcInfo }
  | { ok: false; error: string };

export type TurnResult =
  | { ok: true; blocked: boolean; blockReason: string | null; reply: string | null; characterName: string }
  | { ok: false; error: string };

export type Presence = {
  locationName: string;
  timeOfDay: string;
  present: string[];
  currentHappening: string | null;
};

/** Starts a session (PG) and picks the first interactive NPC to talk to. */
export async function startChat(): Promise<StartChatResult> {
  const client = createFenwickClient(API_BASE_URL);

  const { data: session, response: sessionRes } = await client.POST("/api/Sessions", {
    body: { townId: null, contentRating: "PG", commercialMode: false },
  });
  if (!session) {
    return { ok: false, error: `Could not start a session (HTTP ${sessionRes.status})` };
  }

  // Scope the roster to this session so only characters admitted at its rating come back.
  const { data: characters, response: charsRes } = await client.GET("/api/Characters", {
    params: { query: { sessionId: session.sessionId! } },
  });
  if (!characters || characters.length === 0) {
    return { ok: false, error: `No NPCs available (HTTP ${charsRes.status})` };
  }

  const npc = characters[0];
  return {
    ok: true,
    sessionId: session.sessionId!,
    character: { id: npc.characterId!, name: npc.name!, description: npc.lockedDescription! },
  };
}

/** Sends one player utterance to an NPC. The minor-safety gate runs server-side before any model call. */
export async function sendTurn(
  sessionId: string,
  characterId: string,
  input: string,
): Promise<TurnResult> {
  const client = createFenwickClient(API_BASE_URL);

  const { data, response } = await client.POST(
    "/api/sessions/{sessionId}/characters/{characterId}/turn",
    { params: { path: { sessionId, characterId } }, body: { input } },
  );

  if (!data) {
    return { ok: false, error: `Turn failed (HTTP ${response.status})` };
  }

  return {
    ok: true,
    blocked: data.blocked ?? false,
    blockReason: data.blockReason ?? null,
    reply: data.reply ?? null,
    characterName: data.characterName ?? "NPC",
  };
}

export type PortraitResult =
  | { ok: true; approved: boolean; status: string; dataUrl: string | null }
  | { ok: false; error: string };

/**
 * Renders (or reuses) an NPC's portrait. The full P3 pipeline runs server-side: render gate →
 * prompt → LoRA governance → generation → stage → moderation. Only an approved image comes back,
 * and its bytes are fetched here and inlined as a data URL so the browser never calls the API directly.
 */
export async function renderPortrait(sessionId: string, characterId: string): Promise<PortraitResult> {
  const client = createFenwickClient(API_BASE_URL);

  const { data, response } = await client.POST(
    "/api/sessions/{sessionId}/characters/{characterId}/portrait",
    { params: { path: { sessionId, characterId } } },
  );

  if (!data) {
    // 502 means the image backend (ComfyUI) is unreachable; everything else is a plain failure.
    const hint = response.status === 502 ? "image backend unavailable" : `HTTP ${response.status}`;
    return { ok: false, error: `Couldn’t render a portrait (${hint})` };
  }

  if (!data.approved || !data.imageAssetId) {
    return { ok: true, approved: false, status: data.status ?? "pending", dataUrl: null };
  }

  const imageRes = await fetch(`${API_BASE_URL}/api/images/${data.imageAssetId}`);
  if (!imageRes.ok) {
    return { ok: false, error: `Couldn’t fetch the portrait (HTTP ${imageRes.status})` };
  }
  const bytes = Buffer.from(await imageRes.arrayBuffer());
  const mime = imageRes.headers.get("content-type") ?? "image/png";
  return { ok: true, approved: true, status: data.status ?? "Approved", dataUrl: `data:${mime};base64,${bytes.toString("base64")}` };
}

/** Deterministic "who's here" query — occupancy + the current town happening at the session's tick. */
export async function getPresence(sessionId: string): Promise<Presence | null> {
  const client = createFenwickClient(API_BASE_URL);
  const { data } = await client.GET("/api/sessions/{sessionId}/presence", {
    params: { path: { sessionId } },
  });
  if (!data) return null;
  return {
    locationName: data.locationName ?? "",
    timeOfDay: data.timeOfDay ?? "",
    present: data.present ?? [],
    currentHappening: data.currentHappening ?? null,
  };
}

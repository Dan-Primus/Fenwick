"use server";

import { createFenwickClient } from "@fenwick/shared";

// The C# tier is the security boundary: the Next server calls it, never the browser directly.
const API_BASE_URL = process.env.FENWICK_API_BASE_URL ?? "http://localhost:5087";

export type NpcInfo = { id: string; name: string; description: string };

export type StartChatResult =
  | { ok: true; sessionId: string; worldDate: string; character: NpcInfo }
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

export type SessionSummary = {
  sessionId: string;
  worldDate: string;
  turnCount: number;
  participants: string[];
  preview: string | null;
  lastActiveAt: string;
};

/** The owner's past conversations (sessions with at least one exchange), newest-active first. */
export async function listSessions(): Promise<SessionSummary[]> {
  const client = createFenwickClient(API_BASE_URL);
  const { data } = await client.GET("/api/Sessions", {});
  return (data ?? []).map((s) => ({
    sessionId: s.sessionId!,
    worldDate: s.worldDate!,
    turnCount: Number(s.turnCount ?? 0),
    participants: s.participants ?? [],
    preview: s.preview ?? null,
    lastActiveAt: s.lastActiveAt!,
  }));
}

export type ResumedLine =
  | { kind: "player"; text: string }
  | { kind: "npc"; name: string; text: string };

export type ResumeChatResult =
  | { ok: true; sessionId: string; worldDate: string; transcript: ResumedLine[] }
  | { ok: false; error: string };

/**
 * Reopens an existing session: its current world date and the full conversation so far. The transcript
 * is the "what was said" record (not world-date filtered); the NPCs' own recall still follows the
 * calendar server-side when the conversation continues.
 */
export async function resumeChat(sessionId: string): Promise<ResumeChatResult> {
  const client = createFenwickClient(API_BASE_URL);

  const { data: session, response: sessionRes } = await client.GET("/api/Sessions/{sessionId}", {
    params: { path: { sessionId } },
  });
  if (!session) {
    return { ok: false, error: `Couldn’t open that conversation (HTTP ${sessionRes.status})` };
  }

  const { data: transcript } = await client.GET("/api/Sessions/{sessionId}/transcript", {
    params: { path: { sessionId } },
  });

  const lines: ResumedLine[] = (transcript?.lines ?? []).map((l) =>
    l.isPlayer
      ? { kind: "player", text: l.content }
      : { kind: "npc", name: l.speaker ?? "NPC", text: l.content },
  );

  return { ok: true, sessionId: session.sessionId!, worldDate: session.worldDate!, transcript: lines };
}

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
    worldDate: session.worldDate!,
    character: { id: npc.characterId!, name: npc.name!, description: npc.lockedDescription! },
  };
}

/** The present, addressable roster for a session (same presence+rating gate as the picker). */
export async function getRoster(sessionId: string): Promise<NpcInfo[]> {
  const client = createFenwickClient(API_BASE_URL);
  const { data } = await client.GET("/api/Characters", {
    params: { query: { sessionId } },
  });
  return (data ?? []).map((c) => ({
    id: c.characterId!,
    name: c.name!,
    description: c.lockedDescription!,
  }));
}

export type SetWorldDateResult =
  | { ok: true; worldDate: string }
  | { ok: false; error: string };

/**
 * Sets the session's world date (SCRUM-6 calendar control). The date is a trusted world input, not a
 * safety override: the server still gates presence and the config-immune minor rules, so advancing the
 * clock changes who is around and their derived ages without ever unlocking a canonical minor.
 */
export async function setWorldDate(sessionId: string, worldDate: string): Promise<SetWorldDateResult> {
  const client = createFenwickClient(API_BASE_URL);
  const { data, response } = await client.PUT("/api/Sessions/{sessionId}/world-date", {
    params: { path: { sessionId } },
    body: { worldDate },
  });
  if (!data) {
    return { ok: false, error: `Couldn’t set the world date (HTTP ${response.status})` };
  }
  return { ok: true, worldDate: data.worldDate! };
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

export type RoundReply = { characterId: string; characterName: string; reply: string };

/** How the world clock moved for a round (SCRUM-13): held for small talk, ticked, or jumped on a time cue. */
export type RoundClock = {
  kind: "Hold" | "Tick" | "Jump";
  timeOfDay: string;
  worldDate: string;
  cue: string | null;
  note: string | null;
};

export type RoundResult =
  | { ok: true; blocked: boolean; blockReason: string | null; replies: RoundReply[]; clock: RoundClock | null }
  | { ok: false; error: string };

/**
 * Sends one player utterance to several present characters as a single round: they reply in order,
 * each seeing the earlier replies, and the world clock advances once. The minor-safety gate runs
 * server-side on the input before any model call; a blocked input refuses the whole round.
 */
export async function sendRound(
  sessionId: string,
  characterIds: string[],
  input: string,
): Promise<RoundResult> {
  const client = createFenwickClient(API_BASE_URL);

  const { data, response } = await client.POST("/api/sessions/{sessionId}/round", {
    params: { path: { sessionId } },
    body: { characterIds, input },
  });

  if (!data) {
    return { ok: false, error: `Round failed (HTTP ${response.status})` };
  }

  return {
    ok: true,
    blocked: data.blocked ?? false,
    blockReason: data.blockReason ?? null,
    replies: (data.replies ?? []).map((r) => ({
      characterId: r.characterId!,
      characterName: r.characterName!,
      reply: r.reply!,
    })),
    clock: data.clock
      ? {
          kind: data.clock.kind,
          timeOfDay: data.clock.timeOfDay,
          worldDate: data.clock.worldDate,
          cue: data.clock.cue ?? null,
          note: data.clock.note ?? null,
        }
      : null,
  };
}

export type DraftResult =
  | { ok: true; blocked: boolean; blockReason: string | null; draft: string | null }
  | { ok: false; error: string };

/**
 * SCRUM-8 "Direct": the player gives a stage direction and the model drafts the player's own line for
 * them to edit, then send as a normal "Say". The minor-safety gate runs server-side first; nothing is
 * written — this only returns a suggestion. Selected characters are passed for scene flavour only.
 */
export async function draftLine(
  sessionId: string,
  characterIds: string[],
  direction: string,
): Promise<DraftResult> {
  const client = createFenwickClient(API_BASE_URL);
  const { data, response } = await client.POST("/api/sessions/{sessionId}/round", {
    params: { path: { sessionId } },
    body: { characterIds, input: direction, intent: "Direct" },
  });
  if (!data) {
    return { ok: false, error: `Draft failed (HTTP ${response.status})` };
  }
  return {
    ok: true,
    blocked: data.blocked ?? false,
    blockReason: data.blockReason ?? null,
    draft: data.draft ?? null,
  };
}

export type KnowledgeScope = "ThisCharacter" | "EveryonePresent" | "Objective";

export type EstablishResult =
  | { ok: true; blocked: boolean; blockReason: string | null; recipients: string[] }
  | { ok: false; error: string };

/**
 * SCRUM-8/9 "Establish": a world/story beat, not dialogue. It is recorded as a held belief for a chosen
 * scope — only the addressed character(s), or everyone present — and surfaces in those characters' later
 * replies. The minor-safety gate runs server-side first; the beat is never spoken and advances no clock.
 */
export async function establishBeat(
  sessionId: string,
  input: string,
  scope: KnowledgeScope,
  characterIds: string[],
): Promise<EstablishResult> {
  const client = createFenwickClient(API_BASE_URL);
  const { data, response } = await client.POST("/api/sessions/{sessionId}/round", {
    params: { path: { sessionId } },
    body: { characterIds, input, intent: "Establish", scope },
  });
  if (!data) {
    return { ok: false, error: `Establish failed (HTTP ${response.status})` };
  }
  return {
    ok: true,
    blocked: data.blocked ?? false,
    blockReason: data.blockReason ?? null,
    recipients: data.recipients ?? [],
  };
}

export type PortraitResult =
  | { ok: true; approved: boolean; status: string; dataUrl: string | null }
  | { ok: false; error: string };

/** Fetches an approved image's bytes and inlines them as a data URL (the browser never calls the API). */
async function fetchApprovedImage(imageAssetId: string): Promise<string | null> {
  const res = await fetch(`${API_BASE_URL}/api/images/${imageAssetId}`);
  if (!res.ok) return null;
  const bytes = Buffer.from(await res.arrayBuffer());
  const mime = res.headers.get("content-type") ?? "image/png";
  return `data:${mime};base64,${bytes.toString("base64")}`;
}

/**
 * Requests an NPC's portrait. The API renders asynchronously (P4): it returns an already-approved
 * portrait immediately, or enqueues a render job that a background worker processes while we poll it
 * here. The full P3 pipeline (gate → prompt → LoRA governance → generate → stage → moderation) runs
 * server-side; only an approved image's bytes come back, inlined so the browser never hits the API.
 */
export async function renderPortrait(sessionId: string, characterId: string): Promise<PortraitResult> {
  const client = createFenwickClient(API_BASE_URL);

  const { data, response } = await client.POST(
    "/api/sessions/{sessionId}/characters/{characterId}/portrait",
    { params: { path: { sessionId, characterId } } },
  );

  if (!data) {
    if (response.status === 403) {
      return { ok: true, approved: false, status: "not available for this character", dataUrl: null };
    }
    return { ok: false, error: `Couldn’t request a portrait (HTTP ${response.status})` };
  }

  // An approved portrait already existed — return it straight away.
  if (data.ready && data.imageAssetId) {
    const url = await fetchApprovedImage(data.imageAssetId);
    return url
      ? { ok: true, approved: true, status: "Approved", dataUrl: url }
      : { ok: false, error: "Portrait approved but could not be fetched" };
  }

  // Otherwise poll the async render job to a terminal state.
  const jobId = data.renderJobId;
  if (!jobId) return { ok: false, error: "No render job was created" };

  for (let attempt = 0; attempt < 40; attempt++) {
    await new Promise((resolve) => setTimeout(resolve, 1500));
    const { data: job } = await client.GET("/api/render-jobs/{renderJobId}", {
      params: { path: { renderJobId: jobId } },
    });
    if (!job) continue;

    if (job.status === "Succeeded" && job.imageAssetId) {
      const url = await fetchApprovedImage(job.imageAssetId);
      return url
        ? { ok: true, approved: true, status: "Approved", dataUrl: url }
        : { ok: true, approved: false, status: "held for review", dataUrl: null };
    }
    if (job.status === "Failed") {
      return { ok: false, error: job.error ?? "The portrait render failed" };
    }
  }

  return { ok: false, error: "Timed out waiting for the portrait" };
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

export type CharacterProfile = {
  id: string;
  name: string;
  description: string;
  age: number | null;
  interactable: boolean;
  referenceOnly: boolean;
  towns: string[];
  traits: Record<string, string>;
  affiliations: { kind: string; placeName: string; townName: string | null }[];
  relationships: { kind: string; otherId: string; otherName: string }[];
  /** Same-origin URL for an approved portrait (proxied by app/portraits/[id]), or null. */
  portraitUrl: string | null;
};

/**
 * The world-wide character directory (every person, locations excluded). Read-only reference data:
 * reference-only characters are listed but flagged, and the API only ever returns a portrait id for a
 * character the render gate clears, so no image of a minor can reach this page.
 */
export async function getCharacterDirectory(): Promise<CharacterProfile[] | null> {
  const client = createFenwickClient(API_BASE_URL);
  const { data } = await client.GET("/api/Characters/directory", {});
  if (!data) return null;
  return data.map((c) => ({
    id: c.characterId!,
    name: c.name!,
    description: c.lockedDescription!,
    age: c.age == null ? null : Number(c.age),
    interactable: c.interactable ?? false,
    referenceOnly: c.referenceOnly ?? true,
    towns: c.towns ?? [],
    traits: (c.traits ?? {}) as Record<string, string>,
    affiliations: (c.affiliations ?? []).map((a) => ({
      kind: a.kind!,
      placeName: a.placeName!,
      townName: a.townName ?? null,
    })),
    relationships: (c.relationships ?? []).map((r) => ({
      kind: r.kind!,
      otherId: r.otherCharacterId!,
      otherName: r.otherName!,
    })),
    portraitUrl: c.portraitImageAssetId ? `/portraits/${c.portraitImageAssetId}` : null,
  }));
}

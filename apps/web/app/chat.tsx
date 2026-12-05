"use client";

import { useEffect, useRef, useState, useTransition } from "react";
import {
  startChat,
  resumeChat,
  listSessions,
  sendRound,
  draftLine,
  establishBeat,
  getPresence,
  getRoster,
  setWorldDate,
  renderPortrait,
  type NpcInfo,
  type Presence,
  type SessionSummary,
  type KnowledgeScope,
} from "./actions";

/** SCRUM-8 turn intents: say verbatim, direct (let the model draft your line), or establish a beat. */
type TurnIntent = "Say" | "Direct" | "Establish";

/** sessionStorage key for the conversation this tab has open (per tab, cleared on "← Conversations"). */
const ACTIVE_SESSION_KEY = "fenwick.activeSession";

type Message =
  | { kind: "player"; text: string }
  | { kind: "npc"; name: string; text: string }
  | { kind: "system"; text: string };

export function Chat() {
  // "home" shows the list of past conversations + a "start new" button; "chat" is a live session.
  // We no longer create a session on page load — one is created only when the player starts or resumes
  // one, so idle visits stop piling up empty sessions.
  const [view, setView] = useState<"home" | "chat">("home");
  const [sessions, setSessions] = useState<SessionSummary[]>([]);
  const [loadingHome, setLoadingHome] = useState(true);
  const [sessionId, setSessionId] = useState<string | null>(null);
  const [startError, setStartError] = useState<string | null>(null);
  const [messages, setMessages] = useState<Message[]>([]);
  const [input, setInput] = useState("");
  const [intent, setIntent] = useState<TurnIntent>("Say");
  const [scope, setScope] = useState<KnowledgeScope>("EveryonePresent");
  const [presence, setPresence] = useState<Presence | null>(null);
  // The present, addressable roster and which of them the next message goes to (multi-select).
  const [roster, setRoster] = useState<NpcInfo[]>([]);
  const [selectedIds, setSelectedIds] = useState<string[]>([]);
  const [worldDate, setWorldDateState] = useState<string | null>(null);
  const [portrait, setPortrait] = useState<{ dataUrl: string | null; note: string | null }>({ dataUrl: null, note: null });
  const [isSending, startSending] = useTransition();
  const [isRendering, startRendering] = useTransition();
  const [isSkipping, startSkipping] = useTransition();
  const [isEntering, startEntering] = useTransition();
  const [resetKey, setResetKey] = useState(0);
  const [fullscreen, setFullscreen] = useState(false);
  const transcriptRef = useRef<HTMLDivElement>(null);
  const inputRef = useRef<HTMLTextAreaElement>(null);

  // The message box grows with its content, up to a cap, then scrolls. Recompute whenever the text
  // changes (including when it is cleared after sending).
  useEffect(() => {
    const el = inputRef.current;
    if (!el) return;
    el.style.height = "auto";
    el.style.height = `${Math.min(el.scrollHeight, 160)}px`;
  }, [input]);

  // Let Escape leave full screen.
  useEffect(() => {
    if (!fullscreen) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") setFullscreen(false);
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [fullscreen]);

  // Keep the selection to characters still present; default to the first when it empties out.
  function reconcileRoster(next: NpcInfo[]) {
    setRoster(next);
    setSelectedIds((ids) => {
      const kept = ids.filter((id) => next.some((c) => c.id === id));
      return kept.length > 0 ? kept : next.length > 0 ? [next[0].id] : [];
    });
  }

  // Load (or reload) the list of past conversations for the home screen. The effect awaits before any
  // setState so it never updates state synchronously during render (react-hooks/set-state-in-effect);
  // re-keying (goHome) re-runs it.
  useEffect(() => {
    let cancelled = false;
    (async () => {
      const list = await listSessions();
      if (cancelled) return;
      setSessions(list);
      setLoadingHome(false);
    })();
    return () => {
      cancelled = true;
    };
  }, [resetKey]);

  // Load who's here + the roster for a session we've just entered, and pick an addressable NPC.
  async function loadSceneFor(id: string) {
    const [p, r] = await Promise.all([getPresence(id), getRoster(id)]);
    setPresence(p);
    setRoster(r);
    setSelectedIds(r.length > 0 ? [r[0].id] : []);
  }

  // Remember the open conversation for this tab, so switching to Characters and back returns to it.
  useEffect(() => {
    if (view === "chat" && sessionId) sessionStorage.setItem(ACTIVE_SESSION_KEY, sessionId);
  }, [view, sessionId]);

  // On arrival, reopen the conversation this tab was in (if any) instead of the list. Awaits before any
  // setState (react-hooks/set-state-in-effect); a stale or deleted session just falls back to the list.
  useEffect(() => {
    const id = sessionStorage.getItem(ACTIVE_SESSION_KEY);
    if (!id) return;
    let cancelled = false;
    (async () => {
      const result = await resumeChat(id);
      if (cancelled) return;
      if (!result.ok) {
        sessionStorage.removeItem(ACTIVE_SESSION_KEY);
        return;
      }
      setSessionId(result.sessionId);
      setWorldDateState(result.worldDate);
      setMessages(result.transcript);
      await loadSceneFor(result.sessionId);
      if (!cancelled) setView("chat");
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  // Start a brand-new conversation (creates the session server-side) and drop into it.
  function startNew() {
    if (isEntering) return;
    setStartError(null);
    startEntering(async () => {
      const result = await startChat();
      if (!result.ok) {
        setStartError(result.error);
        return;
      }
      setSessionId(result.sessionId);
      setWorldDateState(result.worldDate);
      setMessages([]);
      await loadSceneFor(result.sessionId);
      setView("chat");
    });
  }

  // Reopen a past conversation: its world date, its transcript, and the live scene.
  function resume(summary: SessionSummary) {
    if (isEntering) return;
    setStartError(null);
    startEntering(async () => {
      const result = await resumeChat(summary.sessionId);
      if (!result.ok) {
        setStartError(result.error);
        return;
      }
      setSessionId(result.sessionId);
      setWorldDateState(result.worldDate);
      setMessages(result.transcript);
      await loadSceneFor(result.sessionId);
      setView("chat");
    });
  }

  // Leave the live session and return to the conversation list (reloading it so the one we just left,
  // with its new last line, floats to the top).
  function goHome() {
    sessionStorage.removeItem(ACTIVE_SESSION_KEY);
    setStartError(null);
    setMessages([]);
    setSessionId(null);
    setInput("");
    setPresence(null);
    setRoster([]);
    setSelectedIds([]);
    setWorldDateState(null);
    setPortrait({ dataUrl: null, note: null });
    setFullscreen(false);
    setLoadingHome(true);
    setView("home");
    setResetKey((k) => k + 1);
  }

  const selected = roster.filter((c) => selectedIds.includes(c.id));
  const primary = selected[0] ?? null;

  function toggleSelected(id: string) {
    setSelectedIds((ids) => (ids.includes(id) ? ids.filter((x) => x !== id) : [...ids, id]));
    setPortrait({ dataUrl: null, note: null }); // the portrait tracks the primary; clear on any change
  }

  // SCRUM-6: move the session's calendar day. The server re-derives presence and ages, so after the
  // skip we refresh who's here and reconcile the selection — a canonical minor is never unlocked, and
  // anyone who has left (or been de-aged out) drops from the roster and the selection.
  function changeWorldDate(nextDate: string) {
    if (!sessionId || isSkipping || !nextDate || nextDate === worldDate) return;
    const hadSelection = selected.map((c) => c.id);
    startSkipping(async () => {
      const result = await setWorldDate(sessionId, nextDate);
      if (!result.ok) {
        setMessages((m) => [...m, { kind: "system", text: `⚠ ${result.error}` }]);
        return;
      }
      setWorldDateState(result.worldDate);
      const [p, r] = await Promise.all([getPresence(sessionId), getRoster(sessionId)]);
      setPresence(p);
      reconcileRoster(r);
      setPortrait({ dataUrl: null, note: null });

      let note = "";
      if (r.length === 0) {
        note = " No one you can talk to is here now.";
      } else if (hadSelection.length > 0 && !hadSelection.some((id) => r.some((c) => c.id === id))) {
        note = ` Your group isn’t around now — you’re with ${r[0].name}.`;
      }
      setMessages((m) => [
        ...m,
        { kind: "system", text: `⏳ The town moves to ${formatWorldDate(result.worldDate)}.${note}` },
      ]);
    });
  }

  function showPortrait() {
    if (!sessionId || !primary || isRendering) return;
    const target = primary;
    setPortrait({ dataUrl: null, note: null });
    startRendering(async () => {
      const result = await renderPortrait(sessionId, target.id);
      if (!result.ok) {
        setPortrait({ dataUrl: null, note: result.error });
        return;
      }
      if (!result.approved) {
        setPortrait({ dataUrl: null, note: `Portrait ${result.status.toLowerCase()} — not available to show.` });
        return;
      }
      setPortrait({ dataUrl: result.dataUrl, note: null });
    });
  }

  useEffect(() => {
    transcriptRef.current?.scrollTo({ top: transcriptRef.current.scrollHeight, behavior: "smooth" });
  }, [messages, isSending]);

  const blockNote = (reason: string | null) =>
    `🛡 Blocked by the minor-safety gate — ${reason}`;

  function send() {
    const text = input.trim();
    if (!text || !sessionId || isSending) return;
    // Say needs someone to answer; Direct/Establish don't address anyone.
    if (intent === "Say" && selected.length === 0) return;

    if (intent === "Direct") {
      // Ask the model to draft the player's own line from a stage direction. Nothing is committed: the
      // draft replaces the input for the player to edit, and the intent flips back to Say to send it.
      const direction = text;
      startSending(async () => {
        const result = await draftLine(sessionId, selected.map((t) => t.id), direction);
        if (!result.ok) {
          setMessages((m) => [...m, { kind: "system", text: `⚠ ${result.error}` }]);
        } else if (result.blocked) {
          setMessages((m) => [...m, { kind: "system", text: blockNote(result.blockReason) }]);
        } else if (result.draft) {
          setInput(result.draft);
          setIntent("Say");
          setMessages((m) => [
            ...m,
            { kind: "system", text: "✍️ Drafted your line — edit it if you like, then Send." },
          ]);
        }
      });
      return;
    }

    if (intent === "Establish") {
      // A world/story beat recorded as a belief for the chosen scope — the addressed character(s), or
      // everyone present. It is gated but not spoken; the recipients then carry it in their replies.
      if (scope === "ThisCharacter" && selected.length === 0) return;
      const beat = text;
      setInput("");
      startSending(async () => {
        const result = await establishBeat(sessionId, beat, scope, selected.map((t) => t.id));
        if (!result.ok) {
          setMessages((m) => [...m, { kind: "system", text: `⚠ ${result.error}` }]);
        } else if (result.blocked) {
          setMessages((m) => [...m, { kind: "system", text: blockNote(result.blockReason) }]);
        } else if (scope === "Objective") {
          const who =
            result.recipients.length === 0
              ? "no one is here to see it yet"
              : `${result.recipients.join(", ")} can see it`;
          setMessages((m) => [...m, { kind: "system", text: `🌍 Now true here: “${beat}” — ${who}.` }]);
        } else {
          const who =
            result.recipients.length === 0
              ? "No one here to tell"
              : `${result.recipients.join(", ")} now ${result.recipients.length === 1 ? "knows" : "know"}`;
          setMessages((m) => [...m, { kind: "system", text: `📝 Told “${beat}” — ${who}.` }]);
        }
      });
      return;
    }

    // Say: one round — the selected characters answer in order, each seeing the earlier replies, and the
    // world clock advances once (the server orchestrates it).
    const targets = selected;
    setMessages((m) => [...m, { kind: "player", text }]);
    setInput("");
    startSending(async () => {
      const result = await sendRound(sessionId, targets.map((t) => t.id), text);
      if (!result.ok) {
        setMessages((m) => [...m, { kind: "system", text: `⚠ ${result.error}` }]);
      } else if (result.blocked) {
        setMessages((m) => [...m, { kind: "system", text: blockNote(result.blockReason) }]);
      } else {
        setMessages((m) => [
          ...m,
          ...result.replies.map((r) => ({ kind: "npc" as const, name: r.characterName, text: r.reply })),
        ]);
        // SCRUM-13: a time cue jumped the clock (maybe into a new day) — say so, and follow the date.
        const clock = result.clock;
        if (clock?.kind === "Jump") {
          const dayNote = clock.worldDate !== worldDate ? `, ${formatWorldDate(clock.worldDate)}` : "";
          setMessages((m) => [
            ...m,
            { kind: "system", text: `🕰️ Time passes (“${clock.cue}”) — it's now ${clock.timeOfDay.toLowerCase()}${dayNote}.` },
          ]);
        } else if (clock?.note) {
          setMessages((m) => [...m, { kind: "system", text: `🕰️ ${clock.note}` }]);
        }
        if (clock) setWorldDateState(clock.worldDate);
      }
      // The world clock may have moved — refresh who's here and reconcile the selection.
      const [p, r] = await Promise.all([getPresence(sessionId), getRoster(sessionId)]);
      setPresence(p);
      reconcileRoster(r);
    });
  }

  if (startError) {
    return (
      <div className="w-full max-w-md rounded-xl border border-line bg-card p-6 shadow-[0_2px_0_var(--line)]">
        <p className="text-sm text-clay">Something went wrong: {startError}</p>
        <button
          onClick={goHome}
          className="mt-3 rounded-md border border-line px-3 py-1.5 text-sm text-muted hover:text-ink"
        >
          Back to conversations
        </button>
      </div>
    );
  }

  if (view === "home") {
    return (
      <HomeScreen
        sessions={sessions}
        loading={loadingHome}
        busy={isEntering}
        onStartNew={startNew}
        onResume={resume}
      />
    );
  }

  const initial = primary?.name?.[0]?.toUpperCase() ?? "…";
  const headerName =
    selected.length === 0
      ? sessionId
        ? roster.length > 0
          ? "Pick someone"
          : "Nobody here"
        : "Connecting…"
      : selected.length === 1
        ? selected[0].name
        : `${selected[0].name} +${selected.length - 1}`;
  const thinkingNames = selected.map((c) => c.name).join(", ");
  const needsTarget = intent === "Say" || (intent === "Establish" && scope === "ThisCharacter");
  const canSend = !isSending && input.trim().length > 0 && (!needsTarget || selected.length > 0);
  const sendLabel = intent === "Direct" ? "Draft" : intent === "Establish" ? "Establish" : "Send";
  const placeholder =
    intent === "Direct"
      ? "Describe what you want to say — e.g. “gently decline”…"
      : intent === "Establish"
        ? "Set a scene or world beat — e.g. “a storm rolls in”…"
        : selected.length === 1
          ? `Say something to ${selected[0].name}…`
          : selected.length > 1
            ? `Say something to ${selected.length} people…`
            : roster.length > 0
              ? "Pick someone from “Who’s here”…"
              : sessionId
                ? "No one here to talk to…"
                : "Connecting…";

  return (
    <div
      className={
        fullscreen
          ? "fixed inset-0 z-50 flex w-full flex-col overflow-hidden border-0 bg-card"
          : "flex max-h-[calc(100dvh-10rem)] w-full max-w-5xl flex-col overflow-hidden rounded-xl border border-line bg-card shadow-[0_2px_0_var(--line)]"
      }
    >
      {/* header */}
      <header className="flex items-center justify-between gap-4 border-b border-line-soft px-6 py-4">
        <div className="flex items-center gap-3.5">
          <Avatar dataUrl={portrait.dataUrl} initial={initial} rendering={isRendering} />
          <div>
            <h2 className="font-display text-xl font-semibold leading-none text-ink-strong">
              {headerName}
            </h2>
            <p className="mt-1.5 text-[13px] text-muted">
              Driftwood Mercantile
              <span className="ml-1.5 inline-block rounded-md bg-bubble px-2 py-0.5 align-middle text-[11px] font-semibold tracking-wide text-clay">
                PG
              </span>
            </p>
          </div>
        </div>
        <div className="flex items-center gap-2">
          <button
            onClick={showPortrait}
            disabled={!primary || isRendering}
            title={primary ? `Portrait of ${primary.name}` : undefined}
            className="rounded-lg border border-clay-dark bg-clay px-3.5 py-2 text-sm text-cream hover:bg-clay-dark disabled:opacity-40"
          >
            {isRendering ? "Rendering…" : "Portrait"}
          </button>
          <button
            onClick={goHome}
            className="rounded-lg border border-line px-3.5 py-2 text-sm text-muted hover:text-ink"
          >
            ← Conversations
          </button>
          <button
            onClick={() => setFullscreen((f) => !f)}
            title={fullscreen ? "Exit full screen (Esc)" : "Full screen"}
            aria-pressed={fullscreen}
            className="rounded-lg border border-line px-3 py-2 text-sm text-muted hover:text-ink"
          >
            {fullscreen ? "⤡ Exit" : "⤢ Full screen"}
          </button>
        </div>
      </header>

      {portrait.note && (
        <p className="border-b border-line-soft px-6 py-2 text-xs italic text-faint">{portrait.note}</p>
      )}

      {/* two-column body */}
      <div className="flex min-h-0 flex-1 flex-col lg:flex-row">
        {/* left: conversation */}
        <div className="relative flex min-h-0 min-w-0 flex-1 flex-col lg:border-r lg:border-line-soft">
          {presence && (
            <div className="flex flex-wrap items-center gap-x-2 gap-y-1 border-b border-line-soft bg-rail px-6 py-3 text-[13px] text-muted">
              <span className="inline-block h-2 w-2 rounded-full bg-gold" aria-hidden="true" />
              <span className="font-medium text-ink">{presence.timeOfDay}</span>
              {presence.currentHappening && (
                <>
                  <span className="text-line">·</span>
                  <span className="italic">{presence.currentHappening}</span>
                </>
              )}
            </div>
          )}

          <div
            ref={transcriptRef}
            className="flex min-h-[24rem] flex-1 flex-col gap-3.5 overflow-y-auto bg-[#fbf6ea] px-6 pt-5 pb-28"
          >
            {primary && selected.length === 1 && messages.length === 0 && !isSending && (
              <p className="text-xs italic text-faint">{primary.description}</p>
            )}
            {messages.map((m, i) => (
              <MessageBubble key={i} message={m} />
            ))}
            {isSending && intent === "Say" && (
              <p className="text-xs italic text-faint">
                {thinkingNames} {selected.length > 1 ? "are" : "is"} thinking…
              </p>
            )}
            {isSending && intent === "Direct" && (
              <p className="text-xs italic text-faint">Drafting your line…</p>
            )}
          </div>

          {/* Floating composer: sits over the bottom of the chat and grows with the text. The padded
              wrapper lets clicks fall through to the transcript; only the bar itself is interactive. */}
          <div className="pointer-events-none absolute inset-x-0 bottom-0 p-4">
            <div className="pointer-events-auto flex flex-col gap-2 rounded-xl border border-line bg-white/85 p-2 shadow-[0_6px_20px_rgba(90,64,30,0.18)] backdrop-blur">
              <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
                <IntentPicker intent={intent} disabled={isSending} onChange={setIntent} />
                {intent === "Establish" && (
                  <ScopePicker scope={scope} disabled={isSending} onChange={setScope} />
                )}
              </div>
              <div className="flex items-end gap-2.5">
                <label htmlFor="fenwick-input" className="sr-only">
                  {selected.length > 0 ? `Say something to ${thinkingNames}` : "Message"}
                </label>
                <textarea
                  ref={inputRef}
                  id="fenwick-input"
                  rows={1}
                  value={input}
                  onChange={(e) => setInput(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === "Enter" && !e.shiftKey) {
                      e.preventDefault();
                      send();
                    }
                  }}
                  disabled={isSending || (needsTarget && selected.length === 0)}
                  placeholder={placeholder}
                  className="max-h-40 flex-1 resize-none self-center bg-transparent px-2 py-1.5 text-[15px] text-ink outline-none placeholder:text-faint"
                />
                <button
                  onClick={send}
                  disabled={!canSend}
                  className="rounded-lg border border-green-dark bg-green px-5 py-2.5 font-display text-[15px] text-cream hover:bg-green-dark disabled:opacity-40"
                >
                  {sendLabel}
                </button>
              </div>
            </div>
          </div>
        </div>

        {/* right rail */}
        <aside className="flex w-full flex-col overflow-y-auto bg-rail lg:w-80">
          <WorldDateControl
            worldDate={worldDate}
            disabled={!sessionId || isSkipping}
            skipping={isSkipping}
            onChange={changeWorldDate}
          />

          <div className="border-b border-line-soft px-5 py-4">
            <h3 className="mb-3 font-display text-[13px] font-semibold tracking-wide text-muted">
              Who’s here
            </h3>
            <RosterList
              roster={roster}
              selectedIds={selectedIds}
              disabled={isSending || isSkipping}
              onToggle={toggleSelected}
            />
            <p className="mt-2.5 text-xs leading-snug text-faint">
              Tap to choose who answers — pick several to ask them all. Minors never appear here.
            </p>
          </div>

          <div className="mt-auto px-5 py-5">
            <p className="mb-2 text-[10px] uppercase tracking-widest text-faint">Advertisement</p>
            <div className="flex aspect-[300/250] w-full max-w-[280px] flex-col items-center justify-center gap-1.5 rounded-lg border border-line bg-gradient-to-br from-bubble to-[#e6d7b4] text-faint">
              <span className="font-display text-base text-muted">Your ad here</span>
              <span className="text-xs">300 × 250</span>
            </div>
          </div>
        </aside>
      </div>
    </div>
  );
}

// --- SCRUM-8 turn-intent picker ---

const INTENT_OPTIONS: { value: TurnIntent; label: string; hint: string }[] = [
  { value: "Say", label: "Say", hint: "Speak your exact words" },
  { value: "Direct", label: "Direct", hint: "Describe what you want to say; the game drafts your line to edit" },
  { value: "Establish", label: "Establish", hint: "Set a scene or world beat (not spoken to anyone)" },
];

function IntentPicker({
  intent,
  disabled,
  onChange,
}: {
  intent: TurnIntent;
  disabled: boolean;
  onChange: (i: TurnIntent) => void;
}) {
  return (
    <div className="flex items-center gap-1" role="group" aria-label="What is this turn?">
      {INTENT_OPTIONS.map((o) => {
        const active = o.value === intent;
        return (
          <button
            key={o.value}
            type="button"
            onClick={() => onChange(o.value)}
            disabled={disabled}
            aria-pressed={active}
            title={o.hint}
            className={`rounded-md px-2.5 py-1 text-xs font-semibold transition-colors disabled:opacity-50 ${
              active ? "bg-clay text-cream" : "text-muted hover:bg-bubble"
            }`}
          >
            {o.label}
          </button>
        );
      })}
    </div>
  );
}

// --- SCRUM-9 knowledge-scope picker (Establish only) ---

const SCOPE_OPTIONS: { value: KnowledgeScope; label: string; hint: string }[] = [
  { value: "EveryonePresent", label: "Everyone here", hint: "Everyone present is told this beat" },
  { value: "ThisCharacter", label: "Just them", hint: "Only the selected character is told this beat" },
  { value: "Objective", label: "It's just true", hint: "Objective world fact — anyone present can see it, no one is told" },
];

function ScopePicker({
  scope,
  disabled,
  onChange,
}: {
  scope: KnowledgeScope;
  disabled: boolean;
  onChange: (s: KnowledgeScope) => void;
}) {
  return (
    <div className="flex items-center gap-1 border-l border-line pl-3" role="group" aria-label="Who learns it?">
      <span className="text-[11px] text-faint">learns:</span>
      {SCOPE_OPTIONS.map((o) => {
        const active = o.value === scope;
        return (
          <button
            key={o.value}
            type="button"
            onClick={() => onChange(o.value)}
            disabled={disabled}
            aria-pressed={active}
            title={o.hint}
            className={`rounded-md px-2 py-1 text-xs font-semibold transition-colors disabled:opacity-50 ${
              active ? "bg-gold/30 text-ink" : "text-muted hover:bg-bubble"
            }`}
          >
            {o.label}
          </button>
        );
      })}
    </div>
  );
}

// --- Home: the list of past conversations + a "start new" entry point ---

/** A compact "time since" label for a session's last activity (an ISO date-time string). */
function formatRelative(iso: string): string {
  const then = new Date(iso).getTime();
  if (Number.isNaN(then)) return "";
  const secs = Math.round((Date.now() - then) / 1000);
  if (secs < 60) return "just now";
  const mins = Math.round(secs / 60);
  if (mins < 60) return `${mins}m ago`;
  const hrs = Math.round(mins / 60);
  if (hrs < 24) return `${hrs}h ago`;
  const days = Math.round(hrs / 24);
  if (days < 7) return `${days}d ago`;
  return formatWorldDate(iso.slice(0, 10));
}

function HomeScreen({
  sessions,
  loading,
  busy,
  onStartNew,
  onResume,
}: {
  sessions: SessionSummary[];
  loading: boolean;
  busy: boolean;
  onStartNew: () => void;
  onResume: (s: SessionSummary) => void;
}) {
  return (
    <div className="flex max-h-[calc(100dvh-10rem)] w-full max-w-2xl flex-col overflow-hidden rounded-xl border border-line bg-card shadow-[0_2px_0_var(--line)]">
      <header className="flex items-center justify-between gap-4 border-b border-line-soft px-6 py-4">
        <div>
          <h2 className="font-display text-xl font-semibold leading-none text-ink-strong">
            Halden Cove
          </h2>
          <p className="mt-1.5 text-[13px] text-muted">Pick up where you left off, or start fresh.</p>
        </div>
        <button
          onClick={onStartNew}
          disabled={busy}
          className="shrink-0 rounded-lg border border-green-dark bg-green px-4 py-2 font-display text-[15px] text-cream hover:bg-green-dark disabled:opacity-40"
        >
          {busy ? "Opening…" : "+ New conversation"}
        </button>
      </header>

      <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4">
        {loading ? (
          <p className="px-2 py-6 text-sm italic text-faint">Loading your conversations…</p>
        ) : sessions.length === 0 ? (
          <p className="px-2 py-6 text-sm italic text-faint">
            No conversations yet. Start a new one to meet the folk of Halden Cove.
          </p>
        ) : (
          <ul className="flex flex-col gap-2">
            {sessions.map((s) => (
              <li key={s.sessionId}>
                <button
                  onClick={() => onResume(s)}
                  disabled={busy}
                  className="flex w-full flex-col gap-1 rounded-lg border border-line bg-[#fbf6ea] px-4 py-3 text-left transition-colors hover:border-clay/60 disabled:opacity-50"
                >
                  <div className="flex items-baseline justify-between gap-3">
                    <span className="font-display text-[15px] text-ink-strong">
                      {s.participants.length > 0 ? s.participants.join(", ") : "Conversation"}
                    </span>
                    <span className="shrink-0 text-xs text-faint">{formatRelative(s.lastActiveAt)}</span>
                  </div>
                  {s.preview && <p className="line-clamp-1 text-[13px] text-muted">{s.preview}</p>}
                  <div className="mt-0.5 flex items-center gap-2 text-[11px] text-faint">
                    <span>
                      {s.turnCount} {s.turnCount === 1 ? "turn" : "turns"}
                    </span>
                    <span className="text-line">·</span>
                    <span>{formatWorldDate(s.worldDate)}</span>
                  </div>
                </button>
              </li>
            ))}
          </ul>
        )}
      </div>
    </div>
  );
}

// --- SCRUM-6 world-date (calendar) control ---

/** ISO "YYYY-MM-DD" → a friendly label like "1 Dec 2026", parsed as a plain date (no timezone shift). */
function formatWorldDate(iso: string): string {
  const [y, m, d] = iso.split("-").map(Number);
  if (!y || !m || !d) return iso;
  const date = new Date(Date.UTC(y, m - 1, d));
  return date.toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric", timeZone: "UTC" });
}

/** Shift an ISO date by whole years, clamping Feb 29 → Feb 28, and return ISO "YYYY-MM-DD". */
function shiftYears(iso: string, years: number): string {
  const [y, m, d] = iso.split("-").map(Number);
  const targetYear = y + years;
  const day = m === 2 && d === 29 ? 28 : d;
  const mm = String(m).padStart(2, "0");
  const dd = String(day).padStart(2, "0");
  return `${targetYear}-${mm}-${dd}`;
}

function WorldDateControl({
  worldDate,
  disabled,
  skipping,
  onChange,
}: {
  worldDate: string | null;
  disabled: boolean;
  skipping: boolean;
  onChange: (iso: string) => void;
}) {
  return (
    <div className="border-b border-line-soft px-5 py-4">
      <h3 className="mb-2 font-display text-[13px] font-semibold tracking-wide text-muted">
        World date
      </h3>
      <div className="flex items-center gap-2">
        <button
          type="button"
          aria-label="Back one year"
          disabled={disabled || !worldDate}
          onClick={() => worldDate && onChange(shiftYears(worldDate, -1))}
          className="rounded-md border border-line bg-card px-2.5 py-1.5 text-sm text-muted hover:text-ink disabled:opacity-40"
        >
          −1 yr
        </button>
        <span className="flex-1 text-center font-medium text-ink tabular-nums">
          {worldDate ? formatWorldDate(worldDate) : "…"}
        </span>
        <button
          type="button"
          aria-label="Forward one year"
          disabled={disabled || !worldDate}
          onClick={() => worldDate && onChange(shiftYears(worldDate, 1))}
          className="rounded-md border border-line bg-card px-2.5 py-1.5 text-sm text-muted hover:text-ink disabled:opacity-40"
        >
          +1 yr
        </button>
      </div>
      <div className="mt-2 flex items-center gap-2">
        <label htmlFor="fenwick-world-date" className="sr-only">
          Set the world date
        </label>
        <input
          id="fenwick-world-date"
          type="date"
          value={worldDate ?? ""}
          disabled={disabled}
          onChange={(e) => e.target.value && onChange(e.target.value)}
          className="flex-1 rounded-md border border-line bg-white px-2.5 py-1.5 text-[13px] text-ink outline-none focus:border-clay disabled:opacity-40"
        />
        {skipping && <span className="text-xs italic text-faint">moving…</span>}
      </div>
      <p className="mt-2 text-xs leading-snug text-faint">
        Fast-forward or rewind the town’s calendar. Minors are never unlocked by the clock.
      </p>
    </div>
  );
}

function Avatar({ dataUrl, initial, rendering }: { dataUrl: string | null; initial: string; rendering: boolean }) {
  if (dataUrl) {
    return (
      // eslint-disable-next-line @next/next/no-img-element
      <img
        src={dataUrl}
        alt="Character portrait"
        className="h-13 w-13 rounded-full border-2 border-white object-cover shadow-[0_1px_3px_rgba(90,64,30,0.3)]"
        style={{ height: "3.25rem", width: "3.25rem" }}
      />
    );
  }
  return (
    <div
      className="flex items-center justify-center rounded-full border-2 border-white bg-bubble font-display text-xl text-clay shadow-[0_1px_3px_rgba(90,64,30,0.3)]"
      style={{ height: "3.25rem", width: "3.25rem" }}
      aria-hidden="true"
    >
      {rendering ? "…" : initial}
    </div>
  );
}

function RosterList({
  roster,
  selectedIds,
  disabled,
  onToggle,
}: {
  roster: NpcInfo[];
  selectedIds: string[];
  disabled: boolean;
  onToggle: (id: string) => void;
}) {
  if (roster.length === 0) {
    return <p className="text-sm italic text-faint">No one is around just now.</p>;
  }
  return (
    <ul className="flex flex-col gap-2">
      {roster.map((c) => {
        const talking = selectedIds.includes(c.id);
        return (
          <li key={c.id}>
            <button
              type="button"
              onClick={() => onToggle(c.id)}
              disabled={disabled}
              aria-pressed={talking}
              className={`flex w-full items-center gap-2.5 rounded-lg border px-3 py-2 text-left text-[15px] transition-colors disabled:opacity-60 ${
                talking
                  ? "border-clay bg-[#f0e0c4] text-clay-dark"
                  : "border-line bg-card text-muted hover:border-clay/50"
              }`}
            >
              <span
                className={`flex h-7 w-7 items-center justify-center rounded-full text-xs font-semibold ${
                  talking ? "bg-clay text-white" : "bg-line text-ink"
                }`}
                aria-hidden="true"
              >
                {c.name[0]?.toUpperCase()}
              </span>
              {c.name}
              {talking && <span className="ml-auto text-[11px] font-semibold text-clay">talking</span>}
            </button>
          </li>
        );
      })}
    </ul>
  );
}

function MessageBubble({ message }: { message: Message }) {
  if (message.kind === "system") {
    return (
      <div className="self-center max-w-[90%] rounded-md bg-gold/15 px-3 py-1.5 text-center text-xs text-clay-dark">
        {message.text}
      </div>
    );
  }

  const isPlayer = message.kind === "player";
  return (
    <div className={`flex flex-col ${isPlayer ? "items-end" : "items-start"}`}>
      {message.kind === "npc" && (
        <span className="mb-1 ml-1 font-display text-xs text-[#8a6d3d]">{message.name}</span>
      )}
      <div
        className={`max-w-[85%] px-3.5 py-2.5 text-[15px] leading-relaxed ${
          isPlayer
            ? "rounded-2xl rounded-br-sm bg-clay text-cream"
            : "rounded-2xl rounded-bl-sm bg-bubble text-ink"
        }`}
      >
        {message.text}
      </div>
    </div>
  );
}

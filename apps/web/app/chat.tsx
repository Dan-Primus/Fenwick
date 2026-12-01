"use client";

import { useEffect, useRef, useState, useTransition } from "react";
import {
  startChat,
  sendTurn,
  getPresence,
  getRoster,
  setWorldDate,
  renderPortrait,
  type NpcInfo,
  type Presence,
} from "./actions";

type Message =
  | { kind: "player"; text: string }
  | { kind: "npc"; name: string; text: string }
  | { kind: "system"; text: string };

export function Chat() {
  const [npc, setNpc] = useState<NpcInfo | null>(null);
  const [sessionId, setSessionId] = useState<string | null>(null);
  const [startError, setStartError] = useState<string | null>(null);
  const [messages, setMessages] = useState<Message[]>([]);
  const [input, setInput] = useState("");
  const [presence, setPresence] = useState<Presence | null>(null);
  const [worldDate, setWorldDateState] = useState<string | null>(null);
  const [portrait, setPortrait] = useState<{ dataUrl: string | null; note: string | null }>({ dataUrl: null, note: null });
  const [isSending, startSending] = useTransition();
  const [isRendering, startRendering] = useTransition();
  const [isSkipping, startSkipping] = useTransition();
  const [resetKey, setResetKey] = useState(0);
  const transcriptRef = useRef<HTMLDivElement>(null);

  // Load (or reload) the NPC. The effect awaits before any setState so it never updates state
  // synchronously during render (react-hooks/set-state-in-effect); the reset button re-keys it.
  useEffect(() => {
    let cancelled = false;
    (async () => {
      const result = await startChat();
      if (cancelled) return;
      if (!result.ok) {
        setStartError(result.error);
        return;
      }
      setSessionId(result.sessionId);
      setNpc(result.character);
      setWorldDateState(result.worldDate);
      const p = await getPresence(result.sessionId);
      if (!cancelled) setPresence(p);
    })();
    return () => {
      cancelled = true;
    };
  }, [resetKey]);

  function restart() {
    setStartError(null);
    setMessages([]);
    setNpc(null);
    setSessionId(null);
    setInput("");
    setPresence(null);
    setWorldDateState(null);
    setPortrait({ dataUrl: null, note: null });
    setResetKey((k) => k + 1);
  }

  // SCRUM-6: move the session's calendar day. The server re-derives presence and ages, so after the
  // skip we refresh who's here and re-pick an addressable NPC — a canonical minor is never unlocked,
  // and someone who has left (or been de-aged out) is dropped from the conversation.
  function changeWorldDate(nextDate: string) {
    if (!sessionId || isSkipping || !nextDate || nextDate === worldDate) return;
    startSkipping(async () => {
      const result = await setWorldDate(sessionId, nextDate);
      if (!result.ok) {
        setMessages((m) => [...m, { kind: "system", text: `⚠ ${result.error}` }]);
        return;
      }
      setWorldDateState(result.worldDate);
      const [p, roster] = await Promise.all([getPresence(sessionId), getRoster(sessionId)]);
      setPresence(p);

      const previous = npc;
      const stillHere = previous !== null && roster.some((c) => c.id === previous.id);
      const nextNpc = stillHere ? previous : (roster[0] ?? null);
      setNpc(nextNpc);
      if (!stillHere) setPortrait({ dataUrl: null, note: null });

      let note = "";
      if (!stillHere) {
        if (!nextNpc) {
          note = " No one you can talk to is here now.";
        } else if (previous) {
          note = ` ${previous.name} isn’t around now — you’re with ${nextNpc.name}.`;
        } else {
          note = ` You’re now with ${nextNpc.name}.`;
        }
      }

      setMessages((m) => [
        ...m,
        { kind: "system", text: `⏳ The town moves to ${formatWorldDate(result.worldDate)}.${note}` },
      ]);
    });
  }

  function showPortrait() {
    if (!sessionId || !npc || isRendering) return;
    setPortrait({ dataUrl: null, note: null });
    startRendering(async () => {
      const result = await renderPortrait(sessionId, npc.id);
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

  function send() {
    const text = input.trim();
    if (!text || !sessionId || !npc || isSending) return;

    setMessages((m) => [...m, { kind: "player", text }]);
    setInput("");

    startSending(async () => {
      const result = await sendTurn(sessionId, npc.id, text);
      if (!result.ok) {
        setMessages((m) => [...m, { kind: "system", text: `⚠ ${result.error}` }]);
        return;
      }
      if (result.blocked) {
        setMessages((m) => [
          ...m,
          { kind: "system", text: `🛡 Blocked by the minor-safety gate — ${result.blockReason}` },
        ]);
        return;
      }
      setMessages((m) => [...m, { kind: "npc", name: result.characterName, text: result.reply ?? "…" }]);
      // The world clock advanced this turn — refresh who's here and the time of day.
      setPresence(await getPresence(sessionId));
    });
  }

  if (startError) {
    return (
      <div className="w-full max-w-md rounded-xl border border-line bg-card p-6 shadow-[0_2px_0_var(--line)]">
        <p className="text-sm text-clay">Couldn’t start: {startError}</p>
        <button
          onClick={restart}
          className="mt-3 rounded-md border border-line px-3 py-1.5 text-sm text-muted hover:text-ink"
        >
          Retry
        </button>
      </div>
    );
  }

  const initial = npc?.name?.[0]?.toUpperCase() ?? "…";

  return (
    <div className="flex w-full max-w-5xl flex-col overflow-hidden rounded-xl border border-line bg-card shadow-[0_2px_0_var(--line)]">
      {/* header */}
      <header className="flex items-center justify-between gap-4 border-b border-line-soft px-6 py-4">
        <div className="flex items-center gap-3.5">
          <Avatar dataUrl={portrait.dataUrl} initial={initial} rendering={isRendering} />
          <div>
            <h2 className="font-display text-xl font-semibold leading-none text-ink-strong">
              {npc ? npc.name : sessionId ? "Nobody here" : "Connecting…"}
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
            disabled={!npc || isRendering}
            className="rounded-lg border border-clay-dark bg-clay px-3.5 py-2 text-sm text-cream hover:bg-clay-dark disabled:opacity-40"
          >
            {isRendering ? "Rendering…" : "Portrait"}
          </button>
          <button
            onClick={restart}
            className="rounded-lg border border-line px-3.5 py-2 text-sm text-muted hover:text-ink"
          >
            New conversation
          </button>
        </div>
      </header>

      {portrait.note && (
        <p className="border-b border-line-soft px-6 py-2 text-xs italic text-faint">{portrait.note}</p>
      )}

      {/* two-column body */}
      <div className="flex flex-col lg:flex-row">
        {/* left: conversation */}
        <div className="flex min-w-0 flex-1 flex-col lg:border-r lg:border-line-soft">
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

          <div ref={transcriptRef} className="flex h-96 flex-col gap-3.5 overflow-y-auto bg-[#fbf6ea] px-6 py-5">
            {npc && messages.length === 0 && !isSending && (
              <p className="text-xs italic text-faint">{npc.description}</p>
            )}
            {messages.map((m, i) => (
              <MessageBubble key={i} message={m} />
            ))}
            {isSending && <p className="text-xs italic text-faint">{npc?.name} is thinking…</p>}
          </div>

          <div className="flex gap-2.5 border-t border-line-soft p-4">
            <label htmlFor="fenwick-input" className="sr-only">
              {npc ? `Say something to ${npc.name}` : "Message"}
            </label>
            <input
              id="fenwick-input"
              value={input}
              onChange={(e) => setInput(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === "Enter" && !e.shiftKey) {
                  e.preventDefault();
                  send();
                }
              }}
              disabled={!npc || isSending}
              placeholder={npc ? `Say something to ${npc.name}…` : sessionId ? "No one here to talk to…" : "Connecting…"}
              className="flex-1 rounded-lg border border-line bg-white px-3.5 py-2.5 text-[15px] text-ink outline-none placeholder:text-faint focus:border-clay"
            />
            <button
              onClick={send}
              disabled={!npc || isSending || input.trim().length === 0}
              className="rounded-lg border border-green-dark bg-green px-5 py-2.5 font-display text-[15px] text-cream hover:bg-green-dark disabled:opacity-40"
            >
              Send
            </button>
          </div>
        </div>

        {/* right rail */}
        <aside className="flex w-full flex-col bg-rail lg:w-80">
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
            <PresenceList presence={presence} currentName={npc?.name ?? null} />
            <p className="mt-2.5 text-xs leading-snug text-faint">
              Only characters present can be addressed. Minors never appear here.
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

function PresenceList({ presence, currentName }: { presence: Presence | null; currentName: string | null }) {
  const here = presence?.present ?? [];
  if (here.length === 0) {
    return <p className="text-sm italic text-faint">No one is around just now.</p>;
  }
  return (
    <ul className="flex flex-col gap-2">
      {here.map((name) => {
        const talking = name === currentName;
        return (
          <li
            key={name}
            className={`flex items-center gap-2.5 rounded-lg border px-3 py-2 text-[15px] ${
              talking ? "border-clay bg-[#f0e0c4] text-clay-dark" : "border-line bg-card text-muted"
            }`}
          >
            <span
              className={`flex h-7 w-7 items-center justify-center rounded-full text-xs font-semibold ${
                talking ? "bg-clay text-white" : "bg-line text-ink"
              }`}
              aria-hidden="true"
            >
              {name[0]?.toUpperCase()}
            </span>
            {name}
            {talking && <span className="ml-auto text-[11px] font-semibold text-clay">talking</span>}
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

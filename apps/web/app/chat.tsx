"use client";

import { useEffect, useRef, useState, useTransition } from "react";
import { startChat, sendTurn, getPresence, renderPortrait, type NpcInfo, type Presence } from "./actions";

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
  const [portrait, setPortrait] = useState<{ dataUrl: string | null; note: string | null }>({ dataUrl: null, note: null });
  const [isSending, startSending] = useTransition();
  const [isRendering, startRendering] = useTransition();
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
    setPortrait({ dataUrl: null, note: null });
    setResetKey((k) => k + 1);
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
      <div className="w-full max-w-xl rounded-xl border border-black/10 dark:border-white/15 p-6">
        <p className="text-sm text-red-600 dark:text-red-400">Couldn’t start: {startError}</p>
        <button onClick={restart} className="mt-3 rounded-md border px-3 py-1.5 text-sm">
          Retry
        </button>
      </div>
    );
  }

  return (
    <div className="flex w-full max-w-xl flex-col rounded-xl border border-black/10 dark:border-white/15 overflow-hidden">
      <header className="flex items-center justify-between gap-3 border-b border-black/10 dark:border-white/15 px-5 py-3">
        <div>
          <h2 className="text-sm font-semibold">{npc ? npc.name : "Connecting…"}</h2>
          <p className="text-xs opacity-60">Fenwick general store · PG session</p>
        </div>
        <div className="flex items-center gap-2">
          <button
            onClick={showPortrait}
            disabled={!npc || isRendering}
            className="rounded-md border border-black/10 dark:border-white/20 px-2.5 py-1 text-xs opacity-80 hover:opacity-100 disabled:opacity-40"
          >
            {isRendering ? "Rendering…" : "Portrait"}
          </button>
          <button
            onClick={restart}
            className="rounded-md border border-black/10 dark:border-white/20 px-2.5 py-1 text-xs opacity-80 hover:opacity-100"
          >
            New conversation
          </button>
        </div>
      </header>

      {(portrait.dataUrl || portrait.note || isRendering) && (
        <div className="flex items-center gap-3 border-b border-black/10 dark:border-white/15 px-5 py-3 text-xs">
          {isRendering && <p className="opacity-60">Rendering {npc?.name}’s portrait…</p>}
          {!isRendering && portrait.dataUrl && (
            // eslint-disable-next-line @next/next/no-img-element
            <img
              src={portrait.dataUrl}
              alt={`${npc?.name ?? "NPC"} portrait`}
              className="h-40 w-40 rounded-lg object-cover border border-black/10 dark:border-white/15"
            />
          )}
          {!isRendering && portrait.note && <p className="opacity-60 italic">{portrait.note}</p>}
        </div>
      )}

      {presence && (
        <div className="border-b border-black/10 dark:border-white/15 bg-black/[.02] dark:bg-white/[.03] px-5 py-2 text-xs">
          <div className="flex flex-wrap items-center gap-x-2 gap-y-1 opacity-80">
            <span className="font-medium">{presence.timeOfDay}</span>
            <span className="opacity-40">·</span>
            <span>
              Here:{" "}
              {presence.present.length > 0 ? presence.present.join(", ") : "no one"}
            </span>
          </div>
          {presence.currentHappening && (
            <p className="mt-0.5 opacity-55 italic">Around town: {presence.currentHappening}</p>
          )}
        </div>
      )}

      <div ref={transcriptRef} className="h-80 overflow-y-auto px-5 py-4 flex flex-col gap-3">
        {npc && messages.length === 0 && !isSending && (
          <p className="text-xs opacity-50 italic">{npc.description}</p>
        )}
        {messages.map((m, i) => (
          <MessageBubble key={i} message={m} />
        ))}
        {isSending && <p className="text-xs opacity-50">{npc?.name} is thinking…</p>}
      </div>

      <div className="flex gap-2 border-t border-black/10 dark:border-white/15 p-3">
        <input
          value={input}
          onChange={(e) => setInput(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === "Enter" && !e.shiftKey) {
              e.preventDefault();
              send();
            }
          }}
          disabled={!npc || isSending}
          placeholder={npc ? `Say something to ${npc.name}…` : "Connecting…"}
          className="flex-1 rounded-md border border-black/10 dark:border-white/20 bg-transparent px-3 py-2 text-sm outline-none focus:border-black/30 dark:focus:border-white/40"
        />
        <button
          onClick={send}
          disabled={!npc || isSending || input.trim().length === 0}
          className="rounded-md bg-foreground text-background px-4 py-2 text-sm font-medium disabled:opacity-40"
        >
          Send
        </button>
      </div>
    </div>
  );
}

function MessageBubble({ message }: { message: Message }) {
  if (message.kind === "system") {
    return (
      <div className="self-center max-w-[90%] rounded-md bg-amber-500/10 text-amber-700 dark:text-amber-300 px-3 py-1.5 text-xs text-center">
        {message.text}
      </div>
    );
  }

  const isPlayer = message.kind === "player";
  return (
    <div className={`flex flex-col ${isPlayer ? "items-end" : "items-start"}`}>
      {message.kind === "npc" && <span className="text-[11px] opacity-50 mb-0.5">{message.name}</span>}
      <div
        className={`max-w-[85%] rounded-2xl px-3.5 py-2 text-sm ${
          isPlayer
            ? "bg-foreground text-background rounded-br-sm"
            : "bg-black/[.05] dark:bg-white/[.08] rounded-bl-sm"
        }`}
      >
        {message.text}
      </div>
    </div>
  );
}

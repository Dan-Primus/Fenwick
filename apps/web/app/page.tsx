import { Chat } from "./chat";

export default function Home() {
  return (
    <main className="flex min-h-screen flex-col items-center justify-center gap-8 p-6">
      <div className="text-center">
        <h1 className="text-3xl font-bold tracking-tight">Fenwick</h1>
        <p className="mt-2 text-sm opacity-60">Palefox Labs · orchestrators, not oracles.</p>
        <p className="mt-1 text-xs opacity-40">
          P1 · talk to an NPC — every message passes the minor-safety gate before any model call.
        </p>
      </div>
      <Chat />
    </main>
  );
}

import { Chat } from "./chat";

export default function Home() {
  return (
    <main className="flex min-h-screen flex-col items-center justify-center gap-8 p-6">
      <div className="text-center">
        <h1 className="font-display text-4xl font-semibold tracking-tight text-ink-strong">
          Fenwick
        </h1>
        <p className="mt-2 text-sm text-muted">Palefox Labs · orchestrators, not oracles.</p>
      </div>
      <Chat />
    </main>
  );
}

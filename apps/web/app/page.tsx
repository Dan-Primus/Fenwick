import { HelloSession } from "./hello-session";

export default function Home() {
  return (
    <main className="flex min-h-screen flex-col items-center justify-center gap-8 p-8">
      <div className="text-center">
        <h1 className="text-3xl font-bold tracking-tight">Fenwick</h1>
        <p className="mt-2 text-sm opacity-60">Palefox Labs · orchestrators, not oracles.</p>
      </div>
      <HelloSession />
    </main>
  );
}

import Link from "next/link";
import { connection } from "next/server";
import { getCharacterDirectory } from "../actions";
import { CharacterDirectory } from "./directory";

export const metadata = { title: "Characters · Fenwick" };

export default async function CharactersPage() {
  await connection(); // live world data — never prerender
  const profiles = await getCharacterDirectory();

  return (
    <main className="mx-auto flex w-full max-w-6xl flex-col gap-6 p-6">
      <div className="flex items-end justify-between gap-4">
        <div>
          <Link href="/" className="text-sm text-clay hover:text-clay-dark">
            ← Fenwick
          </Link>
          <h1 className="mt-1 font-display text-3xl font-semibold tracking-tight text-ink-strong">
            Folk of the Cove
          </h1>
          <p className="mt-1 text-sm text-muted">Everyone in the world — search, then open a card for the full story.</p>
        </div>
      </div>
      {profiles === null ? (
        <p className="rounded-xl border border-line bg-card p-6 text-sm italic text-faint">
          Couldn’t reach the world right now. Is the API running?
        </p>
      ) : (
        <CharacterDirectory profiles={profiles} />
      )}
    </main>
  );
}

import { Chat } from "./chat";

export default function Home() {
  return (
    <main className="flex flex-1 flex-col items-center justify-center gap-4 p-6">
      <Chat />
      <p className="text-xs text-faint">Palefox Labs · orchestrators, not oracles.</p>
    </main>
  );
}

"use client";

import { useState, useTransition } from "react";
import { createHelloSession, type HelloSessionResult } from "./actions";

export function HelloSession() {
  const [result, setResult] = useState<HelloSessionResult | null>(null);
  const [isPending, startTransition] = useTransition();

  function run() {
    startTransition(async () => {
      setResult(await createHelloSession());
    });
  }

  return (
    <div className="w-full max-w-xl rounded-xl border border-black/10 dark:border-white/15 p-6">
      <h2 className="text-lg font-semibold">P0 · Hello session round-trip</h2>
      <p className="mt-1 text-sm opacity-70">
        React → ASP.NET Core → Postgres, via the spec-derived API client.
      </p>

      <button
        onClick={run}
        disabled={isPending}
        className="mt-4 rounded-md bg-foreground text-background px-4 py-2 text-sm font-medium disabled:opacity-50"
      >
        {isPending ? "Creating…" : "Create a session"}
      </button>

      {result && (
        <pre className="mt-4 overflow-auto rounded-md bg-black/[.05] dark:bg-white/[.06] p-3 text-xs">
          {result.ok
            ? JSON.stringify(result, null, 2)
            : `Error: ${result.error}`}
        </pre>
      )}
    </div>
  );
}

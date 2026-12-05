"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";

const TABS = [
  { href: "/", label: "Chat" },
  { href: "/characters", label: "Characters" },
] as const;

/** The app-wide top bar: wordmark plus tabs between the chat and the character directory. */
export function SiteNav() {
  const pathname = usePathname();

  return (
    <nav className="sticky top-0 z-40 border-b border-line bg-parchment/95 backdrop-blur">
      <div className="mx-auto flex h-14 w-full max-w-6xl items-center justify-between gap-6 px-6">
        <Link href="/" className="font-display text-xl font-semibold tracking-tight text-ink-strong">
          Fenwick
        </Link>
        <ul className="flex items-center gap-1">
          {TABS.map((tab) => {
            const active = tab.href === "/" ? pathname === "/" : pathname.startsWith(tab.href);
            return (
              <li key={tab.href}>
                <Link
                  href={tab.href}
                  aria-current={active ? "page" : undefined}
                  className={`rounded-lg px-3.5 py-1.5 font-display text-[15px] transition-colors ${
                    active ? "bg-clay text-cream" : "text-muted hover:bg-bubble hover:text-ink"
                  }`}
                >
                  {tab.label}
                </Link>
              </li>
            );
          })}
        </ul>
      </div>
    </nav>
  );
}

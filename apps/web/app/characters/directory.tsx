"use client";

import { useMemo, useState } from "react";
import type { CharacterProfile } from "../actions";

type Filter = "all" | "talk" | "reference";

const TRAIT_LABELS: Record<string, string> = {
  politics: "Politics",
  education: "Education",
  household: "Household",
  heritage: "Heritage",
};

const AFFILIATION_VERB: Record<string, string> = {
  Owner: "Owns",
  Works: "Works at",
  Lives: "Lives at",
  Regular: "Regular at",
};

/** Everything a search term can match on, lower-cased once per profile. */
function haystack(p: CharacterProfile): string {
  return [
    p.name,
    p.description,
    p.age?.toString() ?? "",
    ...p.towns,
    ...Object.values(p.traits),
    ...p.affiliations.map((a) => `${a.kind} ${a.placeName} ${a.townName ?? ""}`),
    ...p.relationships.map((r) => `${r.kind} ${r.otherName}`),
  ]
    .join(" ")
    .toLowerCase();
}

function initials(name: string): string {
  return name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((w) => w[0]!.toUpperCase())
    .join("");
}

function headline(p: CharacterProfile): string | null {
  const a = p.affiliations.find((x) => x.kind === "Owner" || x.kind === "Works") ?? p.affiliations[0];
  return a ? `${AFFILIATION_VERB[a.kind] ?? a.kind} ${a.placeName}` : null;
}

export function CharacterDirectory({ profiles }: { profiles: CharacterProfile[] }) {
  const [query, setQuery] = useState("");
  const [filter, setFilter] = useState<Filter>("all");
  const [expandedId, setExpandedId] = useState<string | null>(null);

  const indexed = useMemo(() => profiles.map((p) => ({ p, text: haystack(p) })), [profiles]);
  const knownIds = useMemo(() => new Set(profiles.map((p) => p.id)), [profiles]);

  const visible = useMemo(() => {
    const terms = query.toLowerCase().split(/\s+/).filter(Boolean);
    return indexed
      .filter(({ p }) =>
        filter === "all" ? true : filter === "talk" ? p.interactable : p.referenceOnly,
      )
      .filter(({ text }) => terms.every((t) => text.includes(t)))
      .map(({ p }) => p);
  }, [indexed, query, filter]);

  // Jump to another character from a relationship link: clear the search so they're visible, open them.
  function openCharacter(id: string) {
    setQuery("");
    setFilter("all");
    setExpandedId(id);
    requestAnimationFrame(() =>
      document.getElementById(`character-${id}`)?.scrollIntoView({ behavior: "smooth", block: "start" }),
    );
  }

  return (
    <div className="flex flex-col gap-5">
      <div className="flex flex-wrap items-center gap-3">
        <input
          type="search"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          placeholder="Search by name, place, family, trait…"
          aria-label="Search characters"
          className="min-w-64 flex-1 rounded-lg border border-line bg-card px-4 py-2.5 text-[15px] text-ink placeholder:text-faint focus:border-clay/60 focus:outline-none"
        />
        <div className="flex overflow-hidden rounded-lg border border-line bg-card text-sm" role="group" aria-label="Filter">
          {(
            [
              ["all", "Everyone"],
              ["talk", "Can talk to"],
              ["reference", "Reference only"],
            ] as const
          ).map(([key, label]) => (
            <button
              key={key}
              onClick={() => setFilter(key)}
              aria-pressed={filter === key}
              className={`px-3 py-2 ${filter === key ? "bg-clay text-cream" : "text-muted hover:bg-bubble"}`}
            >
              {label}
            </button>
          ))}
        </div>
        <span className="text-sm text-faint">
          {visible.length} of {profiles.length}
        </span>
      </div>

      {visible.length === 0 ? (
        <p className="rounded-xl border border-line bg-card p-6 text-sm italic text-faint">
          Nobody matches “{query}”.
        </p>
      ) : (
        <ul className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
          {visible.map((p) => (
            <CharacterCard
              key={p.id}
              profile={p}
              expanded={expandedId === p.id}
              onToggle={() => setExpandedId(expandedId === p.id ? null : p.id)}
              onOpenCharacter={openCharacter}
              knownIds={knownIds}
            />
          ))}
        </ul>
      )}
    </div>
  );
}

function Portrait({ profile, large }: { profile: CharacterProfile; large?: boolean }) {
  const size = large ? "h-56 w-44" : "aspect-[4/5] w-full";
  if (profile.portraitUrl) {
    return (
      // eslint-disable-next-line @next/next/no-img-element -- same-origin proxied asset, sized by CSS
      <img
        src={profile.portraitUrl}
        alt={`Portrait of ${profile.name}`}
        loading="lazy"
        className={`${size} shrink-0 rounded-lg border border-line object-cover`}
      />
    );
  }
  return (
    <div
      className={`${size} flex shrink-0 flex-col items-center justify-center gap-1 rounded-lg border border-line bg-bubble`}
      aria-label={profile.referenceOnly ? "Not portrayed" : "No portrait yet"}
    >
      <span className="font-display text-4xl text-faint">{initials(profile.name)}</span>
      <span className="text-[11px] italic text-faint">
        {profile.referenceOnly ? "Not portrayed" : "No portrait yet"}
      </span>
    </div>
  );
}

function Badge({ profile }: { profile: CharacterProfile }) {
  return profile.interactable ? (
    <span className="rounded-full bg-green/15 px-2 py-0.5 text-[11px] text-green-dark">Can talk to</span>
  ) : (
    <span className="rounded-full bg-line-soft px-2 py-0.5 text-[11px] text-muted">Reference only</span>
  );
}

function CharacterCard({
  profile: p,
  expanded,
  onToggle,
  onOpenCharacter,
  knownIds,
}: {
  profile: CharacterProfile;
  expanded: boolean;
  onToggle: () => void;
  onOpenCharacter: (id: string) => void;
  knownIds: Set<string>;
}) {
  const line = headline(p);
  const traits = Object.entries(p.traits);

  return (
    <li
      id={`character-${p.id}`}
      className={`scroll-mt-6 rounded-xl border bg-card shadow-[0_2px_0_var(--line)] transition-colors ${
        expanded ? "border-clay/60 sm:col-span-2 lg:col-span-3 xl:col-span-4" : "border-line hover:border-clay/40"
      }`}
    >
      {!expanded ? (
        <button onClick={onToggle} aria-expanded={false} className="flex w-full flex-col gap-3 p-3 text-left">
          <Portrait profile={p} />
          <div className="flex flex-col gap-1 px-1">
            <div className="flex items-baseline justify-between gap-2">
              <span className="font-display text-[17px] leading-tight text-ink-strong">{p.name}</span>
              {p.age != null && <span className="shrink-0 text-xs text-faint">{p.age}</span>}
            </div>
            {line && <span className="text-[13px] text-clay">{line}</span>}
            <p className="line-clamp-2 text-[13px] text-muted">{p.description}</p>
            <div className="mt-1">
              <Badge profile={p} />
            </div>
          </div>
        </button>
      ) : (
        <div className="flex flex-col gap-5 p-5 md:flex-row">
          <Portrait profile={p} large />
          <div className="flex min-w-0 flex-1 flex-col gap-4">
            <div className="flex items-start justify-between gap-4">
              <div>
                <h2 className="font-display text-2xl font-semibold leading-tight text-ink-strong">{p.name}</h2>
                <div className="mt-1 flex flex-wrap items-center gap-2 text-sm text-muted">
                  {p.age != null && <span>Age {p.age}</span>}
                  {p.towns.length > 0 && <span>· {p.towns.join(", ")}</span>}
                  <Badge profile={p} />
                </div>
              </div>
              <button
                onClick={onToggle}
                aria-expanded={true}
                className="shrink-0 rounded-lg border border-line px-3 py-1.5 text-sm text-muted hover:bg-bubble"
              >
                Close
              </button>
            </div>

            <p className="text-[15px] leading-relaxed text-ink">{p.description}</p>

            <div className="grid gap-5 sm:grid-cols-3">
              <Section title="Background">
                {traits.length === 0 ? (
                  <Empty />
                ) : (
                  <dl className="flex flex-col gap-1.5 text-sm">
                    {traits.map(([k, v]) => (
                      <div key={k}>
                        <dt className="text-[11px] uppercase tracking-wide text-faint">{TRAIT_LABELS[k] ?? k}</dt>
                        <dd className="text-ink">{v}</dd>
                      </div>
                    ))}
                  </dl>
                )}
              </Section>

              <Section title="Places">
                {p.affiliations.length === 0 ? (
                  <Empty />
                ) : (
                  <ul className="flex flex-col gap-1 text-sm text-ink">
                    {p.affiliations.map((a, i) => (
                      <li key={i}>
                        <span className="text-muted">{AFFILIATION_VERB[a.kind] ?? a.kind}</span> {a.placeName}
                        {a.townName && <span className="text-faint"> · {a.townName}</span>}
                      </li>
                    ))}
                  </ul>
                )}
              </Section>

              <Section title="People">
                {p.relationships.length === 0 ? (
                  <Empty />
                ) : (
                  <ul className="flex flex-col gap-1 text-sm text-ink">
                    {p.relationships.map((r, i) => (
                      <li key={i}>
                        <span className="text-muted">{r.kind} of</span>{" "}
                        {knownIds.has(r.otherId) ? (
                          <button
                            onClick={() => onOpenCharacter(r.otherId)}
                            className="text-clay underline decoration-clay/30 underline-offset-2 hover:text-clay-dark"
                          >
                            {r.otherName}
                          </button>
                        ) : (
                          r.otherName
                        )}
                      </li>
                    ))}
                  </ul>
                )}
              </Section>
            </div>
          </div>
        </div>
      )}
    </li>
  );
}

function Section({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section className="flex flex-col gap-2">
      <h3 className="font-display text-[13px] font-semibold uppercase tracking-wide text-clay">{title}</h3>
      {children}
    </section>
  );
}

function Empty() {
  return <p className="text-sm italic text-faint">Nothing recorded.</p>;
}

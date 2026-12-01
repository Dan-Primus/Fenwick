# SCRUM-6 — Birthday + per-session world date (design decisions)

> **Status:** decisions agreed, **DO NOT BUILD yet** — this write-up is the record to review before any migration lands.
> **Ticket:** [SCRUM-6](https://winningst.atlassian.net/browse/SCRUM-6)
> **Depends on / relates to:** SCRUM-5 (present-character selection, done), SCRUM-12 (slower, configurable tick, done), SCRUM-13 (content-aware clock advance, backlog).

---

## Goal

Replace `Character.Age` (int) with a **birthday**, and give each **session a world date** (default: today) with a calendar control to fast-forward the world — e.g. +20 years so a child is grown and could be a parent. This is what enables generational / life-sim play.

## Why this is not a field rename (the crux)

Today `Character.Age` is the **single, intrinsic source of truth** for the config-immune minor-safety gate (`RatingRuleDeriver`, `RenderPolicy`, `NpcTurnService`). Switching to birthday + session date turns age into a **derived function of (character, session-date)**: the same character is a minor in one session and an adult in another.

That is exactly the generational feature we want — and also the one thing the gate was built to forbid: a **session-controlled knob that can unlock a canonical minor** for rendering / voicing / interaction. The decisions below deliver the feature **without** ever letting the calendar become that knob.

---

## Decisions (agreed)

### 1. Minor→adult: auto-derive age, but never auto-promote a canonical minor

- **Age is auto-derived** from birthday + session world-date for all **world logic** — relationships, presence, events, dialogue context. This is the default behaviour the feature needs and is fine on its own.
- **The config-immune gate does not run on derived age.** A character carries an **intrinsic "originates-as-minor" marker** that the calendar can never clear. Date arithmetic alone never makes a canonical minor renderable, voiceable, or interactable.
- **"Adult Alice" is a deliberately authored identity**, not the same row with a bigger number. The `LockedDescription` is fed verbatim into the image prompt — Alice's says *"a ten-year-old,"* so no computed age makes the render an adult. Crossing minor→adult is an **authoring action** that produces a new identity with its **own locked description and its own seed image**, never a silent side-effect of advancing the clock.
- **Seed images are saved per age-instance.** Each authored identity (child Alice, adult Alice) keeps its own seed image so renders are stable and reviewable.

### 2. The risky direction is backward, not forward

- Moving **forward** in a session is the safe, common case (watch the town age).
- Moving **backward** — before a character existed, or to when a current adult was a child — is the sensitive case. A character who is not yet "born" at the world date is **removed from the scene** at that point; they are simply not present in the story then.
- **Memory is a filtered view over timestamped, append-only events.** When the clock moves forward again, a character regains all memories up to the new world date — nothing is destroyed by time travel, it is filtered by the current world date. (User framing: *"If we went back before I was born I should not be part of the story at that point, but if we move time forward again I should have all my memories."*)

### 3. Two time mechanisms, both kept

- **In-place fast-forward** for small and/or forward skips — the "vacation is in a week, we don't want to tick seven days" case. The current session advances; this is the default.
- **Snapshot-clone / flashback** for large or backward jumps. Cloning yields a separate "what-if 20 years on" (or a flashback into the past) session, and it pairs with the existing clone invariant: **rating may rise, never fall.** A clone is the natural vehicle for a big time-skip so the original session is untouched.

### 4. Tick and world-date stay independent

- `Tick` (time-of-day, already slowed and made configurable in SCRUM-12) and `WorldDate` (calendar day) are **separate axes**. A tick does not roll the calendar date. SCRUM-13 (content-aware clock advance) is where smarter tick→date coupling, if any, would be explored — not here.

---

## Invariant that must survive the build

The **config-immune minor-safety gate stays config-immune.** World date is a **trusted world input** (it drives events, relationships, presence, derived age for logic) — it is **never a safety override.** The calendar can fast-forward freely; it simply cannot auto-unlock a canonical minor. Any implementation that lets session state flip a canonical minor to renderable/voiceable/interactable is wrong by construction.

---

## Mechanical parts (lower safety weight, settled in principle)

- `Character.Birthday` (`DateOnly?`); age = whole years to session world-date; `null → unknown → locked` (same fail-safe as today's unknown-age path).
- Intrinsic **originates-as-minor** marker on the character, independent of derived age.
- `Session.WorldDate` (default = today); independent of `Tick`.
- Authored-identity model: canonical identity vs. a rendered-at-date instance, each with its own locked description and seed image.
- Session clone copies `WorldDate`; clone rating may rise, never fall.
- DB migration: `Age` → `Birthday`; add `Session.WorldDate`; add the originates-as-minor marker; back-fill existing seed characters (derive a plausible birthday from current age against a fixed reference date; set the marker from current minor status).
- UI: calendar control to set / advance the session world-date.

## Still open (resolve during build planning, not blockers to the decisions above)

- Exact back-fill reference date and how legacy `Age` maps to a stored `Birthday`.
- Where the originates-as-minor marker lives (its own column vs. part of the rating-rules row) — must be unreachable by session config either way.
- Authoring flow for creating an adult identity from a minor (ties into the parked user-authoring-UI work, which must also route through the safety gates).

---

## Build gate

Build **after** this write-up is reviewed, as **one migration**, once decision #1's authored-identity model is confirmed in code review. Until then: **DO NOT BUILD.**

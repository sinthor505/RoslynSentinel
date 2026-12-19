---
name: todo-review
description: Review of docs/current/TODO.md in two phases - an autonomous prep pass that checks every non-parked item for stale, grounded and scoped (with effort) and sketches designs for the ones that need one, then a short owner session that bulk-confirms the proposed outcomes and settles only the real owner decisions. Records each outcome ([READY], designed, [PARKED] or closed) so a later todo-punchlist run starts from settled items. Use when the user says "todo review" or asks to settle, solidify or groom TODO.md items. Never implements.
---

# TODO review

Goal: every reviewed item leaves the session as `[READY]` (decided and scoped), designed (doc
written), `[PARKED]` (reason and unpark trigger) or closed (stale or dropped), with the owner doing
only two things: confirming proposed outcomes in bulk and answering the questions that are really
theirs. The session never edits C# or dispatches implementers. CLAUDE.md applies (ASCII only, `Git`
scope `listed`, doc genres per `docs/current/templates/README.md`).

Phase A (sections 1-3) runs without the owner; Phase B (sections 4-6) is interactive.

## 1. Gather

1. Triage `docs/current/INBOX.md` (rules in its header). Each line becomes a card like any TODO item
   (section 2) and is proposed as: move to TODO.md, fix, or close; the owner confirms it in Phase B.
2. Run `pwsh -NoProfile -File scripts/Get-TodoReviewInput.ps1 -OutFile <scratch>\todo_review_input.json`
   (scratch root, never the repo; about 25 s). Per TODO.md entry it gives: line, tag, scope, age, effort,
   link targets (exists, in a `closed/` folder, leading Status word), backticked paths and identifiers
   (still there?) and `signals` (`DeadLink`, `MissingPath`, `IdentifierNotFound`, `LinksClosedPlan`,
   `LinkedDocClosedOrDone`, `OlderThan30Days`, `NoEffort`). Signals are hints for the assessor, never verdicts.
3. Extra sources, each treated as an item: the "Needs owner review" section of TODO.md, `PARKED` lines
   in the memory index, and the "Deferred decisions" of earlier `.claude/handoff/*_todo_punchlist_*.progress.md`
   and `*overnight*.progress.md` trackers (skip entries a later review record already answered).
4. Default scope is every item with `scope: review` (OPEN, READY, BLOCKED) plus INBOX and the extra
   sources. `PARKED` items get only the mechanical unpark check (section 2, Parked); `IN-PROGRESS` is
   skipped. The owner may widen or narrow this; say so up front if the user did.
5. Not `// TODO:` comments in code (`todo-markers` skill).

State the scope and cost before dispatching: item count, assessor count (about 5 items each) and that it
is high-token work (CLAUDE.md asks to flag that). Reuse older work: when a previous
`.claude/handoff/*_todo_review_*.cards.md` holds a card for an item whose text is unchanged, whose
`verified-at` commit has no later commit touching its anchor files, and which has no new signal, keep
that card and mark it `UNCHANGED since <sha>`.

## 2. Assess (autonomous)

Dispatch `explore-tier2`, one assessor per about 5 items split by area, at most two at once; pass
`model: sonnet` for assessors holding `NEEDS-DESIGN` candidates. Brief each with the item line numbers,
the input JSON path, and the card format below. The assessor reads TODO.md and each item's linked doc
(for a `[READY]` item the doc's `## Decisions` entries are owner rulings: never re-ask them). It does
not edit anything. Each item comes back as a card (at most about 15 lines):

```
#<n> <title> (TODO.md line <l>, tag <tag>)
Stale:     LIVE | PARTIAL (shrunk text) | STALE (evidence: commit, test or file:line showing it is done)
Grounded:  each factual claim in the line (symbol, count, path, "after X") -> VERIFIED (evidence) |
           WRONG (corrected text) | UNVERIFIED (what could not be checked)
Scoped:    CLEAR | DECISION | NEEDS-DESIGN | LIVE-WINDOW
           anchors (file:symbol); acceptance check (test or observable result);
           effort S|M|L|DS (plan-writer skill, section 3a) with a one-line reason (files, projects, call sites)
Sketch:    for DECISION and NEEDS-DESIGN only: 2-3 options, what concretely changes, effort per option,
           recommendation; open questions each tagged OWNER | INVESTIGATE | PROBE | IMPLEMENTER-DEFAULT
Resolved:  the INVESTIGATE and PROBE questions the assessor already answered (with evidence), and the
           decide-and-report calls it made per reference_askuserquestion_conventions.md
Proposed:  the exact new TODO.md line (one sentence, tag, "; effort X"), or the CLOSED.md Evidence text,
           or the Decisions text, or the PARKED reason and unpark trigger
verified-at: <short HEAD>
```

Rules for assessors:
- **No evidence, no verdict.** A claim without `file:line`, commit or test is `UNVERIFIED`; a `STALE`
  verdict without evidence is `LIVE`. Do not confirm the item's own hypothesis.
- **Run it, do not ask.** An INVESTIGATE question is answered by reading code; a PROBE question by a
  read-only probe. Only a question left that needs a preference, a priority or an irreversible choice is
  `OWNER`. Anything the conventions list under "decide it yourself and report" is decided and listed
  under `Resolved`.
- **Parked:** check whether the unpark trigger in the line is already met (linked plan or doc closed or
  implemented, the named phase done, the eval or failure it waits for happened). Report `UNPARK-MET
  (evidence)` or `STILL-PARKED`; nothing more.
- **Design sketches** for `NEEDS-DESIGN` items go in a DRAFT doc via `design-doc-scribe` in the folder
  `templates/README.md` prescribes (status line `DRAFT, not yet confirmed`); the card links it. The TODO.md
  line does not link it until the owner confirms. A large design stays a stub (problem, constraints, open
  questions) with the `/plan-design <doc path>` command.

The main session appends each returned card to
`.claude/handoff/<yyyy-MM-dd>_todo_review_<sid8>.cards.md` (`<sid8>` from the journal filename) as soon as
it arrives, so the pack survives compaction.

## 3. Check the pack (autonomous)

Before presenting, the main session makes one small verification read per proposed close (`STALE`
evidence) and per `UNPARK-MET`: a wrong close is the costly error. A close whose evidence does not hold
becomes `LIVE`. Cards with `UNVERIFIED` claims stay visible as such. Then bin every item:

- **Confirm:** `STALE` closes, `CLEAR` items proposed `[READY]`, `PARTIAL` rewrites, `WRONG` corrections,
  `UNPARK-MET` unparks, INBOX moves.
- **Questions:** items with at least one `OWNER` question.
- **FYI:** `STILL-PARKED`, decide-and-report calls, large designs sent to `/plan-design`, `LIVE-WINDOW`
  items, `UNCHANGED` items.

## 4. Present (owner joins)

Write this in the chat, in three parts. Items keep their numbers for the session.

1. **Confirm table:** `# | item | proposed outcome | evidence (one phrase) | effort`, grouped by outcome
   (close, `[READY]`, rewrite, unpark, INBOX), each row showing the exact new line text or a pointer to
   the card. The owner answers "confirm all", or "confirm all except 3, 7" with a word of why per
   exception. "As recommended" settles only what this message shows.
2. **Open questions:** only the `OWNER` ones, in the question format of
   `docs/current/references/reference_askuserquestion_conventions.md`, each carrying its item number
   and title, the card's evidence, options with effort and a recommendation, and a pointer to the draft
   sketch. Follow that reference for what to ask at all, dialog use, numbering, and when to step back.
   **One item per question**; a decision in an item the owner is not asked about is never bundled.
3. **FYI:** the FYI bin, one line each. The owner may overturn any of them.

Per item the owner can also say "explain in more detail" (a fuller restatement of the same card, not a
new investigation), "design now", "park" or "drop". Follow-up questions an answer raises go in the next
message; a new assessment only when the answer invalidates the scoping.

## 5. Record

Write the confirmed outcomes to `<same stem>.decisions.json` (format in
`scripts/Apply-TodoReviewDecisions.ps1`: `id, action close|rewrite|none, prefix, title, evidence, newLine,
decisionsDoc, decisionsText, inboxPrefix`), run the script with `-WhatIf` first, then for real. It
validates everything before writing anything and handles:

- **Decided:** a dated bullet in the linked doc's `## Decisions` (question, choice, one line of why, the
  acceptance check); with no linked doc the TODO.md line carries a one-sentence decision, otherwise create
  the doc per templates/README.md. The line becomes `[READY]` with `; effort S|M|L|DS`.
- **Design now / draft sketch confirmed:** the TODO.md line links the doc and becomes `[READY]` if no
  open question is left, else it stays `[OPEN]`; remove the DRAFT marker from the doc's status line.
  Unconfirmed drafts are deleted or left unlinked, say which.
- **Stale / dropped:** `Close-TodoItem` evidence (commit, test, or "dropped by owner <date>: <reason>").
- **Parked / unparked:** the tag changes; the line says why and what would unpark it.
- A source outside TODO.md (memory PARKED line, tracker deferred decision) that is now settled: put the
  result into TODO.md or close it, and update or close the memory entry by hand.

TODO.md stays one line per entry; design prose goes in the linked doc, never in TODO.md.

## 6. Review record and commit

- Finish `.claude/handoff/<yyyy-MM-dd>_todo_review_<sid8>.md`: one table row per item
  `# | item | outcome | where recorded | verified-at`, then items left unreviewed and questions still open.
  The cards file is its detail; the next `todo-review` reuses it and `todo-punchlist` may reuse a
  `[READY]` item's card instead of re-scoping while its `verified-at` is current.
- `Git(status)`, then commit TODO.md, CLOSED.md, INBOX.md, the docs written this session and the three
  handoff files with scope `listed` and the `Co-Authored-By` trailer. Never push.
- Final message: counts per outcome, the commit hash, the review record path, the `[READY]` items grouped
  by effort as a ready-made punchlist candidate, then the next-step commands and progress tables per
  `docs/current/references/reference_next_steps_block.md`.

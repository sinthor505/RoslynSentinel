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

Each assessor appends its cards to
`.claude/handoff/<yyyy-MM-dd>_todo_review_<sid8>.cards.<batch>.md` (`<sid8>` from the journal filename) so the
pack survives compaction. Some assessor runs are read-only and refuse to write: then the main session writes
a compact card file from the returned table. Do not tell assessors to return full card text.

## 3. Check the pack (autonomous)

Before presenting, the main session makes one small verification read per proposed close (`STALE`
evidence) and per `UNPARK-MET`: a wrong close is the costly error. A close whose evidence does not hold
becomes `LIVE`. Cards with `UNVERIFIED` claims stay visible as such. Then bin every item:

- **Confirm:** `STALE` closes, `CLEAR` items proposed `[READY]`, `PARTIAL` rewrites, `WRONG` corrections,
  `UNPARK-MET` unparks, INBOX moves.
- **Questions:** items with at least one `OWNER` question.
- **FYI:** `STILL-PARKED`, decide-and-report calls, large designs sent to `/plan-design`, `LIVE-WINDOW`
  items, `UNCHANGED` items.

## 4. Present in rounds (owner joins)

Present in **rounds of about 12 rows**, quick wins first: S effort, then M, L, DS. Items keep their numbers
for the session. A round is two turns, because `AskUserQuestion` hides chat text from its own turn
(reference_askuserquestion_conventions.md, "The dialog"):

1. **Chat turn: the table and the options.** One row per item:
   `# | item | what it is (2 sentences) | effort | impact (H/M/L) | category | status (now -> proposed)`.
   Category is `tool`, `feature`, `bugfix`, `refactor`, `eval` or `cleanup`; `cleanup` is for S-effort minor
   items (leftovers, small fixups and sweeps, plan leftovers), `refactor` for larger splits, moves and
   restructuring (typically M to DS). A row with one obvious outcome (most closes, rewrites, S-effort `[READY]`
   retags) is marked `(Confirm)`. A row with a real choice (the `OWNER` questions) is marked with its Q number
   and below the table gets 2-3 options of 2-3 sentences each, recommended first, in the question format of
   the reference. Show decide-and-report calls in the table or a short list so the owner can overturn them.
   End the turn; do not open the dialog in it.
2. **Dialog turn:** at most 4 questions per call: up to 2-3 item decisions (one item per question, short
   labels pointing back at the chat options), one question that bulk-confirms the `(Confirm)` rows by number
   ("Confirm, name exceptions" via Other), and a final "Continue review / Stop review". With more decisions
   than slots, use a second dialog in the same round.

After each dialog, write that round's outcomes to `<stem>.round<N>.decisions.json` and apply them (section 5)
before the next round, so stopping at any point leaves TODO.md consistent; "Stop review" applies, then
commits (section 6). A mid-round answer that is a question ("why...", "could this run on...") is answered
in the chat (investigate with a subagent if needed) and the item is re-asked in the next dialog.

Per item the owner can also say "explain in more detail" (a fuller restatement of the same card, not a
new investigation), "design now", "park" or "drop". Follow-up questions an answer raises go in the next
round; a new assessment only when the answer invalidates the scoping. Leave INBOX lines that a running
plan session appended after the triage began for that session or the next review.

## 5. Record

Write each round's confirmed outcomes to `<same stem>.round<N>.decisions.json` (format in
`scripts/Apply-TodoReviewDecisions.ps1`: `id, action close|rewrite|add|none, prefix, title, evidence, newLine,
section (add), decisionsDoc, decisionsText, inboxPrefix`), run the script with `-WhatIf` first, then for real.
It validates everything before writing anything and handles:

- **New entry** (`add`): a TODO.md line inserted at the end of the named `## ` section. INBOX lines that
  resolve (fixed, folded, closed) are deleted with `action: none` plus `inboxPrefix` (the full line); keep the
  originals in a `findings/finding_inbox_triage_<date>.md` doc, written before applying. An INBOX line whose
  close still needs a code `// TODO:` stays until a code session adds it.
- **Decided:** a dated bullet in the linked doc's `## Decisions` (question, choice, one line of why, the
  acceptance check); with no linked doc the TODO.md line carries a one-sentence decision, otherwise create
  the doc per templates/README.md. The line becomes `[READY]` with `; effort S|M|L|DS`.
- **Design now / draft sketch confirmed:** the TODO.md line links the doc and becomes `[READY]` if no
  open question is left, else it stays `[OPEN]`; remove the DRAFT marker from the doc's status line.
  Unconfirmed drafts are deleted or left unlinked, say which.
- **Stale / dropped:** `Close-TodoItem` evidence (commit, test, or "dropped by owner <date>: <reason>").
- **Leave as-is / won't fix / by design:** the decision needs a `// NOTE:` at the code spot (behaviour, reason,
  date), or it is lost and gets re-raised. Add one `[READY]` entry per review that lists the spots and the
  reason for each; an INBOX or TODO line it covers may be closed once it is listed there. Before applying an
  older ruling to a new case, check what the behaviour loses there.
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

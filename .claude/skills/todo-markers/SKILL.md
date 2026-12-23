---
name: todo-markers
description: Review and fix the inline TODO comments in the code - list them with scripts/Get-TodoMarkers.ps1, triage by effort, then without stopping dispatch implementer-senior batches to remove stale ones and fix quick and clear medium ones, commit per batch and report what is left. Optional limit argument (a batch count and/or a path filter). Use when the user says "todo markers", "TODO comment review" or asks to clean up or fix the TODO comments in code. For the items in docs/current/TODO.md use todo-review or todo-punchlist instead.
---

# TODO markers: triage and fix the inline `// TODO:` comments

Arguments (both optional, default is every marker): a number caps the implementer batches; any other
text is a path filter (`Engines.Basic`, a folder or a file).

**Invoking this skill is the approval** to fix the STALE, QUICK and MEDIUM groups, to convert NOTE
items and to commit each batch to master. Never push. Report the breakdown, then continue without
waiting.

The main session triages, dispatches, commits and reports. It does not open code to judge a marker,
does not review diffs and does not write or suggest fixes. Haiku agents do the code-reading checks and
the diff review (sections 3a and 4); Sonnet only takes escalations and MEDIUM items.
## 1. List

```
& .\scripts\Get-TodoMarkers.ps1 -Format Grouped -PathFilter <filter>
```

The output is grouped by project and cluster (markers sharing a linked doc, or a tag plus a file, are
one cluster: judge it once), each marker with its `T<n>` id, mechanical signals and a hint
(DEFERRED, CHECK-STALE, PLANNED, TRACKED, DECISION; see the script header). Hints and signals are
guesses for triage, never verdicts. Omit `-PathFilter` for every marker. The count of listed markers
is the starting number. Ids are permanent for the run; lines shift, so match markers by text later. The script shows only a comment's
first line and skips matches inside string literals. A false positive that still gets through is a
script bug: report it, do not annotate the source.

## 2. Triage (from the marker text only)

| Group | Meaning | Action |
| --- | --- | --- |
| STALE | already done, or what it refers to is gone | remove the marker |
| QUICK | one spot, obvious change | fix |
| MEDIUM | clear fix that meets every test below | fix |
| NOTE | accepted limitation or deliberate behaviour; no action intended | rewrite as `// NOTE:` |
| DECISION | needs an owner choice or a design | leave |
| PLANNED | owned by a plan, proposal or TODO.md item | leave |

MEDIUM needs all of: no owner choice; no change to a tool's schema or response shape; no new DTO; at
most 5 files in one project plus its tests; a build or test can show it works. Anything unsure goes
to DECISION, never to NOTE.

Triage is an estimate; the implementer confirms each verdict against the code. Report the counts per
group, then go on.

## 3a. Staleness check (Haiku)

Dispatch `explore-tier2` (Haiku, read-only), one agent per project, about 10 markers each (keep each
agent well under 100k context; split larger projects). Brief: the markers (id, file:line, text,
triage group); for each, read the code and answer `<id> STALE|QUICK|MEDIUM|NOTE|DECISION|PLANNED` with
one line of evidence (what proves it stale, or the one spot and change for QUICK). Read-only; no edits.
Take these verdicts as the groups for section 4; a changed verdict updates the tracker. Agents may
run in parallel (read-only).

## 3. Tracker

Write it before the first dispatch, per "Tracker" in
`docs/current/references/reference_autonomous_run_conventions.md` (`<kind>_<slug>` = `todo_markers`):
the starting number, one row per marker (id, file, group, status), batches and commits.

## 4. Batches

- STALE, QUICK and NOTE items go to the Haiku `implementer`, one project per batch (3 files max per
  its tier limits; split otherwise). MEDIUM items go to `implementer-senior`. A Haiku `ESCALATE:` or
  failed build resumes on `implementer-senior` via `SendMessage`.
- The same one-line edit in more than 3 files (a cluster of NOTE conversions or identical stale
  removals) goes to one `implementer-sweep` instead (Haiku, one `ReplaceSnippet` batch, tier limits in
  `.claude/implementer-tiers.json`). Brief it per `dispatch-implementer`, "Pick a lane".
- Group items by project, about 10 per batch, fewer when MEDIUM items dominate. STALE-looking and quick items first. Files do not overlap between batches that run at once.
- Load `dispatch-implementer` and follow its "Concurrent C# dispatches" and "Tests and test runs"
  sections (at most two agents, foreground).
- Before each batch, `Git(status)`: skip markers in files with another session's uncommitted edits
  (status `DEFERRED (dirty file)`), and enable any toolset the batch needs.

Brief:

```
Resolve these TODO markers (skill todo-markers). Markers: <id> <file:line> <text> [expected group]
For each: confirm the group against the code, then
- STALE: remove the marker.
- QUICK/MEDIUM: fix it, add or update a test for a behaviour change, remove the marker.
- NOTE: rewrite as "// NOTE:" only if the behaviour is deliberate.
A marker that is bigger than its group (MEDIUM tests: <paste them>) stays as it is; say why.
New issues: leave "// TODO:" and one docs/current/INBOX.md line; do not fix them.
Acceptance: clean Build. Do not run tests and do not commit.
Report per marker: <id> FIXED|STALE|NOTE|DECISION|PLANNED|BLOCKED - one line. Then new markers
(file:line, text, suggested group), test classes touched, and for each DECISION its impact in one line.
```

After each report, quick review: dispatch `explore-tier2` (Haiku) with the batch's file list and the
report; it reads `Git(diff)` and answers `OK` or concerns only (wrong marker removed, behaviour change
without a test, unrelated edits, a NOTE that is not deliberate). Concerns go to `implementer-senior`
for a fix before the commit. Then commit the batch's files (`Git`, scope `listed`), start the detached
test run for the touched classes, update the tracker. Take verdicts from the reports without
re-reading the code.
For a fixed or stale issue that also has an `INBOX.md` line or a TODO.md entry, close it there
(INBOX header rules; `scripts/Close-TodoItem.ps1`).

## 5. New markers

New markers that fit STALE, QUICK, MEDIUM or NOTE (and the path filter) form one follow-up wave.
Markers found during that wave are only logged. The batch cap covers both waves.

## 6. Finish

1. Collect the test results; run one fast suite per affected test project
   (`dispatch-implementer`, "Tests and test runs"). A real failure gets a fix batch before the report.
2. Regenerate `docs/generated/todo_markers.md` and commit it.
3. Report:
   - starting number, number added, ending number from the script (explain any difference);
   - per group: fixed (or converted) and unfixed, with the reason for unfixed (reclassified, dirty
     file, batch cap, blocked);
   - commits and test result;
   - up to 5 high-impact open issues for follow-up design sessions: `file:line`, why it matters,
     effort (S/M/L/DS). Choose from DECISION and PLANNED, ranking wrong results or lost data above
     friction, and friction above tidiness.

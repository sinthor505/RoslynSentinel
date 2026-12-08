# Reference: conventions shared by long agent-driven runs (todo-punchlist, implement-plan)

**Status:** CURRENT 2026-11-07. Distilled from the 2026-10-20 and 2026-11-07 TODO runs.

## Purpose

The `todo-punchlist` and `implement-plan` skills (and `todo-review` for the review half) share
standing rulings, a tracker, a dispatch contract and an end-of-run report. They live here so the
skills do not drift apart. Each skill says which sections it uses; the skill wins where it is more
specific.

## How it works

### Standing rulings (the owner gave these once; do not ask again, copy them into the tracker)

- Restart your **own** server instance freely when it is idle (no agent mid-operation); never
  another session's. After server source changes: `Build(level: fullBuild)`, then restart only when
  a live check needs it.
- Model-eval runs are allowed. First run `scripts\Get-EvalHostStatus.ps1 -Json` and pick a reachable
  endpoint whose `loaded` holds a `qwen3.5` variant; pass that id with `-Model`.
  If no endpoint has one, defer the eval work.
- Loading and unloading models during testing is approved (owner, 2026-11-19), with two conditions:
  - A freshly loaded model gets LM Studio's default sampler settings (penalties included). Only the owner
    can set the penalties by hand, so do not reload when the run depends on non-default penalties and the
    owner is away. Temperature and top-p can still be sent per request.
  - Keep exactly one model loaded per machine at a time, whichever backend serves it (limited VRAM):
    unload before loading, and never unload while a queue job is running on that machine.
- Commit each finished slice to master; never push.
- Decisions: with the owner present, ask with `AskUserQuestion`, recommended option first. With the
  owner away, defer the decision (tracker "Deferred decisions", with a recommendation) and continue
  with work that does not depend on it.

### Live-window steps

Actions on the owner's running environment rather than the repo: restarting other VS Code windows
or other sessions' servers, `/mcp` reconnect or fresh-session checks of the client tool list,
editing `C:\Users\Administrator\.mcp.json` or user-profile settings, publishing hooks to the profile
(`scripts/publish-agent-identity-hook.ps1`), anything that needs two real windows. Unattended they
disrupt other sessions or need a human at the client. Usual ruling: do the code part, put the live
step in the tracker's morning checklist. Restarting your own idle instance is not a live-window step.

### Tracker

- Path `.claude/handoff/<yyyy-MM-dd>_<kind>_<slug>_<sid8>.progress.md` (`<sid8>` from the journal
  filename; the folder is git-ignored). Append (never overwrite) a line to `.claude/handoff/INDEX.md`:
  `<yyyy-MM-dd HH:mm> | <sid8> | open | <topic> | <tracker filename>`; the SessionStart hook lists open entries.
- Add a `project_` memory file and a MEMORY.md line "READ <tracker> first" so it survives
  compaction; at the end mark it closed and move the index line to MEMORY_CLOSED.md.
- Only the main session writes it, after every state change (dispatch, report, commit, decision).
  Dispatchers report; they do not edit it.

Common sections (a skill adds its own, for example Scoping notes):

```markdown
# <Run kind>: <subject> (started <date>)
READ THIS FIRST after compaction or in a resumed session. Journal: <path>
## Owner rulings            (scope, decisions, standing rulings from this reference)
## Rules to keep following  (mode, tiers from .claude/implementer-tiers.json, 0-failure test baseline, commit rule)
## Status
| # | Item or step | Ref | Status |
## Batches                  (letter, items, state, agent id)
## In flight
## Commits                  (hash, items)
## Morning checklist        (live-window steps, things to check by hand)
## Deferred decisions       (each a question the owner can answer quickly, with a recommendation)
```

Status values: `TODO` / `WIP` / `DONE (hash)` / `PARTIAL (what is left)` / `DEFERRED (why)` /
`STALE (evidence)`.

### Dispatch modes

- **Direct:** the main session briefs `implementer` / `implementer-sweep` / `test-writer` itself
  (load `dispatch-implementer` first), one slice or one disjoint pair at a time, reads the report,
  runs `Build`, commits, and starts the slice's filtered test run detached (`dispatch-implementer`,
  "Tests and test runs"). Only for a small, tier-sized plan that needs no supervision (conditions in
  `implement-plan`, phase 3).
- **Batched (the default):** one `orchestrator` per batch; **one batch at a time**. Batches group work by code area
  so no two touch the same files. The brief points at tracker rows rather than restating them and says:
  - run every child in the foreground (`run_in_background: false`); load `dispatch-implementer`;
    re-verify scoping anchors before briefing; append each dispatch to
    `.claude/journal/implementer-ledger.md`
  - no `SendMessage` resumes for new work (a resumed child runs in the background and reports to the
    main session); one `implementer-senior` per multi-step unit in one file, one commit per unit
    (`dispatch-implementer`, "Briefing an orchestrator")
  - run two slices at once when their files are disjoint (preferably different projects): two
    `Agent` calls in one message, both foreground (`dispatch-implementer`, "Concurrent C# dispatches")
  - per slice: implementers write the tests but only `Build`; the orchestrator commits, then starts a
    detached filtered run of the touched classes with `Invoke-WorktreeTests.ps1 -WorktreeRoot` and
    dispatches the next slice without waiting, collecting `summary.json` results before later commits
    (`dispatch-implementer`, "Tests and test runs"); no full project runs (the main session runs them
    after the batch)
  - commit each finished slice with `Git` scope `listed`,
    the skill's message rule and the `Co-Authored-By` trailer; never push
  - leave `// TODO:` markers per CLAUDE.md; defer anything needing design or owner judgement and keep
    going; do not edit the tracker
  - final report, at most 15 lines: per item `#n STATUS (hash) - one line`, new TODOs, owner
    questions with a recommendation, tests run and result
- Before each dispatch or batch: `Git(status)`. Name other sessions' dirty files in the brief as not
  ours. Resume a finished agent with `SendMessage` for small follow-ups instead of a fresh spawn.

### After each batch (or each Direct step that changed code)

One fast run per affected test project after a batch, started by the main session in the background
with `scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees -Ref <batch's last commit> -Suite fast` (fresh
worktree per run, so it does not block the next batch's builds or other runs); the next batch is dispatched at once.
Measured 2026-11-22 (`scripts/Get-TestRunTimings.ps1`): a full run has a median of 1,328 s over 47 runs; a fast run took 567 s, build included.
Use `-Suite full` (the default) before a push; when `.roslynsentinel/full-test-marker.json` is stale (2 days, or 40 fast
runs; the script counts fast unfiltered runs); and when the batch touched git, `RunTest`/`Build` or process-spawning code
(`GitProcess`, `ChildProcessCapture`, `TestRunEngine`, the `Git*` tools, `scripts/Invoke-WorktreeTests.ps1`). Inside a batch and
after a Direct step, detached filtered runs of the touched test classes only, started by the dispatcher,
never by an implementer (owner rules 2026-11-09 and 2026-11-11: catching a failure late is acceptable;
bisect the commits to locate it). Baseline is 0 failures. Re-run a failure alone: if it passes, record it as a flake; if
it comes from another session's commits, say so; otherwise it is the next thing to fix.

### Failures and stalls

A tool failure follows the CLAUDE.md blocker rule (blocker doc, item `DEFERRED (blocker <slug>)`),
then the run continues with other work. If a dispatcher stalls or returns without a report, check
`ListAgents`, record the state in the tracker and resume or re-dispatch. If usage runs low, the
tracker is the handoff: bring it up to date, then follow the `wrapup` skill.

### End-of-run summary

Commits per batch, the last full-run test result, counts done/partial/deferred/stale, the morning
checklist, deferred decisions (question + recommendation each), new TODOs. Point to the tracker for
detail; do not repeat it. End with the next-step commands and progress tables of
[reference_next_steps_block.md](reference_next_steps_block.md).

## Gotchas

- An orchestrator that backgrounds its children stalls: their reports go to the main session, not
  to it. Always brief `run_in_background: false`.
- The `enforce-dogfood.ps1` hook refuses an implementer brief that does not match the
  `dispatch-implementer` template (for example `Symbols (...)` instead of a line starting `Symbols:`).
- A new `[McpServerToolType]` class is invisible to the running session even after a restart; verify
  it with `LaunchTestInstance` (`reference_live_server_freshness.md`) and leave the in-session check
  for a fresh chat.
- `"isServerBinaryStale": true` only means a newer DLL exists; it matters only when the next step
  depends on the new server behaviour.

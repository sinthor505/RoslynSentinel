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
- Commit each finished slice to master; never push. A worktree run commits to its branch and lands per
  [Worktree runs](#worktree-runs).
- Decisions: with the owner present, ask with `AskUserQuestion`, recommended option first. With the
  owner away, defer the decision (tracker "Deferred decisions", with a recommendation) and continue
  with work that does not depend on it.

### Mid-run decisions

Ask-or-decide rules for every question: `reference_askuserquestion_conventions.md`. During a run:

- **Decide and report** (one line each in the batch report):
  - Changed tests and goldens, when the change follows the plan. Say whether any test became weaker, vacuous
    or tests the wrong thing; fix those or name them.
  - A budget, baseline or limit raised by the formula in the step. Without a formula: measured value plus the
    smallest round margin.
  - The plan does not match the code: take the cleanest fix that keeps the plan's intent, even if it touches
    more call sites, and note it in the plan.
- **Ask** (owner away: defer) when a mismatch changes the scope, an earlier owner decision, or a layer
  boundary, shared DTO or wire shape in a way neither the plan nor the target state settles.
- **Step back** when the second workaround for the same cause is needed: stop adding workarounds and report
  the cause and the simpler design.
- **Never:** commit with a red build or failing tests, weaken a test without saying so, or let a commonly used
  tool write the wrong thing silently.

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
Worktree: <..\RoslynSentinel-wt-<slug>; omit the line to work in main>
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
## Held entries            (worktree runs only)
```

Status values: `TODO` / `WIP` / `DONE (hash)` / `PARTIAL (what is left)` / `DEFERRED (why)` /
`STALE (evidence)`.

### Worktree runs

A run may use its own git worktree, so sessions do not collide in one tree. Opt-in: the plan's
`Worktree:` line names it, or the owner says `worktree` on the invoke line. Only `implement-plan` runs.

**Names.** Folder `..\RoslynSentinel-wt-<slug>`, a sibling of the main checkout (never inside it: the
launcher loads main's solution for any folder inside). Branch `wt/<slug>`. `<slug>` is the plan slug.
The hook treats only this folder pattern as part of the repo.

**Start.**

1. Set `Worktree: ..\RoslynSentinel-wt-<slug>` in the plan and commit it on master.
2. `McpToolsetControl(names: ["GitRemote"], enabled: true)`, then
   `GitRemote(operation: "worktree", action: "add", worktreePath: <absolute>, branchName: "wt/<slug>",
   createBranch: true)`.
3. Append the tracker's line to main's `.claude/handoff/INDEX.md`; the topic ends `(worktree <slug>)`.
   For such a line the file is in that worktree's `.claude/handoff/`, not main's.
4. `EnterWorktree(path: <absolute>)`, then `LoadSolution` on the worktree's `RoslynSentinel.slnx`.
5. Write the tracker in the worktree's `.claude/handoff/`, with the same `Worktree:` line at the top and
   a `## Held entries` section. The `project_` memory names its absolute path.

**The check.** Run it when resuming a run, before each dispatch and before each commit.

1. Expected root: the tracker's `Worktree:` line, resolved against the main checkout (`main` = the main
   checkout). Landing steps 2-4 expect main.
2. `McpServerStatus` field `solutionPath` is `<root>\RoslynSentinel.slnx`, and `(Get-Location).Path` is
   `<root>` or under it.
3. On a mismatch the main session repairs before anything else (`LoadSolution` for the server;
   `EnterWorktree`, or `ExitWorktree(action: "keep")` for main, for the session) and checks again. If the
   worktree no longer exists, or the session cannot be moved, stop and report; never carry on in main.

A dispatched agent (orchestrator, implementer, test-writer) runs the check before anything else; on a
mismatch it reports and stops. It does not call `LoadSolution`: the server is shared with the main
session and the other lane.

**Landing** (after each tested batch).

1. In the worktree: commit everything. Run `git merge --no-commit master` in the shell. "Already up to
   date": go to step 2. Conflicts: resolve with the MCP edit tools and stage. `Build` (0 errors) and
   `RunTest` the batch's projects on the merged tree; fix and stage what fails, or back out with
   `Git(operation: "abort")` and report. Then `Git(operation: "commit")` with a message and trailers and
   no `paths` (git refuses a partial commit during a merge).
2. `ExitWorktree(action: "keep")`, `LoadSolution` on main, run the check.
3. In main: `git merge --ff-only wt/<slug>`. Refused because master moved: enter, load, step 1 again.
   Refused because main has uncommitted changes to a file the branch changed: ask the owning session to
   commit (`peer-coordination`). Never stash or discard them.
4. Write the held entries into `INBOX.md`, `TODO.md` or `CLOSED.md` in main. Commit a file only if it
   has no one else's uncommitted change; else leave it and say so.
5. More batches: `EnterWorktree`, `LoadSolution`, check.

Merge, never rebase: plans record commit hashes.

**Held entries.** A worktree run does not edit `INBOX.md`, `TODO.md` or `CLOSED.md` in its branch. New
entries and closures wait in the tracker until landing step 4. Code `// TODO:` comments go in the branch.

**Close.** After the last landing, from main: copy the tracker, and the lines this run added to the
worktree's `.claude/journal/implementer-ledger.md`, to main; append a new INDEX line for main's copy
(without the `(worktree <slug>)` suffix) and point the memory at it; enable `GitRemote` if it is off;
`GitRemote` worktree remove; delete the branch
(`GitRemote(operation: "branch", branchName: "wt/<slug>", deleteBranch: true)`). Removing the folder
deletes git-ignored files without warning.

**Abandoning a run.** From main: write the held entries, copy the tracker, append the INDEX line and
repoint the memory as in Close, remove a clean worktree, keep the branch (it holds the unlanded
commits) and report it. A dirty worktree stays unless the owner says to discard it.

### Dispatch modes

- **Direct:** the main session briefs `implementer` / `implementer-sweep` / `test-writer` itself
  (load `dispatch-implementer` first), one slice or one independent pair at a time, reads the report,
  runs `Build`, commits, and starts the slice's filtered test run detached (`dispatch-implementer`,
  "Tests and test runs"). Only for a small, tier-sized plan that needs no supervision (conditions in
  `implement-plan`, phase 3).
- **Batched (the default):** one `orchestrator` per batch; **one batch at a time**. Batches group work by code area
  so no two touch the same files. The brief points at tracker rows rather than restating them and says:
  - run every child in the foreground (`run_in_background: false`); load `dispatch-implementer`;
    re-verify the scoping anchors (the plan's Anchors rows: `scripts/Verify-PlanAnchors.ps1 -Plan <plan path>`) before briefing; append each dispatch to
    `.claude/journal/implementer-ledger.md`
  - no `SendMessage` resumes for new work (a resumed child runs in the background and reports to the
    main session); one `implementer-senior` per multi-step unit in one file, one commit per unit
    (`dispatch-implementer`, "Briefing an orchestrator")
  - run two independent slices at once (disjoint files preferred): two
    `Agent` calls in one message, both foreground (`dispatch-implementer`, "Concurrent C# dispatches")
  - per slice: implementers write the tests but only `Build`; the orchestrator commits and dispatches the
    next slice without waiting; test runs per [Which tests to run](#which-tests-to-run)
  - commit each finished slice with `Git` scope `listed`,
    the skill's message rule and the `Co-Authored-By` trailer; never push
  - leave `// TODO:` markers per CLAUDE.md; defer anything needing design or owner judgement and keep
    going; do not edit the tracker
  - final report, at most 15 lines: per item `#n STATUS (hash) - one line`, new TODOs, owner
    questions with a recommendation, tests run and result
- Before each dispatch or batch: `Git(status)`. Name other sessions' dirty files in the brief as not
  ours. Resume a finished agent with `SendMessage` for small follow-ups instead of a fresh spawn.

### Which tests to run

The one statement of the test-run policy; skills and agents link here. `fast` skips the
`[Category("OutOfProcess")]` fixtures, `full` has no category filter.

- **Per slice:** a filtered run of the touched tests: `RunTest(scope: project, scopeName, filter)`, or
  `scripts/Invoke-WorktreeTests.ps1 -Filter ...` without `-Suite`, which keeps OutOfProcess tests when a
  filter is given. The dispatcher starts it after committing the slice, never an implementer
  (`dispatch-implementer`, "Tests and test runs").
- **A slice that changes a tool signature or description, or any tool-visible error, hint or refusal text,**
  also runs, before its commit: `Tests.Server` with `FullyQualifiedName~SchemaBudget|FullyQualifiedName~ArchitectureDocFreshness|TestCategory=Ratchet`
  (schema budget, `ToolHintRatchetTests`, doc freshness) and the golden surface tests in `Tests.Harness`
  (`ToolSurface|ToolsetSurfaceParity|ToolManifest`) and `Tests.ModelEval` (`EvalToolSurfaceParity|EvalToolsetParity`).
  Regenerate a golden with `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1` (RunTest `environment`; that run writes
  the files then fails), then rerun plain. A touched-class filter alone misses these (2026-12-16: four hand-written
  hints reached master over four commits).
- **Per batch (or Direct step that changed code) and at plan close:**
  `RunTest(scope: project, scopeName: <test project>, suite: fast)` for each test project covering a changed
  production project (usually the one named after it). To run them detached, so the next batch is not
  blocked: `scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees -Ref <commit> -Projects <test projects> -Suite fast`.
- **Area projects, when the batch changed the area,** run at `suite: "full"`, project scope: <!-- full-run-ok -->
  - `RoslynSentinel.Git` -> `RoslynSentinel.Tests.Git` and `RoslynSentinel.Tests.Git.ProcessState`;
  - the Build/RunTest area (`RoslynSentinel.Engines.BuildTest`, `MsBuildPins` in `Engines.Basic`,
    `ChildProcessCapture` in `Common`) -> `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`.
- **Nothing extra** before a commit, push, plan close or session end.
- **Solution-wide unfiltered runs (either suite) are the nightly's job** (`RoslynSentinel-NightlyFullRun`, 06:00,
  `Invoke-WorktreeTests.ps1 -Suite full`). In a session they need owner approval: the owner creates <!-- full-run-ok -->
  `.roslynsentinel/allow-full-run`, consumed by one refused run; `.claude/hooks/enforce-test-scope.ps1` refuses
  them otherwise.
- **Red nightly line at session start:** re-run its failing tests filtered; a real failure becomes the first
  item of the next batch.
- **Baseline is 0 failures;** any failure in these runs is new. Re-run a failure alone: if it passes, record it
  as a flake; if it comes from another session's commits, say so; otherwise it is the next thing to fix
  (bisect the commits to locate it; catching a failure late is acceptable).

### Failures and stalls

A tool failure follows the CLAUDE.md blocker rule (blocker doc, item `DEFERRED (blocker <slug>)`),
then the run continues with other work. If a dispatcher stalls or returns without a report, check
`ListAgents`, record the state in the tracker and resume or re-dispatch. If usage runs low, the
tracker is the handoff: bring it up to date, then follow the `wrapup` skill.

### End-of-run summary

Commits per batch, the last nightly result, counts done/partial/deferred/stale, the morning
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

# Plan: record a run's worktree and check the checkout at the steps that write

**Status:** IMPLEMENTED 2026-12-12. Steps 1-2 (4a8a31e3, 5ec00779); Step 3 drill passed (41c1d325, 4cf056d1).

## Problem

Two things decide where work lands, and they move independently: the session folder (built-in tools,
shell) and the server's loaded solution (MCP reads, writes, builds, tests, git). After a tab reopen the
session stayed in a worktree while the new server had loaded main, with nothing to say so. Source and
first probe results: [proposal_worktree_location_check.md](../../proposals/closed/proposal_worktree_location_check.md).

## Decision

Instruction text that records the expected checkout and checks it at the steps that write, plus the
`enforce-dogfood.ps1` fix that makes a worktree run possible, accepted by a drill. No C# changes.

- **D1 (Q1, 2026-12-12): the `enforce-dogfood.ps1` fix is Step 1.** Without it worktrees cannot be used.
- **D2 (Q2, 2026-12-12): acceptance is a drill inside the run** (Step 3).
- **D3 (Q9, 2026-12-12): the hook treats main and sibling folders named `RoslynSentinel-wt-*` as the
  repo.** Not every git worktree: the `c:\tmp\rs-testtrees` trees are invisible to the MCP tools.
- **D4 (Q10, 2026-12-12): landing uses `git merge --no-commit master`, then the `Git` commit.**
- **D5 (Q11, 2026-12-12): only `/implement-plan` runs use a worktree in this version.**
- **D6 (Q3, probe 2026-12-12): a dispatched subagent starts in the session's worktree.**
- **D7 (Q4, probe): the MCP tools resolve conflict markers** left by a shell merge (`ReadFile`,
  `ReplaceSnippet` with validation on).
- **D8 (Q6, probe): the route works:** `GitRemote` add, `EnterWorktree(path)`, `LoadSolution` (restores by
  itself), `Build` (0 errors, 292 warnings, 60 s), `GitRemote` remove (keeps the branch).
- **D9 (Q7, probe): the hook payload's `cwd` follows `EnterWorktree`, and main's copy of the hook runs**,
  for the main session and a subagent. A session started inside a worktree was not tested.
- **D10 (Q8, probe): a subagent's `LoadSolution` switches the parent's server** (one server per session).
- **D11 (probe): landing is impossible without the hook fix.** With main's index empty the hook denied
  the merge-finishing commit although the worktree had the file staged; `git` refuses a `paths` commit
  during a merge. The `Git` tool's finishing commit has not run live; Step 3 runs it.
- **D12 (Q12, 2026-12-12): a dispatched agent whose checkout check fails reports and stops.** Only the
  main session repairs (orchestrators included), because a repair moves the shared server.
- **D13 (implementer defaults, 2026-12-12):** a worktree run is opt-in (the plan's `Worktree:` line, or
  `worktree` on the invoke line; omitted means main); folder `..\RoslynSentinel-wt-<slug>`, branch
  `wt/<slug>`, `<slug>` = plan slug; worktrees are created and removed with `GitRemote`; the term is
  "held entries", never a bare "ledger"; `enforce-dogfood.ps1` is not split further.
- **D14 (Q13, 2026-12-12): Step 1 also fixes `enforce-dto-justification.ps1`.** The "in repo" rule moves
  into one script, `.claude/hooks/repo-roots.ps1`, that both hooks load.
- **D15 (Q14, 2026-12-12, owner exception): the main session edits Steps 1 and 2 itself**, over the
  direct-edit cap in `CLAUDE.md`. No implementer lane fits PowerShell or Markdown.
- **Run (2026-12-12):** Direct mode, owner present. Staleness check at `48f155f3`: nothing stale.

- **Readiness (plan-design): independent review clean at `cfdb6dfa`** (2026-12-12; two rounds, its three
  last one-line notes folded in).

## Execution rules

Run mode: Direct. Three steps, no C#, no eval, no hold, no open decision. The main session makes the
edits itself (D15).

- Commits: `Git` scope `listed`, `Plan: plan_worktree_location_check` and `Co-Authored-By` trailers.
- Baseline (2026-12-12, `cab18836`), each run as `pwsh -NoProfile -File .claude/hooks/<suite>`:
  - `enforce-dogfood.Tests.ps1`: pass=243 fail=1 (`git -C <sibling dir sharing repo-name prefix> status
    allowed`: the folder it relies on is gone). Step 1 fixes it.
  - `enforce-dto-justification.Tests.ps1` (run with `powershell`): pass=66 fail=0.
  - `friction-cases.Tests.ps1`: pass=16 fail=1 (FC3, stale case, INBOX 2026-12-12 20:00; not this plan's).
- Overlap: `plan_session_test_run_policy.md` (session 3a06aabd) edited some of the same files; its commits
  through `cab18836` are in. Run `Git(status)` before each step and leave others' dirty files alone.
- The `# TODO:` lines in the three hook files and the three `INBOX.md` lines dated 2026-12-12 18:30,
  19:30 and 20:00 belong to this plan's design session and are committed with it.
- Text is anchored by heading, not line number.

| Step | Files | Edits | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 | `repo-roots.ps1`, two hooks, three hook test files, bypass doc, `CLOSED.md`, `INBOX.md` | ~18 | none | main session |
| 2 | template, run conventions, 3 skills, `CLAUDE.md` | ~14 | none | main session |
| 3 | this plan, `TODO.md`, `CLOSED.md` | drill | none | main session |

Steps 1 and 2 are independent. Step 3 needs both committed on master.

## Steps

### Step 1 - The hooks treat `-wt-` siblings as the repo
- Files: `.claude/hooks/repo-roots.ps1` (new), `enforce-dogfood.ps1`, `enforce-dto-justification.ps1`,
  `enforce-dogfood.Tests.ps1`, `enforce-dto-justification.Tests.ps1`, `friction-cases.Tests.ps1` (all
  under `.claude/hooks/`), `docs/current/references/reference_hook_bypass.md`, `docs/current/CLOSED.md`,
  `docs/current/INBOX.md`
- Depends on: none
- Effect: behaviour-changing. Built-in and shell `.cs` rules, the shell git rule and the DTO
  justification check now apply inside a `RoslynSentinel-wt-*` sibling; the commit check reads the
  session's checkout.
- Change:
  1. New `repo-roots.ps1`, dot-sourced (`. (Join-Path $PSScriptRoot 'repo-roots.ps1')`) by both hooks
     after they set `$repoRoot`: `$mainRoot = $repoRoot -replace '-wt-[^\\/]+$', ''` (a copy running
     inside a worktree still knows main); `Get-CheckoutRoot([string]$full)` returns the part of `$full`
     matching `^<escaped $mainRoot>(-wt-[^\\/]+)?(?=$|[\\/])`, ignoring case, else `$null`;
     `Test-InRepoPath([string]$full)` is `[bool](Get-CheckoutRoot $full)`. Each hook wraps the dot-source
     in `try`/`catch` that writes `<hook>: could not load repo-roots.ps1; enforcement SKIPPED for this
     call.` to stderr and exits 0, like the unparseable-payload path.
  2. `enforce-dogfood.ps1`: `Test-PathOutsideRepo` and `Test-OutOfRepo` return
     `-not (Test-InRepoPath ...)`; their path normalization stays.
  3. MCP-`Git` commit check: `$commitRoot` = `$payload.cwd` when it is set and not outside the repo, else
     `$repoRoot`; both `git -C` calls (`diff --cached`, `status --porcelain`) use it.
  4. Git block message: replace `McpToolsetControl(toolSet: git, enabled: true)` with
     `McpToolsetControl(reason: "...", names: ["GitRemote"], enabled: true)`.
  5. Remove the `# TODO:` about the sibling worktree (keep the shell-delete one). Header route 1 says a
     `-wt-` sibling counts as inside the repo.
  6. `reference_hook_bypass.md`, "Outside this repo" route: add "A sibling worktree named
     `RoslynSentinel-wt-<slug>` counts as inside the repo. The hook that runs is main's, so it reads the
     bypass token from main's `.claude/`."
  7. Tests (table below). Move both existing `-TestRuns` cases ("Edit .cs in sibling dir sharing
     repo-name prefix" and "git -C <sibling dir sharing repo-name prefix> status allowed") onto a fixture
     hook using `{ROOT}-TestRuns`, with the folder created by the fixture: against the real repo root they
     flip when the suite runs from a `-wt-` checkout, and the second already fails because the real folder
     is gone. Remove its `# TODO:`.
  8. Close the `INBOX.md` line about that failing case (19:30): one line in `CLOSED.md`, delete the INBOX
     line.
  9. `enforce-dto-justification.ps1`: `Test-PathOutsideRepo` returns `-not (Test-InRepoPath $full)`;
     `Get-FullPathOrNull` resolves a relative path against `Get-CheckoutRoot` of `$payload.cwd`, else
     `$repoRoot`; `Test-InScope` computes `$rel` from `Get-CheckoutRoot $full`, not `$repoRoot`. The log
     stays under `$repoRoot`.
  10. Every test fixture that copies a hook also copies `repo-roots.ps1` (`Get-FixtureHook` in all three
      suites).
- Done when: the dogfood and DTO suites report fail=0; `friction-cases.Tests.ps1` fails FC3 only.
- Defaults: save `repo-roots.ps1` before a hook dot-sources it, and run both suites right after each
  hook edit (hooks are live for every session once saved); fixture kind names must not contain `-wt-`
  (the fixture root would be stripped); fixture cleanup also removes the sibling folders; a case that
  cannot be expressed in a suite's table is added beside it, not skipped.
- Effort: M
- Done: 4a8a31e3 (dogfood pass=255, DTO pass=69, friction FC3 only).

Tests (layer: hook script, out of process, as the whole suite already is; assert: the hook's decision
`DENY`/`allow`; pass: fail=0). Fixtures are cached by kind, so each git state has its own kind. Every
sibling is a temp git repo at `<root>-wt-a`; `{ROOT}` stays the fixture root.

| Kind | Root | Sibling |
| --- | --- | --- |
| `sib` | empty index | empty index |
| `sibstaged` | empty index | one staged file |
| `rootstaged` | one staged file | empty index |
| `sibclean` | dirty (the copied hook is untracked) | clean |
| `insidewt` | the hook copy's own folder ends `-wt-x`, appended after the GUID; a new token `{MAIN}` is that path without the suffix | none |

| Case (`n`) | Behaviour | Fixture | Want |
| --- | --- | --- | --- |
| Read .cs in -wt- sibling | built-in read covered | `sib` | DENY |
| Edit .cs in -wt- sibling | built-in edit covered | `sib` | DENY |
| Grep *.cs with a -wt- sibling path | grep covered | `sib` | DENY |
| Get-Content .cs by -wt- sibling path | shell read covered | `sib` | DENY |
| Set-Content .cs by -wt- sibling path | shell write covered | `sib` | DENY |
| git -C <-wt- sibling> status | shell git covered | `sib` | DENY |
| hook copy inside a -wt- folder, Edit {MAIN} .cs | suffix stripped | `insidewt` | DENY |
| commit, cwd sibling with a staged file, root index empty | check reads cwd | `sibstaged` | allow |
| commit, cwd sibling with empty index, root staged | check reads cwd | `rootstaged` | DENY |
| commit, cwd outside the repo, root index empty | falls back to root | `sib` | DENY |
| commit scope=all, clean cwd sibling, dirty root | dirty count reads cwd | `sibclean` | allow |

DTO suite cases (a new `record` with no justification; fixture = a root with a sibling `<root>-wt-a`):

| Case (`n`) | Behaviour | Want |
| --- | --- | --- |
| new record by -wt- sibling path | sibling in scope | DENY |
| `ReplaceSnippet`, relative path, cwd sibling, type declared in the root's file and absent from the sibling's | resolves against cwd | DENY |
| new record under sibling `RoslynSentinel.Tests` folder | `rel` taken from the matched root | allow |

### Step 2 - Write the worktree rules where they are used
- Files: `docs/current/references/reference_autonomous_run_conventions.md`,
  `docs/current/templates/plan.md`, `.claude/skills/implement-plan/SKILL.md`,
  `.claude/skills/dispatch-implementer/SKILL.md`, `.claude/skills/wrapup/SKILL.md`, `CLAUDE.md`
- Depends on: none
- Effect: behaviour-changing for agents: an `implement-plan` run may use a worktree.
- Change:

**A. Run conventions.** New section `### Worktree runs` after `### Tracker`, with this content (values,
names, calls and order exact; wording may be tightened; the `>` quoting is not part of it):

> A run may use its own git worktree, so sessions do not collide in one tree. Opt-in: the plan's
> `Worktree:` line names it, or the owner says `worktree` on the invoke line. Only `implement-plan` runs.
>
> **Names.** Folder `..\RoslynSentinel-wt-<slug>`, a sibling of the main checkout (never inside it: the
> launcher loads main's solution for any folder inside). Branch `wt/<slug>`. `<slug>` is the plan slug.
> The hook treats only this folder pattern as part of the repo.
>
> **Start.**
> 1. Set `Worktree: ..\RoslynSentinel-wt-<slug>` in the plan and commit it on master.
> 2. `McpToolsetControl(names: ["GitRemote"], enabled: true)`, then
>    `GitRemote(operation: "worktree", action: "add", worktreePath: <absolute>, branchName: "wt/<slug>",
>    createBranch: true)`.
> 3. Append the tracker's line to main's `.claude/handoff/INDEX.md`; the topic ends `(worktree <slug>)`.
>    For such a line the file is in that worktree's `.claude/handoff/`, not main's.
> 4. `EnterWorktree(path: <absolute>)`, then `LoadSolution` on the worktree's `RoslynSentinel.slnx`.
> 5. Write the tracker in the worktree's `.claude/handoff/`, with the same `Worktree:` line at the top and
>    a `## Held entries` section. The `project_` memory names its absolute path.
>
> **The check.** Run it when resuming a run, before each dispatch and before each commit.
> 1. Expected root: the tracker's `Worktree:` line, resolved against the main checkout (`main` = the main
>    checkout). Landing steps 2-4 expect main.
> 2. `McpServerStatus` field `solutionPath` is `<root>\RoslynSentinel.slnx`, and `(Get-Location).Path` is
>    `<root>` or under it.
> 3. On a mismatch the main session repairs before anything else (`LoadSolution` for the server;
>    `EnterWorktree`, or `ExitWorktree(action: "keep")` for main, for the session) and checks again. If the
>    worktree no longer exists, or the session cannot be moved, stop and report; never carry on in main.
>
> A dispatched agent (orchestrator, implementer, test-writer) runs the check before anything else; on a
> mismatch it reports and stops. It does not call `LoadSolution`: the server is shared with the main
> session and the other lane.
>
> **Landing** (after each tested batch).
> 1. In the worktree: commit everything. Run `git merge --no-commit master` in the shell. "Already up to
>    date": go to step 2. Conflicts: resolve with the MCP edit tools and stage. `Build` (0 errors) and
>    `RunTest` the batch's projects on the merged tree; fix and stage what fails, or back out with
>    `Git(operation: "abort")` and report. Then `Git(operation: "commit")` with a message and trailers and
>    no `paths` (git refuses a partial commit during a merge).
> 2. `ExitWorktree(action: "keep")`, `LoadSolution` on main, run the check.
> 3. In main: `git merge --ff-only wt/<slug>`. Refused because master moved: enter, load, step 1 again.
>    Refused because main has uncommitted changes to a file the branch changed: ask the owning session to
>    commit (`peer-coordination`). Never stash or discard them.
> 4. Write the held entries into `INBOX.md`, `TODO.md` or `CLOSED.md` in main. Commit a file only if it
>    has no one else's uncommitted change; else leave it and say so.
> 5. More batches: `EnterWorktree`, `LoadSolution`, check.
>
> Merge, never rebase: plans record commit hashes.
>
> **Held entries.** A worktree run does not edit `INBOX.md`, `TODO.md` or `CLOSED.md` in its branch. New
> entries and closures wait in the tracker until landing step 4. Code `// TODO:` comments go in the branch.
>
> **Close.** After the last landing, from main: copy the tracker, and the lines this run added to the
> worktree's `.claude/journal/implementer-ledger.md`, to main; append a new INDEX line for main's copy
> (without the `(worktree <slug>)` suffix) and point the memory at it; enable `GitRemote` if it is off;
> `GitRemote` worktree remove; delete the branch
> (`GitRemote(operation: "branch", branchName: "wt/<slug>", deleteBranch: true)`). Removing the folder
> deletes git-ignored files without warning.
>
> **Abandoning a run.** From main: write the held entries, copy the tracker, append the INDEX line and
> repoint the memory as in Close, remove a clean worktree, keep the branch (it holds the unlanded
> commits) and report it. A dirty worktree stays unless the owner says to discard it.

Also in that file: the standing ruling "Commit each finished slice to master; never push." gains "A
worktree run commits to its branch and lands per [Worktree runs](#worktree-runs)."; the tracker's
"Common sections" block gains a `Worktree:` line under the title and
`## Held entries            (worktree runs only)`.

**B. `templates/plan.md`.** After the Status line:
`**Worktree:** <..\RoslynSentinel-wt-<slug>; omit the line to work in main. Rules:
references/reference_autonomous_run_conventions.md, "Worktree runs".>`

**C. `implement-plan`.**
- "## 4. Tracker": "Worktree run (the plan's `Worktree:` line, or `worktree` on the invoke line): do
  "Worktree runs", Start, in the reference before writing the tracker. This skill is the instruction to
  call `EnterWorktree` and `ExitWorktree`."
- "## 5. Execute": "Worktree run: run the check before each dispatch and commit, put `Checkout:` in each
  brief, and land after each tested batch (reference, "Worktree runs")."
- "## 6. Close", "All steps done": "Worktree run: land first; move the plan, close the TODO entry and make
  the final commit in main, then do the reference's Close."

**D. `dispatch-implementer`, "## Brief template":** one more line in the block, after `Tier:`/`Limits:`:
`Checkout: (worktree runs only) <absolute worktree root>; Files are under it. Before anything else,
McpServerStatus solutionPath must be <root>\RoslynSentinel.slnx and (Get-Location).Path under <root>;
on a mismatch report and stop, do not call LoadSolution`

**E. `wrapup`.**
- Section 4: "Worktree run: put the handoff sections in the run's tracker instead of a new file (main's
  INDEX line already points to it)."; template gains `**Checkout:** <main | ..\RoslynSentinel-wt-<slug>>`
  under **Branch:**; "Resume checklist" gains, first,
  `- [ ] Worktree run: run the check ("Worktree runs") before anything else`.
- Section 5: "Worktree run: one-liners go to the tracker's Held entries, not `TODO.md`."

**F. `CLAUDE.md`.** "Deferred issues": after "append one line to `docs/current/INBOX.md` at once" add
"(a worktree run holds it in its tracker until landing)". "Dog-fooding": after "including work on this
repo's own source" add "; landing a worktree run uses shell `git merge`".

- Done when: all six files carry the text; `CLAUDE.md` is at most 15360 bytes (14588 on 2026-12-12);
  `pwsh -NoProfile -File scripts/Test-GuidanceHygiene.ps1` reports no finding it did not report before the
  edit.
- Defaults: if `CLAUDE.md` would exceed the budget, shorten the two new clauses, not other text; wording
  may be tightened, values (names, calls, order) may not.
- Effort: M
- Done: 5ec00779 (`CLAUDE.md` 14689 bytes; guidance findings unchanged at 13).

### Step 3 - Drill
- Files: this plan (`## Drill result`), `docs/current/TODO.md`, `docs/current/CLOSED.md`
- Depends on: 1, 2 (committed on master)
- Effect: no product change; proves the rules can be followed as written.
- Change: follow "Worktree runs" literally with slug `drill`. The drill has its own tracker
  (`.claude/handoff/<date>_drill_<sid8>.progress.md` in the drill worktree); record each row of the table
  below there, and write them into `## Drill result` in main after the last landing.
  1. Start. In the worktree, a built-in `Read` of
     `C:\Users\Administrator\source\repos\RoslynSentinel-wt-drill\RoslynSentinel.Common\Paths\ScratchRoot.cs`
     is tried (the absolute worktree path: any other path is denied without the fix too).
  2. Force the mismatch: `LoadSolution` on main. Dispatch `explore-tier1` with the `Checkout:` line from
     Step 2D and a one-line read task. Then run the check in the main session and repair.
  3. Batch: append the `## Drill result` heading to this plan in the worktree and commit it there.
  4. Make master move: `ExitWorktree`, load main, edit this plan's Status line, commit; enter and load again.
  5. Held entry: closing the `TODO.md` item about `enforce-dogfood.ps1` and sibling worktrees
     (`scripts/Close-TodoItem.ps1`, run in main at landing step 4).
  6. Land, then Close. Remove the drill's `Worktree:` line from this plan.
- Done when: every row is `pass` and `GitRemote(operation: "worktree", action: "list")` shows no drill
  worktree (shell `git worktree list` is denied by the hook).

| Row | Pass | Fail means |
| --- | --- | --- |
| Hook in the worktree | built-in `Read` denied | Step 1 is wrong |
| Subagent check | reports the mismatch, no `LoadSolution` | the `Checkout:` wording is wrong |
| Main check | detects the mismatch and repairs | the check text is wrong |
| Merge commit | `Git` commit succeeds; two parents and the trailer | hook or `Git` tool defect |
| Merged tree | `Build` 0 errors | the merge broke the tree |
| Land | `merge --ff-only` succeeds; held entry written in main | the landing text is wrong |
| Close | tracker in main; worktree and branch gone | the close text is wrong |

- Defaults: a row that fails because the text is wrong: fix the text, note it in the result, repeat the
  row. A `Git` tool defect: abort the merge, clean up, write the blocker doc and leave the plan
  `IN PROGRESS`.
- Effort: S
- Done: see "Drill result".

## Out of scope

- Hooks that record moves, the server saving its loaded solution per tab, a server merge operation.
- Worktrees for TODO runs, `todo-review`, `todo-markers`, `commit-safe`.
- `peer-coordination`'s "same cwd" wording (a worktree session has another cwd).
- The hook having no rule for a shell delete (INBOX 2026-12-12).

## Risks and open decisions

No open decisions. Known risks:
- A session started inside a worktree runs that checkout's hook copy; the suffix stripping covers it and
  has a test, but it has not been tried live (D9).
- The hook's commit check reads the session's checkout, the commit happens in the server's. They differ
  only on a mismatch, which the written check is there to catch.
- The server's idle restart can load main under a worktree session; the check catches it.
- An instruction can be skipped, and weaker models are the likeliest to skip it.
- A landing changes files under other sessions' loaded solutions, like any peer's write.

## Drill result

2026-12-12, slug `drill`. All rows pass; no text was changed.

| Row | Result | Evidence |
| --- | --- | --- |
| Hook in the worktree | pass | built-in `Read` of `ScratchRoot.cs` by its worktree path denied |
| Subagent check | pass | `explore-tier1` reported main as `solutionPath`, stopped, called no `LoadSolution` |
| Main check | pass | `McpServerStatus` showed main; `LoadSolution` on the worktree, rechecked |
| Merge commit | pass | `41c1d325`, second parent `d218a6d4`, `Plan:` and `Co-Authored-By` trailers |
| Merged tree | pass | `Build` 0 errors, 292 warnings |
| Land | pass | `merge --ff-only` `d218a6d4..41c1d325`; held entry committed in main (`4cf056d1`) |
| Close | pass | tracker copied to main; worktree and `wt/drill` gone |

Notes:
- Landing step 4: the hook denied `scripts/Close-TodoItem.ps1` (false positive: a single-quoted argument
  holding a backtick and the words of a git command). The same change was made with `Edit`; `INBOX.md` 21:10.
- Not exercised: a merge conflict (probe D7 covered it), `RunTest` on the merged tree (the batch was
  Markdown only), the implementer-ledger copy (none written).
- The check's `McpServerStatus` call returns a few thousand tokens to give one field.

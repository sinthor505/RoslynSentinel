# Plan: sessions never run the full test suite; the nightly run covers it, and a hook enforces it

**Status:** IMPLEMENTED 2026-12-25. Steps 1-6 done 2026-12-12 (637af43d, 826a95f2, d1fe0fa1, ef483138, 258b1edd, cab18836); the Step 7 measurement held (Decision log).

**Part of:** [proposal_isolate_heavy_test_areas_by_project.md](../../proposals/proposal_isolate_heavy_test_areas_by_project.md),
the selection rule (plan A of three: A policy and enforcement, B `affected` test selection, C Tests.Git internal/boundary split).

## Problem

Sessions run the full suite as routine although a nightly full run exists. Evidence (grounding 2026-12-12, journal call
logs `.claude/journal/*.calls.jsonl` 2026-11-28 to 2026-12-12):

- 10 unfiltered `RunTest(suite: full)` solution-wide calls by main sessions, 307 min (15-43 min each); 536 project-scope
  `suite: full` calls, 518 min; 80 unfiltered full worktree runs (`C:\tmp\rs-testtrees\_results`, median 1,175 s), about 14
  of them the nightly. All `RunTest` calls: 1,263, 1,493 min.
- The nightly works: task `RoslynSentinel-NightlyFullRun` (`scripts/Register-NightlyFullRun.ps1`, daily 06:00) ran every
  night since 2026-11-28 (10 green, 5 red), about 1,743 s sequential (`..\RoslynSentinel-ScratchDir\nightly\last-nightly.json`,
  2026-12-12); `.claude/hooks/nightly-status-session-start.ps1` prints a line when it is red or older than 26 h. Nothing
  tells a session it can rely on it.

Why earlier attempts did not hold (`plans/closed/plan_shorten_verification_loop.md` D1, `plan_nightly_full_test_run.md`):

- D1's exceptions are almost always true: full "when the marker is stale" (the marker, `FullTestMarkerStore`, is reset by
  an unfiltered full run, including the nightly, but goes stale after 40 fast runs, about half a day of `RunTest` calls)
  or "when the batch touched git/RunTest/Build/process code".
- Instructions that say full without conditions: `ToolParams.cs:20-21` (`RunTestSuite`: "full runs everything - use before
  committing"), `FullTestMarkerStore.cs:42` ("Run the full test suite before committing.", appended to fast `RunTest` and
  `Git` commit results), `implement-plan/SKILL.md:105`, `todo-punchlist/SKILL.md:72`, `orchestrator.md:26`,
  `journal-improvement-planner.md:66-67`, `reference_autonomous_run_conventions.md:104-114` ("full (the default)"),
  `dispatch-implementer/SKILL.md:125-136`, `reference_splitting_functionality_out_of_common.md:112`; untracked
  `.claude/skills/commit-safe/SKILL.md:8` ("full-pass").
- Script defaults: `Invoke-WorktreeTests.ps1:123-124` defaults to `-Suite full` (only script caller: the nightly, which
  passes `-Suite full` explicitly, `Invoke-NightlyFullRun.ps1:170`); `build.ps1` defaults to `-Mode Both` (`:68-69`), so
  `build.ps1 -Flavor Solution` (the layering check named at `CLAUDE.md:170`) runs `Test-Parallel.ps1` over every project
  unless `-Fast` (`:251-264`).
- No enforcement: no hook matches `RunTest` (`.claude/settings.json` PreToolUse matchers `:27`, `:43`, `:59`); the only
  enforced test rule is "implementers do not run tests" (`enforce-dogfood.ps1:1253-1269`).

## Decision

Write the verification policy once (D2, D7), make every script and tool text agree with it (D3, D4, D6), and enforce the
one rule that costs the most - no solution-wide unfiltered run in a session - with a PreToolUse hook (D13, D5).

### Decision log

- 2026-12-12 Q1: three plans (A this plan; B `affected` selection; C Tests.Git internal/boundary split). Owner.
- 2026-12-12 Definitions confirmed by owner: fast = adds `TestCategory!=OutOfProcess`; full = no category filter;
  solution scope = every test project one after another; marker = `FullTestMarkerStore` (stale after 2 days or 40 fast
  runs); nightly = `Invoke-WorktreeTests -Suite full` in a fresh worktree.
- 2026-12-12 Q11 (corrected the same day): the nightly DOES reset the marker. `scripts/Invoke-WorktreeTests.ps1:479-497`
  writes `.roslynsentinel/full-test-marker.json` after any unfiltered all-projects `-Suite full` run, and
  `Invoke-NightlyFullRun.ps1:169-170` takes that path (live marker: lastFullRunUtc 2026-12-12T13:19:07Z, fastRunsSince 7).
  The marker still goes stale within a day through the 40-fast-runs threshold (about 90 `RunTest` calls a day,
  2026-11-28 to 2026-12-12), and its text still prescribes a full run. D3 stands. Investigation.
- 2026-12-12 Q12: docs settle that PreToolUse hooks fire for MCP tools (`mcp__<server>__<tool>` matchers) and for
  subagent calls, with `agent_id`/`agent_type` in the input (https://code.claude.com/docs/en/hooks.md;
  `enforce-dogfood.ps1:966` already reads them). Whether a hook `"ask"` still prompts in bypassPermissions is
  undocumented; under `-p` a call needing approval is denied (https://code.claude.com/docs/en/permission-modes.md). So
  `ask` is unverified and unattended-unsafe. Docs lookup.
- 2026-12-12 Q2 -> **D2: area-scoped verification.** Per slice a filtered run; per batch and plan close
  `RunTest(scope: project, suite: fast)` on each test project covering a changed production project, plus `suite: full`
  at project scope on an area project when its area changed (`RoslynSentinel.Git` -> Tests.Git and Tests.Git.ProcessState;
  Build/RunTest engine -> Tests.Tools.Basic.BuildRunTest); nothing extra before commit, push or session end; solution-wide
  full only in the nightly or with owner approval; a red nightly line means re-running its failing tests filtered. Owner.
- 2026-12-12 Q3 -> **D3: delete the marker.** `FullTestMarkerStore`, `FullSuiteStalenessOptions`, the warning call sites
  and their tests go; logged in `reference_removed_code.md`. The nightly session-start line replaces it. Owner.
- 2026-12-12 Q4 -> **D4: no wire change.** `RunTest` `suite` description becomes facts only (what full adds, its
  solution-wide cost, that the nightly covers it); the hook enforces. Owner.
- 2026-12-12 Q5 -> **D5: deny plus one-shot approval file.** The hook denies with a fact; the owner approves by creating
  `.roslynsentinel/allow-full-run`, which the hook consumes, or runs the script. Owner.
- 2026-12-12 Q13 -> **D13: hook blocks solution-wide unfiltered runs**, main session and subagents: `RunTest` with scope
  solution or unset and no filter (either suite); `Invoke-WorktreeTests.ps1 -Suite full` without `-Projects`;
  `Test-Parallel.ps1` without `-Filter`; `build.ps1` in a test mode without `-Fast`; `dotnet test` on a `.sln`/`.slnx`
  without a filter. Project-scope runs stay allowed. Owner.
- 2026-12-12 Q6 -> **D6: cheap script defaults.** `Invoke-WorktreeTests.ps1` defaults to `-Suite fast`; `build.ps1
  -Flavor Solution` defaults to build only, tests opt-in. Owner.
- 2026-12-12 Q7 -> **D7: one source of truth plus hygiene check.** A "Which tests to run" section in
  `reference_autonomous_run_conventions.md`; skills and agents link to it with one line; one CLAUDE.md Verification line;
  a `scripts/Test-GuidanceHygiene.ps1` check flags `suite: "full"` / `-Suite full` in `.claude/` and
  `docs/current/references/` outside that section. Owner.
- 2026-12-12 Q14 -> **D14: C# steps wait for the DTO plan.** Steps 1-4 (no C#) run now. Step 5 (D3) waits for
  `plan_build_runtest_result_dtos.md` Step 8, Step 6 (D4) for its Step 9. Step 3 rewrites that plan's Step 10 to D2. D4's
  text is no longer than today's. Owner. Readiness review 2026-12-12: DTO Steps 6, 8, 9 are already committed (23614450,
  fac39266, 3d81c131; that plan's Status line is stale), so the gates are met; another session was editing that plan's
  test files the same day, so the `OWNS` checks in Execution rules still apply.
- 2026-12-12 Review fix **D15: filtered script runs keep their OutOfProcess tests** (refines D6 and D13; reported to the
  owner). Per-slice commands omit `-Suite` and rely on the full default (`dispatch-implementer/SKILL.md:115`,
  `orchestrator.md:26`, `Invoke-WorktreeTests.ps1:95-101`); a plain default flip would AND `TestCategory!=OutOfProcess`
  onto their filter (`Invoke-WorktreeTests.ps1:145-147`) and run zero Git/Build/process tests. So: with no `-Suite` given,
  the script uses full when `-Filter` is given and fast otherwise; the hook refuses `-Suite full` only when neither
  `-Projects` nor `-Filter` is given (as `RunTest` with a filter is allowed). An unfiltered all-project
  `Invoke-WorktreeTests.ps1 -Suite fast` stays allowed on purpose: it runs the projects in parallel in a detached worktree
  (median 238 s, grounding 2026-12-12) and is today's per-batch route (`dispatch-implementer/SKILL.md:125-127`), whereas a
  solution-scope `RunTest` runs them one after another and blocks the caller; Step 7 does not count it as a leak.
- 2026-12-12 Review fix **D16: `dotnet test` rule narrowed.** Refuse only an explicit `.sln`/`.slnx` argument without
  `--filter`; bare forms (`dotnet test -c Debug --no-build`, project directories) are allowed, since a positional token
  cannot be told from an option value without parsing (Step 4 default "ambiguous commands are allowed").
- 2026-12-12 Design review (checklist items 1-7): pass. No new C# types (1). Policy text in one section; blocked patterns,
  the approval-file path and the policy string are constants in the hook; the doc section and the hygiene message describe
  them (Markdown cannot reference a script constant), and the "about 30 min" figure appears only in `RunTestSuite` (2).
  The hook copies `enforce-dogfood.ps1`'s input parsing (`:977-992`), stderr plus `exit 2` deny (`:67-71`),
  `Write-BlockLog` (`:936-974`, inline, so copied not dot-sourced) and `Write-BypassLog` (`:912`); the approval file
  follows the `.claude/bypass.local.json` precedent (`:82-96`); the hygiene check follows LINK-FORM
  (`Test-GuidanceHygiene.ps1:176-193`) (3). New hook file instead of adding to the 1,537-line `enforce-dogfood.ps1`; C#
  changes are deletions (4). D3 radius 3 production call sites plus pins; the next policy change touches one section and
  the hook (5). Deleting the `fullSuiteStale` wire field is accepted by the roadmap (wire changes accepted) (6). Simplest
  version is wording only, which failed twice; the hook is the smallest enforcement that holds and the hygiene check the
  cheapest drift guard (7). Owner reviewed.
- 2026-12-12 Readiness (plan-design): independent review clean at 896c6a91. Round 1 raised 16 findings, round 2 marked
  15 fixed and raised 5 small ones (N1 todo-markers command anchor, N2 AST check quoting, N3 approval log source and
  directory, N4 unfiltered fast script runs allowed on purpose, N5 heading replacement wording); all fixed in the plan,
  N1 and N2 verified by running them (2026-12-12), finding 16 is this entry.

- 2026-12-12 Run: Step 3's edit of `plan_build_runtest_result_dtos.md` Step 10 is dropped; its owning session reports the
  closing full run already started and the plan closes with it.
- 2026-12-25 Step 7 measurement: **held**. Window 2026-12-13T02:21Z to 2026-12-25 (one day short of 14). Unapproved
  solution-wide unfiltered `RunTest` calls: 0 (baseline 10, 307 min). Hook: 2 `test-scope` refusals, 0 approvals.
  Worktree runs in `_results`: 26 unfiltered `-Suite full` outside the nightly, 1 of them all-project (44baccf9,
  2026-12-24 23:35, 25 projects, 1,687 s; baseline about 66). `RunTest` total about 2,542 min over 2,939 calls, all
  scopes (baseline 1,493 min in 15 days): more project-scope testing, not solution-wide runs.

## Execution rules

Run mode: Direct - small plan, Steps 1-4 independent of C# and of each other except where stated; no supervision needed.

- Steps 1-4 are PowerShell and Markdown; Edit/Write is the sanctioned route for those files (CLAUDE.md, Dog-fooding).
  Hook and hygiene scripts run under Windows PowerShell 5.1 (`settings.json:31` runs `powershell.exe`): no `??`, `?.` or
  other 7-only syntax.
- Steps 5-6 are C#: MCP tools only. Before starting either, re-read `plan_build_runtest_result_dtos.md` Status and git log
  for its prerequisite (D14; met at 2026-12-12).
- Verification follows D2 itself: no solution-wide unfiltered run anywhere in this plan.
- Overlap: `plan_build_runtest_result_dtos.md` (IN PROGRESS; owning peer session "Build runtest result DTOs plan",
  busy on 2026-12-12; it edited its Step 8 test files that day)
  touches `WorkspaceBuildTestService.cs`, `TestRunEngine.cs`, `ToolParams.cs`, the tool-surface goldens and its own plan
  doc. Before Step 3 edits that plan doc and before Steps 5 and 6, send `OWNS` for those files (`peer-coordination`
  skill). If a peer owns the plan doc, send it the D2 plan-close rule for its Step 10 instead of editing. No baseline is
  shared.
- `.claude/skills/commit-safe/SKILL.md` is untracked and was present before this plan's session; Step 3 edits it only if
  its owning session agrees (`OWNS`), else sends that owner the D2 rule via `SendMessage`.

| Step | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 1 | 1 | 0 | 0 | D1: 3 files, 10 edits | implementer |
| 2 | 2 | 5 | 0 | 0 | D1 | implementer |
| 3 | 10 docs | about 14 | 0 | 0 | over D1 | implementer-senior |
| 4 | 3 (2 new) | 3 | 0 | 0 | over D1 (new script about 200 lines) | implementer-senior |
| 5 | 14 | about 15 | 3 production | 4 | over D1 | implementer-senior |
| 6 | 1 + goldens | 1 | 1 | 1 | D1 | implementer |
| 7 | 0 | 0 | 0 | 0 | n/a | main session, out-of-run |

Pairs: Steps 1 and 2 (disjoint files). Step 3 after Step 1; Step 4 after Steps 2 and 3; Step 5 after Step 2 (shares
`Invoke-WorktreeTests.ps1`); Step 6 independent of Steps 1-5.

## Steps

### Step 1 - Hygiene check TEST-FULL (D7)
- Done: 637af43d
- Files: `scripts/Test-GuidanceHygiene.ps1`
- Depends on: none
- Effect: text-neutral (report-only script, always exits 0, `:6`, `:233`).
- Change: add a check with code `TEST-FULL` modelled on the LINK-FORM block (`:176-193`, skips fences). It scans
  `CLAUDE.md`, `.claude/agents/**/*.md`, `.claude/skills/**/*.md` and `docs/current/references/*.md` (not
  `.claude/journal/` or `.claude/handoff/`, which record history; the script scans no `.claude/` path today) for the
  regex `suite:\s*\\?"?full|-Suite\s+full`, skips any line containing `<!-- full-run-ok -->`, and calls
  `Add-Finding 'TEST-FULL' "${rel}:${n}: names a full test run without the full-run-ok marker; policy: reference_autonomous_run_conventions.md, Which tests to run"`.
  Define the regex and the exempt marker once, as script variables. The exemption is per line: every line that names a
  full run on purpose carries the marker.
- Done when: `pwsh -NoProfile -File scripts/Test-GuidanceHygiene.ps1` (main checkout, which has the memory dir) lists
  TEST-FULL findings for exactly these lines (verified 2026-12-12 by the readiness review): `journal-improvement-planner.md:67`,
  `orchestrator.md:26`, `dispatch-implementer/SKILL.md:132`, `implement-plan/SKILL.md:105`, `todo-punchlist/SKILL.md:72`,
  `reference_autonomous_run_conventions.md:108`, `reference_splitting_functionality_out_of_common.md:112`. This run is the
  detection test; Step 3's Done-when is the zero run.
- Defaults: scanning ignores `docs/current/plans/` and other doc folders (plans describe history); a line list that
  differs from the above is reported, not fixed here.
- Effort: S

### Step 2 - Script defaults (D6, D15)
- Done: 826a95f2
- Files: `scripts/Invoke-WorktreeTests.ps1`, `scripts/build.ps1`
- Depends on: none
- Effect: behaviour-changing: `Invoke-WorktreeTests.ps1` with neither `-Suite` nor `-Filter` runs fast (with `-Filter`
  and no `-Suite` it still runs full, so today's per-slice commands keep their OutOfProcess tests); `build.ps1` with no
  `-Mode` only builds.
- Change:
  - `Invoke-WorktreeTests.ps1:123-124`: drop the `'full'` default from `-Suite` (keep `[ValidateSet('full','fast')]`);
    after parameter binding, when `-Suite` was not passed (`$PSBoundParameters.ContainsKey('Suite')` is false) set it to
    `'full'` if `-Filter` is non-empty, else `'fast'`. Update the docstring `:52-62` ("full (the default)") and the
    examples `:92-101` to state this rule; leave the marker text in the docstring for Step 5.
  - `build.ps1:68-69`: `-Mode` default `'Both'` -> `'Build'`; docstring states tests are opt-in (`-Mode Test` or
    `-Mode Both`, `-Fast` for the fast filter) and that `-UpdateBaseline` without `-Mode` now refreshes only the warnings
    baseline (`:36-37`).
  - Do not touch the marker code (`:479-523`; Step 5).
- Done when: this snippet, run in the PowerShell tool from the repo root (not wrapped in `pwsh -Command "..."`, which
  would expand the dollars), prints `scripts/build.ps1 Mode = 'Build'` and `scripts/Invoke-WorktreeTests.ps1 Suite = `
  with nothing after it (verified 2026-12-12 to print `'Both'` and `'full'` before the change):
  `foreach ($p in @(@('scripts/build.ps1','Mode'),@('scripts/Invoke-WorktreeTests.ps1','Suite'))) { $a=[System.Management.Automation.Language.Parser]::ParseFile((Resolve-Path $p[0]),[ref]$null,[ref]$null); "$($p[0]) $($p[1]) = " + ($a.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq $p[1] }).DefaultValue.Extent.Text }`;
  dispatcher runs
  `scripts/build.ps1 -Flavor Solution` once (about 2 min) and it prints no test stage. `Invoke-NightlyFullRun.ps1:170`
  still passes `-Suite full` (unchanged).
- Defaults: no other parameter changes.
- Effort: S

### Step 3 - One policy section and the doc sweep (D2, D7, D14)
- Done: d1fe0fa1 (also `reference_changing_claude_lean_tools.md`; `commit-safe` skipped, owner unknown)
- Files: `docs/current/references/reference_autonomous_run_conventions.md`, `.claude/skills/dispatch-implementer/SKILL.md`,
  `.claude/skills/implement-plan/SKILL.md`, `.claude/skills/todo-punchlist/SKILL.md`, `.claude/agents/orchestrator.md`,
  `.claude/agents/journal-improvement-planner.md`, `docs/current/references/reference_splitting_functionality_out_of_common.md`,
  `docs/current/plans/plan_build_runtest_result_dtos.md` (Step 10, `:397-408`; per Execution rules), `CLAUDE.md`, and
  `.claude/skills/commit-safe/SKILL.md` only per Execution rules.
- Depends on: Step 1 (its run is the before-state)
- Effect: behaviour-changing for agents (what they run per slice, per batch and at close).
- Change:
  - `reference_autonomous_run_conventions.md`: replace `### After each batch` (`:104-114`, heading included) with a new
    `### Which tests to run` subsection at the same place under `## How it works`, stating D2 as the allowed workflow:
    - per slice: a filtered run of the touched tests (`RunTest(scope: project, scopeName, filter)` or
      `Invoke-WorktreeTests.ps1 -Filter ...`, which keeps OutOfProcess tests when a filter is given, D15);
    - per batch and at plan close: `RunTest(scope: project, scopeName: <test project>, suite: fast)` for each test
      project covering a changed production project (usually the one named after it);
    - area projects at `suite: "full"`, project scope, when the batch changed the area: `RoslynSentinel.Git` ->
      `RoslynSentinel.Tests.Git` and `RoslynSentinel.Tests.Git.ProcessState`; the Build/RunTest engine (`BuildEngine`,
      `BuildIsolation`, `TestRunEngine`, `TestSuiteFilter`, `ChildProcessCapture`) -> `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`;
    - nothing extra before a commit, push, plan close or session end;
    - solution-wide unfiltered runs (either suite) are the nightly's job (`RoslynSentinel-NightlyFullRun`, 06:00,
      `Invoke-WorktreeTests.ps1 -Suite full`); in a session only with owner approval (the owner creates
      `.roslynsentinel/allow-full-run`, consumed by one refused run); `.claude/hooks/enforce-test-scope.ps1` refuses them
      otherwise;
    - a red nightly line at session start: re-run its failing tests filtered; a real failure becomes the first item of
      the next batch;
    - the baseline is 0 failures; any failure in these runs is new.
    Every line in the subsection that matches the Step 1 regex carries `<!-- full-run-ok -->`. Drop the marker sentences
    (`:108`; the marker goes in Step 5).
  - Same file `:88-92` (orchestrator bullet under `### Dispatch modes`): keep its non-test rules (implementers only
    `Build`; the orchestrator commits and dispatches); replace only the test-run clause with a link to
    `### Which tests to run`. `:125` ("the last full-run test result"): reword to the last nightly result.
  - `dispatch-implementer/SKILL.md:113-136` (keep `:113-124` per-slice mechanics, updating `:115` and `:118` to the D15
    rule), `implement-plan/SKILL.md:105`, `todo-punchlist/SKILL.md:70-72`, `orchestrator.md:26` (the `suite` clause and
    the `Invoke-WorktreeTests` per-slice text only), `journal-improvement-planner.md:66-67`: replace the restated rule with
    one line linking the subsection ("Verification runs: reference_autonomous_run_conventions.md, Which tests to run").
    Keep the surrounding non-test content.
  - `reference_splitting_functionality_out_of_common.md:112`: the baseline run becomes the D2 batch rule plus "a
    solution-wide run with owner approval"; if a script line must name `-Suite full`, it carries the marker.
  - `plan_build_runtest_result_dtos.md` Step 10: replace the closing full-suite run with the D2 plan-close rule.
  - `CLAUDE.md` `## Verification` (`:203-209`, 946 bytes of headroom): add one line, at most 200 bytes: "Never run a
    solution-wide unfiltered test run in a session; the nightly covers it. Which tests to run:
    `docs/current/references/reference_autonomous_run_conventions.md`."
- Done when: `pwsh -NoProfile -File scripts/Test-GuidanceHygiene.ps1` prints no TEST-FULL and no SIZE-OVER finding;
  `Grep` for `Run the full test suite before committing` in `.claude/` and `docs/current/references/` finds nothing.
- Defaults: state the workflow positively (CLAUDE.md, Agent conduct); a skill line that also carries other rules keeps
  them; wording conflicts go to the reference subsection's text.
- Effort: M

### Step 4 - Hook enforce-test-scope (D13, D5, D15, D16)
- Done: ef483138 (hook tests 61/0; live RunTest refusal seen 2026-12-12 without a session restart)
- Files: `.claude/hooks/enforce-test-scope.ps1` (new), `.claude/hooks/enforce-test-scope.Tests.ps1` (new),
  `.claude/settings.json`
- Depends on: Step 2 (the `build.ps1` and `Invoke-WorktreeTests.ps1` rules assume the new defaults), Step 3 (the deny
  text links the subsection)
- Effect: behaviour-changing: solution-wide unfiltered test runs are refused in the main session and in subagents.
- Change:
  - Input: read stdin JSON as `enforce-dogfood.ps1:977-992` does (`tool_name`, `tool_input`); fail open (exit 0) on empty
    or unparseable input. Repo root: `Join-Path $PSScriptRoot '..\..'` as `enforce-dogfood.ps1:65`.
  - `RunTest` (`$toolName -eq 'RunTest' -or $toolName -match '__RunTest$'`): refuse when `scope` is missing or
    `solution` and `filter` is null or whitespace, whatever `suite` is.
  - `Bash`/`PowerShell` (`tool_input.command`): refuse when the command
    - runs `Invoke-WorktreeTests(.ps1)` with `-Suite full` and neither `-Projects` nor `-Filter` (D15);
    - runs `Test-Parallel(.ps1)` without `-Filter`;
    - runs `build.ps1` with `-Mode Test` or `-Mode Both` and without `-Fast`;
    - runs `dotnet test` with an explicit `.sln` or `.slnx` argument and without `--filter` (D16).
  - Approval (D5): only when a call is about to be refused, check `<repo root>\.roslynsentinel\allow-full-run`; if it
    exists, delete it, log the approval to `hook-bypass.jsonl` with the record shape of `Write-BypassLog`
    (`enforce-dogfood.ps1:912`, copied: `ts, session, tool, source, target, reason`) using `source` =
    `test-scope-approval`, and allow. The copy resolves the log directory as `Write-BlockLog` does (honours
    `ROSLYNSENTINEL_JOURNAL_DIR`, `:938`), not the hard-coded `.claude\journal` of `Write-BypassLog` (`:914`), and its
    stderr note names this hook, not `enforce-dogfood.ps1` (`:923`). Calls that would be allowed never consume the file.
  - Refusal: stderr text plus `exit 2` (`enforce-dogfood.ps1:67-71`), logged to `hook-blocks.jsonl` with a copy of
    `Write-BlockLog` (`enforce-dogfood.ps1:936-974`; it is inline and reads script-scope `$payload`, `$toolInput`,
    `$toolName`, `$repoRoot`, so copy it, do not dot-source). The text starts `BLOCKED by test-scope policy: ` (parsed at
    `enforce-dogfood.ps1:945` and `scripts/Get-HookBlockReport.ps1:9,175`), then facts and options: which pattern
    matched; "solution-wide unfiltered test run; the nightly run (06:00) covers it"; options:
    `RunTest(scope: project, scopeName: <test project>)` per changed project, or a filter; "owner approval: the owner
    creates .roslynsentinel/allow-full-run (consumed by one refused run)"; "Which tests to run:
    docs/current/references/reference_autonomous_run_conventions.md".
  - Patterns, the approval-file path, the policy string and the doc path are script constants.
  - `settings.json`: one new PreToolUse entry, matcher `.*__RunTest|Bash|PowerShell`, command running the hook as the
    `:27` entry runs `enforce-dogfood.ps1`.
  - Tests (`enforce-test-scope.Tests.ps1`, plain assert script like `enforce-dogfood.Tests.ps1`, which spawns
    `powershell.exe` per case at `:17`; run with `pwsh -NoProfile -File`): see the test table.
- Done when: `pwsh -NoProfile -File .claude/hooks/enforce-test-scope.Tests.ps1` passes all cases; `settings.json` parses
  (`Get-Content .claude/settings.json -Raw | ConvertFrom-Json`); after a session restart, a live
  `RunTest(reason: ..., scope: solution)` with no filter is refused and appears in `hook-blocks.jsonl` (dispatcher).
- Defaults: ambiguous shell commands (pattern not certain) are allowed; the hook never rewrites a command.
- Effort: M

### Step 5 - Delete the marker (D3)
- Done: 258b1edd
- Files: `RoslynSentinel.Engines.Basic/FullTestMarkerStore.cs` (221 lines; delete with `DeleteFile`),
  `RoslynSentinel.Common/Configuration/FullSuiteStalenessOptions.cs` (41 lines; `[StartupSettingGroup]` found by
  reflection, no registration to remove; delete), `RoslynSentinel.Engines.Basic/TestRunEngine.cs` (`:74`,
  `TestRunResult.FullSuiteStale`), `RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs` (`:485`
  `RecordRun`, `:489-490` `EvaluateForRoot` and `FullSuiteStale =`), `RoslynSentinel.Services.Basic/GitOps/GitService.cs`
  (`:189-191`, `StaleFindings`), `RoslynSentinel.Tests.Engines.Basic/FullTestMarkerStoreTests.cs` (397 lines, fixtures at
  `:12` and `:340`; delete), `RoslynSentinel.Tests.Engines.Basic/BareFileWriteRatchetTests.cs` (`:53` pin),
  `docs/known-long-message-pins.txt` (`:157`), `docs/generated/configuration.md` (regenerated),
  `docs/generated/todo_markers.md` (regenerated; the `FullTestMarkerStore.cs:174` TODO goes), `scripts/Invoke-WorktreeTests.ps1`
  (marker text in the docstring `:52-62`, marker write `:479-523`), `docs/current/references/reference_common_family_map.md`
  (`:142`), `docs/current/references/reference_removed_code.md` (new entry).
- Depends on: Step 2; `plan_build_runtest_result_dtos.md` Step 8 committed (D14; met)
- Effect: behaviour-changing (wire): `RunTest` results lose `fullSuiteStale`; `Git` commit results lose the
  `FullSuiteStale` finding; flags `--full-suite-max-age-days`/`--full-suite-max-fast-runs` and env vars
  `ROSLYNSENTINEL_FULL_SUITE_MAX_AGE_DAYS`/`ROSLYNSENTINEL_FULL_SUITE_MAX_FAST_RUNS` go.
- Change: remove the three call sites first (one `ReplaceSnippet` per file), then the property, then `DeleteFile` the two
  production files and the test file. Remove the ratchet pin and the long-message pin line. Regenerate
  `configuration.md` with `$env:ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1; scripts/Generate-ArchitectureMap.ps1`
  (`:25-44`) and, after the `DeleteFile` calls, `todo_markers.md` with `pwsh -NoProfile -File scripts/Get-TodoMarkers.ps1`
  (the command its generated header names; it writes `docs/generated/todo_markers.md` by default). Log the
  deleted types in `reference_removed_code.md` (CLAUDE.md, Working conventions). Leave plan docs and
  `scripts/eval-review/fixtures/reader-shapes.transcript.json` (history) as they are.
- Done when: `Build` 0 errors; `Search(mode: text, query: "FullTestMarker|FullSuiteStale", includeTests: true)` finds
  nothing in `.cs`; dispatcher runs, each at project scope with a filter: `BareFileWriteRatchetTests` and
  `MessageTextRatchetTests.LongMessagePins_NeverExceedTheBaseline` (`RoslynSentinel.Tests.Engines.Basic`),
  `ConfigurationReferenceFreshnessTests` (`RoslynSentinel.Tests.ModelEval`), all green (a dropped pin is a decrease,
  which passes with a warning).
- Defaults: line numbers drift; follow the symbols. A reference not listed here is a RESCOPE.
- Effort: M

### Step 6 - `suite` description as facts (D4)
- Done: cab18836
- Files: `RoslynSentinel.Common/ToolParams.cs` (`:20-21`, `RunTestSuite`); goldens regenerated:
  `RoslynSentinel.Tests.Harness/ToolSurfaceGolden/`, `RoslynSentinel.Tests.ModelEval/ToolSurfaceGolden/`
- Depends on: `plan_build_runtest_result_dtos.md` Step 9 committed (D14; met; same goldens and schema budget)
- Effect: behaviour-changing (description text).
- Change: `RunTestSuite` (single use `WorkspaceTools.cs:264`) from
  `fast (default) skips [Category(\"OutOfProcess\")] fixtures (git/build/test-run/process tests) unless filter is exactly FullyQualifiedName=<one test>; full runs everything - use before committing.`
  (193 characters unescaped) to
  `fast (default) skips [Category(\"OutOfProcess\")] (git/build/process) fixtures unless filter is exactly FullyQualifiedName=<one test>; full adds them (solution-wide about 30 min; run nightly).`
  (190 characters unescaped; delta -3, measured 2026-12-12 with PowerShell `.Length`, confirmed by the readiness review).
  "about 30 min" is the nightly's measured 1,743 s (`last-nightly.json`, 2026-12-12). Facts only (Tool authoring rules,
  `plan-design` skill). Regenerate goldens with `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1`
  (`ToolSurfaceGolden.cs:42`).
- Done when: `Build` 0 errors; dispatcher runs `ToolSurfaceParityTests` and `ToolSurfaceGoldenUpdateModeTests`
  (`RoslynSentinel.Tests.Harness`), `EvalToolSurfaceParityTests` (`RoslynSentinel.Tests.ModelEval`),
  `ClaudeLeanSchemaBudgetTests` (`RoslynSentinel.Tests.Server`), each at project scope with a filter, all green.
- Defaults: a negative delta cannot break the budget test; if the DTO plan changed the surrounding text, keep the delta
  at 0 or below against the then-current text. A budget failure is trimmed, never raised.
- Effort: S

### Step 7 - Measurement (out-of-run, 14 days after Step 4's commit)
- Files: none (result recorded in this plan's Decision log and the proposal's Progress table)
- Depends on: Step 4 committed and 14 calendar days
- Effect: none.
- Change: from `.claude/journal/*.calls.jsonl` count `RunTest` calls with scope solution or unset and `hasFilter` false;
  from `hook-blocks.jsonl` count `test-scope` refusals; from `hook-bypass.jsonl` count `source: test-scope-approval`; from
  `C:\tmp\rs-testtrees\_results` count unfiltered all-project full runs that are not the nightly; total `RunTest` minutes
  per day.
- Done when: the numbers are recorded against the baseline (2026-11-28 to 2026-12-12: 10 solution-wide unfiltered full
  runs, 307 min; about 66 non-nightly unfiltered full worktree runs; 1,493 `RunTest` minutes in 15 days).
- Outcome classes: **held** (0 unapproved solution-wide unfiltered runs) -> close the plan; **leak** (any unapproved one)
  -> name the route the hook missed and add it to the hook as a follow-up slice; **workaround** (many project-scope full
  runs covering all projects) -> raise with the owner, plan B's priority goes up.
- Defaults: none.
- Effort: S

## Tests

| Test (case in `enforce-test-scope.Tests.ps1` unless named) | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| RunTest scope solution, no filter, suite full | hook | D13 | JSON piped to the hook | exit code | 2 |
| RunTest scope unset, suite unset, no filter | hook | D13 | JSON | exit code | 2 |
| RunTest scope project, suite full | hook | D2 area runs | JSON | exit code | 0 |
| RunTest scope solution, filter set | hook | D13 | JSON | exit code | 0 |
| RunTest refused shape with the approval file present; then again | hook | D5 one-shot | temp repo root with the file | exit code, file exists | 0 and file gone; then 2 |
| allowed call with the approval file present | hook | D5 not consumed | temp repo root | exit code, file exists | 0 and file kept |
| refused RunTest with `agent_id`/`agent_type` (subagent) | hook | D13 covers subagents | JSON | exit code | 2 |
| `Invoke-WorktreeTests.ps1 -Suite full`; with `-Projects`; with `-Filter`; no `-Suite` | hook | D13, D15 | JSON command | exit codes | 2 / 0 / 0 / 0 |
| `Test-Parallel.ps1`; with `-Filter` | hook | D13 | JSON command | exit codes | 2 / 0 |
| `build.ps1 -Flavor Solution -Mode Both`; with `-Fast`; no `-Mode` | hook | D13, D6 | JSON command | exit codes | 2 / 0 / 0 |
| `dotnet test RoslynSentinel.slnx`; with `--filter`; `dotnet test x.csproj`; `dotnet test -c Debug --no-build` | hook | D13, D16 | JSON command | exit codes | 2 / 0 / 0 / 0 |
| refusal text and log | hook | D13 | JSON, temp `ROSLYNSENTINEL_JOURNAL_DIR` | stderr starts `BLOCKED by test-scope policy: `; one `hook-blocks.jsonl` line | as stated |
| approval log | hook | D5 | temp `ROSLYNSENTINEL_JOURNAL_DIR` | one `hook-bypass.jsonl` line with `source` `test-scope-approval`; nothing in the real journal | as stated |
| empty or invalid stdin | hook | fail open | none | exit code | 0 |
| `Test-GuidanceHygiene.ps1` before Step 3 / after | script | D7 | the repo | TEST-FULL lines | 7 listed / 0 |
| `build.ps1` / `Invoke-WorktreeTests.ps1` param defaults (Step 2 Done-when AST read) | script | D6, D15 | the scripts | default value text | `'Build'` / none |
| `BareFileWriteRatchetTests`, `MessageTextRatchetTests.LongMessagePins_NeverExceedTheBaseline`, `ConfigurationReferenceFreshnessTests` | engine / doc | D3 | existing | existing | green |
| `ToolSurfaceParityTests`, `ToolSurfaceGoldenUpdateModeTests`, `EvalToolSurfaceParityTests`, `ClaudeLeanSchemaBudgetTests` | server | D4 | existing | existing | green |

Hook tests run a PowerShell process per case; that is the hook's real execution model (items 9-10 justified). No C# test
is added: the behaviour lives in scripts and docs; D3 only removes code.

## Out of scope

- Plan B (`RunTest` `affected` selection; reopens `plan_shorten_verification_loop` Step 13 "no affected-test selection
  plan") and plan C (Tests.Git split): separate plans.
- Proposal Areas 2 and 3 (Build/RunTest project, PersistentWorkspaceManager fixtures); separate repos or solutions;
  per-symbol selection (`proposal_runtest_tests_for_members.md`); run-speed work (`plan_full_suite_nightly_and_tail_shard.md`,
  PARKED).
- Bare `dotnet test` at the repo root (D16): allowed; the dog-fooding rule already routes tests through `RunTest`.

## Risks and open decisions

- A hook `ask` was not probed (Q12); D5 avoids depending on it.
- Live subagent MCP payloads were not captured; the rule is the same for every caller, and the test case proves a payload
  carrying `agent_id` is refused.
- `Test-GuidanceHygiene.ps1` throws without a memory dir (in a worktree); Steps 1 and 3 run it in the main checkout.
- Plan B questions (recorded here until plan B's draft exists): Q8 `affected` in C# (`RunTest`, workspace project graph)
  or a script; Q9 which project holds the source-tree ratchets and whether `affected` always includes it.
- Plan C question: Q10 can the internal Git tests reference only `RoslynSentinel.Git`, or must the tool-level parity tests
  be retargeted to `GitEngine`.

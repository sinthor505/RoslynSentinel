# Plan: put every live-model fixture in one `.Live` test project, then fix test project folders and namespaces

**Status:** IMPLEMENTED 2026-12-08. `023bec74`, `044c2215`, `5d0ca96b`, `2629f858`; full run at `2629f858`
0 failed; queued `Scenario` run `20261208-072334-001` passed from `Tests.ModelEval.Live`. Steps 10-11 used
`ChangeNamespace`; Step 9 needed no baseline file (two exempt set-up fixtures). Still to watch: the first
nightly run after this.

## Problem

- Live fixtures (they need a real LLM host) sit beside offline tests in `Tests.ModelEval` and
  `Tests.ErrorVariants`, so nothing in a name says which tests need a model. `Tests.Harness` declares
  `RoslynSentinel.Tests.ModelEval` in 106 of 121 files, so offline tests look like model evals.
- `scripts/Invoke-WorktreeTests.ps1:153` excludes all of `Tests.ModelEval`
  (`$excludedByDefault = @('ModelEval')`), so its offline tests never run nightly.
- The folders `RoslynSentinel.Tests.Basic` and `RoslynSentinel.Tests.Advanced` hold projects named
  `...Tests.Engines.Basic` and `...Tests.Engines.Advanced`; `...Tools.Basic.BuildRunTestTests` holds
  `...Tools.Basic.BuildRunTest.csproj`.
- Replaces the open design question in
  [issue_modeleval_test_project_placement.md](../../issues/closed/issue_modeleval_test_project_placement.md): once
  only `*.Live` is excluded, offline tests can stay in `Tests.ModelEval`.

## Decision

1. New project `RoslynSentinel.Tests.ModelEval.Live` holds all 16 live fixtures (15 from `Tests.ModelEval`
   plus `ErrorVariantReplayTests`) and the live preflight `ModelEvalAssemblySetUp`. Nothing offline goes there.
2. It references `Tests.ModelEval` and `Tests.ModelEval.ErrorVariants`. Neither references it.
3. `Tests.ErrorVariants` is renamed to `Tests.ModelEval.ErrorVariants`.
4. The three mismatched folders are renamed to their csproj names.
5. A test-namespace ratchet, then namespace cleanup, `Tests.Harness` first.
6. 2026-12-07, owner (D1): folders are renamed with `git mv` by the main session, not with `MoveFile`; the
   owner disabled the dog-fooding hook for it. Step 6 is dropped. This covers folder and project-file renames
   in Steps 7 and 8 only.

## Execution rules

Run mode: Batched - three phases (A split, B renames, C namespaces), strictly sequential, one orchestrator per phase.

- Names below omit the `RoslynSentinel.` prefix.
- One `Build`/`RunTest` at a time. After any `.slnx` or csproj path change: `LoadSolution(forceReload: true)`.
- Overlap: peers seen 2026-12-07 on this tree: `roslynsentinel-56` (todo punchlist run), `roslynsentinel-8c`
  (Qwen model evals), `roslynsentinel-10` (Common interfaces), all idle. Phases A and B move files and
  rename folders: before each, `ListAgents`, ask every peer `OWNS`, and start only with a clean tree
  (the owner's uncommitted `enforce-dogfood.ps1` to `.bak` rename is expected: never stage it).
- The eval queue must be empty and stay empty through Phase A: queued jobs build `Tests.ModelEval` from
  their recorded repo root (`roslynsentinel-evalqueue.ps1:1203`).
- Baseline: `Build` the whole solution and a full nightly-style run at the starting commit; record the
  commit and per-project passed/failed/skipped counts. The 2026-12-07 13:00 UTC nightly at `802dd1cb` had one
  failure (`LongMessagePins_NeverExceedTheBaseline`); confirm it is gone or note it as pre-existing.

| Step | Files | Projects | Lane |
| --- | --- | --- | --- |
| 1 | 0 | all | dispatcher |
| 2 | about 11 | ModelEval | implementer-senior |
| 3 | about 5 | new + 3 | implementer-senior (3-5 are one commit) |
| 4 | 18 moved, about 4 edited | 4 | implementer-senior |
| 5 | about 8 scripts/docs | none | implementer-senior |
| 6 | dropped | - | - |
| 7 | folders: 237 + 63 + 16 tracked files | 3 | dispatcher (`git mv`) |
| 8 | 54 moved, about 6 edited | 3 | implementer-senior |
| 9 | 2 new | Engines.Basic | test-writer |
| 10 | 121 plus users | Harness, ModelEval, Live | implementer-senior |
| 11 | about 210 | 8 | implementer-senior, one project per slice |
| 12 | docs | none | dispatcher |

## Steps

### Step 1 - Preflight and prove the excluded offline tests pass
- Files: none
- Depends on: none
- Effect: text-neutral
- Change: record the baseline above. Run `RunTest` on `RoslynSentinel.Tests.ModelEval` unfiltered (live
  fixtures are `[Explicit]` or ignored without a model). Record counts: ideal = all pass; test defect = fix
  in its own commit before Step 3; environment dependence (git, `dotnet`, NuGet) = note it and decide per test
  whether it becomes `[Explicit]`; hang = RESCOPE.
- Done when: the offline `Tests.ModelEval` tests have 0 failures, with counts and duration recorded.
- Defaults: never mark a test `[Explicit]` just to turn it green without naming the dependency.
- Effort: M
- Done: baseline at `9cc5760a`, all 14 non-excluded projects 0 failed (13,757 tests); `Tests.ModelEval` 643
  total, 285 passed, 0 failed, 358 skipped, 1m55s. `LongMessagePins_NeverExceedTheBaseline` no longer fails.

### Step 2 - Move shared helpers out of live fixture classes
- Files: `Tests.ModelEval/ScenarioAgentTests.cs`, `ImplementationScenarioAgentTests.cs`,
  `ResumeFaultExecutionTests.cs`, `ResumeDriftProbeTests.cs`, `ResumeScenariosTests.cs`,
  `StopAdherenceControlRunTestTests.cs`, `StopFamilyCasesTests.cs`, `ImplementationScenarioGoldenTests.cs`,
  helper files (new)
- Depends on: 1
- Effect: text-neutral
- Change: into offline-side internal types in `Tests.ModelEval`:
  - `ScenarioAgentTests.ScenarioEnvironment` (nested class: `CreateAsync`, `StageScenarioFilesAsync`) becomes
    top-level `ScenarioEnvironment` (new file);
  - `ScenarioAgentTests.ApplyResumeFaultCallsAsync`, `ApplyResumeFaultAsync` (also called by the live
    fixture, so it becomes internal), the private members they need and `NextSeedTurnNumber` into
    `ResumeSeeding` (new);
  - `ScenarioAgentTests.StopFamilyCases`, `StopFamilyCategory` into `ScenarioCaseSources` (new), with
    `TestCaseSource(typeof(...), ...)` on the live fixture;
  - `ImplementationScenarioAgentTests.StepCases` into the same type; replace the reflection lookup at
    `ImplementationScenarioGoldenTests.cs:366` with a direct reference (`StepCases` becomes internal).
  Remove the aliases at `ResumeFaultExecutionTests.cs:2` and `StopAdherenceControlRunTestTests.cs:8`.
  Test case names must not change (`ImplScenario_<Id>_Step<k>` is a script filter).
- Done when: `Build` 0 errors; no non-live file references a live fixture class in code (comments and
  `<see cref>` aside); `Tests.ModelEval` counts match Step 1.
- Defaults: move, do not redesign. `MoveMember` is in toolset `moveExtract` (not probed on these members);
  where it cannot, `CreateFile` plus `Member`. Anything needing a behaviour change is a RESCOPE.
- Effort: M

### Step 3 - Create the empty Live project
- Files: `RoslynSentinel.Tests.ModelEval.Live/RoslynSentinel.Tests.ModelEval.Live.csproj` (new),
  `.../AssemblyAttributes.cs` (new), `RoslynSentinel.slnx`, `Tests.ModelEval` csproj
- Depends on: 2
- Effect: text-neutral
- Change: csproj copied from the `Tests.ModelEval` one; project references `Tests.ModelEval`,
  `Tests.ErrorVariants`, `Tests.Harness`, `Tests`, `AgentLoop`, `Common`, `Server.Advanced`. Add
  `InternalsVisibleTo` `RoslynSentinel.Tests.ModelEval.Live` to `Tests.ModelEval`. The new attributes file holds
  `[assembly: RoslynSentinel.Tests.ModelEval.RewriteBodyArchivedOutcome]`. Add the project to `/Tests/` in the slnx.
  Do not copy the `<None Include="error-policy.md">` item (`Tests.ModelEval` csproj line 55): the file is not in
  the Live folder and flows through the project reference. Regenerate `docs/generated/architecture_projects.md`
  (`scripts/Generate-ArchitectureMap.ps1`), or `ArchitectureDocFreshnessTests` fails.
- Done when: `Build` 0 errors. No commit yet (3, 4 and 5 are one commit).
- Defaults: the folder name must start with `RoslynSentinel.Tests` (test discovery in scripts and ratchets).
- Effort: S

### Step 4 - Move the live fixtures
- Files: the 15 `Tests.ModelEval` fixtures (`ScenarioAgentTests`, `ImplementationScenarioAgentTests`,
  `ShippingKindSteppedAgentTests`, `ShippingKindResumeAgentTests`, `ShippingKindReplayTests`,
  `ShippingKindMappingProbeTests`, `OrderPricingRefactorAgentTests`, `OrderPricingRefactorChainAgentTests`,
  `WholeFileRewriteAgentTests`, `LargeResultPagingAgentTests`, `PlanOnlyAgentTests`,
  `PlanThenExecuteAgentTests`, `PlanImplementVerifyAgentTests`, `SizeThresholdAgentTests`,
  `TranscriptResumeAgentTests`), `ModelEvalAssemblySetUp.cs`, `ErrorVariantReplayTests.cs`;
  `Tests.Basic/RealWorkspaceManagerRatchetTests.cs`; `ResumeDriftProbeTests.cs`
- Depends on: 3
- Effect: behaviour-changing: live tests move assembly and namespace; their method names do not change.
- Change: one `MoveFile` call with all 17 pairs, `namespaceHandling: update`, `dryRun` first, with
  `addProjectReferences` and `addInternalsVisibleTo` true. Then:
  - `ModelEvalAssemblySetUp` needs no assembly change: settings discovery walks transitive references
    (`StartupSettings.cs:50-92`). It now also covers `ErrorVariantReplayTests`, including `ThrowIfInvalid`.
  - Update the `[Explicit]` text at `ScenarioAgentTests.cs:38`, which names `Tests.ModelEval`.
  - The dry run is expected to add an `ErrorVariants` to `Live` internals grant, because
    `ErrorVariantReplayTests.cs:56` uses the internal `ErrorVariants` archiver; repoint the line and drop the grant.
  - `ErrorVariantReplayTests` uses the `Tests.ModelEval` `ModelTestingResultsArchiver`. Delete the diverged
    `ErrorVariants` copy, its `RewriteBodyArchivedOutcomeAttribute` and
    `RewriteBodyArchivedOutcomeEndToEndTests` with `DeleteFile` if nothing else uses them, and log them in
    `docs/current/references/reference_removed_code.md`. From a test body both copies write Unfinished and
    register a rewrite, so behaviour is the same.
  - Move `ResumeDriftProbeTests` (offline) out of the `LiveModel` namespace.
  - Update the 13 live-fixture paths in `RealWorkspaceManagerRatchetTests.AllowedGroups`.
- Done when: `Build` 0 errors; `Live` output contains `error-policy.md`, `eval-hosts.json` and the
  `ErrorVariants\**\*.md` files; `RunTest` on `Live` with no model reports only skipped tests;
  `ModelEval` + `ErrorVariants` + `Live` totals equal the Step 1 totals minus the deleted tests.
- Defaults: a missing `AgentLoop`/`Git` internal grant is added; anything else the build demands beyond
  usings, references and grants is a RESCOPE.
- Effort: M

### Step 5 - Point scripts, the nightly run and docs at Live
- Files: `scripts/roslynsentinel-modeleval.ps1`, `roslynsentinel-evalqueue.ps1`,
  `roslynsentinel-errorvariants.ps1`, `Invoke-WorktreeTests.ps1`,
  `docs/current/references/reference_model_eval_procedure.md`, `reference_model_testing_results_archiver.md`,
  `reference_architecture_map.md`
- Depends on: 4
- Effect: behaviour-changing: nightly and fast runs now include the offline `ModelEval` tests.
- Change:
  - modeleval: csproj, testhost path and `bin\...\debug\model-eval` paths (about lines 592, 789, 790, 808) to
    `Live`. The `-Clean` path (592) runs before `$csproj` is set and needs the same project choice. Resolve the `# TODO:` above `$csproj`: `-Test ScoreTranscript` targets
    `ScoreSavedTranscript_AppendsOneLine` in `Tests.Harness`, so choose the Harness csproj and paths for it.
    Remove its INBOX line.
  - evalqueue: lines 59, 1080, 1203 to `Live`.
  - errorvariants: lines 131-132 to `Live`; keep the data-folder paths pointing at `ErrorVariants`.
  - `Invoke-WorktreeTests.ps1`: `$excludedByDefault = @('Live')` and the `-Projects` help text (lines 48-51).
  - `Generate-ArchitectureMap.ps1:32,39`, `Get-SlipCounts.Tests.ps1:44` and
    `eval-review/EvalRunReader.Tests.ps1:203` stay: their targets are offline and do not move.
- Done when: `-Test ScoreTranscript` on a saved transcript runs 1 test; one live `-Test Scenario` run and one
  errorvariants run complete against a host (ideal) or reach the model preflight and skip (limit: no free
  host, noted). Then commit Steps 3-5, and an `Invoke-WorktreeTests.ps1` run of that commit (it tests commits
  only) lists `ModelEval` and not `ModelEval.Live`, 0 failures.
- Defaults: no script refactoring beyond the paths and the ScoreTranscript choice.
- Effort: M

### Step 6 - Dropped (decision D1)
- **TOOL-GAP**, recorded, not fixed here: `MoveFile` cannot rename a project folder. It counts and rejects
  `bin/`/`obj/` files, caps a call at 200 files, and (code reading) refuses a `.cs` destination inside no loaded
  project (`MoveSetPlanner.CheckProjectsAndCollectFactsAsync`, `OutsideLoadedProject`).

### Step 7 - Rename the mismatched folders and drop dead grants
- Files: folders `Tests.Basic`, `Tests.Advanced`, `Tests.Tools.Basic.BuildRunTestTests` (D2);
  `RoslynSentinel.slnx:11,13,25`; `Common`, `Engines.Basic`, `Git` csproj;
  `RealWorkspaceManagerRatchetTests` (about 26 paths); `TestPlacementRatchetTests.ScannedProjects`;
  `Invoke-WorktreeTests.ps1:49,93`; `.claude/skills/dispatch-implementer/SKILL.md:106-108`;
  `docs/current/references/` (`reference_architecture_map.md`, `reference_code_file_write_paths.md`,
  `reference_file_watcher_and_drift_detection.md`); `docs/known-misplaced-core-tests.txt:5`
- Depends on: 5; no other work in flight
- Effect: behaviour-changing: file paths only. Project, assembly and test names are unchanged.
- Change: main session runs `git mv <old folder> <new folder>` for `Tests.Engines.Basic`,
  `Tests.Engines.Advanced`, `Tests.Tools.Basic.BuildRunTest`, then deletes the moved `bin/` and `obj/`. Delete the
  `InternalsVisibleTo Include="RoslynSentinel.Tests.Basic"` lines (`Common.csproj:38` with its comment,
  `Engines.Basic.csproj:26`, `Git.csproj:26`): no assembly has that name, so they grant nothing. Remove the
  leftover untracked old folders after checking they hold only build output.
- Also update `Tests.Integration/README.md:7-9`, `Samples/ContosoOrders/SCENARIOS.md:509` and
  `Tests.Engines.Basic/DiffEngineTests.cs:393`; regenerate `docs/generated/todo_markers.md`.
- Done when: `Build` 0 errors; `Search` for `Tests.Basic/`, `Tests.Advanced/` and `BuildRunTestTests` finds
  no live path: only history (closed and dated docs, `reference_removed_code.md`, transcripts, goldens); full
  test run 0 failures.
- Defaults: saved transcripts and golden files keep the old names (they record past runs).
- Effort: M

### Step 8 - Rename `Tests.ErrorVariants` to `Tests.ModelEval.ErrorVariants`
- Files: the folder and csproj; `RoslynSentinel.slnx:16`; `AgentLoop.csproj:18`; `.gitignore:34-35`;
  `Live` csproj reference; `roslynsentinel-errorvariants.ps1` (lines 3, 9, 35)
- Depends on: 7
- Effect: behaviour-changing: assembly and project name.
- Change: main session runs `git mv` on the folder, then on the csproj file. Update `.gitignore` negations in the same
  commit, and confirm with `git check-ignore` that `TestData/*.json` is not ignored. Namespaces change in Step 11.
  Regenerate `docs/generated/architecture_projects.md` (it lists the project by name).
- Done when: `Build` 0 errors; `Tests.ModelEval.ErrorVariants` and `Live` pass or skip as before; the nightly
  selection still includes the renamed project (`-like "*.Live"` does not match it).
- Defaults: variant data folder `ErrorVariants\` inside the project keeps its name.
- Effort: S

### Step 9 - Test-namespace ratchet
- Files: `Tests.Engines.Basic/TestNamespaceRatchetTests.cs` (new),
  `docs/known-test-namespace-mismatches.txt` (new)
- Depends on: 8
- Effect: text-neutral
- Change: `[Category("Ratchet")]` test over every `RoslynSentinel.Tests*` project: a declared namespace must
  equal the project name or start with it plus `.`. Baseline lists current offenders and only shrinks. The
  assembly-wide set-up fixtures in `RoslynSentinel.Tests` (`HarnessAssemblySetUp`, `ModelEvalRootSetUp`) and
  namespaces inside string literals are exempt. Follow `CommonFamilyNamespaceRatchetTests` for the shape.
  Also assert that no `[Explicit("Requires loaded model` / `Requires a loaded model` test exists outside
  `*.Live` (D4). First correct the reason text of `Tests.Harness/TranscriptReplayTests.cs:78`: it says
  "Requires loaded model" but uses no LLM, and would fail the assertion.
- Done when: `TestNamespaceRatchetTests` passes; a temporary wrong namespace makes it fail.
- Defaults: match by syntax tree, not by text.
- Effort: S

### Step 10 - `Tests.Harness` namespaces
- Files: 120 files in `Tests.Harness`, their users in `Tests.ModelEval` and `Live`; the ratchet baseline
- Depends on: 9
- Effect: behaviour-changing: full test names change, so timing history splits. Script filters use method
  names and are unaffected.
- Change: `Tests.ModelEval` (106) to `Tests.Harness`; `.ModelEval.Fixtures` (4) to `.Harness.Fixtures`;
  `.SubAgent` (6) to `.Harness.SubAgent`; `.PlanStepRunner` (4) to `.Harness.PlanStepRunner`. Tool:
  `ChangeNamespace` (gated: `McpToolsetControl(names: ["ChangeNamespace"], enabled: true)`; not probed). First
  action: probe that it can change one project's declarations of a namespace that `Tests.ModelEval` also
  declares, and adds the `using` lines. `RenameSymbol` on the namespace is wrong here: it would rename both
  projects. Neither tool fits = TOOL-GAP, stop. `<see cref>` and the 5 hard-coded `Tests.ModelEval` path
  strings refer to the ModelEval folder and do not change.
- Done when: `Build` 0 errors; Harness has only the exempt entry in the baseline; Harness, ModelEval and Live
  counts unchanged.
- Defaults: no manual file-by-file sweep.
- Effort: L

### Step 11 - Remaining namespaces
- Files: by project, offenders measured 2026-12-07 as they will stand after Steps 7-8:
  `Engines.Basic` 57 (`Tests.Engines.Advanced` 25, `Tests.Battery.Advanced` 22, `Engines.Basic` 7,
  `Services.Core.Hints` 2, `Tests.Asyncify` 1), `Git` 49, `Tools.Basic` 45, `ModelEval.ErrorVariants` 40,
  `Git.ProcessState` 7, `Server` 4, `Tools.Basic.BuildRunTest` 4, `Support.Advanced` 2, `Tools.Advanced` 1
- Depends on: 10
- Effect: behaviour-changing: full test names change.
- Change: one project per slice and commit, with the tool route proven in Step 10. Check each hit first: some
  in `Engines.Basic` are likely namespace lines inside test source strings. A file whose namespace says it
  belongs to another project (22 `Battery.Advanced` files in `Engines.Basic`) keeps its folder; only the
  namespace changes (moving it is out of scope, noted in INBOX).
- Done when: per slice, `Build` 0 errors and that project's tests unchanged; baseline holds only exemptions.
- Defaults: `Git.ProcessState` links four files from `Tests.Git`; those keep the `Tests.Git` namespace and
  are exempted.
- Effort: L

### Step 12 - Close
- Files: this plan, `issue_modeleval_test_project_placement.md`, `docs/current/TODO.md:80`, CLOSED.md
- Depends on: 11
- Effect: text-neutral
- Change: close the placement issue and its parked TODO entry (offline tests stay in `Tests.ModelEval` and now
  run). Confirm the first nightly after Step 8 is green. Regenerate build-warning baselines with
  `scripts/build.ps1 -Flavor Solution` if paths in them changed.
- Done when: docs moved to `closed/`; nightly 0 failures.
- Defaults: none.
- Effort: S

## Out of scope

- Merging or redesigning `ModelEvalMcpEnvironment` and `ModelEvalFakeModelEnvironment`.
- Moving offline tests out of `Tests.ModelEval`.
- Moving misplaced tests between projects, including the `Battery.Advanced` files in `Engines.Basic`.
- `Tests.Integration` (not in the solution).

## Risks and open decisions

- **D1 (settled).** Folders are renamed with `git mv` by the main session (Decision 6).
- **D2 (settled: yes).** Rename `...BuildRunTestTests` to `...BuildRunTest` in Step 7.
- **D3 (settled: yes).** Rename `ErrorVariants` to `ModelEval.ErrorVariants` (Step 8).
- **D4 (settled: yes).** Step 9 also ratchets "no live test outside `*.Live`".
- Offline `Tests.ModelEval` tests have not been run by this plan; Step 1 may find failures. Tests marked
  `[Explicit]` (for example `ImplementationScenarioGoldenTests`, `MutationGraderTests`) still will not run nightly.
- Nightly duration will grow by the offline `ModelEval` run (unmeasured).
- Eval jobs queued before Step 5 and pinned to an older checkout would fail against the new queue script.
- Whether live fixtures use `internal` members of `AgentLoop` or `Git` is unchecked; Step 4's dry run reports it.
- `MoveMember` and `ChangeNamespace` routes are unprobed (Steps 2 and 10 say what to do if they do not fit).

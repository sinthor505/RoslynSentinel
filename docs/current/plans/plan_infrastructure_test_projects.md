# Plan: Move the infrastructure tests out of Tests.Engines.Basic to Tests.Common and Tests.Ratchets

**Status:** IN PROGRESS 2026-12-17. Steps 1-7 done (cbb5de584f4b4b0d0d6af19eaab07671a1746e6c, 3f882c7722be32c4c3008904c944aaa36625dce6, 117388b5e8369344c022291fe99770f46d5c94e9, a19d1536deb6527db6b86b991882feff16297c16, 3aa20d186399b6e98c771455df294f6186603386, 35a4125e9b5357913a203097a13d3e3bb5b2d9cc, e9418272e07c30103bdd2b11f9be7ce4440aa26d). Not yet closed.

**Part of:** [proposal_engines_basic_regrouping.md](../proposals/proposal_engines_basic_regrouping.md), decision 4.

## Problem
About 100 test files in `RoslynSentinel.Tests.Engines.Basic` test `Common`, `Engines.Core.Workspace`,
`Engines.BuildTest` or scan repo source, not `Engines.Basic`.

## Original intent
<!-- Only the owner changes this section. Confirmed by the owner 2026-12-17. -->
- **Goal:** move the infrastructure tests to projects matching their subject: `Tests.Common` (write pipeline, EOL,
  config, errors), `Tests.Ratchets` (source scanners), `Tests.Tools.Basic.BuildRunTest` (BuildTest engine tests).
- **Non-goals:** no production code change; tests that follow a production subject move in that subject's slice.
- **Hard requirements:** every step builds green; the same tests run before and after.
- **Aims:** each test project's name says what it tests.
- **Why:** the largest test project is mislabelled and will be more so as production code leaves `Engines.Basic`.
- **Parent target state:** tests follow their subject (proposal decisions 3 and 4).

## Decision
- 2026-12-17, scope: a separate plan from
  [plan_engines_core_navigation_support_lift.md](plan_engines_core_navigation_support_lift.md).
- 2026-12-17, Q9: every `[Category("Ratchet")]` file of `Tests.Engines.Basic` (24) plus
  `DocumentEditResultInitializerScanTests` and the four scan helpers goes to `Tests.Ratchets`.
- 2026-12-17, Q10: `Invoke-WorktreeTests.ps1 -WithRatchets` always includes `Tests.Ratchets`, so the same ratchets run.
- 2026-12-17, Q11: the behaviour tests missing from the proposal's appendix go to `Tests.Common`.
- 2026-12-17, Q12: each new project gets its own `AssemblyInfo.cs` and `LeakDetectorSetUp.cs`.
- 2026-12-17, Q13: `RunTestBlameHangTests` and `GateBusyDetailTests` go to BuildRunTest; no assembly-wide parallel
  attribute is added there.
- 2026-12-17, Q15: this plan runs before the Core lift plan.
- 2026-12-17, Q16: the indirect `Engines.Basic` reference (through `Tests` and `Tests.Support.Basic`) is accepted.
- 2026-12-17, Q20 (raised by the owner): file moves run as playbooks through `scripts/New-MoveScript.ps1`, not as
  calls typed by an implementer.
- 2026-12-17, Q22 (default): access grants (`InternalsVisibleTo`) and project references added to production projects
  are part of a test move, not a production code change.
- 2026-12-17, simplest alternative (checklist 7): moving only the ratchets. Not chosen: the intent is that each
  project name says what it tests.

- 2026-12-17, Readiness (plan-design): independent review clean at `3173b8966`.

## Execution rules
Run mode: Batched (`implement-plan` default; more than 4 steps and a senior lane).
- Precondition: the suite is green (the 3 failures left by `8adb8a703` were fixed in `3173b8966`).
- Files move only with `MoveFile` (`namespaceHandling: update`, one destination folder per call,
  `addProjectReferences: true`, `addInternalsVisibleTo: true`), run as a playbook. Never shell moves.
- Playbook: the dispatcher writes the move file with the block below from the step's file list, under
  `<scratch root>\movedriver\`, runs `scripts/New-MoveScript.ps1 -MoveFile <it> -OutFile <runner>`, then the runner
  with `-DryRunOnly`, then without it. The runner refuses uncommitted `.cs`/`.csproj`/`.slnx` changes, so each step
  starts from a commit. It writes through its own server: afterwards `LoadSolution(forceReload: true)`, then `Build`.
  Allowlist keys are hand edits after the run. A failed step stops the run (`-StartAt <id> -AllowDirty` resumes).

```powershell
# Set $step, $to (destination folder) and $names (file names without .cs) from the step.
$from = 'RoslynSentinel.Tests.Engines.Basic'
$moves = @($names | ForEach-Object { @{ sourcePath = "$from/$_.cs"; destinationPath = "$to/$_.cs" } })
$move = @{ name = "infra-tests-step$step"; steps = @(@{ id = 'move'; tool = 'MoveFile'; args = @{
    moves = $moves; namespaceHandling = 'update'; addProjectReferences = $true; addInternalsVisibleTo = $true } }) }
$move | ConvertTo-Json -Depth 10 | Set-Content <move file>
```

- Ratchet allowlists and baselines: change path keys only, never counts or entries, except the two new
  `LeakDetectorSetUp.cs` entries of Step 2. A count change is a RESCOPE.
- A step that changes a project file or adds a project regenerates `docs/generated/architecture_projects.md`
  (`scripts/Generate-ArchitectureMap.ps1`) in the same commit. The script runs tests, so the dispatcher runs it, not
  the implementer.
- One `Build`/`RunTest` at a time.

| Step | Files | Projects | Lane |
| --- | --- | --- | --- |
| 1 | none | - | dispatcher |
| 2 | 11 new or edited | 2 new | implementer-senior |
| 3 | 29 moved | 2 | dispatcher (playbook) |
| 4 | 2 | - | implementer, dispatcher verifies |
| 5 | 71 moved, 1 edited | 2 | dispatcher (playbook), then implementer |
| 6 | 6 moved | 2 | dispatcher (playbook) |
| 7 | docs | - | dispatcher |

## Steps

### Step 1 - Baseline counts
- Files: this plan (record the numbers under "Baseline").
- Depends on: none.
- Effect: text-neutral.
- Change: (dispatcher) `RunTest(scope: project)` on `RoslynSentinel.Tests.Engines.Basic` and
  `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`, `suite: full`, one at a time; record total, passed, skipped and HEAD.
- Done when: both numbers recorded with 0 failures.
- Defaults: any failure is a RESCOPE.
- Effort: S
- Done: cbb5de584f4b4b0d0d6af19eaab07671a1746e6c

### Step 2 - Two empty test projects
- Files: `RoslynSentinel.Tests.Common/{RoslynSentinel.Tests.Common.csproj, AssemblyInfo.cs, LeakDetectorSetUp.cs}` (new),
  the same three in `RoslynSentinel.Tests.Ratchets/` (new), `RoslynSentinel.slnx`,
  `RoslynSentinel.Common/AssemblyInfo.cs`, `RoslynSentinel.Git/AssemblyInfo.cs`,
  `RoslynSentinel.Tests.Engines.Basic/ProcessStateWriteRatchetTests.cs`, `docs/generated/architecture_projects.md`.
- Depends on: Step 1.
- Effect: text-neutral.
- Change: copy target framework, platforms, configurations, packages, global usings and project references from
  `RoslynSentinel.Tests.Engines.Basic.csproj` (without its `Resources\Golden` item); add
  `Engines.Core.Workspace`. `AssemblyInfo.cs` keeps the parallel attribute only; `LeakDetectorSetUp.cs` is copied
  verbatim. Add `InternalsVisibleTo` for both new projects to the `AssemblyInfo.cs` of `Common` and `Git` (the setup
  file uses their internals). Add the two new setup paths to the `ProcessStateWriteRatchetTests` allowlist.
- Done when: `Build` 0 errors with 2 more projects in the solution; dispatcher: `RunTest` on
  `Tests.Engines.Basic` filtered to `TestCategory=Ratchet`, 0 failures.
- Defaults: an unused reference is kept; unspecified behaviour is a RESCOPE.
- Effort: S
- Done: 3f882c7722be32c4c3008904c944aaa36625dce6

### Step 3 - Ratchets to Tests.Ratchets
- Files: from `RoslynSentinel.Tests.Engines.Basic/` to `RoslynSentinel.Tests.Ratchets/`: every file with
  `[Category("Ratchet")]` (24; `Search(mode: text, query: "Category(\"Ratchet\")")`), and
  `DocumentEditResultInitializerScanTests.cs`, `RepoSourceScan.cs`, `TestSourceScan.cs`, `SourceCountBaseline.cs`,
  `NamespaceDeclarationScan.cs`.
- Depends on: Step 2.
- Effect: text-neutral.
- Change: one playbook run for the 29 files. No allowlist names one of them; `TestPlacementRatchetTests`
  `BasicDestination` stays.
- Done when: `Build` 0 errors; dispatcher: `RunTest` on `Tests.Ratchets`, 0 failures.
- Defaults: a failing ratchet whose fix is more than a path key is a RESCOPE. The dry run of this move happens at run time.
- Effort: M
- Done: 117388b5e8369344c022291fe99770f46d5c94e9 (no project file change; `Tests.Ratchets` 125 total, 124 passed,
  1 skipped).

### Step 4 - `-WithRatchets` includes Tests.Ratchets
- Files: `scripts/Invoke-WorktreeTests.ps1` (including the `-WithRatchets` help at :61-65),
  `.claude/skills/dispatch-implementer/SKILL.md` (including the ratchet counts near :125).
- Depends on: Step 3.
- Effect: behaviour-changing (script): `-WithRatchets` runs `Tests.Ratchets` whatever `-Projects` names.
- Change: with `-WithRatchets`, add `RoslynSentinel.Tests.Ratchets` to the selected projects once. Update the skill
  text that says the ratchets live in `Tests.Engines.Basic`.
- Done when: dispatcher: a script run on a committed ref with `-Projects` naming one other project and
  `-WithRatchets` also runs `Tests.Ratchets`.
- Defaults: no new parameter.
- Effort: S
- Done: 2c4e809e5f0e06154c84989293d7611eb80aebb1 (script), a19d1536deb6527db6b86b991882feff16297c16 (skill).
- Note: the project is added whenever `-WithRatchets` is passed, also without `-Filter`. `Tests.Tools.Basic` has no
  `Ratchet` test (the skill's counts were stale); the skill now also names `Tests.Git`, `Tests.Harness`, `Tests.ModelEval`.

### Step 5 - Write pipeline, EOL, config and error tests to Tests.Common
- Files (all `RoslynSentinel.Tests.Engines.Basic/`, `Tests.cs` suffix omitted), 71:
  - A (34): StaleReadGuard, DiffEngine, FoldPendingGuard, RuntimeStateRetention, AppliedChangeSummary,
    ApplyPostImages, EditEffectChokepoint, StaleReadLedgerRefresh, FoldOnRead, EditAttributionConflictRefusal,
    FileLineChange, EditEffectSeeder, DiffEngineCreateDiff, WriteRefusal, CrossProcessWriteLockChokepoint,
    OperationOutcomeRouting, AppliedChangeSummaryFrom, EdgeGateLease, CrossProcessWriteLock, EditEffectIndex,
    ToolCallContextEffects, LargeResultSweep, UndoLastOnlyGuard, DiffHunkAnalyzer, WorkspaceWatcherFold,
    ToolCallContext, DocumentChangeSet, ApplyDeleteValidation, ChangedContentOffload, LinkedDocuments,
    ApplyChangesResultSummary, FilePathLock, CountResultItems, PreImageComparer
  - B (6): EolChokepointConversion, WorkspaceResolveEol, EolWritePolicy, EolFileWriter, EditorConfigEolReader,
    EolResolver
  - C (15): StartupSettingRegistry, StartupSettingParser, ScratchRoot, LatestBuildFileAndIdleRestartOptions,
    ErrorPolicyOptions, ErrorPolicyDocument, AnalyzerRuleStore, IdleRestartPolicy, NotFoundInventoryOptions,
    CompilationWarmupOptions, ServerActivityTracker, AgentOperatingModeOptions, TestRunRetentionOptions,
    TryGetSolution, AnalyzerRuleStoreWorkspaceLoad
  - D (8): NameCandidates, SentinelException, MissingTargetKinds, ToolErrorDetail, AppliedChangeSummaryWireShape,
    ErrorPolicySymbolWireResolverRoute, ErrorPolicyDocumentLookupRoute, ResultErrorFacts
  - Extra (8): DocumentLookupBareName, EditAttributionFindings, EditAttributionLedger, EditAttributionRecording,
    EditAttributionRevalidation, EditEffectEvidence, ErrorPolicyClassifierKind, ValidationEngineBaselineSplit
  - Then `RoslynSentinel.Tests.Ratchets/RealWorkspaceManagerRatchetTests.cs`: the allowlist keys naming a moved file
    (16, in blocks near lines 170, 192-196, 210-217, 230, 260).
- Depends on: Step 3.
- Effect: text-neutral.
- Change: one playbook run to `RoslynSentinel.Tests.Common/`; then rewrite those keys as block edits.
- Done when: `Build` 0 errors; dispatcher: `RunTest` on `Tests.Common` and `Tests.Ratchets`, 0 failures.
- Defaults: a listed file that no longer exists is reported, not replaced. A moved file that needs a helper still
  used by a staying file: the helper stays and is made visible; anything more is a RESCOPE.
- Effort: M
- Done: 3aa20d186399b6e98c771455df294f6186603386 (`Tests.Common` 815 passed; the move also added
  `InternalsVisibleTo` to `Engines.Core.Workspace`).
- Note: the hook refuses the Execution rules block's `Set-Content` of a move file that names `.cs` paths; the
  move files were written with the Write tool instead.

### Step 6 - BuildTest engine tests to BuildRunTest
- Files: `TestRunEngineTrxOutputTests.cs`, `TestRunFileStoreTests.cs`, `TestRunOutcomeTests.cs`,
  `TestProjectSchedulerTests.cs`, `RunTestBlameHangTests.cs`, `GateBusyDetailTests.cs` to
  `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/`. No allowlist names them.
- Depends on: Step 5.
- Effect: text-neutral (these fixtures lose fixture-level parallelism).
- Change: one playbook run.
- Done when: `Build` 0 errors; dispatcher: `RunTest` on BuildRunTest (`suite: full`), 0 failures.
- Defaults: a test that fails only after the move because of the missing parallel attribute or setup is a RESCOPE.
- Effort: S
- Done: 35a4125e9b5357913a203097a13d3e3bb5b2d9cc (BuildRunTest 237 total, 234 passed, 3 skipped).

### Step 7 - Documents and verification
- Files: `docs/generated/architecture_projects.md` and `todo_markers.md` (regenerate:
  `scripts/Generate-ArchitectureMap.ps1`, `scripts/Get-TodoMarkers.ps1`), `docs/current/references/`
  `reference_architecture_map.md`, `reference_code_file_write_paths.md`, `reference_tool_response_pipeline.md`,
  `reference_exception_wire_routes.md`, `reference_file_watcher_and_drift_detection.md`,
  `reference_nunit5_test_conventions.md`, the proposal Progress row, this plan.
- Depends on: Step 6.
- Effect: text-neutral.
- Change: (dispatcher) replace the old project name where a doc names a moved test; run `suite: full` per project for
  `Tests.Engines.Basic`, `Tests.Common`, `Tests.Ratchets`, BuildRunTest, then `Tests.Server`.
- Done when: the four totals sum to the two Step 1 totals (same skipped count), `Tests.Server` has 0 failures.
- Defaults: a count difference is a RESCOPE.
- Effort: S
- Done: e9418272e07c30103bdd2b11f9be7ce4440aa26d. Total/passed/skipped: `Tests.Engines.Basic` 2785/2784/1,
  `Tests.Common` 815/815/0, `Tests.Ratchets` 125/124/1, BuildRunTest 237/234/3 (sum 3962/3957/5, equal to Step 1);
  `Tests.Server` 1515/1481/34, 0 failures. `Tests.Common` and BuildRunTest figures are the Step 5 and 6 runs (no
  code change since). `docs/generated/` regenerated with no difference.

## Baseline
2026-12-17, HEAD `4418bfd92`, `RunTest(scope: project, suite: full)`:

| Project | Total | Passed | Failed | Skipped |
| --- | --- | --- | --- | --- |
| `RoslynSentinel.Tests.Engines.Basic` | 3781 | 3779 | 0 | 2 |
| `RoslynSentinel.Tests.Tools.Basic.BuildRunTest` | 181 | 178 | 0 | 3 |

## Test table (checklist items 8-11)
| Test | Layer | Behaviour | Fixture | Asserts | Pass criterion |
| --- | --- | --- | --- | --- | --- |
| Per-project `totalCount` comparison (no new test) | run | same tests run before and after | none | counts | sums equal Step 1 |
| `TestNamespaceRatchetTests` (existing) | source ratchet | moved files carry their project namespace | none | offender list | empty |
| `RealWorkspaceManagerRatchetTests`, `ProcessStateWriteRatchetTests` (existing) | source ratchet | path keys match moved files | none | stale and missing keys | empty |
| `ArchitectureDocFreshnessTests` (existing) | doc check | generated project table | none | equality | passes |

## Probe record
- 2026-12-17, Q14: `MoveFile` dry run of 9 test files from `Tests.Engines.Basic` to `RoslynSentinel.Tests`,
  `namespaceHandling: update`: validated, no new compiler errors. Path strings in ratchet allowlists are not
  rewritten.
- 2026-12-17, Q20: playbook run with `-DryRunOnly` (server build `8adb8a70`): the Step 6 move of 6 files validated.
  Steps 3 and 5 are not probed (their destination projects do not exist).

## Out of scope
- Production code moves. The 3 `Engines.Core`-subject test files (Core lift plan). `LocalFunctionCandidateTests`,
  `AgentIdentityHookTransformTests`, `PlacementGraphTests`, `MoveSetFixture.cs` stay.

## Risks and open decisions
- None open for the owner. The new projects are not yet probed (they do not exist).

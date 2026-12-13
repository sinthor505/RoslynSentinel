# Plan: Build and RunTest results carry their own failure data; RunTest saves each run to files (Phase 4.2b)

**Status:** IMPLEMENTED 2026-12-12. cc33f949, 66acd3e8, 8a4a6054, d52bedf8, 64ccaacd, cbb9689e, 23614450, fac39266, 3d81c131,
a453a223, 896c6a91. Full run at 1472724b: 14672 passed, 0 failed, 393 skipped.

**Part of:** [roadmap](../plan_roadmap_layering_and_project_splits.md), Phase 4.2b (Phase 4.1e step 5).

## Problem

Two Build/RunTest paths set both `SuccessData` and `ErrorData` on the result envelope
(`RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs`):

- red Build (`:456`): `errorData` holds `BuildFailed`, a message (summary counts, drift hint, `Next:` Build) and two
  findings in `otherData`; the payload is the `BuildResult`.
- incomplete RunTest (`:532`): `errorData` holds `TestRunIncomplete` and `Detail` plus a `Next:` sentence; the same
  `Detail` is in `successData.detail` and `successData.projectSummaries[].detail`.

The RunTest result also loses what a caller needs (owner-requested review, 2026-12-12): failure messages cut to 300
characters (newest sample: 19,438), rows without class or project, stored rows capped by `maxDetails`, passing-test
output unavailable, an incomplete run paging every project's output tail. The TRX goes to `%TEMP%` and is deleted
after parsing (`TestRunEngine.cs:575, 725`).

Sources: roadmap "Phase 4.2b", [finding_per_area_data_carrier_variants.md](../../findings/finding_per_area_data_carrier_variants.md),
[proposal_result_envelope_ownership_and_flat_wire.md](../../proposals/proposal_result_envelope_ownership_and_flat_wire.md)
(a domain failure is a payload with `isError:true`; `ResultError` only when no domain object exists).

Goal: no Build or RunTest path sets both slots; text appears once; a failure can be acted on from the response, and the
complete run is on disk. Non-goals: the project move (4.3); renaming `successData` to `data` (envelope step 8);
flake/history reporting ([idea](../../ideas/idea_test_run_history_flake_tracking.md)).

## Decision

Owner (2026-12-12):

- D1: no serialized `message` on the two results.
- D2: next-step sentences become typed facts rendered into `hints[]`.
- D3: an incomplete run's `detail` names the projects only; the reason stays per project.
- D4: the three readers of `errorData.message` are fixed in this plan.
- D5: this plan goes before `plan_concurrent_runtest_solution_scope.md`; its Step 7 uses the one-slot shape.
- D12: failure messages share one inline budget, so a few failures arrive complete.
- D13: rows carry class and project; `failuresByTestClass` is dropped.
- D14: every row is retrievable (on disk); summary mode still names the failed tests.
- D15: an incomplete run lists failed projects first, sends no output tails inline, and gets failure grouping and the
  rerun hint.
- D16: Build sends a project count instead of the project name list.
- D17: fix `includeOutput` on a clean RunTest, the description's output claim, and `suppressedDownstreamErrorCount`.
- D18: D12-D17 are part of this plan.
- D19: each run is saved in its own run folder; the response carries what is needed to act plus the paths. The files
  replace the detached `fullResults`.
- D20: the server prunes the run folders in a background sweep. Longer history is a separate plan.
- D21: run folders are kept 7 days by default.
- D22: history reporting belongs to the flake-tracking plan; this plan stamps each run so history accumulates.
- D23: cleanup is best-effort and ignores failures; the age window alone protects active runs (no marker, no lock); an
  environment variable overrides the 7 days.
- D33: the run-file format is whatever is easiest for agents, so the server's own files stay; keeping the raw TRX
  instead was rejected (about 23 MB of XML per full run against 4-5 MB, class names in a separate section, no text
  search over non-`.cs` files through the server). A query tool belongs to the flake plan.
- D34: total size cap, default 500 MB (about 100 full runs), overridden by `ROSLYNSENTINEL_TESTRUN_MAX_MB`. Oldest
  runs go first; runs younger than one day are never removed for size; the sweep also runs after each test run.
  Recommended in chat for the owner's runaway-growth question; no veto.
- D35 (Q21 A): run folders live at `<solution root>/.roslynsentinel/testruns/<runId>/`. This supersedes
  `plan_concurrent_runtest_solution_scope.md` D4 (scratch-root folder, newest 30) and D26 (`resultsDirectory`): that
  plan writes into these folders and reports `runFiles`. Whether it also keeps TRX files there is its own call. It
  affects the result files only, not where tests are built or run.

Readiness (plan-design): independent review round 2 (2026-12-12, HEAD b67a83ac) found no blockers; its six one-line
fixes and nits are applied and were not re-reviewed.

Implementer defaults (2026-12-12):

- D7: a typed `FilterRejected` on `TestRunResult` replaces the message-text match `IsInvalidFilterDetail`.
- D8: the external-drift sentence moves unchanged to a `Caution` `otherData` item on the Build payload.
- D9: `BuildResult` implements `IOtherDataResult` and `IHasFacts`.
- D10: per-path tests assert `ErrorData` is null; no repo-wide ratchet.
- D11: the zero-match sentence repeated on the success path gets a `// TODO:`, unchanged otherwise.
- D24: every run writes files (passing, filtered, `summary=true`).
- D25: `results.json` is a JSON array with one test per line, failed rows first; `run.json` holds the run stamp.
- D26: failure files are numbered (`failures/001.txt`); test names run up to 2,598 characters.
- D27: the sweep joins `SweepRuntimeStateInBackground` (runs on each solution load).
- D28: the run folders belong to the loaded solution root, also for `repoPath` runs; `testruns/.gitignore` holds `*`.
- D29: inline message budget 8,000 characters shared by at most the first 10 failed rows, never below 300 per row
  (offload threshold 19,200 characters, `ToolResultMarshaller`).
- D30: rename to `DownstreamErrorCount`; `BuildResult.ProjectsCompiled` stays in process, `ProjectCount` is serialized.
- D31: if writing the files fails, the response keeps its inline data, adds a `Caution` item with the cause, omits
  `runFiles`, and keeps the old tail rule.
- D32: a timed-out project gets its console log only.

(D6 was an investigation: the latch uses `errorData.message` only for a "Next step:" sentence.)

## Current design

Red Build and incomplete RunTest return the payload alone: `isError:true`, top-level `errorCode` from `Code`, next step
in `hints[]`, findings in the payload's `otherData`. RunTest writes `run.json`, `results.json`, `failures/NNN.txt` and
one `<project>.console.log` per project, and returns a `runFiles` object plus, per failed row, `className`,
`projectName`, `detailFile`. About 4-5 MB per full run (TRX samples: 22.8-23.7 MB, 13,969-15,250 tests).

## Design review (checklist)

1. Named types: two new DTOs and one writer class (Step 5); no tuple crosses a member boundary.
2. One definition: run-folder path and protected age in `RuntimeStateRetention`, file names in `TestRunFileStore`,
   budgets in the projector, retention and cap defaults in `TestRunRetentionOptions`, the incomplete-detail prefix in
   `TestRunEngine`.
3. Reuse: `FileIoHelper`, the `RuntimeStateRetention` sweeps, `StartupSetting`, `OtherDataItem`, `FactRenderer<T>`,
   `RepoWorktrees.ReadHeadCommit`.
4. Placement: `PersistentWorkspaceManager.cs` is 3,571 lines; Step 2 adds one call inside its existing sweep method and
   no logic. No other touched class is over 1,500 lines. New in `Common`: one sweep beside its siblings, one options
   class (`Configuration`), one failure-text reader (`CallGuards`; used by `AgentLoop` and `Server.Advanced`).
5. Next change: a next-step wording change is one renderer arm; a new row field reaches files without projector work.
6. Structured: typed `FilterRejected`; the harness reader parses JSON fields, not prose.
7. Simplest alternative: stop deleting the TRX and save the console output. Rejected (D33).
8-11. Tests: table below; file logic is tested in a temp directory, envelope paths in the existing `RunTest` and
   `Build` fixtures (already out of process); asserts are on fields, and `detail` against the shared prefix.
12. Waves below; paired steps edit disjoint files.
13. No new top-level response key.

No contract-skeleton step: the only new types arrive complete in Step 5, in the order given there.

## Tool probes

- `ReadFile` on a non-`.cs` file under `.roslynsentinel/` (2026-12-12): returns the text.
- `RenameSymbol(filePath: BuildResult.cs, symbolName: SuppressedDownstreamErrorCount, newName: DownstreamErrorCount,
  dryRun: true)` (2026-12-12): 4 files, 8 edits; left over: the `ToolParams.cs` description string and two goldens.

## Tests

| Test (class.method) | Project | Covers | Step |
| --- | --- | --- | --- |
| `PayloadFailureTextTests` (3) | Tests.Server | D4 | 1 |
| `RuntimeStateRetentionTests.SweepTestRuns_*` (3) | Tests.Engines.Basic | D20, D23, D34 | 2 |
| `TestRunRetentionOptionsTests.InvalidValueKeepsDefault` | Tests.Engines.Basic | D21 | 2 |
| `BuildToolResultShapeTests.RedBuild_PayloadOnly` | Tests.Tools.Basic.BuildRunTest | D2, D8, D9, D10 | 3 |
| `BuildHintRendererTests` new case | Tests.Server | D2 | 3 |
| `BuildToolResultShapeTests.ProjectCountSerializesNotNames` | Tests.Tools.Basic.BuildRunTest | D16 | 4 |
| `TestRunFileStoreTests` (4) | Tests.Engines.Basic | D19, D25, D26, D31 | 5 |
| `TestRunEngineTrxOutputTests.ParseTrx_ReadsClassName`, `_KeepsOutputOfPassedRows`; `OrderProjectSummaries_*` | Tests.Engines.Basic | D13, D15 | 6 |
| `RunTestTests` summary test (updated) | Tests.Tools.Basic.BuildRunTest | D14 | 6 |
| `TestRunResultProjectorTests` (6) | Tests.Engines.Basic | D12, D15, D29 | 7 |
| `TestRunHintRendererTests` (2 cases); `RunTestTests` incomplete, run-files and include-output tests | Tests.Server; BuildRunTest | D2, D3, D7, D15, D17, D19 | 8 |

Baseline: 0 failing tests at b67a83ac (CLAUDE.md). No eval arm: same information, and wire changes are accepted
without eval parity (roadmap).

## Execution rules

- `Build` 0 errors before each commit; one `Build`/`RunTest` at a time. In a paired wave the lanes only edit and the
  dispatcher builds once; otherwise the implementer builds. The dispatcher runs tests and regenerations, and commits
  everything `scripts/Generate-ArchitectureMap.ps1` changes.
- C# through the MCP tools. New DTOs carry the `NEW-DTO:` block of Step 5 in the call's `reason`.
- No raw exceptions or internal paths in `ResultError` or `otherData` text (sanitize the cause).
- Overlap: peer "TODO.md interactive review" holds uncommitted `TODO.md`, `INBOX.md`, `CLOSED.md` (2026-12-12); ask
  before editing them. `plan_concurrent_runtest_solution_scope.md` (DRAFT) edits the same source files and waits (D5).

Run mode: Batched - ten steps with wire changes that need supervision.

| Step | Files (without tests) | Edits | Lane | Effort |
| --- | --- | --- | --- | --- |
| 1 Readers | 4 | ~8 | implementer-senior | S |
| 2 Retention | 3 + generated doc | ~8 | implementer-senior | S |
| 3 Build one slot | 5 | ~12 | implementer-senior | M |
| 4 Build content | 3 + goldens | ~6 | implementer-senior | S |
| 5 Run file store | 2 | ~8 | implementer-senior | M |
| 6 Engine writes files | 2 | ~15 | implementer-senior | M |
| 7 Projector | 1 | ~6 | implementer-senior | S |
| 8 RunTest one slot | 4 | ~15 | implementer-senior | M |
| 9 Descriptions | 2 + goldens | ~3 | implementer-senior | S |
| 10 Closure | docs | - | main session | S |

Waves: (1, 2), (3, 5), (4, 7), 6, 8, 9, 10. No step is call-site heavy (largest: the Step 4 rename, 8 edits).

## Steps

### Step 1 - Failure readers work without `errorData`
- Done: cc33f949
- Files: `RoslynSentinel.Common/CallGuards/PayloadFailureText.cs` (new), `RoslynSentinel.AgentLoop/LoopAssist.cs`
  (`LoopAssistTracker.ExtractErrorText`), `RoslynSentinel.Server.Advanced/LoopLatchFilter.cs` (`ReadFailure`),
  `scripts/eval-review/EvalRunReader.ps1` (~:118), `scripts/eval-review/EvalRunReader.Tests.ps1`.
- Depends on: none
- Effect: failed-test runs (payload only today) compare and report by failure content, not by the whole result.
- Change: `public static class PayloadFailureText` (same namespace as `ToolLoopLatch`) with
  `public static string? Read(JsonElement root)`. It joins, in order: each `hints[]` entry as
  `tool(name=value, ...) text` (`tool` and `arguments` may be absent; `ResponseHint.cs`), `successData.detail`,
  `successData.failureSummary` (raw JSON), `successData.errorSummary` (raw JSON). Null when none exist. It never reads
  durations, output tails or `runFiles`.
  `ExtractErrorText` order: `errorData.message`, then the existing root `error`/`message` strings, then `Read`, then the
  whole text. `ReadFailure`: unchanged when `errorData` is an object; otherwise the existing `message`/`error` check,
  then `Read` as both message and diagnostic text, then the whole text. Script: only when `isError` is true and there
  is no `errorData`, `Message` is the joined `hints[]` (tool and text), else `successData.detail`.
- Done when: `Build` 0 errors; `PayloadFailureTextTests` (`RoslynSentinel.Tests.Server`):
  `SameFailureDifferentDurationReadsEqual`, `ErrorSummaryCarriesDiagnosticId`, `NoFieldsReturnsNull`; `LoopLatchTests`,
  `LoopAssistTrackerTests`, `LoopAssistRunnerTests` pass; the script test has a payload-only case.
- Defaults: lower-risk option on a tie; unlisted behaviour is a RESCOPE.
- Lane: implementer-senior. Effort: S

### Step 2 - Retention settings and sweep
- Done: 66acd3e8
- Files: `RoslynSentinel.Common/Configuration/TestRunRetentionOptions.cs` (new),
  `RoslynSentinel.Common/Lifecycle/RuntimeStateRetention.cs`, `RoslynSentinel.Common/PersistentWorkspaceManager.cs`,
  `docs/generated/configuration.md` (regenerated).
- Depends on: none
- Effect: run folders older than the window, or over the size cap, are deleted after a solution load.
- Change: a `[StartupSettingGroup("Test run retention")]` class shaped like `FullSuiteStalenessOptions` with
  `public static int RetentionDays` (`--testrun-retention-days`, `ROSLYNSENTINEL_TESTRUN_RETENTION_DAYS`, default 7)
  and `public static int MaxTotalMb` (`--testrun-max-mb`, `ROSLYNSENTINEL_TESTRUN_MAX_MB`, default 500); unparsable or
  non-positive keeps the default. Settings groups are found by reflection, so there is no wiring.
  In `RuntimeStateRetention`: `public static string TestRunsDirectory(string solutionRoot)` (the single definition of
  the location, `<root>/.roslynsentinel/testruns`), `public static readonly TimeSpan
  TestRunsProtectedAge` (one day), and `public static int SweepTestRuns(string solutionRoot, TimeSpan maxAge,
  long maxTotalBytes, DateTime? utcNow = null)`: delete each run folder whose newest write is older than `maxAge`,
  then the oldest remaining ones until the total is within `maxTotalBytes`, skipping any younger than the protected
  age; ignore every failure. Call it from `SweepRuntimeStateInBackground` (one call).
- Done when: `Build` 0 errors; `RuntimeStateRetentionTests.SweepTestRuns_DeletesOnlyFoldersOlderThanWindow`,
  `_IgnoresALockedFile`, `_OverCapRemovesOldestFirstButKeepsLastDay`;
  `TestRunRetentionOptionsTests.InvalidValueKeepsDefault` (`RoslynSentinel.Tests.Engines.Basic`); the dispatcher
  regenerates `configuration.md` with `scripts/Generate-ArchitectureMap.ps1` and
  `ConfigurationReferenceFreshnessTests` passes.
- Defaults: lower-risk option on a tie; unlisted behaviour is a RESCOPE.
- Lane: implementer-senior. Effort: S

### Step 3 - Red Build returns the payload alone
- Done: 8a4a6054
- Files: `RoslynSentinel.Common/BuildModel/BuildResult.cs`, `RoslynSentinel.Common/OtherDataItem.cs`,
  `RoslynSentinel.Engines.Basic/BuildHint.cs`, `RoslynSentinel.Rendering/BuildHintRenderer.cs`,
  `WorkspaceBuildTestService.cs` (`Build`); tests `BuildHintRendererTests.cs`, `BuildToolResultShapeTests.cs`,
  `BuildDiagnosticsAttributionFindingsTests.cs`.
- Depends on: 1
- Effect: a red build has no `errorData`; `errorCode` is top-level, the next step is in `hints[]`, findings are in
  `successData.otherData`.
- Change: `BuildResult` gets a last positional `List<OtherDataItem>? OtherData = null` (omitted when null) with
  `WithOtherData`, and `[JsonIgnore] IReadOnlyList<IEngineHint> Facts { get; init; } = []`; it implements
  `IOtherDataResult` and `IHasFacts`. Add `OtherDataItem.Sources.Build`. New `BuildHintKey.FixBuildErrors`, rendered as
  a `NextCall` to `Build` with `level=quickBuild` and purpose "after fixing the errors in this result (root-cause
  project first)."; add it to the renderer test's `Cases`. In the red path the service adds the drift sentence
  (`DriftMessages.BuildHint`, source `Build`, severity `Caution`) and the two existing findings to the payload, sets
  the fact, and returns no `ErrorData` and no `IsError` flag. Remove `SummarizeBuild` and its helper if now unused.
- Done when: `Build` 0 errors; `BuildToolResultShapeTests.RedBuild_PayloadOnly` (`IsError`, `ErrorData` null,
  `ErrorCode` = `ToolErrorCode.BuildFailed`, fact key); the renderer test passes;
  `BuildDiagnosticsAttributionFindingsTests` reads the payload's `OtherData`.
- Defaults: lower-risk option on a tie; unlisted behaviour is a RESCOPE.
- Lane: implementer-senior. Effort: M

### Step 4 - Build content
- Done: 64ccaacd
- Files: `BuildResult.cs`, `RoslynSentinel.Common/BuildModel/BuildResultProjector.cs` (rename only),
  `RoslynSentinel.Common/ToolParams.cs` (`BuildDescription`), both `ToolSurfaceGolden` folders (Tests.Harness and
  Tests.ModelEval: `_catalog.json` and the per-case `*.txt` hash files).
- Depends on: 3
- Effect: `projectCount` replaces `projectsCompiled` on the wire (also inside `GetDiagnostics` and workspace health);
  `downstreamErrorCount` replaces `suppressedDownstreamErrorCount`.
- Change: `RenameSymbol` `SuppressedDownstreamErrorCount` to `DownstreamErrorCount` (probe above). Make
  `ProjectsCompiled` `[property: JsonIgnore]` and add `public int ProjectCount => ProjectsCompiled.Count;`. In the
  description say "project count" and the new name; it is 697 characters today and must not grow.
- Done when: `Build` 0 errors; `BuildResultProjectorTests`, `BuildScopeFullBuildTests`, `BatteryTwentyTests` pass;
  `BuildToolResultShapeTests.ProjectCountSerializesNotNames`; the dispatcher regenerates both goldens with
  `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1` (that run writes, then fails; run again).
- Defaults: lower-risk option on a tie; the schema budget is not raised; unlisted behaviour is a RESCOPE.
- Lane: implementer-senior. Effort: S

### Step 5 - Run file store
- Done: d52bedf8
- Files: `RoslynSentinel.Engines.Basic/TestRunEngine.cs` (record members only),
  `RoslynSentinel.Engines.Basic/TestRunFileStore.cs` (new).
- Depends on: 2
- Effect: text-neutral (no callers).
- Change, in this write order so each write compiles:
  1. `TestCaseResult` gets, after `Output`, `string? ClassName = null, string? ProjectName = null,
     string? DetailFile = null` (omitted from JSON when null); `TestRunResult` gets
     `[JsonIgnore] bool FilterRejected { get; init; }`.
  2. Create `TestRunFileStore.cs`:
     - `public sealed record TestRunFiles(string Directory, string ResultsFile, string FailureDirectory, List<string> ConsoleLogs);`
     - `public sealed record TestRunRecord(string RunId, DateTime StartedUtc, string? Commit, ToolScope Scope, string? ScopeName, TestSuite Suite, string? Filter);`
     - `public sealed class TestRunFileStore` (`DTO-EXEMPT: writer`):
       `public static Task<TestRunFileStore> CreateAsync(string? solutionRoot, DateTime startedUtc, CancellationToken cancellationToken = default)`,
       `public string RunId { get; }`, `public string? FailureCause { get; }` (sanitized, first failure),
       `public Task WriteConsoleLogAsync(string projectName, string stdout, string stderr, CancellationToken cancellationToken = default)`,
       `public List<TestCaseResult> AssignDetailFiles(IReadOnlyList<TestCaseResult> rows)` (failed rows get
       `failures/NNN.txt`),
       `public Task<TestRunFiles?> WriteAsync(TestRunRecord record, IReadOnlyList<TestCaseResult> rows, CancellationToken cancellationToken = default)`
       (rows from `AssignDetailFiles`; null when `FailureCause` is set).
  3. Add `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TestRunFiles? RunFiles { get; init; }` to
     `TestRunResult`.
  - Folder: `RuntimeStateRetention.TestRunsDirectory(root)/<yyyyMMddTHHmmssZ>_<8 hex>/`; `testruns/.gitignore` holds
    `*`. `run.json` is the `TestRunRecord`. `results.json` is `[`, one row per line (camelCase, enum names, nulls
    omitted, every `TestCaseResult` field, passed rows with output), failed rows first, `]`. A failure file has test,
    class, project, then message, stack trace and output, uncapped. The log is `<project>.console.log`, stdout then
    stderr under headings. Returned paths are relative to the solution root with forward slashes. Writes go through
    `FileIoHelper.WriteAllTextAsync`. Nothing throws except cancellation; a null `solutionRoot` sets `FailureCause`.
  - `NEW-DTO: TestRunFiles (Item, Engines.Basic.test). Evaluated: LargeResultInfo - describes a paged stored envelope;
    ProjectTestSummary - per-project counts. Wire impact: new tool output field.`
  - `NEW-DTO: TestRunRecord (Item, Engines.Basic.test). Evaluated: FullTestMarker - one last-full-run marker, no scope
    or filter. Wire impact: none (file only).`
- Done when: `Build` 0 errors; `TestRunFileStoreTests` (new, Tests.Engines.Basic, temp directory):
  `ResultsFileHasOneRowPerLineFailedFirst`, `FailureFileHoldsFullMessage`, `WritesGitIgnoreAndRunStamp`,
  `UnwritableRootReturnsCauseWithoutThrowing`; `BareFileWriteRatchetTests` passes unchanged.
- Defaults: lower-risk option on a tie; unlisted behaviour is a RESCOPE.
- Lane: implementer-senior. Effort: M

### Step 6 - The engine records each run
- Done: 23614450
- Files: `TestRunEngine.cs`, `WorkspaceBuildTestService.cs` (one line in `RunTest`); tests
  `TestRunEngineTrxOutputTests.cs`, `RunTestTests.cs`.
- Depends on: 5, 7
- Effect: every run writes files; rows carry class and project; summary mode names the failed tests; incomplete and
  failed projects are listed first.
- Change:
  - `ParseTrx` reads `className` from `TestDefinitions/UnitTest/TestMethod` joined on `testId` (null when absent) and
    keeps every row's output uncapped; delete `MaxTestOutputChars`.
  - `RunOneProjectAsync` takes the store, writes the console log (full stdout and stderr) on every exit path after the
    process capture, sets `ProjectName` on its rows, and sets `FilterRejected` when its `Detail` is the
    `InvalidFilterDetail` text.
  - `RunAsync` creates the store from `_workspaceManager.GetSolutionRoot()`, and after all projects calls
    `AssignDetailFiles` and `WriteAsync` on all rows before applying `maxDetails`. The stamp's commit is
    `RepoWorktrees.ReadHeadCommit` of `repoRoot ?? solutionRoot` (null, without the call, when both are null). When
    `WriteAsync` returns null, keep the original rows (no `DetailFile`) and add an `OtherDataItem`
    (source `RunTest`, `Caution`, "Run files were not saved: <FailureCause>"). Then start
    `RuntimeStateRetention.SweepTestRuns` in the background with the two `TestRunRetentionOptions` values.
  - `FilterRejected` on the aggregate is true when any project set it.
  - `public static List<ProjectTestSummary> OrderProjectSummaries(IReadOnlyList<ProjectTestSummary>)`: incomplete
    (timed out or run error), then failed, then the rest.
  - Tails combine the failed and incomplete projects; when there are none, all projects as today.
  - Summary mode: the failed rows, at most `maxDetails`, with message, stack and output null. In the service, summary
    mode sets `OmittedResultCount = FailedCount - Results.Count` instead of 0.
  - Do not change the incomplete `Detail` here (Step 8).
- Done when: `Build` 0 errors; `ParseTrx_ReadsClassName`, `ParseTrx_KeepsOutputOfPassedRows`,
  `OrderProjectSummaries_IncompleteThenFailed`; `RunTest_SummaryTrue_OmitsResultsRegardlessOfResultsTypeAsync` is
  updated to expect named failed rows; `ParseTrx_PassedTestWithStdOut_OutputIsNull` and
  `ParseTrx_FailedTestWithLargeStdOut_IsCappedAndPrefixed` are updated or deleted (they assert the old behaviour); the
  `RunTest` fixtures pass.
- Defaults: lower-risk option on a tie; unlisted behaviour is a RESCOPE.
- Lane: implementer-senior. Effort: M

### Step 7 - Projector: shared budget and inline rules
- Done: cbb9689e
- Files: `RoslynSentinel.Engines.Basic/TestRunResultProjector.cs`; tests `TestRunResultProjectorTests.cs`.
- Depends on: 5
- Effect: one to three failures arrive with long messages; passed rows carry no output inline.
- Change:
  - `public const int SharedMessageBudget = 8000`; `public const int MaxInlineOutputChars = 2000`.
  - With n failed rows, `share = max(300, SharedMessageBudget / max(1, min(n, 10)))`. The first 10 failed rows get
    message cap `share`, later failed rows 150; no redistribution. Rows that did not fail keep today's 300 (first 10)
    and 150. The stack rule is unchanged.
  - Output is inline only when `includeOutput` is true and the row failed, keeping the last `MaxInlineOutputChars`
    with the `[truncated] ` prefix (as `TestRunEngine`'s `CapOutput` does today, not the head-keeping `Truncate`).
  - Keep both tails when `includeOutput`, or when `RunFiles` is null and the run is incomplete or has zero tests.
  - `ClassName`, `ProjectName`, `DetailFile` pass through.
- Done when: `Build` 0 errors; tests `ThreeLongFailuresShareTheBudget`, `ManyFailuresKeepAtLeast300`,
  `PassedRowsHaveNoOutput`, `TailsDroppedWhenRunFilesExist`, `TailsKeptWhenRunFilesMissing`,
  `ThreeTwentyThousandCharFailuresStayInline` (serialized length under
  `LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)`); `Project_LongErrorMessage_...` and
  `Project_LeavesTheUnprojectedInputRowsIntact...` (`:242`) are updated to the new caps.
- Defaults: lower-risk option on a tie; unlisted behaviour is a RESCOPE.
- Lane: implementer-senior. Effort: S

### Step 8 - RunTest returns the payload alone
- Done: fac39266, a453a223, 896c6a91
- Files: `WorkspaceBuildTestService.cs` (`RunTest`), `RoslynSentinel.Engines.Basic/TestRunHint.cs`,
  `RoslynSentinel.Rendering/TestRunHintRenderer.cs`, `TestRunEngine.cs`; tests `TestRunHintRendererTests.cs`,
  `RunTestTests.cs`, `RunTestRejectedFilterEndToEndTests.cs`, `RoslynSentinel.Tests.Services.Basic/RunTestIncompleteHintTests.cs`.
- Depends on: 1, 6
- Effect: an incomplete run has no `errorData`; `fullResults` and `failuresByTestClass` are gone; incomplete runs get
  failure grouping and the rerun hint; `includeOutput` keeps tails on a clean run.
- Change:
  - `TestRunHintKey.IncompleteRun`: `NextCall` to `Build` with `level=quickBuild`, purpose "to rule out compile errors,
    then retry the test run.". `TestRunHintKey.RejectedFilter`: `NextCall` to `RunTest` with
    `filter=FullyQualifiedName~ClassName` (literal example), purpose "with a corrected filter expression, for example
    FullyQualifiedName~ClassName.". Construct `TestRunHint(key, filter ?? "", scope, scopeName)`; choose by
    `FilterRejected`. Add both to the renderer test's `Cases`.
  - Remove the incomplete early return. `FirstFailureRerunHint` requires `FailedCount > 0` instead of outcome
    `TestsFailed`. Add `ZeroMatchFact` and `AllSkippedFact` only when `RanToCompletion`.
  - Incomplete `Detail` becomes `TestRunEngine.IncompleteDetailPrefix` (`public const`, "Did not complete: ") plus the
    project names; each project keeps its reason. Delete `IsInvalidFilterDetail`.
  - Remove the `Detach("fullResults")` call, `FailuresByTestClass`, `TestClassOf`, `IncompleteRunMessage`.
  - `WithoutTailsWhenClean` for `TestRunResult` applies only when `includeOutput` is false.
  - `// TODO:` at the zero-match `Detail` in `RunAsync`: the same sentence also appears per project and in the hint.
- Write order: remove the test references before deleting `IsInvalidFilterDetail`, `IncompleteRunMessage` and
  `FailuresByTestClass`, so each write compiles.
- Done when: `Build` 0 errors; renderer tests `IncompleteRun_NamesQuickBuild`, `RejectedFilter_NamesRunTest`;
  `RunTestRejectedFilterEndToEndTests` asserts `FilterRejected`, and its rejection-text asserts (`:64-69`) move from
  `result.Detail` to `result.ProjectSummaries[0].Detail`; `RunTestTests`: the fails-to-build case (~:465)
  asserts `ErrorData` null, `ErrorCode` = `ToolErrorCode.TestRunIncomplete` and the prefix plus project names;
  `FailedRun_HasRunFilesAndNoFullResults` replaces the two detach tests (~:370-410); `CleanRun_IncludeOutputKeepsTails`;
  the `FailuresByTestClass` asserts (`:124, :148`) are removed; `RunTestIncompleteHintTests` is deleted in favour of
  the renderer tests; no `IsInvalidFilterDetail` reference remains.
- Defaults: lower-risk option on a tie; unlisted behaviour is a RESCOPE.
- Lane: implementer-senior. Effort: M

### Step 9 - RunTest descriptions
- Done: 3d81c131
- Files: `ToolParams.cs` (`RunTestDescription`), `RoslynSentinel.Tools.Basic/WorkspaceTools.cs` (`summary` parameter
  description, `:268`), both `ToolSurfaceGolden` folders (`_catalog.json` and the per-case `*.txt` hash files).
- Depends on: 4, 8
- Effect: the description names `runFiles` and `detailFile`, and no longer names `failuresByTestClass`, `fullResults`,
  output on failed rows by default, or "summary=true omits it".
- Change: rewrite `RunTestDescription` within 649 characters. `summary`: "true = failed tests named only, no messages
  or stacks." (54 characters, 55 today). Schema headroom is 194 characters (51,691 of 51,885).
- Done when: `Build` 0 errors; `ClaudeLeanSchemaBudgetTests` passes; the dispatcher regenerates the goldens (as in
  Step 4) and runs `scripts/Generate-ArchitectureMap.ps1`; golden and freshness tests pass.
- Defaults: lower-risk option on a tie; the schema budget is not raised; unlisted behaviour is a RESCOPE.
- Lane: implementer-senior. Effort: S

### Step 10 - Closure
- Done: full run and live Build/RunTest checks 2026-12-12; closing commit
- Files: `docs/current/references/reference_tool_response_pipeline.md` (~:150, :172, :299), the roadmap doc,
  `finding_per_area_data_carrier_variants.md` (the two "both slots" rows), `plan_concurrent_runtest_solution_scope.md`,
  `TODO.md`.
- Depends on: 9
- Effect: documentation only.
- Change: full-suite run; after a restart, a live red `Build` and failing `RunTest`; update the docs above. In the
  concurrent plan note: its Step 7 uses the one-slot shape (D5), and its D4 run folder and D26 `resultsDirectory`
  are superseded by this plan's folders and `runFiles` (D35). Fix `TODO.md:9` "drafted". Search for `NotImplementedException`.
- Done when: 0 failing tests; docs updated; plan moved to `closed/`.
- Defaults: unlisted behaviour is a RESCOPE.
- Lane: main session. Effort: S

## Out of scope

- Flake and history reporting and a result query tool; raising `dotnet test` verbosity; parsing a timed-out project's
  partial TRX.
- Saving a Build console log (errors are already structured).

## Risks and open decisions

- Unverified: that `TestMethod@className` is filled for parameterized fixtures; a missing one leaves `ClassName` null.
- Unverified: which toolsets other than `claude-lean`, `eval-lean` and `planstep-runner` expose `ReadFile` beside
  `RunTest`; the paths are still useful to a caller with file tools.

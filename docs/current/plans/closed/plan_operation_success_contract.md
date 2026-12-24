# Plan: `IOperationSuccess` replaces `IOperationResult`, and a red Build or RunTest throws

**Status:** IMPLEMENTED 2026-12-24. The success contract, the ratchets, red Build and RunTest throwing, and the first 18 types. Steps 1-13 done (1 and 4: e3fe0f663; 2: 0d142cca3, e6f549cd7; 3: 0d15644a1; 5: 05e1387d5, CS0618 count 125; 6: 9891a636d; 7: aa3c7f40c; 8: 241334459; 9: 996f2609d, 714057f19; 10: c6bc8ae37; 11: bc992f694; 12: 9914abee9; 13: this docs commit).

**Part of:** [design_result_taxonomy](../../design/design_result_taxonomy.md), stage 3, first of two plans. The second is
[plan_result_root_on_named_dtos](plan_result_root_on_named_dtos.md).

## Problem

`IOperationResult` (`RoslynSentinel.Common/IOperationResult.cs`) declares `Status`, `IsError` and `Code`, so a returned
result can be a failure. 73 production types implement it: 10 always report success, 5 never report an error, 58
compute an error state. Only the wire envelope reads those members through the interface. With design rule 1 (a failure
throws) the members have no purpose below the wire.

## Original intent

Confirmed by the owner 2026-12-24.

- Goal: a returned result means the operation succeeded, a thrown exception means it failed, and the wire layer alone
  sets `isError`.
- Hard requirements:
  - Facts are returned on both paths; no error row, count or summary of a red build or test run is lost.
  - The migration is phased and its progress is a number that can only go down.
- Aims: each slice compiles and can land alone; no big-bang edit of the 73 types.
- Non-goals: converting the results that compute an error, other than Build and RunTest (each area's own stage does
  that); the 35 named types without a root (second plan).
- Parent target: design rules 1 and 2.

## Decision

- 2026-12-24, owner: `Status` and `IsError` leave the result contract. `IsError` is only a wire concern.
- 2026-12-24, owner (Q1): the Build and RunTest engines throw on a red outcome, and the exception carries the typed
  result.
- 2026-12-24, owner (Q4): two plans. This one holds the contract, the throw mechanism and Build/RunTest.
- 2026-12-24, owner: introduce `IOperationSuccess` as the twin of `IOperationError` and move types to it from
  `IOperationResult`, so the migration is phased and measurable. The name was in an earlier draft of
  `proposal_throw_typed_exceptions_not_failure_results.md` and was dropped on 2026-10-21 because wrappers, aggregates and
  the envelope implement the same interface while carrying a failure. Failures now throw, so that reason is gone.
  This replaces the temporary interim interface considered earlier: the old `IOperationResult` is the interim.
- 2026-12-24, owner: marking `IOperationResult` obsolete is the migration tracker. The separate baseline file is dropped.
- 2026-12-24, decided and reported (review round 1): the wire of a red Build or RunTest changes in two more ways. The code
  moves from the top-level `errorCode` to `errorData.errorCode` (the envelope sends it once), and a note that a filter
  appends goes to `errorData.otherData` instead of `successData.otherData`. No fact is lost: the two callers of
  `WithAddedErrorItems` add not-found notes and a selection note, which are text.
- 2026-12-24, Readiness (plan-design): independent review clean at e682e9f84. Two step reviewers and one seams
  reviewer (`explore-tier2`, sonnet), two rounds; every finding applied, anchors exit 0.

## Current design

- `public interface IOperationSuccess : IHasFacts`, with no member of its own and a default empty `Facts`.
- `IOperationResult` stays unchanged, marked `[Obsolete("Use IOperationSuccess")]`, until its last implementer is gone.
- A type moves only when none of its producers returns a failure. No type implements both interfaces.
- Progress: the `[Obsolete]` mark is the tracker; each remaining use is a CS0618 warning with file and line. No new
  baseline file. `OperationResultCodeSweepTests` compares the implementer count with one constant, exactly: a ceiling
  would pass when the assemblies fail to load. Its load check counts implementers of either interface. The four
  `SuccessOnlyTypes` entries migrate, so that list is deleted.
- `IOperationSuccess` sits in the existing `RoslynSentinel.Common.ResultContract` namespace beside `FailureCode` and
  `ResultError`: code kept in `Common` takes a sub-namespace (`CLAUDE.md`). `IOperationResult` and `IOperationError` stay
  where they are.
- Carried result: `SentinelException` gains `public virtual IHasFacts? CarriedResult => null`. `BuildFailedException`
  (`BuildResult Result`) and `TestRunFailedException` (`TestRunResult Result`) sit beside `BuildNotRunException` in
  `Engines.BuildTest` and override it. The outcome-to-code mapping, written twice today (`TestRunResult.Code`,
  `ProjectTestSummary.Code`), moves to `TestRunFailedException`.
- The return-shape classifier accepts both interfaces as the root.
- `SentinelCallToolResult.IsError` reads a payload that is an `IOperationResult`, else the flag the construction site set
  (default true). Production sites use `Ok` or set `IsError = false`, so moved types need no envelope change. A test that
  builds an envelope with a moved payload and no flag now reads as an error and sets the flag.
- Batches: every item runs first. All failed throws, with the result on the exception; some failed returns, with the
  failures in the item rows. A row type is not an operation result and drops the interface.
- Red Build/RunTest: the engine throws with the typed result; the services catch, add their findings and rethrow;
  `GetDiagnostics` catches and embeds the result as data; `TestInstanceLauncher` already converts it to an exception.
- The wire layer puts the carried result in `successData` beside `errorData`, before the marshaller pages it.
  `SubAgentEvalResult` parses `outcome` and `errorCount` out of that payload, so it must stay there.

### Grounded throw path (2026-12-24, investigation; source read, nothing run)

- Two catch points, one shared helper. A bare-payload tool (Build, RunTest) is caught in
  `ErrorRouteAIFunction.InvokeCoreAsync` (`RoslynSentinel.Server.Advanced/ToolSurface/SentinelToolBoundary.cs`); others in
  `ToolCall.RunAsync`, `Run` and `RunPagedAsync` (`RoslynSentinel.Tools.Core/ToolCall.cs`), which service tests also
  use through `TestCall.Run`. A second `SentinelCallToolResult<T>.Fail` factory builds the failed envelope from
  the `ResultError` and the exception, with `CarriedResult` as `SuccessData` when it is a `T`. Both points call it.
- Both points already pass the envelope to the marshaller, and `SequencePager` reads only `successData`, so paging,
  hints and not-found notes need no change. The comment in `CallToolFailureHandler.ToFailureResult` that a typed throw
  skips the marshaller is stale; correct it.
- Throw only from the public `BuildEngine.RunQuickBuildAsync`, `BuildEngine.RunFullBuildAsync` and
  `TestRunEngine.RunAsync`. The internal `RunDotnetBuildAsync` keeps returning, so `TestRunEngine.BuildTargetsAsync` is
  unchanged.
- `TestInstanceLauncher.RebuildAsync`: its `catch (SentinelException)` means "did not run". A
  `catch (BuildFailedException)` goes before it and replaces the `Outcome` check.
- `WorkspaceBuildTestService.RunVerificationBuildAsync` catches `BuildFailedException` and returns its `Result`. Other
  exceptions still propagate (pinned by `RunVerificationBuildAsync_OtherToolException_Propagates`).
- `scripts/build.ps1` fails on any warning outside its baseline, so `[Obsolete]` would break it. It treats CS0618 as
  expected (CLAUDE.md says so) and prints the CS0618 count: that line is the tracker.
- Wire: `errorData` now appears for a red run, and the top-level `errorCode` goes (it is sent only without `errorData`).
  `LoopAssist` and `scripts/Get-NotFoundRecoveryReport.ps1` then read
  `errorData.message` first, so the message leads with the failure and not with a note from `Detail`.
- Existing tests: 7 places call an engine directly and expect red: `BuildScopeFullBuildTests` 2,
  `BuildCascadeFixtureTests`, `TestSolutionFixtureRestoreTests` (its helper), and the helpers of
  `RunTestMsBuildPinStripTests`, `RunTestRejectedFilterEndToEndTests` and `RunTestRerunEndToEndTests`.
  `ExceptionFamilyShapeTests` lists every direct child of `SentinelException`, so the two new ones are added there. 23 go through the tool or service and keep passing
  through the helper, except 4 asserts that `ErrorData` is null (`BuildToolResultShapeTests`, `RunTestTests` x2,
  `BuildDiagnosticsAttributionFindingsTests`) and 12 that read `result.ErrorCode` (`RunTestTests` 11,
  `BuildToolResultShapeTests` 1).
- Hypothesis, proven by test 9: the pager finds `[ResultRecords]` from the runtime payload type when `T` is `object`.

## Tests

New tests. Existing tests that expect a returned red result are converted to `await Assert.ThrowsAsync<...>`, or to a
helper that catches and returns `ex.Result`, in the step that changes their entry point (7 places in engine tests). In
tool tests 16 asserts on `ErrorData` and `ErrorCode` change.

| # | Test (class.method) | Layer | Behaviour | Fixture | Asserts and pass criterion |
| --- | --- | --- | --- | --- | --- |
| 1 | `OperationResultCodeSweepTests.IOperationResultImplementers_MatchTheMigrationCount` | server ratchet | migration progress; no new implementer | reflection | implementer count equals the constant; a lower count also fails, so each slice lowers it |
| 2 | `OperationResultCodeSweepTests.NoType_ImplementsBothResultInterfaces` | server ratchet | a type is migrated or not, never both | reflection | the list of types with both interfaces is empty |
| 3 | `ReturnShapeClassifierTests.Classify_OperationSuccessType_IsRoot` | server ratchet | the ratchets accept the new root | test record | `ReturnShape.Root` |
| 4 | `BuildFailedExceptionTests.QuickBuild_WithCompileError_ThrowsWithTheResult` | engine | a red build throws and loses nothing | in-memory solution, `RunQuickBuildAsync` | `ErrorCode` is `FailureCode.BuildFailed`; `Result.Errors` holds the CS id; `Result.ErrorCount` is 1 |
| 5 | `TestRunFailedExceptionTests.ErrorCode_FollowsTheOutcome` | engine | one outcome-to-code mapping | hand-built `TestRunResult`, one case per red outcome | TestsFailed: `TestRunFailed`; TimedOut and RunError: `TestRunIncomplete`; BuildFailed: `BuildFailed` |
| 5b | `TestRunFailedExceptionTests.CodeFor_EveryOutcome_IsMapped` | engine | a new outcome cannot be forgotten | enum values | null only for `Passed` and `NoTestsMatched` |
| 6 | `BuildVerificationNotRunTests.RunVerificationBuildAsync_RedBuild_ReturnsItAsData` | service | `GetDiagnostics` still answers | none: the static method gets `() => Task.FromException<BuildResult>(new BuildFailedException(red))`, `red` hand-built like `MinimalBuild` | no throw; `Result` is the same instance as `red`; the finding is null |
| 7 | `BuildToolResultShapeTests.RedBuild_PayloadAndErrorData` (renamed `RedBuild_PayloadOnly`) | service | the rethrown exception carries the enriched result and facts | as today: `ManyErrorsSource(1)` | `ErrorData!.ErrorCode` is `BuildFailed`; the existing asserts on `SuccessData` and `Facts` stay |
| 8 | `CallToolFailureFilterTests.ExceptionWithResult_PutsResultAndErrorOnTheWire` | server | payload and error travel together | the class's fixture, a fake tool that throws | `isError` true; `errorData.errorCode` set; `successData.errors` has every row; hints rendered |
| 9 | `ToolResultMarshallerOnModeTests.ExceptionWithLongErrorList_IsPagedByRecord` | server | paging survives a throw | the class's fixture, 500 or more hand-built errors | `largeResult.resultId` set; `returned` below `totalRecords`, which equals the count built |

No new test starts a process. The throw from `TestRunEngine` itself is proven by the converted tests in
`RoslynSentinel.Tests.Tools.Basic.BuildRunTest`, which already run `dotnet test`.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Common.IOperationResult` | exists |
| type | `RoslynSentinel.Common.IOperationError` | exists |
| type | `RoslynSentinel.Common.EngineHints.IHasFacts` | exists |
| type | `RoslynSentinel.Common.ErrorVocabulary.SentinelException` | exists |
| type | `RoslynSentinel.Common.BuildModel.BuildResult` | exists |
| type | `RoslynSentinel.Common.BuildModel.BuildOutcome` | exists |
| type | `RoslynSentinel.Engines.BuildTest.TestRunResult` | exists |
| type | `RoslynSentinel.Engines.BuildTest.ProjectTestSummary` | exists |
| type | `RoslynSentinel.Engines.BuildTest.TestRunOutcome` | exists |
| type | `RoslynSentinel.Engines.BuildTest.BuildNotRunException` | exists |
| type | `RoslynSentinel.Tools.Core.ToolCall` | exists |
| type | `RoslynSentinel.Server.Advanced.ToolSurface.SentinelToolFactory` | exists |
| type | `RoslynSentinel.Tests.Server.ExceptionFamilyShapeTests` | exists |
| type | `RoslynSentinel.Tests.Server.OperationResultCodeSweepTests` | exists |
| type | `RoslynSentinel.Tests.Server.ReturnShapeClassifier` | exists |
| type | `RoslynSentinel.Tests.Server.ReturnShapeClassifierTests` | exists |
| type | `RoslynSentinel.Common.ResultContract.IOperationSuccess` | exists |
| path | `RoslynSentinel.Engines.BuildTest/BuildFailedException.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.BuildTest/TestRunFailedException.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/BuildFailedExceptionTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/TestRunFailedExceptionTests.cs` | absent (new); not git-ignored |
| path | `scripts/build.ps1` | exists |
| path | `RoslynSentinel.Engines.Basic/ConstructorCallSiteFinder.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/SignatureEdit/ChangeSignatureResult.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/NamedArguments/NamedArgumentsEngine.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/SemanticReplaceTypes.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Support/DiagnosticEngine.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Navigation/ImpactReport.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Navigation/InterfaceCoverageResult.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs` | exists |
| path | `RoslynSentinel.Engines.Advanced/CloneDetectionEngine.cs` | exists |
| path | `RoslynSentinel.Engines.Advanced/TypeStructureEngine.cs` | exists |
| path | `RoslynSentinel.Services.Basic/FileEdits/ExternalFileDriftResult.cs` | exists |
| path | `RoslynSentinel.Engines.Core/EditApplication/AppliedChangeSummary.cs` | exists |
| path | `RoslynSentinel.Server.Advanced/ToolSurface/ToolsetModels.cs` | exists |
| snippet | `RoslynSentinel.Tests.Server/ExceptionFamilyShapeTests.cs`: `"BuildNotRunException",` | 1 match |
| snippet | `RoslynSentinel.Tests.Server/ReturnShapeClassifier.cs`: `if (typeof(RoslynSentinel.Common.ResultContract.IOperationSuccess).IsAssignableFrom(type)` | 1 match |
| snippet | `RoslynSentinel.Tools.Core/ToolCall.cs`: `return SentinelCallToolResult<T>.Fail(ToolErrorMapper.ToResultError(ex, ErrorLabel(toolName)));` | 3 matches |
| snippet | `RoslynSentinel.Server.Advanced/ToolSurface/SentinelToolBoundary.cs`: `var envelope = SentinelCallToolResult<object>.Fail(mapper.Map(exception, _toolName));` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs`: `// A typed throw such as a snippet no-match skips the result marshaller, so its not-found notes are added here.` | 1 match |
| snippet | `RoslynSentinel.Engines.BuildTest/TestInstanceLauncher.cs`: `if (data.Outcome != BuildOutcome.Succeeded)` | 1 match |
| snippet | `RoslynSentinel.Engines.BuildTest/BuildEngine.cs`: `return await RunDotnetBuildAsync(` | 1 match |
| snippet | `RoslynSentinel.Engines.BuildTest/TestRunEngine.cs`: `return buildFailure;` | 1 match |
| snippet | `RoslynSentinel.Engines.BuildTest/TestRunEngine.cs`: `var troubledResults = projectResults.Where(p => p.Result.IsError).ToList();` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs`: `run.ProjectSummaries?.All(p => !p.IsError)` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs`: `catch (SentinelException ex) when (ex is BuildNotRunException or BuildGateBusyException)` | 1 match |
| number | `(Select-String -Path docs/known-build-warnings.Advanced.txt,docs/known-build-warnings.Solution.txt -Pattern CS0618).Count` | 0 |
| snippet | `RoslynSentinel.Tools.Core/Envelope/SentinelCallToolResult.cs`: `public string? ErrorCode => ErrorData is null ? Code : null;` | 1 match |
| snippet | `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/RunTestTests.cs`: `Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.` | 11 matches |
| snippet | `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/BuildToolResultShapeTests.cs`: `Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.BuildFailed));` | 1 match |
| snippet | `RoslynSentinel.Tests.Services.Advanced/BatteryTwentyTwoTests.cs`: `Assert.That(report.Status, Is.EqualTo(ResultStatus.Success));` | 3 matches |
| snippet | `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/RepoPathWorktreeTests.cs`: `public async Task Build_FullBuildWithRepoPath_BuildsInTheWorktreeAndReportsItsHeadAsync()` | 1 match |
| tool | `Build.repoPath` | parameter exists |
| tool | `RunTest.environment` | parameter exists |
| tool | `RunTest.filter` | parameter exists |
| tool | `RunTest.scopeName` | parameter exists |
| slice | Step 1: 3 files, 3 edits | within tier D2 |
| slice | Step 2: 3 files, 3 edits | within tier D2 |
| slice | Step 3: 1 file, 1 edit | within tier D2 |
| slice | Step 4: 3 files, 7 edits | within tier D2 |
| slice | Step 5: 2 files, 4 edits | within tier D2 |
| slice | Step 7: 3 files, 5 edits | within tier D2 |
| slice | Step 8: 2 files, 3 edits | within tier D2 |

## Execution rules

Run mode: Batched - 13 steps over production and test projects, five of them for the senior lane.

- All C# through the MCP tools. New files with one `CreateFile` each; several edits to one file in one `batchEdits` call.
- `Build` 0 errors before every commit. One `Build` or `RunTest` at a time. One commit per step.
- Tests: `RunTest(scope: project, scopeName: <project>, filter: ...)` with the filter each step names. Never unfiltered.
  The dispatcher runs them; implementers do not.
- "Test N" in a step is row N of the Tests table. The brief quotes that row (name, fixture, asserts).
- From Step 5 on, CS0618 warnings for `IOperationResult` are expected. Do not suppress them with a pragma or `NoWarn`.
- No step starts before the one above it is committed. Steps 7 to 11 are ordered so that no commit loses a red result:
  the wire can carry it (7), the services rethrow it (9), then the engines throw it (10, 11).
- The running server keeps the old behaviour until it is restarted. Restart after Step 11, before any live check.
- A file that names `IOperationSuccess` gets `using RoslynSentinel.Common.ResultContract;` where it is missing.
- NEW-DTO: none. `IOperationSuccess` is a marker interface; the two exceptions carry existing DTOs.
- ASCII only in comments, docs and messages.
- Overlap: `plan_service_tests_into_service_projects` (APPROVED) moves tests out of `Tests.Server`, and
  `plan_common_phase6c_hub_families_move` (done 2026-12-24) moved `EditApplication` out of `Common`. Either order works: find a
  moved file by type name with `Search(mode: symbol)`. `plan_apply_changes_result_outcome` and
  `plan_otherdata_payload_pruning` are drafts of other sessions; if one runs first, re-read `AppliedChangeSummary` and
  `BuildResult` before editing them. No baseline is pinned.

| Step | Files | Edits | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 3 | 3 | 1 | D2: 3 files, 20 edits | implementer |
| 2 | 3 | 3 | 2 | D2 | implementer |
| 3 | 1 | 1 | 1 | D2 | test-writer |
| 4 | 3 | 7 | 1 | D2 | implementer |
| 5 | 2 | 4 | 1 | D2 | implementer |
| 6 | 18 + 2 baselines | ~45 | 9 | over D2 | implementer-senior |
| 7 | 3 | 5 | 2 | D2 | implementer |
| 8 | 2 | 3 | 1 | D2 | test-writer |
| 9 | 6 | ~26 | 4 | over D2 | implementer-senior |
| 10 | 7 | ~10 | 3 | over D2 | implementer-senior |
| 11 | 4 | ~7 | 2 | over D2 | implementer-senior |
| 12 | 5 | ~20 | 4 | over D2 | implementer-senior |
| 13 | 5 docs | ~8 | 0 | - | main session |

## Steps

### Step 1 - The success interface and the carried result (done, e3fe0f663)

As built, one addition: `IHasFacts.Facts` is `[JsonIgnore]`, because `NoFactsMemberReachableFromWireSchema` now reaches that
interface through `CarriedResult`.

- **Files:** `RoslynSentinel.Common/ResultContract/IOperationSuccess.cs` (new),
  `RoslynSentinel.Common/ErrorVocabulary/SentinelException.cs`, `RoslynSentinel.Common/IOperationError.cs`.
- **Depends on:** nothing. **Effect:** text-neutral.
- **Change:**
  - `IOperationSuccess` in namespace `RoslynSentinel.Common.ResultContract`: `public interface IOperationSuccess : IHasFacts` with only
    the default `IReadOnlyList<IEngineHint> IHasFacts.Facts => [];`. Doc comment: a returned result means the operation
    succeeded; a failure throws an `IOperationError`.
  - `SentinelException`: `[JsonIgnore] public virtual IHasFacts? CarriedResult => null;`. Doc comment: the typed result
    of an operation that ran and failed, so no row or count is lost; null when there is none.
  - `IOperationError`: its doc comment names `IOperationSuccess` as its counterpart instead of `IOperationResult`.
- **Done when:** `Build` 0 errors.
- **Defaults:** `IOperationResult` is not touched here.
- **Lane:** implementer. **Effort:** S.

### Step 2 - The two exceptions

- **Files:** `RoslynSentinel.Engines.BuildTest/BuildFailedException.cs` (new),
  `RoslynSentinel.Engines.BuildTest/TestRunFailedException.cs` (new), `RoslynSentinel.Tests.Server/ExceptionFamilyShapeTests.cs`.
- **Depends on:** Step 1. **Effect:** text-neutral (nothing throws them yet).
- **Change:** both are `public sealed`, derive from `SentinelException`, take the result as the only constructor
  parameter, expose it as `Result`, override `CarriedResult => Result`, and set `Facts = result.Facts` in the constructor.
  - `BuildFailedException(BuildResult result)`: message `$"Build failed with {result.ErrorCount} error(s)."`, followed by a space and
    `result.Detail` when that is not null; `ErrorCode => FailureCode.BuildFailed`.
  - `TestRunFailedException(TestRunResult result)`: message `"{FailedCount} of {TotalCount} tests failed."` for `TestsFailed`,
    `"The build failed; no test ran."` for `BuildFailed`, else `"The test run did not complete."`, followed the same way by
    `Detail`. `ErrorCode => CodeFor(Result.Outcome)!` (the constructor already refused a result that is not red).
  - `public static string? TestRunFailedException.CodeFor(TestRunOutcome outcome)` is the one mapping: `TestsFailed` ->
    `FailureCode.TestRunFailed`; `TimedOut`, `RunError` -> `FailureCode.TestRunIncomplete`; `BuildFailed` ->
    `FailureCode.BuildFailed`; `Passed`, `NoTestsMatched` -> null, which means "not red".
  - `ExceptionFamilyShapeTests.DirectChildNames` gains `"BuildFailedException"` and `"TestRunFailedException"`.
- **Done when:** `Build` 0 errors. Dispatcher: `RoslynSentinel.Tests.Server`, filter `FullyQualifiedName~ExceptionFamilyShapeTests`.
- **Defaults:** a constructor given a result that is not red throws `ArgumentException`.
- **Lane:** implementer. **Effort:** S.

### Step 3 - Test of the outcome mapping

- **Files:** `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/TestRunFailedExceptionTests.cs` (new).
- **Depends on:** Step 2. **Effect:** text-neutral.
- **Change:**
  - Test 5, `ErrorCode_FollowsTheOutcome`, one `[TestCase]` per red outcome: `TestsFailed` gives `FailureCode.TestRunFailed`,
    `TimedOut` and `RunError` give `TestRunIncomplete`, `BuildFailed` gives `BuildFailed`.
  - Test 5b, `CodeFor_EveryOutcome_IsMapped`: loops over `Enum.GetValues<TestRunOutcome>()` and expects null only for `Passed`
    and `NoTestsMatched`.
- **Done when:** `Build` 0 errors. Dispatcher: `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`, filter
  `FullyQualifiedName~TestRunFailedExceptionTests`.
- **Defaults:** `TestRunResult` is built by hand; no process is started.
- **Lane:** test-writer. **Effort:** S.

### Step 4 - The ratchets know both interfaces (done, e3fe0f663; the count is 73 as planned)

- **Files:** `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs`, `RoslynSentinel.Tests.Server/ReturnShapeClassifier.cs`,
  `RoslynSentinel.Tests.Server/ReturnShapeClassifierTests.cs`.
- **Depends on:** Step 1. **Effect:** text-neutral.
- **Change:**
  - `ReturnShapeClassifier.Classify`: a type assignable to `IOperationResult` or `IOperationSuccess` is `ReturnShape.Root`.
  - `OperationResultCodeSweepTests`: a constant `RemainingOperationResultTypes = 73` and test 1,
    `IOperationResultImplementers_MatchTheMigrationCount`, which compares it exactly with the number of implementers and lists
    them in the failure message. Test 2, `NoType_ImplementsBothResultInterfaces`: the list of production types that implement
    `IOperationResult` and `IOperationSuccess` is empty. The `MinimumImplementers` load check of
    the two existing tests counts implementers of either interface.
  - `ReturnShapeClassifierTests`: test 3, `Classify_OperationSuccessType_IsRoot`: a private record that implements
    `IOperationSuccess` gives `ReturnShape.Root`.
- **Done when:** `Build` 0 errors. Dispatcher: `RoslynSentinel.Tests.Server`, filter
  `FullyQualifiedName~OperationResultCodeSweepTests|FullyQualifiedName~ReturnShapeClassifierTests|FullyQualifiedName~LayerReturnShapeRatchetTests`.
- **Defaults:** 73 is a source count. If test 1 reports another number, set the constant to it, report the difference, and
  shift the later targets (58, 55) by the same amount.
- **Lane:** implementer. **Effort:** S.

### Step 5 - Mark the old interface obsolete

- **Files:** `scripts/build.ps1`, `RoslynSentinel.Common/IOperationResult.cs`.
- **Depends on:** Step 1. **Effect:** behaviour-changing for `scripts/build.ps1` only.
- **Change, in this order:**
  - `Invoke-BuildMode` in `scripts/build.ps1`: a diagnostic line with id `CS0618` and severity `warning` goes into its own
    `HashSet[string]` instead of `$current`, so it is neither new nor written to the baseline. After the build it prints
    `CS0618 (obsolete, expected): <count>`. Add one comment: these warnings track migrations (CLAUDE.md, "Deferred issues").
  - `[Obsolete("Use IOperationSuccess")]` on `IOperationResult`. Its doc comment says: a type moves to `IOperationSuccess`
    once none of its producers returns a failure.
- **Done when:** `Build` 0 errors. Dispatcher: `pwsh scripts/build.ps1 -Flavor Solution -Mode Build -Force` prints a CS0618
  count above 0, and no line it lists as NEW contains `CS0618`.
- **Defaults:** the script exits 1 when the stored baseline is stale (it is, INBOX 2026-12-19); that is not this step's
  failure and the baseline is not rewritten. `-Force` stops every RoslynSentinel process outside `RoslynSentinelInstances`,
  so run it when no other session builds or tests. Record the printed count in the run tracker.
- **Lane:** implementer. **Effort:** S.

### Step 6 - Move the 15 types that never report a failure

- **Files:** the 13 files below, plus `RoslynSentinel.Tests.Server/ResultStatusTests.cs`,
  `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs`,
  `RoslynSentinel.Tests.Server/LayerReturnShapeRatchetTests.cs`,
  `RoslynSentinel.Tests.Engines.Advanced/TypeStructureEngineTests.cs` and
  `RoslynSentinel.Tests.Services.Advanced/BatteryTwentyTwoTests.cs`, and the two baselines
  `docs/known-engine-return-shapes.txt` and `docs/known-service-return-shapes.txt` (header text, rewritten by the test).
- **Depends on:** Steps 4, 5. **Effect:** text-neutral on the wire (every removed member was unserialized).
- **Change:** on each type replace `IOperationResult` with `IOperationSuccess` and remove its `IsError`, `Status`, `Code` and
  `Message` members that served the old interface. `Facts`, `OtherData` and every serialized member stay.

  | Type | File |
  | --- | --- |
  | `AddConstructorParameterCascadeResult` | `RoslynSentinel.Engines.Basic/ConstructorCallSiteFinder.cs` |
  | `ChangeSignatureResult` | `RoslynSentinel.Engines.Basic/SignatureEdit/ChangeSignatureResult.cs` |
  | `NamedArgumentsOutcome` | `RoslynSentinel.Engines.Basic/NamedArguments/NamedArgumentsEngine.cs` |
  | `SemanticReplaceOutcome` | `RoslynSentinel.Engines.Basic/SemanticReplaceTypes.cs` |
  | `DiagnosticSummary` | `RoslynSentinel.Engines.Core/Support/DiagnosticEngine.cs` |
  | `ImpactReport` | `RoslynSentinel.Engines.Core/Navigation/ImpactReport.cs` |
  | `InterfaceCoverageResult` | `RoslynSentinel.Engines.Core/Navigation/InterfaceCoverageResult.cs` |
  | `SymbolHoverInfo` | `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs` |
  | `DuplicateHierarchyResult` | `RoslynSentinel.Engines.Advanced/CloneDetectionEngine.cs` |
  | `FormatPreviewResult` | `RoslynSentinel.Engines.Advanced/TypeStructureEngine.cs` |
  | `ExternalFileDriftResult` | `RoslynSentinel.Services.Basic/FileEdits/ExternalFileDriftResult.cs` |
  | `AppliedChangeSummary` (and by inheritance `NamespaceChangeView`, `ChangeSignatureView`) | `RoslynSentinel.Engines.Core/EditApplication/AppliedChangeSummary.cs` |
  | `ToolSurfaceChange` | `RoslynSentinel.Server.Advanced/ToolSurface/ToolsetModels.cs` |

  - `AppliedChangeSummary`: keep the public string `Status` and `Note` (both are sent); remove only the explicit
    `IOperationResult.Status`, `IsError`, `Code` and `Message`.
  - `ResultStatusTests`: the tests of these types drop the `IsError`/`Status`/`Code`/`Message` asserts and keep the
    serialization asserts; rename a test whose name promises a status. A test left without an assert is deleted. Same rule
    for `TypeStructureEngineTests` and the three `report.Status` asserts in `BatteryTwentyTwoTests`. A local declared as
    `IOperationResult` for a moved type becomes the concrete type, and a cast to the interface goes
    (`AssertAppliedSummaryNotError`). Delete `AddConstructorParameterCascadeResult_ComputedStatusMembers_AreJsonIgnored` and
    `AppliedChangeSummary_ComputedStatusMembers_AreJsonIgnored`: they look the removed members up by name, compile, and fail.
  - `LayerReturnShapeRatchetTests`: the rule text in `BaselineFileLines` and in `WordingFor`, and the class comment, name
    `IOperationSuccess`. The dispatcher runs the class once with `environment`
    `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`; only the header lines of the two baselines change.
  - `OperationResultCodeSweepTests`: delete `SuccessOnlyTypes` and its use; `RemainingOperationResultTypes` 73 -> 58.
- **Done when:** `Build` 0 errors. Dispatcher: `RoslynSentinel.Tests.Server`, filter
  `FullyQualifiedName~ResultStatusTests|FullyQualifiedName~OperationResultCodeSweepTests|FullyQualifiedName~LayerReturnShapeRatchetTests|FullyQualifiedName~PayloadWorkspaceVersionTests`;
  `RoslynSentinel.Tests.Engines.Advanced`, filter `FullyQualifiedName~TypeStructureEngineTests`; `RoslynSentinel.Tests.Services.Advanced`, filter
  `FullyQualifiedName~BatteryTwentyTwoTests`.
- **Defaults:** a compile error at a removed member in production code reads the type's own field instead (`Changed`,
  `Note`); in a test, drop the assert. A type whose producer does return a failure stays on `IOperationResult`, is reported,
  and raises the constant by one.
- **Lane:** implementer-senior. **Effort:** M.

### Step 7 - A failed envelope can carry the result

- **Files:** `RoslynSentinel.Tools.Core/Envelope/SentinelCallToolResult.cs`, `RoslynSentinel.Tools.Core/ToolCall.cs`,
  `RoslynSentinel.Server.Advanced/ToolSurface/SentinelToolBoundary.cs`; the dispatcher appends one line to `docs/current/INBOX.md`.
- **Depends on:** Step 1. **Effect:** text-neutral (no thrown exception carries a result yet).
- **Change:**
  - `SentinelCallToolResult<TSuccess>`: a second factory
    `public static SentinelCallToolResult<TSuccess> Fail(ResultError error, Exception exception)`. It returns `Fail(error)`
    with `SuccessData` set to `(exception as SentinelException)?.CarriedResult` when that value is a `TSuccess`.
  - `ToolCall.RunAsync`, `Run`, `RunPagedAsync`: the general `catch (Exception ex)` passes `ex` as the second argument. The
    `ResultErrorException` catches stay.
  - `ErrorRouteAIFunction.InvokeCoreAsync`: passes `exception` as the second argument.
- **Done when:** `Build` 0 errors. Dispatcher: `RoslynSentinel.Tests.Server`, filter
  `FullyQualifiedName~EnvelopeStatusRuleTests|FullyQualifiedName~CallToolFailureFilterTests`.
- **Defaults:** a carried result that is not a `TSuccess` is dropped from the envelope; add
  `// TODO: a carried result of another type is not sent`, with its INBOX line.
- **Lane:** implementer. **Effort:** S.

### Step 8 - Wire tests of the carried result

- **Files:** `RoslynSentinel.Tests.Server/CallToolFailureFilterTests.cs`, `RoslynSentinel.Tests.Server/ToolResultMarshallerOnModeTests.cs`.
- **Depends on:** Steps 2, 7. **Effect:** text-neutral.
- **Change:**
  - Test 8, `CallToolFailureFilterTests.ExceptionWithResult_PutsResultAndErrorOnTheWire`, modelled on
    `ThrowingTool_ThroughTheRealFilterPipeline_ReturnsStructuredFailure`. The probe tool throws `BuildFailedException` with
    three errors and the fact `new BuildHint(BuildHintKey.FixBuildErrors)`. It is registered in the test host as
    `services.AddSingleton<McpServerTool>(sp => SentinelToolFactory.Create(...))` with `Services = sp` in the create options, as
    in `SentinelToolFactoryParityTests.BuildProbeTool`: a tool added with `WithTools<T>()` has no innermost catch, and without
    `Services` that catch rethrows. Asserts: `isError` true, `errorData.errorCode` `BuildFailed`, three rows in
    `successData.errors`, `hints` not empty.
  - Test 9, `ToolResultMarshallerOnModeTests.ExceptionWithLongErrorList_IsPagedByRecord`, modelled on
    `On_BuildResultWithTwoThousandErrors_PagesErrors_AndTheWarningsStayOutsideTheSequence`, with 500
    errors and the envelope from `SentinelCallToolResult<object>.Fail(error, exception)`. Asserts: `largeResult.resultId` is
    set, `returned` is below `totalRecords`, and `totalRecords` equals the count built.
- **Done when:** `Build` 0 errors. Dispatcher: `RoslynSentinel.Tests.Server`, filter
  `FullyQualifiedName~CallToolFailureFilterTests|FullyQualifiedName~ToolResultMarshallerOnModeTests`.
- **Defaults:** if 500 errors fit the budget, raise the count until the page is cut and assert that count. If the page is not cut by record at
  any count, stop and report: the production fix is a RESCOPE, not a test change.
- **Lane:** test-writer. **Effort:** S.

### Step 9 - The Build and RunTest services rethrow a red result

- **Files:** `RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs`, `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs`
  (comment), `RoslynSentinel.Tests.Services.Basic/BuildVerificationNotRunTests.cs`, and in `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`:
  `BuildToolResultShapeTests.cs`, `RunTestTests.cs`, `BuildDiagnosticsAttributionFindingsTests.cs`.
- **Depends on:** Steps 2, 7, 8. **Effect:** behaviour-changing: a red Build or RunTest response gains `errorData` beside
  the unchanged `successData`, and its code moves from the top-level `errorCode` to `errorData.errorCode`.
- **Change:**
  - `Build`: the engine call goes into a `try` whose `catch (BuildFailedException ex)` sets the local result to `ex.Result`.
    The enrichment stays. The last statement throws `new BuildFailedException(payload)` when `payload.Outcome` is
    `BuildOutcome.Failed`, else returns `payload`.
  - `RunTest`: the same with `TestRunFailedException`; red means `TestRunFailedException.CodeFor(payload.Outcome) is not null`.
  - `RunVerificationBuildAsync`: `catch (BuildFailedException ex) { return (ex.Result, null); }` as the first catch, so
    `GetDiagnostics` still returns the red build as data.
  - Replace the two comments that say the payload alone reports the failure, and the comment in
    `CallToolFailureHandler.ToFailureResult`: only an exception that reaches this last filter skips the marshaller.
  - Test 6, and test 7 (the existing `RedBuild_PayloadOnly`, renamed `RedBuild_PayloadAndErrorData`). The 12 asserts on
    `result.ErrorCode` read `result.Code`, which holds before and after. The four `ErrorData, Is.Null` asserts become an assert on `ErrorData!.ErrorCode` (`BuildFailed`;
    `TestRunFailed` in `FailedRun_HasRunFilesAndNoFullResults`).
- **Done when:** `Build` 0 errors. Dispatcher: `RoslynSentinel.Tests.Services.Basic`, filter
  `FullyQualifiedName~BuildVerificationNotRunTests|FullyQualifiedName~BuildToolFactsRouteTests|FullyQualifiedName~SurfaceAwareHintsBuildTestingTests`;
  `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`, filter
  `FullyQualifiedName~BuildToolResultShapeTests|FullyQualifiedName~RunTestTests|FullyQualifiedName~BuildDiagnosticsAttributionFindingsTests`.
- **Defaults:** the engines still return red results here; the new catches run only after Steps 10 and 11. The error message
  is the exception's message, with no added advice: the hints come from `Facts`.
- **Lane:** implementer-senior. **Effort:** M.

### Step 10 - BuildEngine throws on a red build

- **Files:** `RoslynSentinel.Engines.BuildTest/BuildEngine.cs`, `RoslynSentinel.Engines.BuildTest/TestInstanceLauncher.cs`,
  `RoslynSentinel.Engines.BuildTest/BuildNotRunException.cs` (comment), `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/BuildFailedExceptionTests.cs`
  (new), `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/BuildScopeFullBuildTests.cs`,
  `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/BuildCascadeFixtureTests.cs`, `RoslynSentinel.Tests/TestSolutionFixtureRestoreTests.cs`.
- **Depends on:** Step 9. **Effect:** behaviour-changing for library callers; the wire is unchanged from Step 9.
- **Change:**
  - `RunQuickBuildAsync` and `RunFullBuildAsync` pass their final result through one private helper that throws
    `BuildFailedException` when the outcome is `Failed` and returns the result otherwise. `RunDotnetBuildAsync` keeps
    returning: `TestRunEngine` needs its result.
  - `TestInstanceLauncher.RebuildAsync`: a `catch (BuildFailedException ex)` before the `catch (SentinelException ex)` throws
    the existing "The build needed for the test instance failed" `TestInstanceException`, built from `ex.Result`. The
    `data.Outcome` check and the `data` local go: `BuildOutcome` has only `Succeeded` and `Failed`, so nothing else can reach the
    launch. Both changes are in this one commit: apart, a red build would launch.
  - `BuildNotRunException`: its comment names `BuildFailedException` for a build that ran and failed.
  - Test 4. `FullBuild_SolutionScope_FailsBecauseOfBadProject`, `FullBuild_ProjectScopeBad_Fails` and
    `FullBuild_UpstreamProjectFails_DownstreamProjectsReportNoErrors` use
    `(await Assert.ThrowsAsync<BuildFailedException>(...)).Result` and keep their other asserts.
    `TestSolutionFixtureRestoreTests.RunSolutionQuickBuildAsync` catches `BuildFailedException` and returns `ex.Result`.
- **Done when:** `Build` 0 errors. Dispatcher: `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`, filter
  `FullyQualifiedName~BuildFailedExceptionTests|FullyQualifiedName~BuildScopeFullBuildTests|FullyQualifiedName~BuildCascadeFixtureTests|FullyQualifiedName~BuildEngineTests|FullyQualifiedName~BuildIsolationTests|FullyQualifiedName~BuildToolResultShapeTests|FullyQualifiedName~TestInstanceLauncherTests`;
  `RoslynSentinel.Tests`, filter `FullyQualifiedName~TestSolutionFixtureRestoreTests`; `RoslynSentinel.Tests.Services.Basic`,
  filter `FullyQualifiedName~BuildToolFactsRouteTests|FullyQualifiedName~SurfaceAwareHintsBuildTestingTests|FullyQualifiedName~BuildVerificationNotRunTests`.
- **Defaults:** the build gate lease is released before the throw leaves `RunFullBuildAsync` (its `using` does that).
- **Lane:** implementer-senior. **Effort:** M.

### Step 11 - TestRunEngine throws on a red run

- **Files:** `RoslynSentinel.Engines.BuildTest/TestRunEngine.cs`, and in `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`:
  `RunTestMsBuildPinStripTests.cs`, `RunTestRejectedFilterEndToEndTests.cs`, `RunTestRerunEndToEndTests.cs`.
- **Depends on:** Step 9. **Effect:** behaviour-changing for library callers; the wire is unchanged from Step 9.
- **Change:**
  - `RunAsync`: `return buildFailure;` becomes `throw new TestRunFailedException(buildFailure);`. The final result goes to a
    local and is thrown when `TestRunFailedException.CodeFor(outcome) is not null`, else returned. The run files are saved
    before the throw, as today before the return.
  - `troubledResults` filters with `TestRunFailedException.CodeFor(p.Result.Outcome) is not null` instead of `IsError`.
  - Tests: `RunAsync_WithTheSameBreakingPinsInTheCallerEnvironment_FailsTheBuild` and
    `RunAsync_MalformedFilterRejectedByTheNUnitAdapter_ReportsTheRejectedFilterWithoutAStackTrace` wrap their helper call in
    `await Assert.ThrowsAsync<TestRunFailedException>(...)` and keep their asserts on `ex.Result`. Their helpers stay as they are;
    the other test of each class expects green. In `RunTestRerunEndToEndTests` the helper `RunAsync` becomes `async`, catches
    `TestRunFailedException` and returns `ex.Result`.
- **Done when:** `Build` 0 errors. Dispatcher: `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`, filter
  `FullyQualifiedName~RunTestMsBuildPinStripTests|FullyQualifiedName~RunTestRejectedFilterEndToEndTests|FullyQualifiedName~RunTestRerunEndToEndTests|FullyQualifiedName~RunTestTests|FullyQualifiedName~TestRunEngineTrxOutputTests`.
- **Defaults:** cancellation keeps throwing `OperationCanceledException`.
- **Lane:** implementer-senior. **Effort:** M.

### Step 12 - The run types leave the old interface

- **Files:** `RoslynSentinel.Common/BuildModel/BuildResult.cs`, `RoslynSentinel.Engines.BuildTest/TestRunEngine.cs`,
  `RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs`, `RoslynSentinel.Tests.Server/ResultStatusTests.cs`,
  `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs`.
- **Depends on:** Steps 3, 6, 10, 11. **Effect:** text-neutral on the wire (the removed members are unserialized).
- **Change:**
  - `BuildResult` and `TestRunResult` implement `IOperationSuccess`. `ProjectTestSummary` is a row and implements neither.
    All three lose `IsError`, `Status`, `Code` and `Message`. `RanToCompletion`, `FilterRejected` and `Facts` stay.
  - `WorkspaceBuildTestService.WithoutTailsWhenClean`: `!p.IsError` becomes
    `TestRunFailedException.CodeFor(p.Outcome) is null`.
  - `ResultStatusTests`: delete the `ProjectTestSummary_*` status tests, the `TestRunResult_*` status and message tests and
    `TestRunTypes_ComputedStatusMembers_AreJsonIgnored`; Step 3 covers the mapping. Keep the serialization asserts of
    `BuildResult_OutcomeDrivesStatus_AndSerializationHasNoStatusFields` and the `RanToCompletion` assert of
    `TestRunResult_EveryOutcome_MapsToIsErrorCodeStatusAndCompletion`, both under a name that fits.
  - Lower `RemainingOperationResultTypes` by 3 (58 -> 55 as planned).
- **Done when:** `Build` 0 errors; `Search(mode: text, query: "NotImplementedException")` over the files of Steps 1 to 12
  finds no stub of this plan. Dispatcher: `RoslynSentinel.Tests.Server`, filter
  `FullyQualifiedName~ResultStatusTests|FullyQualifiedName~OperationResultCodeSweepTests|FullyQualifiedName~LayerReturnShapeRatchetTests|FullyQualifiedName~EnvelopeStatusRuleTests`;
  `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`, filter
  `FullyQualifiedName~TestRunFailedExceptionTests|FullyQualifiedName~RunTestTests|FullyQualifiedName~BuildToolResultShapeTests`.
- **Defaults:** a remaining reader of a removed member reads `Outcome`.
- **Lane:** implementer-senior. **Effort:** M.

### Step 13 - Docs and live check

- **Files:** `docs/current/design/design_result_taxonomy.md`, `.claude/skills/dto-conventions/SKILL.md`,
  `docs/current/references/reference_tool_response_pipeline.md`, `docs/current/references/reference_common_family_map.md`,
  `docs/current/proposals/proposal_throw_typed_exceptions_not_failure_results.md`.
- **Depends on:** Step 12. **Effect:** text-neutral.
- **Change:**
  - Design doc: the root contract is `IOperationSuccess`; `IOperationResult` is the obsolete interim. Rule 1: returned means
    succeeded; a red Run throws and carries its result. The rejected alternative on moving status off the root is marked
    reversed 2026-12-24. Open item 3 is closed. Stage 3 progress row updated. Edit these places too: Decision item 1, the
    "Root contract" code block, the Run row of "Kinds" and its diagram ("Status says whether the run passed"), the bullet "Only
    a Run result reports its own failure", and the `ProposedChange` sample (it implements `IOperationSuccess` and has no
    `Status`). Add the batch rule: every item runs first; all failed throws with the result on the exception, some failed
    returns with the failures in the item rows.
  - `dto-conventions` section 4 and the pipeline doc (`isError`, `OperationResultCodeSweepTests`): the new contract, and
    that a failed response may carry `successData`.
  - Family map: a row for `ResultContract/IOperationSuccess.cs`. Proposal section 6 and question 6a: superseded, with a link to this plan.
  - After a server restart: `Build(level: fullBuildThrowaway, scope: project, scopeName: RoslynSentinel.Common, repoPath:
    <worktree>)` on a throwaway worktree with a compile error in `RoslynSentinel.Common` returns `isError: true`,
    `errorData.errorCode` `BuildFailed` and the rows in `successData.errors`. `quickBuild` refuses `repoPath`. The route is
    pinned by `RepoPathWorktreeTests.Build_FullBuildWithRepoPath_BuildsInTheWorktreeAndReportsItsHeadAsync`.
- **Done when:** the files say so; the live response is quoted in the run tracker.
- **Defaults:** the live check runs under the scratch root, never in the repo.
- **Lane:** main session. **Effort:** S.

## Out of scope

See the non-goals in "Original intent".

## Risks and open decisions

None open.

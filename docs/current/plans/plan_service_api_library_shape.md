# Plan: service methods read as a library API, without tool names or the tool-call reason

**Status:** APPROVED 2026-12-26. 13 steps; starts after `plan_declared_result_types` is implemented.

**Part of:** [plan_roadmap_layering_and_project_splits](plan_roadmap_layering_and_project_splits.md), "Target state" (the engines and services are a library).

## Problem

Gap 1 of [finding_architecture_initiatives_progress_and_gaps](../findings/finding_architecture_initiatives_progress_and_gaps.md):
the layers and dependencies let any .NET app use `Services.*`, but the methods still read as tool calls. First look at source
(text-search counts, 2026-12-25): 63 methods in 14 files end in `Tool` (47 in `Services.Advanced`, 16 in `Services.Basic`);
`ToolCallReason` is a parameter at 117 places in 30 files.

## Original intent

Confirmed by the owner 2026-12-26.

- Goal: a .NET caller can use `Services.*` without meeting tool concepts: no `Tool` in method names, no `ToolCallReason` parameter.
- Hard requirements: tool names, parameters (including `reason`) and responses do not change because of the renames; a ratchet
  test holds both counts at zero.
- Non-goals: `[ToolOption]` (owner decision 2026-12-25, `closed/plan_common_phase6e_rest_of_common.md`), string paths and the other parameter
  shapes, splitting services.
- It worked when: both counts are zero, except a use the owner approves, and the tests pass.
- Why: the service API was never in a plan's scope; each plan listed it as somebody else's.
- Parent target: "nothing at or below `Services.*` knows about MCP, tools, tool parameters, hints or the JSON on the wire".

## Decision

- 2026-12-26, owner (question 1): the intent above is right.
- 2026-12-26, owner (question 3): [plan_declared_result_types](plan_declared_result_types.md) is amended so that the methods it splits are created
  without `reason` and without `Tool`; this plan runs after it and does the rest. Why: about 700 test calls are converted once, not twice.
- 2026-12-26, owner (question 2): every `Services.Advanced` method of the return-shape baseline returns a record that implements `IOperationSuccess`, and a method
  with several result shapes is split into one method per result; the MCP tools stay whole. Why: a library caller sees exactly what a method returns, and the
  test calls change anyway when `reason` and `Tool` go. Exception: `GenerateHttpClient`, `InterpolateStringSafe` and the call tree of `GetCallGraph` wait for
  stage 6 of the result taxonomy, because they return `DocumentEditResult`, which that stage redesigns.
- 2026-12-26, scope behind that answer (explore-tier2 over the 36 baseline lines; call counts semantic, nothing built):
  - 6 return `AppliedChangeSummary` only; 15 return one record without the root; 9 return a bare string, list or tuple; 6 return several shapes, all
    chosen by a parameter (`SyncInterface`, `ScanAsyncMigrationCandidates`, `GetCallGraph`, `AnalyzeMethod`, `GetPublicApiSurface`, `RunScanDetector`).
  - All 36: 19 records gain the root, 1 moves off `IOperationResult` (`VariableLifetimeReport`), 12 new records, 12 responses change; with the exception about 9 change.
  - The split: 6 methods become 17, 72 test calls, 4 services and their 4 tool files.
- 2026-12-26, agreed with the session that designs gap 2 ([plan_failure_and_tool_name_ratchets](plan_failure_and_tool_name_ratchets.md)): this plan's ratchet covers member
  names and the `ToolCallReason` parameter in `Services.*`; that plan covers returned failures and tool names in message text. Its baselines are keyed by file, so
  renames do not shift them. A step that moves a counted site to another file, or changes the number of sites, refreshes them in the same commit. It leaves
  `ServiceToolNameRatchetTests` and `EngineToolNameRatchetTests` as they are, and moves the private `UpdateEnvVar` of `LayerReturnShapeRatchetTests` to `RatchetBaselineFile`.
- 2026-12-26, grounding (explore-tier2; full report: `<scratch root>\plan_design_service_api_library_shape\grounding.md`; not re-verified by the main session):
  - 63 `...Tool` methods; 115 `ToolCallReason` parameters (113 public, 2 private) in 29 files, plus a local in `SearchRetryProbe`. 106 ignore the value, 7 only
    forward it, 2 log it (`SubAgentService`, `SubAgentEvalService`). The edit attribution ledger, the write path and the rendering read the reason from the call
    arguments, never from a service parameter.
  - About 2,400 test calls pass a reason: 588 on methods that `plan_declared_result_types` splits (semantic), about 1,790 on the rest (mostly text counts).
  - No suffix-free name collides, except that `Git` equals a namespace segment. No reflection or script uses a service method name.
  - A rename also touches 44 lines of `docs/known-service-return-shapes.txt` (its refresh refuses new lines, so by hand) and a key in `BareFileWriteRatchetTests`.
  - `plan_declared_result_types` needs more than the reason amendment: `GetDiagnostics` (its Step 9) is being folded into `Build` by the overnight run, and
    its Step 16 creates the documentation methods with `ToolCallReason`.
- 2026-12-26, decided and reported (questions 6 to 9):
  - Question 6, names: the suffix goes. A name that is then not a verb gets one: `RunGitOperation`, `RunGitRemoteOperation`, `EditNamedArguments`,
    `ReplaceSemantically`, `ConvertEventHandlersToAsync`, `RunAsyncifyLoop`.
  - Question 7: `ToolCallReason` moves to `Tools.Core` as the last step, once no service uses it, because it is a tool parameter type.
  - Question 8: the two SubAgent log lines no longer hold the reason; the service does not read it from the call context instead, because nothing below the
    tools reads state from above.
  - Question 9: the zero check also covers private methods. `ToolErrorMapper` (gap 4 of the finding) and tool names in constants and `toolName` parameters stay out.
- 2026-12-26, probe (questions 4 and 5; throwaway worktree of 443d30814, private server; scripts, inputs and `calls.jsonl` in
  `<scratch root>\plan_design_service_api_library_shape\`):
  - Question 4: the extended copy of `emit` drops `reason` whatever its value (`"drop": {"reason": "*"}`). `UsingDirective` 7 of 8 test calls, `SummaryComment` 15 of 16,
    `AnalyzerRules` 14 of 14; named, positional, constant and lambda calls. The two left pass `autoStage: false`. Builds 0 errors, 161 tests pass.
    The original `emit` silently drops `autoStage: false`, which `plan_declared_result_types` calls hand work; the copy fixes that.
  - Question 5: `ChangeSignature(parameters: [{originalIndex: 1}, ...], oldSignature: "remove")`, about 18 s per method whatever the number of calls (up to 202
    references), then `RenameSymbol`, about 10 s. Ten signature changes and two renames; full build 0 errors, no new warnings, 713 tests pass. About 40 minutes of tool time for
    all methods (estimate). Positional or constant reasons in test calls did not occur in this sample.
  - Preparation this route needs: restore and `LoadSolution(forceReload: true)` in a new worktree (references are incomplete before that); no `//` comments in the
    parameter list; forwarders after the method they forward to; the cycle `MoveMemberTool` / `MoveMemberWithForwardingAsync` broken by hand first.
- 2026-12-26, decided and reported (after reading `ReturnShapeClassifier`, rule 5: a type with the root `IOperationResult` passes the ratchet):
  - `GenerateHttpClient`, `InterpolateStringSafe` and the call tree declare `DocumentEditResult`, the type they return today. The response stays, and stage 6 still owns
    the redesign. So the `Services.Advanced` part of the return-shape baseline gets empty.
  - `PreviewMoveFileToNamespaceFolder` returns `ProjectEditResult` instead of its JSON text, so it needs no new record.
  - Declared results come before the renames: then no baseline line holds a `...Tool` name any more.
  - Once `ToolCallReason` is in `Tools.Core`, no service can name it, because the project reference direction is already ratcheted. Only the name rule needs a new test.
- 2026-12-26, owner (question 10, approved exception to rule 2 of the result taxonomy): the tool methods `SyncInterface`, `ScanAsyncMigrationCandidates`, `AnalyzeMethod`,
  `GetPublicApiSurface` and `RunScanDetector` declare `Task<IOperationSuccess>`, with a `// TODO:` that names the union follow-up, as `plan_declared_result_types` does. Why:
  each tool still covers several result types. `GetCallGraph` keeps `Task<object>` until stage 6, because `DocumentEditResult` has the other root.
- 2026-12-26, step facts (explore-tier2 at af81ca60b; text-search counts unless stated) and what follows from them:
  - `BuildUpliftDirective` and `ClassifyUpliftSkipReason` become `internal`, and `RoslynSentinel.Services.Advanced.csproj` shows its internals to
    `RoslynSentinel.Tests.Services.Advanced`. Only that test project calls them from outside, so they need no new record.
  - Only three detectors of `RunScanDetector` give something other than a list, and none of them has a disabled-rules note.
  - `VerifyInterfaceCoverage` takes no file path. Today `verify` refuses a bad `filePath` that it never uses; that refusal goes.
  - The text return in the call-tree branch cannot be reached (`GenerateCallTreeAsync` always returns `Modified`) and is deleted.
  - About 35 service parameter lists hold commented-out parameters (`// RequestContext...`, `// ... autoStage`). They are dead and go first.
  - The name rule is a syntax scan in `Tests.Ratchets`, because `LayerOperationScan` does not see private methods or other class names.
- 2026-12-26, decided and reported: both tool defects the probe found are fixed on master (255a0e87a, c47c16d25). [plan_declared_result_types](plan_declared_result_types.md) is amended as question 3 decided;
  its `GetDiagnostics` part is out.
- 2026-12-26, review panel round 1 at 125b56a44 (AV, CP, TL, PC, RS; no owner question). Fixed in the plan, with what it changes in the entries above:
  - `PreviewMoveFileToNamespaceFolder` gets its own record after all: `ProjectEditResult` reports "already in the right folder" as an error, and today that is a success (PC-1, PC-7).
  - `ResetAsyncifyMutationBreaker` returns the existing `BreakerStatusReport` instead of a new record with a fixed sentence (RS-1).
  - A missing-value check that names a tool parameter (`className is required when action=implement.`) moves to the tool with its text; the service parameter is then not nullable (PC-53).
  - `ScanNamespacePathMismatches` and `ScanDuplicateBlocksInHierarchy` take no path. Today a path that they never use is checked first; that refusal goes, as for `VerifyInterfaceCoverage` (CP-1, PC-56).
  - The split makes 18 methods out of 6, not 17 (AV-2). Tests for the tool dispatch, the new outputs and the new refusal are added (PC-4, PC-5, PC-6, PC-51, PC-52, PC-54, PC-55); the ratchet baselines are
    named per step (PC-2, PC-3); step fields, order and docs are completed (AV-1, AV-3, AV-4, CP-2, PC-8, PC-9, PC-57 to PC-60).
  - PC-10 needs nothing: the constructor-injection cleanup is on master (0255ebf1d). `refs` rows are left out: the panel's build counted the calls of Steps 7 to 9 (29, 24, 19), and the script counts those of Steps 10 and 11.
  - Simplest alternative, not chosen: declare only the types returned today and strip `reason` and `Tool`. It leaves 6 methods on `object` and 9 on bare values, which question 2 rules out.
- 2026-12-26, review panel round 2 at a0b052c35 (AV, CP, PC, RS; no blocker): the round 1 fixes hold. Fixed: the new service tests go into existing classes and the tool tests use
  `TestToolsAdvanced` (RS-2 to RS-4, CP-3); row 6 tells `implement` from `sync` (PC-61); one more dropped refusal is listed (PC-56); the tool name `ResetMutationBreaker` (PC-12). PC-11 is question 11.
- 2026-12-26, owner (question 11): if the new type of `GenerateCallTreeAsync` implements `IOperationSuccess`, the `GetCallGraph` tool joins the question 10 exception: `Task<IOperationSuccess>` with the
  same `// TODO:`. Why: it then covers three success types like the other five, and its last `object` return goes.
- 2026-12-26, the call tree has its own type now (master 23d87e3db, faa19a9e4, 6eb2e4f60, 775fa4771; checked in source): `GenerateCallTreeAsync` returns `CallTreeResult(FilePath, Tree)`, which implements `IOperationSuccess`.
  So question 11 applies: `GetCallTree` returns `CallTreeResult`, and only `GenerateHttpClient` and `InterpolateStringSafe` still wait for stage 6. This replaces what the entries above say about the call tree.
  The Step 2 counts hold (19 types in 16 files, 15 engine baseline lines).
- 2026-12-26, Readiness (plan-design): independent review clean at 4d450fa66 (review panel, 2 rounds, last at a0b052c35; anchors 42 MATCH, 1 SKIP, the probe row; the call-tree change after round 2 was checked in source).

## Current design

- **Built, in this order:** the success root on the `Services.Advanced` records and exact types; new records for the bare results; the six splits; `reason` removed from
  every service method; the suffix removed; `ToolCallReason` moved to `Tools.Core`; one test that no `Services.*` method name ends in `Tool`.
- **Split methods:** `ImplementInterface`, `SyncInterface`, `VerifyInterfaceCoverage`; `ScanAsyncMigrationCandidates`, `SummarizeAsyncMigrationCandidates`; `GetCallGraph`,
  `GetReverseCallGraph`, `GetCallTree`; `AnalyzeControlFlow`, `AnalyzeDataFlow`, `AnalyzePathCoverage`, `FindUnreachableCode`; `GetPublicApiSurface`, `CapturePublicApiBaseline`;
  `RunScanDetector`, `ScanStackOverflowRisks`, `ScanNamespacePathMismatches`, `ScanDuplicateBlocksInHierarchy`.
- **Output changes (9):** an object instead of a bare list or string: `ResetMutationBreaker` (the breaker status after the reset), `GenerateDefaultConfigJson`, `GetDiRegistrations`, `DescribeScanDetectors`,
  `ScanBreakingChanges`, `ScanDuplicateBlocksInClass`, `PreviewMoveFileToNamespaceFolder`, `AnalyzeMethod` (unreachable code), `GetPublicApiSurface` (`persistBaseline`).
- **Amendment of `plan_declared_result_types`:** split methods without `reason` and `Tool`; the extended `emit`; its `GetDiagnostics` part goes (folded into `Build`, 19bdc0c61).
- **Left out:** `[ToolOption]`, `ToolErrorMapper`, tool names in constants and `toolName` parameters, the redesign of `DocumentEditResult`.

## Tests

Main proof: the ratchets and the converted tests, which keep their asserts. A new test exists only where behaviour is new.

| # | Test (class.method) | Layer | Behaviour | Fixture | Asserts and pass criterion |
| --- | --- | --- | --- | --- | --- |
| 1 | `LayerReturnShapeRatchetTests`, `ToolReturnShapeRatchetTests` (existing) | server ratchet | the `Services.Advanced` lines and the engine lines of Step 2 are gone | reflection | pass after each rewrite; the diff removes exactly the lines of the step's methods |
| 2 | `OperationResultCodeSweepTests`, `OperationResultFactsTests` (existing) | server ratchet | no record has both roots | reflection | pass; `RemainingOperationResultTypes` drops by one in Step 3 |
| 3 | converted service tests of every changed method | service | same behaviour through the new signature | as today | asserts unchanged, except where a step names a changed output |
| 4 | `AmbiguousNameTargetToolTests` (existing case for a line out of range) | service | `TraceVariableLifetime` refuses with the outline fact | as today | `InvalidArgument` and a `SourceOutlineHint` in `Facts` |
| 5 | `ScanDetectorRuleMapTests`, `BatteryNineteenTests`, `BatteryTwentyTwoTests` (converted) | service | the bare results are records | as today | typed properties; no cast to `string`, no JSON array |
| 6 | `SplitToolDispatchTests` (new, in `RoslynSentinel.Tests.Tools.Advanced`) | tool | the selector picks the right service method; an unknown value and a missing name are refused | `InMemoryWorkspace`, the tool classes from `TestToolsAdvanced` | one `[TestCase]` per selector value (`detector`: the three split ones and one list detector): the result type; `SyncInterface`: `implement` changes only the class file, `sync` only the interface file; `InvalidArgument` for the refusals |
| 7 | `ServiceMethodNameRatchetTests.NoServiceMethodNameEndsInTool` (new) | source ratchet | no method or local function in `Services.*` ends in `Tool` | `RepoSourceScan` | the list of offenders is empty |
| 8 | `ServiceMethodNameRatchetTests.Scanner_FindsPrivateMethodsAndLocalFunctions` (new) | source ratchet | the scan sees what it claims | parsed text | both offenders found, a comment and a `ToolCallHint` use are not |
| 9 | `ServiceMethodNameRatchetTests.NoServiceSourceNamesToolCallReason` (new) | source ratchet | no identifier `ToolCallReason` in `Services.*` | `RepoSourceScan` | the list of offenders is empty (over 100 before Step 10) |
| 10 | `VariableTraceEngineTests.LineOutOfRange_Throws` (new) | engine | the engine throws instead of returning a failed report | the class's workspace | `InvalidArgumentException` with a `SourceOutlineHint` whose purpose is `LocateLines` |
| 11 | `AsyncifyToolsTests.Reset_ReturnsTheClosedBreaker`; `BatteryTwentyTwoTests.ScanBreakingChanges_ReturnsChanges`, `BatteryTwentyTwoTests.ScanDuplicateBlocksInClass_ReturnsGroups` (new) | service | the three changed outputs no test covers today | the workspace of each class | `Open` false and `DirectiveKind.Proceed`; one removed member in `Changes`; one group in `Groups` |
| 12 | `BatteryTwentyTwoTests`: `FindUnreachableCode_ReturnsStatements`, `CapturePublicApiBaseline_ReturnsMembers`; `ScanToolsFailureTests.RunScanDetector_SplitDetectorId_IsRefused` (new) | service | the two new shapes of Step 8 and its one new refusal | the workspace of each class | the statement and the member are in the list; `InvalidArgument` per id |
| 13 | `ExceptionCodeUseRatchetTests` (existing) | source ratchet | the `FailureCode.Exception` use moves to another file | source scan | pass; total unchanged |

No out-of-process test is added.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Common.CallContext.ToolCallReason` | exists |
| type | `RoslynSentinel.Common.ResultContract.IOperationSuccess` | exists |
| type | `RoslynSentinel.Common.EngineHints.SourceOutlineHint` | exists |
| type | `RoslynSentinel.Engines.Advanced.DuplicateHierarchyResult` | exists |
| type | `RoslynSentinel.Engines.Core.EditApplication.ProjectEditResult` | exists |
| path | `docs/known-service-return-shapes.txt` | exists |
| path | `docs/known-untyped-tool-returns.txt` | exists |
| path | `RoslynSentinel.Tests.Ratchets/ServiceMethodNameRatchetTests.cs` | absent (new) |
| path | `RoslynSentinel.Tools.Core/CallContext/ToolCallReason.cs` | absent (new) |
| path | `docs/known-engine-return-shapes.txt` | exists |
| path | `docs/known-exception-code-uses.txt` | exists |
| path | `RoslynSentinel.Services.Advanced/Analysis/IntelligenceService.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/Analysis/QualityService.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/Generation/GenerationService.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/Refactoring/AdvancedRefactoringService.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/Scan/ScanService.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/Scan/ScanDescriptor.cs` | exists |
| path | `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs` | exists |
| path | `RoslynSentinel.Services.Basic/Refactoring/DeclarationService.cs` | exists |
| path | `RoslynSentinel.Services.SubAgent/SubAgentService.cs` | exists |
| path | `RoslynSentinel.Services.SubAgent/SubAgentEvalService.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/BareFileWriteRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/RepoSourceScan.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/ServiceToolNameRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Server/ResultStatusTests.cs` | exists |
| path | `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs` | exists |
| path | `RoslynSentinel.Tests.Services.Advanced/SentinelAsyncifyToolsTests.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Advanced/SplitToolDispatchTests.cs` | absent (new) |
| path | `RoslynSentinel.Tests.Services.Advanced/BatteryTwentyTwoTests.cs` | exists |
| path | `RoslynSentinel.Tests.Services.Advanced/ScanToolsFailureTests.cs` | exists |
| path | `RoslynSentinel.Tests.Support.Advanced/TestToolsAdvanced.cs` | exists |
| type | `RoslynSentinel.Common.CallGuards.BreakerStatusReport` | exists |
| type | `RoslynSentinel.Engines.Advanced.Data.CallTreeResult` | exists |
| path | `RoslynSentinel.Engines.Modernization/PatternConversionAnalysisEngine.cs` | exists |
| type | `RoslynSentinel.Engines.Core.Navigation.VariableLifetimeReport` | exists |
| snippet | `RoslynSentinel.Services.Advanced/Scan/ScanDescriptor.cs`: `internal sealed record ScanDescriptor(` | 1 match |
| tool | `ChangeSignature.oldSignature` | parameter exists |
| tool | `RenameSymbol.newName` | parameter exists |
| slice | Step 1: 10 files, 1 operation | within tier S3 |
| slice | Step 2: 16 files, 1 operation | within tier S3 |
| slice | Step 6: 2 files, 3 edits | within tier D2 |
| probe | `ChangeSignature`, `RenameSymbol`, extended `emit` | probe record: Decision 2026-12-26 (questions 4 and 5) |

## Execution rules

Run mode: Batched - 13 steps over the Common, engine, service, tool and server projects.

- **Start condition:** [plan_declared_result_types](plan_declared_result_types.md) is IMPLEMENTED (its Steps 1, 2 and 10 to 17 are prerequisites). The running server
  holds 255a0e87a (`//` comments in `ChangeSignature`) and c47c16d25 (restore before the startup load). Run `scripts/Verify-PlanAnchors.ps1` first.
- All C# through the MCP tools. `Build` 0 errors before every commit. One `Build` or `RunTest` at a time. One commit per step (Steps 10 and 11: one per service project).
- Tests: `RunTest(scope: project, scopeName: <project>, filter: <the test classes that call the step's methods>)`, run by the dispatcher. Never unfiltered.
- "**Rewrite the baselines**" and "**Convert the calls**" are defined in the Execution rules of `plan_declared_result_types`. The emitter is the extended copy
  `<scratch root>\plan_design_service_api_library_shape\emit`; its map has `"drop": {"reason": "*"}`. It reads `bin/`, so run `Build(level: "fullBuild")` before it.
- In a new worktree: restore, then `LoadSolution(forceReload: true)`, before the first signature change or rename.
- New records implement `IOperationSuccess`, are sealed, and hold `IReadOnlyList<T>` for lists. Each creating call carries the `NEW-DTO:` block of its step.
- A tool method over a split service declares `Task<IOperationSuccess>` and carries `// TODO: declare a union of its result types once the solution targets C# 15`.
- **A check that names a tool parameter** moves to the tool method with its text, and the service parameter it guarded is not nullable. A service test of a moved check moves to
  `SplitToolDispatchTests` and calls the tool, with the same asserts.
- A step that changes a tool description or result regenerates the tool goldens and runs the tests that `reference_autonomous_run_conventions.md`, "Which tests to run",
  names for it. None of the changed tools is in the claude-lean toolset, so its schema budget does not change. One description changes
  (Step 8, 17 characters more).

| Step | Files | Test calls | Lane | Effort |
| --- | --- | --- | --- | --- |
| 1 | 10 services | 0 | implementer-sweep | S |
| 2 | 16 record files | 0 | implementer-sweep | S |
| 3 | 3 production, 4 test, 1 baseline | 6 | implementer-senior | S |
| 4 | 4 services, 5 tool classes, 1 new record, tests | about 60, mostly unchanged | implementer-senior | M |
| 5 | 4 services, 4 tool classes, 4 new records, tests | about 10 | implementer-senior | M |
| 6 | `AsyncifyService`, one csproj | 0 | implementer | S |
| 7 | 2 services, 2 tool classes, tests | 29 | implementer-senior | M |
| 8 | `ScanService`, `ScanTools`, 2 new records, tests | 24 | implementer-senior | M |
| 9 | `AsyncifyService`, `AsyncifyTools`, tests | 19 | implementer-senior | M |
| 10 | all service projects and their tests | about 1,700 | dispatcher, run-playbook | L |
| 11 | all service projects and their tests | about 860 | dispatcher, run-playbook | M |
| 12 | `ToolCallReason`, its users, one new test file | 0 | implementer-senior | S |
| 13 | docs | 0 | dispatcher | S |

Pairs: Step 1 with Step 2 (disjoint files). The rest run one after another, because they share services and test files.

## Steps

### Step 1 - Remove commented-out parameters from service signatures
- Files: `IntelligenceService`, `QualityService`, `AsyncifyService`, `GenerationService`, `AdvancedRefactoringService`, `ScanService`, `CoreRefactoringService`, `GitService`, `DocumentationService`,
  `WholeFileWriteService`, and any other
  `Services.*` file that `Search(mode: text)` finds with `// RequestContext`, a commented `autoStage` or a commented `CancellationToken` inside a parameter list.
- Depends on: none
- Effect: text-neutral
- Change: delete the commented parameter; a comment that explains a real parameter stays.
- Done when: `Build` 0 errors; the search finds none in a parameter list of `Services.*`.
- Defaults: the same comments in `Tools.*` stay. Effort: S

### Step 2 - The success root on the records that have none
- Files: the files of `AsyncMigrationProgressReport`, `LedgerSnapshot`, `BreakerStatusReport`, `MigrationScanSummary`, `MigrationCandidatePageResult`, `GenerationResult`, `SolutionMetrics`,
  `CodeInventoryReport`, `ComprehensiveHealthReport`, `TestCoverageMap`, `ControlFlowSummary`, `DataFlowSummary`, `TestComplexityReport`, `ForeachLinqAnalysis`, `SwitchConversionAnalysis`,
  `PathCoverageReport`, `StackOverflowReport`, `NamespacePathMismatchReport`, `ScanDetectorResult`.
- Depends on: none
- Effect: text-neutral
- Change: add `IOperationSuccess` to each of the 19 types (two are classes). The three that already implement `IHasFacts` keep their `Facts`.
- Done when: `Build` 0 errors; test rows 1 and 2 pass; baselines rewritten: 15 lines leave `docs/known-engine-return-shapes.txt` (the `named-no-root` lines of the engine methods that return these
  types) and 4 leave the service baseline (`GetAsyncMigrationProgressTool`, `GetAsyncMigrationStateTool`, `GetAsyncifyMutationBreakerStatusTool`, `ResetAsyncMigrationStateTool`).
- Defaults: a type that needs more than this is a RESCOPE. Effort: S

### Step 3 - `VariableLifetimeReport` moves to the success root
- Files: `VariableLifetimeReport`, `SymbolNavigationEngine`, `IntelligenceService`, `ResultStatusTests`, `BatteryThirtyFiveTests`, `VariableTraceEngineTests`, `OperationResultCodeSweepTests`,
  `docs/known-exception-code-uses.txt`.
- Depends on: Step 2
- Effect: text-neutral on the wire
- Change: `TraceVariableLifetimeAsync` throws where it returned a failure: `InvalidArgumentException` with a `SourceOutlineHint(..., LocateLines)` fact for a line out of range,
  `EditRefusedException` with `FailureCode.Exception` for a document without syntax tree or semantic model. Messages stay. The record loses `Error`, `ErrorCode`, `Message`, `IsError`, `Code` and
  `Status`; the service loses its failure branch; the `ResultStatusTests` case that builds a failed report goes. The `FailureCode.Exception` use moves from `VariableLifetimeReport.cs` to
  `SymbolNavigationEngine.cs`: refresh the baseline as its header says.
- Done when: `Build` 0 errors; test rows 2, 4, 10 and 13 pass. Defaults: another producer of a failed report is a RESCOPE. Effort: S

### Step 4 - Exact types for the methods with one result
- Files: `AdvancedRefactoringService`, `GenerationService`, `IntelligenceService`, `QualityService`, their tool classes and `AsyncifyTools`, one new record file, `InlineParameterTests`,
  `AmbiguousNameTargetToolTests`, both return-shape baselines.
- Methods: in `AdvancedRefactoringService` the six that return `AppliedChangeSummary` (`ConvertAnonymousToNamedTool`, `InlineClassTool`, `InlineSymbolTool`, `IntroduceParameterObjectTool`,
  `IntroduceSymbolTool`, `InvertAssignmentsTool`); `GenerateClassesFromJsonTool`, `GenerateHttpClientTool`, `InterpolateStringSafeTool`; `GetCodeInventoryTool`,
  `GetComprehensiveHealthReportTool`, `GetSolutionMetricsTool`, `TraceVariableLifetimeTool`, `PreviewMoveFileToNamespaceFolderTool`; the four of `QualityService`; and their tool methods, with
  `GetAsyncifyMutationBreakerStatusTool` on the tool side.
- Depends on: Steps 2 and 3
- Effect: behaviour-changing for `PreviewMoveFileToNamespaceFolder` only: the object instead of its JSON text.
- Change: declare the type each method returns today; `PreviewMoveFileToNamespaceFolderTool` returns a new `NamespaceFolderPreviewResult(EditOutcome Outcome, FilePathWrapper? FilePath, string? Message)`,
  filled from the `ProjectEditResult`. Test helpers typed `Task<object>` over these methods (`InlineParameterTests`) follow; `AmbiguousNameTargetToolTests` asserts `Outcome` is `NoCandidatesFound`.
  - NEW-DTO: NamespaceFolderPreviewResult (Result, Services.Advanced.Analysis). Evaluated: `ProjectEditResult` - root `IOperationResult`, so `NoCandidatesFound` becomes a `NotFound` error.
    Wire impact: new tool output field(s).
- Done when: `Build` 0 errors; test rows 1, 3 and 4 pass; baselines rewritten. Defaults: `DocumentEditResult` stays as it is (stage 6). Effort: M

### Step 5 - Records for the bare results
- Files: `AsyncifyService`, `GenerationService`, `IntelligenceService`, `ScanService`, `ScanDescriptor`, their tool classes, `CloneDetectionEngine` (doc comment), four new record files, the test classes of
  rows 5 and 11, both return-shape baselines.
- Depends on: Steps 2 and 4
- Effect: behaviour-changing: an object instead of a bare string or list.
- Change:
  - `ResetAsyncifyMutationBreakerTool` resets the breaker and returns its `BreakerStatusReport`, as `GetAsyncifyMutationBreakerStatusTool` does.
  - `ScanDuplicateBlocksInClassTool` returns the existing `DuplicateHierarchyResult`; its doc comment then names both uses.
  - Four new records, each beside its service, each with "Wire impact: new tool output field(s)" in its block:
    - NEW-DTO: DefaultConfigJsonResult (Result, Services.Advanced.Generation), `(string Json)`. Evaluated: `GenerationResult` - needs a file path.
    - NEW-DTO: DiRegistrationsResult (Result, Services.Advanced.Analysis), `(IReadOnlyList<DiRegistration> Registrations)`. Evaluated: `TypeLookupItems` - a type lookup with a `Selection`.
    - NEW-DTO: ScanDetectorCatalogResult (Result, Services.Advanced.Scan), `(IReadOnlyList<ScanDescriptor> Detectors)`; `ScanDescriptor` becomes public. Evaluated: `ScanDetectorResult` - findings, untyped rows.
    - NEW-DTO: BreakingChangesResult (Result, Services.Advanced.Scan), `(IReadOnlyList<BreakingChange> Changes)`. Evaluated: `PublicApiSurfaceResult` - rows are `ApiSurfaceEntry`.
  - No description changes: none of them names the old shape.
- Done when: `Build` 0 errors; test rows 1, 3, 5 and 11 pass; baselines rewritten.
- Defaults: an empty result is an empty list, never null. Effort: M

### Step 6 - The two uplift helpers become internal
- Files: `AsyncifyService`, `RoslynSentinel.Services.Advanced.csproj`.
- Depends on: none. Effect: text-neutral.
- Change: `BuildUpliftDirective` and `ClassifyUpliftSkipReason` become `internal static`, the comments that explain `public` go, and the csproj gets `InternalsVisibleTo` for
  `RoslynSentinel.Tests.Services.Advanced`.
- Done when: `Build` 0 errors; baselines rewritten. Defaults: no other member changes visibility. Effort: S

### Step 7 - Split `GetCallGraph` and `SyncInterface`
- Files: `IntelligenceService`, `AdvancedRefactoringService`, their tool classes, `SplitToolDispatchTests` (new), the service tests that call the two methods, both return-shape baselines.
- Depends on: Step 4. Effect: `SyncInterface` with `verify` no longer refuses a bad `filePath`.
- Change: convert the calls (selectors `direction` and `action`).
  - `GetCallGraph`, `GetReverseCallGraph`, `GetCallTree`, each `(filePath, methodName, maxDepth, contextSnippet, lineBefore, lineAfter, cancellationToken)`, return `CallGraphNode`,
    `ReverseCallGraphNode` and `CallTreeResult`. The unknown-direction refusal moves to the tool, and its test
    `GetCallGraph_UnknownDirection_IsInvalidArgument` with it.
  - `ImplementInterface` and `SyncInterface` `(filePath, interfaceName, className, dryRun, returnDiff, cancellationToken)` return `AppliedChangeSummary` and share one private method;
    `VerifyInterfaceCoverage(interfaceName, projectName, cancellationToken)` returns `InterfaceCoverageResult`. The missing-`className` checks name `action`, so they move to the tool.
- Done when: `Build` 0 errors; test rows 1, 3 and 6 pass; baselines rewritten. Defaults: a refusal text does not change when its check moves. Effort: M

### Step 8 - Split the three scan methods
- Files: `ScanService`, `ScanTools`, two new record files, `SplitToolDispatchTests`, `BatteryTwentyTwoTests`, `ScanToolsFailureTests`, the other service tests that call the three methods, the tool goldens,
  both return-shape baselines.
- Depends on: Steps 5 and 7. Effect: behaviour-changing for the unreachable-code aspect and `persistBaseline: true`: an object that holds the list. The two detectors without a path no longer refuse a
  bad or missing file, and `persistBaseline: false` no longer refuses a bad `filePath`, which it never uses.
- Change: convert the calls (selectors `aspect`, `persistBaseline`, `detector`).
  - `AnalyzeControlFlow`, `AnalyzeDataFlow`, `AnalyzePathCoverage`, `FindUnreachableCode`, each `(filePath, methodName, cancellationToken)`. The last returns a new
    `UnreachableCodeResult(IReadOnlyList<string> Statements)`. The unknown-aspect refusal moves to the tool, and its test `UnknownMethodAspect_ReturnsInvalidArgumentError` with it.
  - `GetPublicApiSurface(projectName, includeMethods, includeProperties, includeTypes, cancellationToken)`; the check that `projectName` is given names `persistBaseline`, so it moves to the tool.
    `CapturePublicApiBaseline(projectName, filePath, cancellationToken)` returns a new `PublicApiBaselineResult(IReadOnlyList<PublicApiMember> Members)`. `ScanBreakingChanges` keeps its list parameter; the
    description of its `baseline` parameter becomes "The members list from GetPublicApiSurface(persistBaseline: true)." (17 characters more).
  - `RunScanDetector` keeps every list detector and the disabled-rules note; `ScanStackOverflowRisks(scope, filePath, scopeName, cancellationToken)`,
    `ScanNamespacePathMismatches(projectName, cancellationToken)`, `ScanDuplicateBlocksInHierarchy(rootTypeName, cancellationToken)` take the other three. The path handling of
    `scope: file` is one private method, used by `RunScanDetector` and `ScanStackOverflowRisks`. The tool passes `ScanNamespacePathMismatches(scope == ScopeLevel.project ? scopeName : null)` and
    `ScanDuplicateBlocksInHierarchy(scopeName)`; the check that the root type name is given names `scopeName`, so it moves to the tool.
    `RunScanDetector` with one of the three ids throws `InvalidArgumentException` that names the id and the method that takes it; the tool never does that.
  - NEW-DTO: UnreachableCodeResult (Result, Services.Advanced.Scan). Evaluated: `ScanDetectorResult` - untyped rows and a rule note. Wire impact: new tool output field(s).
  - NEW-DTO: PublicApiBaselineResult (Result, Services.Advanced.Scan). Evaluated: `PublicApiSurfaceResult` - rows are `ApiSurfaceEntry`. Wire impact: new tool output field(s).
- Done when: `Build` 0 errors; test rows 1, 3, 5, 6 and 12 pass; goldens regenerated; baselines rewritten. Defaults: as Step 7. Effort: M

### Step 9 - Split `ScanAsyncMigrationCandidates`
- Files: `AsyncifyService`, `AsyncifyTools`, `SplitToolDispatchTests`, the service tests that call the method, both return-shape baselines.
- Depends on: Steps 2 and 4 to 8. Effect: text-neutral.
- Change: convert the calls (selector `summarize`). `ScanAsyncMigrationCandidates(scope, projectName, filePath, pattern, minScore, forceRescan, limit, offset, progress, cancellationToken)` returns
  `MigrationCandidatePageResult`; `SummarizeAsyncMigrationCandidates(scope, projectName, filePath, pattern, topN, minScore, forceRescan, progress, cancellationToken)` returns `MigrationScanSummary`. One private
  method holds the shared part (path, refusals, flag phase, find, score filter).
- Size: `AsyncifyService` (over 3,500 lines) gets two methods in place of one and no new logic.
- Done when: `Build` 0 errors; test rows 1, 3 and 6 pass; baselines rewritten: no `Services.Advanced` line is left. Defaults: as Step 7. Effort: M

### Step 10 - Remove `reason` from every service method
- Files: every file under `RoslynSentinel.Services.*` that names `ToolCallReason`, its callers in `Tools.*` and the tests; listed by the script.
- Depends on: Steps 1 and 7 to 9. Effect: text-neutral, except that two SubAgent log lines no longer hold the reason.
- Change, one service project at a time (Core, Basic, Advanced, SubAgent), as a playbook (`run-playbook` skill):
  1. The script lists every `Services.*` method with a `ToolCallReason` parameter; no list is kept by hand.
  2. By hand first: the log lines of `SubAgentService` and `SubAgentEvalService`; in `CoreRefactoringService` the argument that `MoveMemberWithForwardingAsync` passes to `MoveMemberTool`
     becomes a literal, which breaks the cycle.
  3. `ChangeSignature(filePath, methodName, containerName, parameters: [{originalIndex: 1}, ...], oldSignature: "remove")` per method, a forwarder after the methods it calls:
     `RetargetForwarderCallersTool`, then `MoveMemberWithForwardingAsync`, then `MoveMemberTool`; `Declaration` after `ModifyModifier`, `ChangeAccessibility`, `ModifyAttribute` and `ModifyBaseType`; any other
     forwarder the script finds, after its callees. A literal that a split method passes as reason goes with its callee's parameter. The reason local of `SearchRetryProbe` goes with its last use.
- Done when: `Build` 0 errors and no new warning; `Search(mode: text, query: "ToolCallReason", fileGlob: "RoslynSentinel.Services.*/**/*.cs")` finds nothing; test row 3 passes per project.
- Defaults: a method the tool refuses is reported with the exact text and done by hand if it has fewer than 10 callers, else TOOL-GAP. Effort: L

### Step 11 - Remove the `Tool` suffix
- Files: every file under `RoslynSentinel.Services.*` with a method that ends in `Tool`, its callers in `Tools.*` and the tests, listed by the script; `BareFileWriteRatchetTests`.
- Depends on: Step 10. Effect: text-neutral.
- Change: `RenameSymbol` per method that still ends in `Tool`, listed by the script; the new name drops the suffix, except for the six names of question 6 in the Decision log. Tool class methods keep their names.
  The key in `BareFileWriteRatchetTests` and comments that name an old service method follow; `RenameSymbol` reports the remaining mentions.
- Done when: `Build` 0 errors; `BareFileWriteRatchetTests` and test row 3 pass. Defaults: a mention that means the MCP tool stays. Effort: M

### Step 12 - `ToolCallReason` moves to `Tools.Core`; the name rule gets its test
- Files: `ToolCallReason.cs`, the files that use it (usings), `SentinelAsyncifyToolsTests`, `ServiceMethodNameRatchetTests` (new).
- Depends on: Steps 10 and 11. Effect: text-neutral.
- Change: `MoveFile(namespaceHandling: "update")` moves the type and its JSON converter to `RoslynSentinel.Tools.Core/CallContext/` with the matching namespace, usings follow (a dry run before Step 10 is
  refused, because the services still use the type); one test names the old full name
  (`SentinelAsyncifyToolsTests`). New `ServiceMethodNameRatchetTests` (test rows 7, 8 and 9) after the pattern of `ServiceToolNameRatchetTests`, without a baseline.
- Done when: `Build` 0 errors; `Search(mode: record, query: "ToolCallReason")` or the matching kind finds the one declaration in `RoslynSentinel.Tools.Core`; test rows 7, 8 and 9 pass. Defaults: a test project that cannot see `Tools.Core` gets the project reference. Effort: S

### Step 13 - Close
- Files: `docs/current/TODO.md`, the docs named below.
- Depends on: all. Effect: docs only.
- Change: restart the server and call each tool under "Output changes" once; record in `plan_tool_boundary_design.md` ("`Common`, stays") and `reference_common_family_map.md` that `ToolCallReason` is now in
  `Tools.Core`; one `TODO.md` line for stage 6: `GenerateHttpClient` and `InterpolateStringSafe` return `DocumentEditResult`; update `design_subagent_tool.md`, the reference docs that name a renamed method, the finding (gap 1) and the Progress tables of the roadmap and the result taxonomy.
- Done when: the live calls show the shapes under "Output changes". Defaults: a doc in `closed/` stays as it is. Effort: S

## Out of scope

`[ToolOption]`; `ToolErrorMapper` and the 23 `ToException` sites (gap 4 of the finding); tool names in constants, `toolName` parameters and message text (gap 2); string paths and other parameter
shapes; splitting service classes; the redesign of `DocumentEditResult`; unions.

## Risks and open decisions

Unverified: the file and call counts of Steps 10 and 11 (the script measures them); that `MoveFile` adds every using in Step 12.

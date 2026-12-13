# Plan: Extract the `Tools.Advanced` logic into seven `*Service` classes (inside `Tools.Advanced`)

**Status:** IMPLEMENTED 2026-12-13. 66cda7ea (Step 1), 6208ddaf (Step 2), 5788357a (Step 3).

**Part of:** [layering roadmap](../plan_roadmap_layering_and_project_splits.md), the `Services.Advanced` extraction, part 1 of 2
(part 2: [plan_move_advanced_services_into_services_advanced.md](../plan_move_advanced_services_into_services_advanced.md); it also needs
[plan_envelope_unwrap_tool.md](../plan_envelope_unwrap_tool.md)).

## Problem

7 of the 9 `Tools.Advanced` tool classes hold their logic themselves (only the two SubAgent classes have a service). Before the services can
move to `RoslynSentinel.Services.Advanced` (part 2), each needs its own `*Service` class, as Basic did in roadmap Phase 5.1. Only
`AsyncifyTools` is over 1,500 lines (4,060).

Grounding (2026-12-12/13): `explore-tier2` sonnet passes and dry runs; line anchors are from 2026-12-13 and are re-checked before use,
because other sessions are moving files out of `Common`.

| Route | Target | Result |
| --- | --- | --- |
| `ExtractClassWithForwarders` | Basic tool classes (Phase 5.1) | used successfully for the `Services.Basic` extraction (owner; roadmap Phase 5.1) |
| `ExtractClassWithForwarders` dry run (e8044386) | `AsyncifyTools` (16), `AdvancedRefactoringTools` (10), `QualityTools` (5), `IntelligenceTools` (7), `GenerationTools` (4), `CommentingTools` (1) | `dry_run_ok`; `AsyncifyTools` warns `DuplicatedCompanion` for `ClassifyUpliftSkipReason`, `BuildUpliftDirective` |
| `ExtractClassWithForwarders` dry run | `ScanTools` (6) | refused `SharedMutableState` on static `scan_descriptors` (Step 2) |
| move runner over HTTP (build 72e751eb, throwaway worktree) | extract, `MoveFile`, `ChangeNamespace`, quick build on `CommentingTools`; `UndoChange` from a new server | all applied |
| `MoveType(outerScope)` dry run | `ScanTools.DetectorId` | fails: `NotFound` for a nested enum (INBOX 2026-12-13) |
| `MoveType(outerScope)` dry run | `ScanTools.ScanDescriptor` | rejected while `DetectorId` is nested |
| `MoveMember` dry run | `scan_descriptors`, `ScanOptions`, `WithRuleStates` | refused (they use `ScanDescriptor`, `_config`) |

## Decision

- **2026-12-12/13 (owner):** services return domain results after conversion (part 2), so no envelope baseline rows are added; extraction
  runs through `scripts/New-MoveScript.ps1`.
- **2026-12-13 (owner):** split the move plan; approve this part without a readiness review ("skipping the readiness review for the moves
  that will be performed by the script"). Step 2 is partly hand work and is covered by the same waiver.
- Implementer defaults (owner approved): `ILogger<XxxTools>` may stay as extraction leaves it until part 2; no class splits;
  `DescribeAdvancedToolOptions` (synchronous, sets `Hints`) stays in `QualityTools` with its option builders.
- `Readiness (plan-design): waived by the owner 2026-12-13; anchors and routes above are the evidence.`

## Execution rules

Run mode: Direct. Three steps in one dependency chain.

- `Build` 0 errors before every commit; one commit per step, `Plan: plan_extract_advanced_services` trailer (the last adds `Closes:`).
- Precondition: no modified or untracked `.cs`, `.csproj` or `.slnx` (`Git(status)`, `ListAgents`). On 2026-12-13 another session had a
  large uncommitted move out of `Common`; wait for it to commit.
- Tools the dispatcher enables with `McpToolsetControl`: `MoveType`.
- After a runner run: `LoadSolution(forceReload: true)` in the session server.
- Test baseline is 0 failures (CLAUDE.md); no solution-wide run.

| Step | Files | Lane | Effort |
| --- | --- | --- | --- |
| 1 test baseline | 0 | main session | S |
| 2 Scan types out of `ScanTools` | about 10 | implementer-senior | M |
| 3 extraction and fix-ups | 7 new, 7 changed, about 6 tests and baselines | main session (runner), then implementer-senior | M |

## Steps

### Step 1 - Test baseline
- Files: none
- Depends on: none
- Effect: none
- Change: `RunTest` for `RoslynSentinel.Tests.Tools.Advanced`, `.Tests.Asyncify`, `.Tests.Harness`, `.Tests.Engines.Basic`,
  `.Tests.Server`, one at a time.
- Done when: commit, counts and any failure are written into this step.
- Defaults: a failure is recorded, not fixed.
- Effort: S
- Done 2026-12-13 on 84224eeb, `suite: fast`, 0 failures (passed/total): Tools.Advanced 228/228, Asyncify 157/157,
  Harness 985/1023 (38 skipped), Engines.Basic 3526/3529 (3 skipped), Server 1372/1405 (33 skipped).

### Step 2 - Scan types and descriptors leave `ScanTools`
- Files: `RoslynSentinel.Tools.Advanced/ScanTools.cs`, `ScanDetectorRuleMap.cs`, new `DetectorId.cs`, `ScanDescriptor.cs`,
  `ScanDetectorCatalog.cs`; in `RoslynSentinel.Tests.Tools.Advanced/`: `AnalyzerRulesToolLevelTests.cs` (:91,102),
  `BatteryTwentyTwoTests.cs` (:61), `ProjectStructureMissAdvancedTests.cs` (:62-85), `ScanDetectorRuleMapTests.cs` (:83-216),
  `ScanToolsFailureTests.cs` (:30,39)
- Depends on: 1
- Effect: text-neutral (tool schema enum values unchanged)
- Change:
  (a) `CreateFile` `DetectorId.cs` with a top-level `public enum DetectorId` copied from the nested one (`ScanTools.cs:941-1048`, all
  members, comments and attributes). Then one `ReplaceSnippet` `batchEdits` call that removes the nested enum and changes every
  `ScanTools.DetectorId` to `DetectorId`; the compile gate rejects a partial form.
  (b) `MoveType(typeName: "ScanDescriptor", destination: "outerScope")`, then `ownFile`.
  (c) `MoveMember(scan_descriptors)` from `ScanTools` to a new `internal static class ScanDetectorCatalog`. `ScanOptions` stays in
  `ScanTools` and reads it from there.
- Done when: `Build` 0 errors; the five test classes pass; a `-DryRunOnly` runner for `ScanTools` (the `scan` step of Step 3's move file)
  reports `dry_run_ok`.
- Defaults: if (b) or (c) is refused, do it by hand the same way as (a). A further `SharedMutableState` field moves to
  `ScanDetectorCatalog`; any other refusal is a RESCOPE.
- Effort: M
- Done 2026-12-13: `Build` 0 errors, Tools.Advanced 228/228, scan extraction `dry_run_ok` (run with the tool, not the runner,
  which refuses an uncommitted tree). `MoveType(ownFile)` omitted two usings (INBOX), so `ScanDescriptor.cs` was created by hand.

### Step 3 - Extract the seven services
- Files: the seven tool classes and their new `*Service.cs`; `RoslynSentinel.Tests.Engines.Basic/BareFileWriteRatchetTests.cs:64`;
  `docs/known-exception-code-uses.txt:9,23`; in `Tests.Tools.Advanced`: `BlobIntegrityInvariantTests.cs:165`,
  `TestFactoryResolveAdvancedTests.cs:30-89`; in `Tests.Asyncify`: `UpliftSkipClassificationTests.cs`, `UpliftDirectiveTests.cs`
- Depends on: 2 committed
- Effect: text-neutral
- Change: run this move file with `scripts/New-MoveScript.ps1` (first with `-DryRunOnly`). Then delete the `AsyncifyTools` copies of
  `ClassifyUpliftSkipReason` and `BuildUpliftDirective` and repoint their two test classes to `AsyncifyService`; re-key
  `BareFileWriteRatchetTests` to `AsyncifyService.cs::AsyncifyLoopTool` and the two baseline lines to the new service file names; point
  `BlobIntegrityInvariantTests` at `AdvancedRefactoringService.cs` (otherwise it passes while scanning nothing).

```json
{ "name": "advanced-extract", "steps": [
  { "id": "asyncify", "tool": "ExtractClassWithForwarders", "args": { "filePath": "RoslynSentinel.Tools.Advanced/AsyncifyTools.cs",
    "className": "AsyncifyTools", "targetClassName": "AsyncifyService", "methodNames": ["ScanAsyncMigrationCandidatesTool",
    "GetAsyncMigrationProgressTool", "FlagAsyncMigrationCandidates", "ClearAsyncMigrationCandidateFlagsTool", "BridgeAsyncMethodsTool",
    "UpliftCallersTool", "PropagateCancellationTokenTool", "AddCancellationTokenTool", "ExtractEventHandlersTool",
    "EventHandlersToAsyncTool", "AsyncifyTool", "AsyncifyLoopTool", "GetAsyncMigrationStateTool", "ResetAsyncMigrationStateTool",
    "ResetAsyncifyMutationBreakerTool", "GetAsyncifyMutationBreakerStatusTool"] } },
  { "id": "scan", "tool": "ExtractClassWithForwarders", "args": { "filePath": "RoslynSentinel.Tools.Advanced/ScanTools.cs",
    "className": "ScanTools", "targetClassName": "ScanService", "methodNames": ["RunScanDetectorTool", "DescribeScanDetectorsTool",
    "AnalyzeMethodTool", "ScanBreakingChangesTool", "ScanDuplicateBlocksInClassTool", "GetPublicApiSurfaceTool"] } },
  { "id": "refactoring", "tool": "ExtractClassWithForwarders", "args": {
    "filePath": "RoslynSentinel.Tools.Advanced/AdvancedRefactoringTools.cs", "className": "AdvancedRefactoringTools",
    "targetClassName": "AdvancedRefactoringService", "methodNames": ["ConvertAnonymousToNamedTool", "InlineClassTool",
    "InvertAssignmentsTool", "IntroduceParameterObjectTool", "IntroduceSymbolTool", "ExtractMembersTool", "SyncInterfaceTool",
    "InlineSymbolTool", "WrapRangeTool", "MoveTypeTool"] } },
  { "id": "commenting", "tool": "ExtractClassWithForwarders", "args": { "filePath": "RoslynSentinel.Tools.Advanced/CommentingTools.cs",
    "className": "CommentingTools", "targetClassName": "CommentingService", "methodNames": ["BulkCommentTool"] } },
  { "id": "generation", "tool": "ExtractClassWithForwarders", "args": { "filePath": "RoslynSentinel.Tools.Advanced/GenerationTools.cs",
    "className": "GenerationTools", "targetClassName": "GenerationService", "methodNames": ["GenerateClassesFromJsonTool",
    "GenerateHttpClientTool", "GenerateDefaultConfigJsonTool", "InterpolateStringSafeTool"] } },
  { "id": "quality", "tool": "ExtractClassWithForwarders", "args": { "filePath": "RoslynSentinel.Tools.Advanced/QualityTools.cs",
    "className": "QualityTools", "targetClassName": "QualityService", "methodNames": ["GetTestCoverageMapTool",
    "GetMethodComplexityTool", "AnalyzeForeachForLinqConversionTool", "AnalyzeSwitchForPatternConversionTool"] } },
  { "id": "intelligence", "tool": "ExtractClassWithForwarders", "args": {
    "filePath": "RoslynSentinel.Tools.Advanced/IntelligenceTools.cs", "className": "IntelligenceTools",
    "targetClassName": "IntelligenceService", "methodNames": ["GetComprehensiveHealthReportTool", "GetSolutionMetricsTool",
    "GetCodeInventoryTool", "GetDiRegistrationsTool", "GetCallGraphTool", "PreviewMoveFileToNamespaceFolderTool",
    "TraceVariableLifetimeTool"] } },
  { "id": "build", "tool": "Build", "args": {} } ] }
```

- Done when: `Build` 0 errors; the five test projects of Step 1 have no new failure (`TestFactoryResolveAdvancedTests` needs the tool
  classes to keep their workspace manager and logger fields).
- Defaults: a field a test reflects on that extraction moved out is restored on the tool class. A refused extraction step stops the run for
  the owner (`TOOL-GAP:`).
- Effort: M
- Done 5788357a: no refusal; `Build` 0 errors, 291 quickBuild warnings as before; the five test projects match Step 1. Hand
  fixes: the manager field restored on five tool classes (`ISolutionProvider _solutionProvider` on `QualityTools` and
  `IntelligenceTools`), and a dead copy of the nested `AsyncifyRunState` removed from `AsyncifyTools` (INBOX). No logger field
  was restored; part 2 Step 4 does that.

## Out of scope

- Converting services to domain results, the new project, moving files (part 2).

## Risks and open decisions

- `AsyncifyTools` extraction has been dry run only; no extraction of an Advanced class has been applied and tested.
- Private statics that extraction would duplicate beyond the two uplift helpers are unknown; the runner prints them as warnings.

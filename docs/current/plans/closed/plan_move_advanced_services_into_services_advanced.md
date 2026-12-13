# Plan: Convert the Advanced services to domain results and move them into `RoslynSentinel.Services.Advanced`

**Status:** IMPLEMENTED 2026-12-13. Part 2 (Steps 4-8): 00aa43b8, 74deaba4, 1da7e4b1 (4), 813e91e9 (5), 351d1e1a, 8ef0137f (6),
32858838 (7). Verified 0 failures; live calls succeeded on build 8ef0137f (`SubAgent` out-of-run). Every converted failure is now logged by
`RunAsync` as `{Tool} failed` (a kept catch logs twice). Later: move the service tests into `Tests.Services.Advanced` (I5).

**Step 4a corrections (2026-12-13, at eb60a39e; these override the anchors below):**
- Step 4: `_logger` restored on the six tool classes (00aa43b8). Dry run: 34 methods convert, 15 refused (`ReturnShapeNotSupported` 6,
  `CatchNotSupported` 5, `SynchronousMethod` 4).
- Step 4: the nine `AsyncifyTools` forwarders are `FlagAsyncMigrationCandidates`, `BridgeAsyncMethodsTool`, `UpliftCallersTool`,
  `PropagateCancellationTokenTool`, `AddCancellationTokenTool`, `ExtractEventHandlersTool`, `EventHandlersToAsyncTool`, `AsyncifyTool`,
  `AsyncifyLoopTool`. Also check `CommentingTools.BulkCommentTool` (`CommentingService` calls `ThrowIfOpen()`). `implGuard`/`syncGuard`
  are in `AdvancedRefactoringService.SyncInterfaceTool`.
- Step 5: `ErrorPolicyKindRatchetTests.cs:30`, `OperationResultCodeSweepTests.cs:16-34`; `Tests.Engines.Advanced` and
  `Tests.Support.Advanced` also reference `Tools.Advanced` and need the new `ProjectReference`.
- Step 6: the `BlobIntegrityInvariantTests` path is at `:166-167`; test files and the nine `*Tools.cs` files that use moved types also need
  `using RoslynSentinel.Services.Advanced.<Area>;`.
- Step 7: the Tools row of the architecture map is line 31.

**Part of:** [layering roadmap](../plan_roadmap_layering_and_project_splits.md), the `Services.Advanced` extraction, part 2 of 2. Part 1
(Steps 1-3, [plan_extract_advanced_services.md](plan_extract_advanced_services.md)) must be IMPLEMENTED first.

## Problem

`RoslynSentinel.Services.Basic` holds the Basic `*Service` classes and `Tools.Basic` holds only tool classes and their wiring (roadmap
Phases 5.1 and 5.2, [plan_move_basic_services_into_services_basic.md](plan_move_basic_services_into_services_basic.md)). The Advanced
flavor has no counterpart. Owner request 2026-12-12: do the same for `Tools.Advanced` with a new `RoslynSentinel.Services.Advanced`.

Goal: `Tools.Advanced` holds tool classes (thin, building the envelope), its DI file and types only tools use; services return domain
results. Wire text, DTO properties and tool schemas do not change. `Tools.Experimental` is not included.

Grounding (2026-12-12/13, `explore-tier2` sonnet passes, at or after 3af3afca; nothing built):

- 9 tool classes, 50 tools; only the two SubAgent classes have a service. Over 1,500 lines: only `AsyncifyTools` (4,060).
- `EnvelopeReferenceRatchetTests` counts `SentinelCallToolResult` tokens per file name in `Services.*` and `Engines.*`, not in `Tools.*`.
- 320 `new SentinelCallToolResult` sites: 181 success, 59 catch blocks, 80 others.
- `Tools.Advanced` does not reference `Services.Basic`; `Services.Advanced` does not need it.
- Overlap: an uncommitted split of `Common/Data` by another session was in the tree on 2026-12-13 (touches a `using` in `ScanTools.cs` and
  four `Tests.Tools.Advanced` files). `closed/plan_common_hub_family_namespace_sweep.md` rewrote `using` lines (last code 9ede3f6c).

### Tool probes (dry runs)

| Route | Target | Result |
| --- | --- | --- |
| `ExtractClassWithForwarders` (2026-12-12, e8044386) | `AsyncifyTools` (16), `AdvancedRefactoringTools` (10), `QualityTools` (5), `IntelligenceTools` (7), `GenerationTools` (4), `CommentingTools` (1) | `dry_run_ok`; `AsyncifyTools` warns `DuplicatedCompanion` for two uplift helpers |
| `ExtractClassWithForwarders` | `ScanTools` (6) | refused `SharedMutableState` on static `scan_descriptors` |
| move runner over HTTP (2026-12-13, build 72e751eb, throwaway worktree) | extract, `MoveFile`, `ChangeNamespace`, quick build on `CommentingTools`; `UndoChange` from a new server | all applied |
| `MoveType(outerScope)` (2026-12-13) | `ScanTools.DetectorId` | fails: `NotFound` for a nested enum (INBOX) - hand edit instead |
| `MoveType(outerScope)` | `ScanTools.ScanDescriptor` | rejected while `DetectorId` is still nested |
| `MoveMember` | `scan_descriptors`, `ScanOptions`, `WithRuleStates` | refused (they use `ScanDescriptor`, `_config`); rerun for `scan_descriptors` alone after the two types move (not probed) |

## Decision

- **2026-12-12 D1 (owner, Q1 = B):** convert the Advanced services to domain results while extracting; no envelope baseline rows.
- **2026-12-12 D2 (owner, Q2):** implementer defaults I1-I6 below.
- **2026-12-12 D3 (owner):** wanted: a script that takes the list of moves and generates a script driving an HTTP instance of the server.
- **2026-12-13 D4 (owner, Q3 = A):** a pass-through exception carries a finished `ResultError` to the wire unchanged.
- **2026-12-13 D5 (owner, Q4):** generator outline approved. Built: `scripts/New-MoveScript.ps1`, `scripts/roslynsentinel-movedriver.ps1`.
- **2026-12-13 D6 (owner, Q5 = A):** the envelope rewrite gets a tool first:
  [plan_envelope_unwrap_tool.md](plan_envelope_unwrap_tool.md) (Q6 = A, a separate on-demand tool), which also adds the pass-through
  exception. The extraction does not wait for it.

- **2026-12-13 D7 (owner):** prepare and approve this part before its prerequisites land, on condition that Step 4a passes. Readiness
  review covers every step except the runner moves of Step 6, which the owner waived.
- **2026-12-13 Readiness (plan-design):** independent review clean at 483c0e4d (round 1: 6 blockers, 7 minor, all applied; round 2: all 13
  fixed, no new blockers). The source was mid-sweep, so Step 4a re-checks anchors.

Implementer defaults:

- I1 Sub-namespaces by area: `Asyncify`, `Scan`, `Refactoring` (advanced refactoring, commenting), `Generation`, `Analysis` (quality,
  intelligence), `SubAgent`.
- I2 `ILogger<XxxTools>` becomes a plain `ILogger`; tools build services with `new`; DI registration and `TaskEnabledToolsHelper` stay.
- I3 Statics the services need move to the service side first; the duplicated uplift helpers keep only the service copy.
  `DescribeAdvancedToolOptions` (synchronous, sets `Hints`, describes the tool surface) stays in `QualityTools` with its option builders,
  so `ScanTools.ScanOptions` and `GenerationTools.GenerateOptions` stay where they are.
- I4 No class splits, including `AsyncifyService` (about 3,950 lines).
- I5 Moving tests into `Tests.Services.Advanced` is a later item; a guard test keeps `*Service` types out of `Tools.Advanced`.
- I6 Not run concurrently with the namespace sweep or another session's edits to `Tools.Advanced`.

### Design review (checklist 1-7, 2026-12-13)

| Item | Result |
| --- | --- |
| 1-3 types, shared values, reuse | pass: no new DTO; the pass-through exception and rewrite tool are reused |
| 4 layering, size | justified: `AsyncifyService` moves over 1,500 lines unsplit (I4), as Basic did |
| 5 blast radius | tool signatures unchanged; tests that name statics or reflect on tool fields are listed per step |
| 6 structured | pass |
| 7 simplicity | the simplest version (move, add baseline rows) was rejected by D1 |

## Execution rules

Run mode: Batched. Main session: the runner and tool calls of Steps 4 and 6, and Step 8. Orchestrator: Step 4's refused methods, Steps 5
and 7.

- `Build` 0 errors before every commit; one commit per step, `Plan: plan_move_advanced_services_into_services_advanced` trailer.
- Extraction, moves and conversion are run with `scripts/New-MoveScript.ps1` (dry run with `-DryRunOnly` first). Move files are kept under
  the scratch root and quoted in the step's Done note.
- "Clean tree" means no modified or untracked `.cs`, `.csproj`, `.slnx`. Run `Git(status)` and `ListAgents` before Steps 4 and 6.
- Line anchors are from 2026-12-13 and are re-checked before each step.

| Step | Files | Lane | Effort |
| --- | --- | --- | --- |
| 4a re-check | 0 (this plan) | main session, one `explore-tier2` | S |
| 4 conversion | 9 services, their tool classes; about 320 sites, of which about 120 by hand (Scan alone about 95) | main session (runner), implementer-senior (refusals; over every tier limit) | L |
| 5 project wiring | about 10 | implementer-senior | S |
| 6 move and namespaces | 19 moved | main session (runner) | M |
| 7 guard test and docs | about 5 | implementer | S |
| 8 verify and close | docs | main session | S |

## Steps

### Step 4a - Re-check against the code as it is then
- Files: this plan
- Depends on: part 1 IMPLEMENTED; `closed/plan_common_hub_family_namespace_sweep` IMPLEMENTED (done 2026-12-13); `plan_envelope_unwrap_tool` IMPLEMENTED
- Effect: none
- Change: restart so the newest build under `builds` is at or after the tool's commit. Have `explore-tier2` confirm every file, line
  anchor, type and namespace named in Steps 4-7 and correct this plan. Read the refusal counts recorded in the tool plan's Step 8.
- Done when: the corrections are committed, and a `-DryRunOnly` runner of Step 4's move file has returned a converted or refused list for
  every service.
- Defaults: a moved line or namespace is updated in place. A route that fails (the tool is missing, a dry run errors, a named file is
  gone) stops the run for the owner.
- Effort: S

### Step 4 - Convert the services to domain results
- Files: the 7 new services, `SubAgentService.cs`, `SubAgentEvalService.cs`, their tool classes
- Depends on: 4a
- Effect: text-neutral on the wire, with two accepted exceptions: a cancelled call may rethrow instead of returning a `Cancelled` envelope,
  and an exception thrown before a method's `try` is now prefixed with the catch label instead of the tool name
- Change: first restore the `_logger` field, its constructor assignment (and parameter if missing) on each tool class that extraction left
  without one (at least `CommentingTools`, `QualityTools`), and commit. Then run the move file below, then hand-convert what the tool
  refused (table below). The two SubAgent services are converted by hand (their tool classes never had a logger field).

```json
{ "name": "advanced-unwrap", "steps": [
  { "id": "asyncify", "tool": "UnwrapResultEnvelope", "args": { "filePath": "RoslynSentinel.Tools.Advanced/AsyncifyService.cs", "className": "AsyncifyService", "errorPolicy": "keepValid" } },
  { "id": "scan", "tool": "UnwrapResultEnvelope", "args": { "filePath": "RoslynSentinel.Tools.Advanced/ScanService.cs", "className": "ScanService", "errorPolicy": "keepValid" } },
  { "id": "refactoring", "tool": "UnwrapResultEnvelope", "args": { "filePath": "RoslynSentinel.Tools.Advanced/AdvancedRefactoringService.cs", "className": "AdvancedRefactoringService", "errorPolicy": "keepValid" } },
  { "id": "commenting", "tool": "UnwrapResultEnvelope", "args": { "filePath": "RoslynSentinel.Tools.Advanced/CommentingService.cs", "className": "CommentingService", "errorPolicy": "keepValid" } },
  { "id": "generation", "tool": "UnwrapResultEnvelope", "args": { "filePath": "RoslynSentinel.Tools.Advanced/GenerationService.cs", "className": "GenerationService", "errorPolicy": "keepValid" } },
  { "id": "quality", "tool": "UnwrapResultEnvelope", "args": { "filePath": "RoslynSentinel.Tools.Advanced/QualityService.cs", "className": "QualityService", "errorPolicy": "keepValid" } },
  { "id": "intelligence", "tool": "UnwrapResultEnvelope", "args": { "filePath": "RoslynSentinel.Tools.Advanced/IntelligenceService.cs", "className": "IntelligenceService", "errorPolicy": "keepValid" } },
  { "id": "build", "tool": "Build", "args": {} } ] }
```

  A compile failure rejects that whole call: narrow it with `methodNames` and hand-convert the method that fails.

  Then, in every service, `ILogger<XxxTools>` becomes a plain `ILogger` (I2; field, constructor parameter, and the argument each tool class
  passes). `<label>` below is the deleted catch's constant context string, else the method name without the `Tool` suffix.

  Then add the mutation-breaker check back to the nine `AsyncifyTools` forwarders whose service method calls `ThrowIfOpen()` outside any
  `try` (at `AsyncifyTools.cs:369, 591, 674, 761, 830, 896, 963, 1043, 1136` before extraction): make the forwarder `async`, call the same
  `ThrowIfOpen()` first, then `return await ToolCall.RunAsync(...)`. Without it `RunAsync` turns `MutationBreakerOpenException` into an
  envelope and `SentinelAsyncifyToolsTests.BatchTools_BreakerOpen_ThrowMutationBreakerOpenBeforeAnyWork` fails. This is done after the tool
  run, because the tool refuses a forwarder that is not pure.

  Hand conversion, one rule: the service returns a domain value or throws; anything that needs the envelope stays in the tool method.

| Refused shape or reason (known sites) | Service | Tool method |
| --- | --- | --- |
| success envelope | `return x;` | wraps with `ToolCall.RunAsync("<label>", _logger, () => _service.X(...))` |
| `new ResultError(...)`, `apply.Error`, `.Fail(e)`; `.Ok(x)` is a success | `throw new ResultErrorException(<error>);` | same |
| `Task.FromResult(<envelope>)` (`ScanService`) | `Task.FromResult(x)` or the throw above | same |
| returned existing envelope: `implGuard`, `syncGuard` (`AdvancedRefactoringTools.cs:580,616` before extraction) and `RequireUpdatedText` results | `if (guard.IsError) throw new ResultErrorException(guard.ErrorData!); return guard.SuccessData!;` - never `return guard;` (it compiles as `Task<object>` and nests the envelope) | same |
| catch-all that only maps the error with a constant context | delete it | the context becomes `<label>` |
| `CatchNotSupported`: a context built at run time or different from the method's label (`AsyncifyLoop iteration N`, the inner catches of `ExtractMembers` and `InlineSymbol`), or a catch that edits the error (`TraceVariableLifetimeTool`) | keep the catch and its log call; `throw new ResultErrorException(ToolErrorMapper.ToResultError(ex, ..., <same context>));` (edit the error first where it did) | wraps as above |
| `ThrowInsideRemainingCatch` | add `catch (ResultErrorException) { throw; }` before the remaining catch | same |
| `CallerNotForwarder` | convert the method and its caller together by hand, under the rows above | a pure forwarder wraps with `RunAsync` |
| `ArgumentException` reported as `InvalidArgument` (`ScanService` core) | typed catch that throws a `ResultErrorException` with `ToolErrorCode.InvalidArgument` and the same message | same |
| synchronous method (`GetAsyncMigrationStateTool`, `ResetAsyncifyMutationBreakerTool`, `GetAsyncifyMutationBreakerStatusTool`, `GenerateClassesFromJsonTool`) | returns the value | stays synchronous and builds the envelope itself, with the `try`/`catch` it had |
| `RunScanDetector` (`ScanService.RunScanDetectorTool` reads the core's result and annotates it) | the private core `RunScanDetectorCoreAsync` returns `object` or throws (about 95 success returns, three `.Fail`, the run-time catch context); `RunScanDetectorTool` annotates the value and returns it | `ToolCall.RunAsync($"Scan ({detector})", ...)` |
| SubAgent `Failure` helpers (they set `Detail`) | `throw new ResultErrorException(<same ResultError>);` | add a `_logger` field, wrap with `RunAsync` |

  A shape not in the table: the service returns a value or throws `ResultErrorException` carrying exactly the `ResultError` it built before.
- Done when: `Build` 0 errors; `Search` finds no `SentinelCallToolResult` and no `ILogger<\w+Tools>` in any `*Service.cs` of the project;
  `EnvelopeReferenceRatchetTests`, `Tests.Tools.Advanced`, `Tests.Asyncify`, `Tests.Harness` pass; no service returns an envelope inside a
  `Task<object>`.
- Defaults: the number of refused methods does not stop the step (owner, 2026-12-13): if a tool defect or limit is complex to fix,
  hand-convert every affected method and record it, instead of fixing or redesigning the tool. A tool class that extraction left without
  `_logger` gets the field and its assignment back by hand before the tool runs. A test pinning cancellation
  (`MigrationScanResultTests` T9) is updated only if it fails for that reason alone.
- Effort: L

### Step 5 - Create `Services.Advanced`
- Files: new `RoslynSentinel.Services.Advanced.csproj`, `RoslynSentinel.slnx`, csproj of `Tools.Advanced`, `Tests.Asyncify`,
  `Tests.Harness`, `Tests.Tools.Advanced`, `Tests.ModelEval`, `Tests.Services.Advanced` (stale comment);
  `TestPlacementRatchetTests.cs:25-31`, `ErrorPolicyKindRatchetTests.cs:29`, `OperationResultCodeSweepTests.cs:16-33`; generated docs
- Depends on: 4
- Effect: text-neutral
- Change: `Write` the project file below; add the `RoslynSentinel.slnx` entry below in folder `/Services/`; `Tools.Advanced` and the test
  projects get a `ProjectReference` to it; add it to the three lists (and, optionally, `FactRendererCoverageTests.cs:15-25`); run `scripts/Generate-ArchitectureMap.ps1`. Global usings added to
  `Services.Basic` or `Tools.Advanced` by the namespace sweep are copied too; no `Services.*` global using.

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <Configurations>Debug;Release;DebugVisualStudio</Configurations>
    <EnforceIntentSelection>true</EnforceIntentSelection>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\RoslynSentinel.AgentLoop\RoslynSentinel.AgentLoop.csproj" />
    <ProjectReference Include="..\RoslynSentinel.Common\RoslynSentinel.Common.csproj" />
    <ProjectReference Include="..\RoslynSentinel.Git\RoslynSentinel.Git.csproj" />
    <ProjectReference Include="..\RoslynSentinel.Engines.Core\RoslynSentinel.Engines.Core.csproj" />
    <ProjectReference Include="..\RoslynSentinel.Engines.Basic\RoslynSentinel.Engines.Basic.csproj" />
    <ProjectReference Include="..\RoslynSentinel.Engines.Advanced\RoslynSentinel.Engines.Advanced.csproj" />
    <ProjectReference Include="..\RoslynSentinel.Services.Core\RoslynSentinel.Services.Core.csproj" />
  </ItemGroup>

  <ItemGroup>
    <InternalsVisibleTo Include="RoslynSentinel.Tools.Advanced" />
  </ItemGroup>

  <ItemGroup>
    <Using Include="RoslynSentinel.Common" />
    <Using Include="RoslynSentinel.Common.Utilities" />
  </ItemGroup>

</Project>
```

```xml
    <Project Path="RoslynSentinel.Services.Advanced/RoslynSentinel.Services.Advanced.csproj">
      <BuildType Solution="DebugVisualStudio|*" Project="Debug" />
    </Project>
```
- Done when: solution loads and builds with 0 errors; `ArchitectureDocFreshnessTests`, `LayeringRatchetTests` and the three list tests pass.
- Defaults: a compile-found missing reference or grant is added and recorded.
- Effort: S

### Step 6 - Move files and namespaces
- Files: to `Services.Advanced/<Area>/`: `Asyncify`: `AsyncifyService`, `AsyncMigrationDiagnostic`, `MigrationCandidatePageResult`; `Scan`: `ScanService`, `DetectorId`,
  `ScanDescriptor`, `ScanDetectorCatalog`, `ScanDetectorRuleMap`, `ScanDetectorResult`; `Refactoring`: `AdvancedRefactoringService`,
  `CommentingService`; `Generation`: `GenerationService`; `Analysis`: `QualityService`, `IntelligenceService`; `SubAgent`:
  `SubAgentService`, `SubAgentEvalService`, `SubAgentModelRun`, `SubAgentRunNaming`, `SubAgentChildServerLauncher`.
  Stays: the 9 `*Tools.cs`, `ToolServiceCollectionExtensionsAdvanced.cs`, `TaskEnabledToolsHelper.cs`
- Depends on: 5
- Effect: text-neutral on the wire; log categories change
- Change: run the move file below with `scripts/New-MoveScript.ps1` (`-DryRunOnly` first: this is the first try of a move into another
  project). Then add explicit `ModelContextProtocol.Protocol`/`.Server` usings where moved code relied on the project's global ones, and
  re-key `BareFileWriteRatchetTests.cs:64`, and point `BlobIntegrityInvariantTests` (`:165`) at
  `RoslynSentinel.Services.Advanced/Refactoring/AdvancedRefactoringService.cs`. Remove leftover `using RoslynSentinel.Tools.Core;` and
  `using RoslynSentinel.Tools.Advanced;` in moved files. The runner's final `Build` may fail until the usings are fixed. Run
  `scripts/Generate-ArchitectureMap.ps1` again (`addProjectReferences` can change the project table).

```json
{ "name": "advanced-move", "steps": [
  { "id": "move", "tool": "MoveFile", "args": { "namespaceHandling": "keep", "addProjectReferences": true, "moves": [
    { "sourcePath": "RoslynSentinel.Tools.Advanced/AsyncifyService.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/AsyncMigrationDiagnostic.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Asyncify/AsyncMigrationDiagnostic.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/MigrationCandidatePageResult.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Asyncify/MigrationCandidatePageResult.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/ScanService.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Scan/ScanService.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/DetectorId.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Scan/DetectorId.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/ScanDescriptor.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Scan/ScanDescriptor.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/ScanDetectorCatalog.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Scan/ScanDetectorCatalog.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/ScanDetectorRuleMap.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Scan/ScanDetectorRuleMap.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/ScanDetectorResult.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Scan/ScanDetectorResult.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/AdvancedRefactoringService.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Refactoring/AdvancedRefactoringService.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/CommentingService.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Refactoring/CommentingService.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/GenerationService.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Generation/GenerationService.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/QualityService.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Analysis/QualityService.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/IntelligenceService.cs", "destinationPath": "RoslynSentinel.Services.Advanced/Analysis/IntelligenceService.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/SubAgentService.cs", "destinationPath": "RoslynSentinel.Services.Advanced/SubAgent/SubAgentService.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/SubAgentEvalService.cs", "destinationPath": "RoslynSentinel.Services.Advanced/SubAgent/SubAgentEvalService.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/SubAgentModelRun.cs", "destinationPath": "RoslynSentinel.Services.Advanced/SubAgent/SubAgentModelRun.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/SubAgentRunNaming.cs", "destinationPath": "RoslynSentinel.Services.Advanced/SubAgent/SubAgentRunNaming.cs" },
    { "sourcePath": "RoslynSentinel.Tools.Advanced/SubAgentChildServerLauncher.cs", "destinationPath": "RoslynSentinel.Services.Advanced/SubAgent/SubAgentChildServerLauncher.cs" } ] } },
  { "id": "ns-asyncify", "tool": "ChangeNamespace", "args": { "filePath": "RoslynSentinel.Services.Advanced/Asyncify", "newNamespace": "RoslynSentinel.Services.Advanced.Asyncify" } },
  { "id": "ns-scan", "tool": "ChangeNamespace", "args": { "filePath": "RoslynSentinel.Services.Advanced/Scan", "newNamespace": "RoslynSentinel.Services.Advanced.Scan" } },
  { "id": "ns-refactoring", "tool": "ChangeNamespace", "args": { "filePath": "RoslynSentinel.Services.Advanced/Refactoring", "newNamespace": "RoslynSentinel.Services.Advanced.Refactoring" } },
  { "id": "ns-generation", "tool": "ChangeNamespace", "args": { "filePath": "RoslynSentinel.Services.Advanced/Generation", "newNamespace": "RoslynSentinel.Services.Advanced.Generation" } },
  { "id": "ns-analysis", "tool": "ChangeNamespace", "args": { "filePath": "RoslynSentinel.Services.Advanced/Analysis", "newNamespace": "RoslynSentinel.Services.Advanced.Analysis" } },
  { "id": "ns-subagent", "tool": "ChangeNamespace", "args": { "filePath": "RoslynSentinel.Services.Advanced/SubAgent", "newNamespace": "RoslynSentinel.Services.Advanced.SubAgent" } },
  { "id": "build", "tool": "Build", "args": {} } ] }
```
- Done when: `Build` 0 errors; `Tools.Advanced` holds 11 `.cs` files; no moved file declares `RoslynSentinel.Tools.Advanced`; the test
  projects of Step 4, `Tests.Server` and the ratchets pass.
- Defaults: a refusal the facts do not explain is `TOOL-GAP:` and stops.
- Effort: M

### Step 7 - Guard test and docs
- Files: new `Tests.Tools.Advanced/ToolsAdvancedProjectContentTests.cs`, `docs/current/references/reference_architecture_map.md`
- Depends on: 6
- Effect: none
- Change: `ToolsAdvanced_DeclaresNoTypeNamedService`, copied from `ToolsBasicProjectContentTests.cs:6-21`, over
  `typeof(ScanTools).Assembly`. In the architecture map, line 16 names `RoslynSentinel.Services.Advanced` beside `Services.Basic`, and the
  Tools row (line 30) says the Advanced `*Service` classes are in `Services.Advanced`. `CLAUDE.md` needs no edit (its layering line already
  covers `Services.*`).
- Done when: the test passes.
- Defaults: no allow-list.
- Effort: S

### Step 8 - Verify and close
- Files: this plan, the roadmap, TODO.md
- Depends on: 7
- Effect: none
- Change: run the test projects of part 1 Step 1; restart on the final commit; enable with `McpToolsetControl` and call `GetAsyncMigrationProgress`, `DescribeScanDetectors`,
  `InvertAssignments` (`dryRun`), `GenerateClassesFromJson` and `GetSolutionMetrics`; disable them again; record the later test move (I5).
  `SubAgent` needs a model host and is out-of-run.
- Done when: no failure (baseline is 0); live calls succeed; plan closed.
- Defaults: a new failure is fixed only if this plan caused it.
- Effort: S

## Tests

| Test | Behaviour | Asserts | Pass |
| --- | --- | --- | --- |
| `ToolsAdvancedProjectContentTests.ToolsAdvanced_DeclaresNoTypeNamedService` (new) | guard | offending names empty | after Step 6 |
| existing `Tests.Tools.Advanced`, `Tests.Asyncify`, `Tests.Harness` | behaviour unchanged by conversion and move | as today | green after Steps 4, 6 |
| `EnvelopeReferenceRatchetTests` | D1 | no new rows | green after Step 5 |

## Out of scope

- `Tools.Experimental`; moving tests to `Tests.Services.Advanced` (I5); splitting large classes; converting `Services.Basic`.

## Risks and open decisions

- The cross-project `MoveFile` into the new project (Step 6) has not been tried.
- Anchors in Steps 4-8 are from 2026-12-13; Step 4a corrects them.

# Plan: Cut the MCP SDK dependency below Tools.* and add the layering ratchets

**Status:** IMPLEMENTED 2026-12-23. 96301027a (1), cd78511fd (2), e25eb6be9 (3), e845a581b (4), 6bde697b6 + a414b0b6d (5; WireJson enum fix 3f0840edb), e0b7bc9f3 (6), 498920c9c + b4abe294c (7). The MCP SDK leaves `Common` and `Services.*` (7 steps, ratchets R1-R3); `AgentLoop` and two sub-agent files stay on an allowlist until 6f.

**Part of:** [roadmap](../plan_roadmap_layering_and_project_splits.md), Phase 6 (the SDK part of "Done when"; separate from the 6d delivery move).

## Problem
The roadmap's Target state says nothing at or below `Services.*` knows MCP, and `Common` never references the MCP SDK. Today
`ModelContextProtocol` 2.5.0 is a direct package reference in `Common` and `Server.Advanced`; every other project gets it
transitively through `Common`. Live SDK types are used in 13 `Common` files (tool surface, result delivery, progress adapter),
4 `Services.*` files (`RequestContext<CallToolRequestParams>`, `ProgressNotificationValue`), 2 sub-agent files
(`McpClient`) and 3 `AgentLoop` files. No ratchet guards any of it. Evidence: grounding 2026-12-23 (two explorer reports in the
design session); [finding](../../findings/finding_architecture_initiatives_progress_and_gaps.md), gap 1; INBOX ARCH-GAP lines.

## Original intent
Owner, 2026-12-23: "Separate it from 6d, just cut the SDK dependency."
- **Goal:** no project at or below `Services.*` (and no `Common`) references the MCP SDK package or uses its types, except the
  `AgentLoop` and sub-agent files listed in an allowlist until 6f; layering ratchets keep it that way.
- **Hard requirements:** a plan separate from the 6d draft (which is revised regardless); `Build` 0 errors; test baseline 0 failures.
- **Aims:** the ratchets cover the roadmap layering rules that have no test today (R1-R3 below).
- **Non-goals:** the 6c hub move, the full 6d delivery move, the SubAgent feature move (6f), the wire layout, wire or tool-schema changes.
- **Parent target state:** [roadmap Target state](../plan_roadmap_layering_and_project_splits.md): engines and services are a library; `Common` never references the MCP SDK.
- **Interim in this plan:** `ToolResultMarshaller` stays in `Common` behind a hook until 6d moves it; `AgentLoop` and two
  sub-agent files keep an explicit SDK reference until 6f.

## Decision
- 2026-12-23, scope (owner): separate plan from 6d; cut only the SDK dependency (plus the ratchets named in the request).
- 2026-12-23, Q1 (owner): `AgentLoop` and the two sub-agent files stay on an explicit-package, source-scan allowlist until 6f; cutting them now would design 6f here.
- 2026-12-23, Q2 (owner): the closure (`SentinelToolFactory`, `SentinelToolBoundary`, `McpToolSchemaPatcher`, six `ToolSurface/` files, `StrippedToolParameters`, `ToolSignatureCatalogReflection`; plus `ToolsetService` and `IToolFailureMapper`) goes to `Server.Advanced`, matching the Target state. Owner addition: tests that need the moved types move to a test project that already references the SDK, or are changed where they use SDK types wrongly (rather than only adding project references).
- 2026-12-23, Q3 (owner): `ToolResultMarshaller` stays in `Common` until 6d; its `Passthrough` SDK use goes behind an SDK-free hook installed at server startup, removed when 6d moves the marshaller.
- 2026-12-23, Q4 (owner): add ratchets R1 (no MCP SDK namespace use below `Tools.*`, source scan, plus no SDK PackageReference in `Common.csproj`; generated shrink-only baseline listing the `AgentLoop` and sub-agent files until 6f), R2 (project-graph direction read from csproj files) and R3 (nothing at or below `Services.*` references `AgentLoop`; baseline `Services.Advanced` until 6f). Left out: Flavor extension to `Server.Advanced`/`Rendering` (needs its own design) and a no-new-files rule for `ToolSurface`/`AgentLoop`.
- 2026-12-23, test treatment (decided and reported, follows Q2): classification of the 14 test files that use a moved type
  (explorer report 2026-12-23). Class "helper" (serialize with `SentinelToolFactory.WireSerializerOptions` or `NullOmittingSdkOptions`,
  8 files) is changed to use the new SDK-free `WireJson` (these tests use the SDK type wrongly: they only serialize a DTO); no move.
  Class "about the moved type" (`AppliedChangeSummaryWireShapeTests`, `ToolSignatureCatalogReflectionTests`, `ToolCallHintTests`)
  moves to `Tests.Server`, which already references `Server.Advanced`. `LayeringRatchetTests` asserts the old namespace of
  `ToolSignatureCatalogReflection` and is updated to the new one. `BatteryTwentyTests` and `DocumentationWireShapeTests` are Basic-flavor
  and heavy: they change to `WireJson`, they do not move. No test project gains a `Server.Advanced` reference.
- 2026-12-23, probe (MoveFile): dry run of the 12-file closure to `Server.Advanced/ToolSurface` with `namespaceHandling: update`
  refused: the build breaks at `ContentBudget` (`SentinelToolFactory.WireSerializerOptions`), `ToolCallHint` (`ToolSignatureCatalogReflection`),
  `ActiveToolSurface` (22 errors: `McpToolSchemaPatcher`, internal `DeclaringClassByTool` needs `InternalsVisibleTo`) and 9 test files; it
  also reports that a `Common` -> `Server.Advanced` reference would be a cycle. So the seams (Steps 2 and 3) land before the move (Step 6);
  the move call itself is re-dry-run in Step 6.
- 2026-12-23, implementer defaults (settled, in the steps): services take `IProgress<EngineProgress>` and the tool builds the SDK progress
  (`McpProgressAdapter`/`McpProgressExtensions` go to `Tools.Core`); an unused `RequestContext` parameter of `CommentingService.BulkCommentTool` is deleted;
  `ActiveToolSurface`, `ToolCallHint` and `ToolResultMarshaller.Passthrough` reach their SDK helpers through hooks installed at server startup
  (precedent: `ToolCallHint.Current`); `ContentBudget.WireLength` gets an SDK-free default through `WireJson`; explicit package references
  where the SDK stops arriving from `Common`.

- 2026-12-23, differences from the Target state, decided and reported (design review): `ActiveToolSurface` and `ToolCallHint` keep tool-name logic in
  `Common` behind two static hooks until Phase 6e moves hint rendering (interim, like Q3); `ActiveToolSurface.DeclaringClassByTool` becomes public;
  `McpProgressAdapter` moves to `Tools.Core` (toward the target: tool layer).

- 2026-12-23, Readiness (plan-design): independent review clean at 1c890df83 (two rounds; round 2 findings N1-N6 settled in the plan by the designer: path and table fixes, hooks fall back to the old code until Step 6, tests relying on the reflected catalog retarget in Step 5, statics tests `[NonParallelizable]`, no new progress test). Direction check: no change of direction; related growth listed (`WireJson`, interim hooks, test moves).

## Current design
Built: the SDK package leaves `Common.csproj`; 12 files plus `ToolsetService`/`IToolFailureMapper` and `StrippedToolParameters` move to
`Server.Advanced`; four services lose the SDK progress types; three hooks replace three reflection calls; an SDK-free `WireJson` is the one
wire-options definition `Common` and tests use; ratchets R1-R3 with generated baselines. Left out: the marshaller move, 6c, 6f, the
`AgentLoop` interface. Exceptions: `AgentLoop`, `Services.Advanced/SubAgent` keep the SDK until 6f (owner, Q1).
Simplest version: leave the files in `Common` and add only R1 with all 13 files baselined; rejected by the goal (the package must leave `Common`).

## Anchors
| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Common/SentinelToolFactory.cs` | exists |
| path | `RoslynSentinel.Common/SentinelToolBoundary.cs` | exists |
| path | `RoslynSentinel.Common/McpToolSchemaPatcher.cs` | exists |
| path | `RoslynSentinel.Common/ToolSurface/ToolRegistry.cs` | exists |
| path | `RoslynSentinel.Common/ToolSurface/ToolSurfaceController.cs` | exists |
| path | `RoslynSentinel.Common/ToolSurface/ToolSurfaceStartupPopulation.cs` | exists |
| path | `RoslynSentinel.Common/ToolSurface/IToolSchemaPatch.cs` | exists |
| path | `RoslynSentinel.Common/ToolSurface/DefaultToolSchemaPatches.cs` | exists |
| path | `RoslynSentinel.Common/ToolSurface/TextRewriteToolSchemaPatch.cs` | exists |
| path | `RoslynSentinel.Common/ToolSurface/ParameterSurface.cs` | exists |
| path | `RoslynSentinel.Common/ToolSignatureCatalogReflection.cs` | exists |
| path | `RoslynSentinel.Common/ToolsetService.cs` | exists |
| path | `RoslynSentinel.Common/IToolFailureMapper.cs` | exists |
| path | `RoslynSentinel.Common/McpProgressAdapter.cs` | exists |
| path | `RoslynSentinel.Common/Paging/ContentBudget.cs` | exists |
| path | `RoslynSentinel.Common/ToolResultMarshaller.cs` | exists |
| path | `RoslynSentinel.Common/ToolCallHint.cs` | exists |
| path | `RoslynSentinel.Common/ActiveToolSurface.cs` | exists |
| path | `RoslynSentinel.Common/Envelope/WireJson.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Ratchets/SdkReferenceRatchetTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Ratchets/ProjectDirectionRatchetTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Ratchets/AgentLoopReferenceRatchetTests.cs` | absent (new); not git-ignored |
| path | `docs/known-sdk-references-below-tools.txt` | absent (new); not git-ignored |
| path | `docs/known-project-direction-violations.txt` | absent (new); not git-ignored |
| path | `docs/known-agentloop-references.txt` | absent (new); not git-ignored |
| type | `SentinelToolFactory` | exists; public |
| type | `McpToolSchemaPatcher` | exists |
| type | `ToolSignatureCatalogReflection` | exists; public |
| type | `ActiveToolSurface` | exists; visible to Rendering |
| type | `ToolCallHint` | exists; public |
| type | `ToolResultMarshaller` | exists |
| type | `EngineProgress` | exists; used by services |
| type | `McpProgressExtensions` | exists |
| type | `StrippedToolParameters` | exists |
| type | `FlavorReferenceRatchetTests` | exists; visible to Tests.Ratchets |
| type | `LayeringRatchetTests` | exists; visible to Tests.Ratchets |
| type | `AsyncifyService` | exists |
| type | `RefactoringStructuralService` | exists |
| type | `RefactoringSignatureService` | exists |
| type | `CommentingService` | exists |
| probe | `MoveFile` dry run of the 12-file closure | probe record: Decision 2026-12-23 |
| slice | Step 6: 14 files, 2 operations | within tier S3 |
| slice | Step 4: 9 files, 1 operations | within tier S2 |

## Execution rules
Run mode: Batched, 7 steps across `Common`, four service/tool projects, tests and ratchets; Steps 5 and 6 need supervision (a project-graph move and a package drop).
Overlap: the workspace-slice plan (5.5) holds dirty files in `Tools.Basic/WorkspaceTools.cs` and `Services.Basic/ProjectAdmin`; this plan touches none of them. The 6c/6d drafts are on hold. Peer sessions were not checked (`ListAgents` unavailable to the explorer): the dispatcher runs `ListAgents` before Step 1. No baseline is pinned: nothing measures a number against a prior run.
One `Build`/`RunTest` at a time. Never a solution-wide unfiltered test run. Per-step test filters are in the Done-when lines.

| Step | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 7 csproj | 7 | 0 | 7 | D1 (3 files) split in 2 sweeps | implementer-sweep (S1) |
| 2 | 5 (WireJson, SentinelToolFactory, ContentBudget, 2 tests) | 8 | 6 | 1 | D1 | implementer |
| 3 | 4 (ActiveToolSurface, ToolCallHint, ToolResultMarshaller, startup) | 9 | 4 | 2 | D1 | implementer |
| 4 | 8 (4 services, 4 tools) + McpProgressAdapter | 25 | 14 | 5 | S2 (15 files, 50 sites) | implementer-sweep |
| 5 | 11 test files | 11 | 20 | 5 | S2 | implementer-sweep, then test-writer for moves |
| 6 | 13 moved files + 1 test + csproj | 2 operations (MoveType, MoveFile) | about 60 | 3 | S3 | implementer-senior |
| 7 | 3 new tests, 3 baselines, 3 docs | - | - | 2 | D2 | test-writer |

(Step order: 1 packages, 2 WireJson, 3 hooks, 4 services, 5 tests, 6 move, 7 package drop, ratchets and close-out. Steps 1 and 2 pair; Steps 3 and 4 pair.)

## Steps

### Step 1 - Explicit package references (text-neutral)
- Done: 96301027a
- Files: `RoslynSentinel.Tools.Core/*.csproj`, `RoslynSentinel.Tools.Basic/*.csproj`, `RoslynSentinel.Tools.Experimental/*.csproj`, `RoslynSentinel.AgentLoop/*.csproj`, `RoslynSentinel.Services.Advanced/*.csproj`, `RoslynSentinel.Utilities.PlanStepRunner/*.csproj`, `RoslynSentinel.Common/Common.csproj`
- Depends on: none
- Effect: text-neutral.
- Change: add `ModelContextProtocol` (same version as `Server.Advanced`, 2.5.0) as an explicit PackageReference to `Tools.Core`, `Tools.Basic`, `Tools.Experimental`, `AgentLoop`, `Services.Advanced`, `Utilities.PlanStepRunner`; add `Microsoft.Extensions.Logging.Abstractions` and `Microsoft.Extensions.DependencyInjection.Abstractions` to `Common.csproj` (`ToolResultMarshaller` uses DI; `ValidationEngine` and `DiffEngine` use Logging). `Common` keeps its SDK reference until Step 7.
- Done when: `Build` 0 errors.
- Defaults: same version as `Server.Advanced`; a project that still fails to resolve Logging/DI types after Step 5 gets the explicit reference it needs there, not earlier.
- Effort: S

### Step 2 - SDK-free `WireJson` (text-neutral)
- Done: cd78511fd
- Files: `RoslynSentinel.Common/Envelope/WireJson.cs` (new, namespace `RoslynSentinel.Common.Envelope`, the family of `EnvelopeWire` and `WireKeys`; the implementer first checks `WireShapeOptions` in that namespace and extends it instead if it already holds serializer settings), `RoslynSentinel.Common/SentinelToolFactory.cs`, `RoslynSentinel.Common/Paging/ContentBudget.cs`
- Depends on: none (pairs with Step 1)
- Effect: text-neutral (byte-identical wire; guarded by T5).
- Change: `WireJson` holds the one definition of the wire serializer settings that need no SDK type (naming, null omission, encoder). `SentinelToolFactory.WireSerializerOptions` and `NullOmittingSdkOptions` are built from `McpJsonUtilities.DefaultOptions` plus the `WireJson` settings, so no value is maintained twice. `ContentBudget.WireLength` defaults to `WireJson` instead of the factory.
- Done when: `Build` 0 errors; `SentinelToolFactoryParityTests` and the new T5, T6 pass.
- Defaults: if `WireJson` and the SDK-built options cannot be proven byte-identical for the DTO samples in T5, keep `ContentBudget` measuring through an encoder-only `JavaScriptEncoder` option and record the difference as a RESCOPE.
- Effort: S

### Step 3 - Hooks for the three SDK reflection calls (text-neutral)
- Done: e25eb6be9
- Files: `RoslynSentinel.Common/ActiveToolSurface.cs`, `RoslynSentinel.Common/ToolCallHint.cs`, `RoslynSentinel.Common/ToolResultMarshaller.cs`, one startup file in `RoslynSentinel.Server.Advanced` (the existing tool-surface registration, found with `Search` on `ToolSurfaceController` use)
- Depends on: none
- Effect: text-neutral.
- Change: All three hooks are static settable members (precedent: `ToolCallHint.Current`), no constructor injection. (a) `ActiveToolSurface.DeclaredToolSource`: `Func<Assembly[], IReadOnlyDictionary<string, string>>` (tool name to declaring class name; a map, not the patcher's tuple list, so no tuple crosses the boundary); `DeclaringClassByTool` reads it and becomes `public` (accepted widening; `Server.Advanced` is not in `Common`'s `InternalsVisibleTo`); default after Step 6: empty map. (b) `ToolCallHint.FallbackCatalogFactory`: `Func<ToolSignatureCatalog>`; `BuildFallback` calls it instead of `ToolSignatureCatalogReflection.FromLoadedAssemblies`; default after Step 6: an empty catalog. (c) `ToolResultMarshaller.SdkContentPredicate`: `Func<object?, bool>` (true = an SDK content shape the SDK turns into content itself); the internal static `Passthrough` uses it instead of naming `ContentBlock`, `AIContent`, `CallToolResult`; default after Step 6: only null and string pass through. Until Step 6 an unset hook falls back to the existing SDK-backed code, so no test turns red in Step 3. A new `Server.Advanced` static `ToolSurfaceHooks.Install()` sets all three from the existing SDK-bearing implementations (new file in `RoslynSentinel.Server.Advanced/ToolSurface/`); it is idempotent and called from the registration extension that already registers `ToolSurfaceController` (the call site is found with `Search(mode: references)` on `ToolSurfaceController`; it must run for hosted and console composition: `ConsoleMode` registers through the same method). Interim: `ActiveToolSurface` and `ToolCallHint` stay in `Common` until Phase 6e (hint rendering last); the hooks go with that move.
- Done when: `Build` 0 errors; T7 passes; `ToolCallHintTests`, `ActiveToolSurface` tests and the marshaller tests in `Tests.Server` still pass.
- Defaults: until Step 6 a hook not installed falls back to the old SDK-backed path; from Step 6 on it is unavailable and a test that needs it calls `ToolSurfaceHooks.Install()` in its fixture (such a test lives in `Tests.Server`) or sets the member directly. A test that calls `Passthrough` with an SDK type (`ResponseSlotTests`, `ResponseHintsWireShapeTests`) installs the predicate or moves to `Tests.Server`. `DeclaringClassByTool` is public, not another `InternalsVisibleTo` grant.
- Effort: M

### Step 4 - Services stop taking SDK progress types (text-neutral)
- Done: e845a581b
- Files: `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs`, `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`, `RoslynSentinel.Services.Basic/Refactoring/RefactoringSignatureService.cs`, `RoslynSentinel.Services.Advanced/Refactoring/CommentingService.cs`, their tool classes (`AsyncifyTools`, `RefactoringStructuralTools`, `RefactoringSignatureTools`, `CommentingTools`), `RoslynSentinel.Common/McpProgressAdapter.cs` to `RoslynSentinel.Tools.Core`
- Depends on: Step 1
- Effect: text-neutral (the tool schemas are unchanged: the `RequestContext` parameter is injected by the SDK, not part of the schema; verify with the tool-surface goldens).
- Change: the 13 service methods (Asyncify 9, Structural 2, Signature 1, Commenting 1) take `IProgress<EngineProgress>?` instead of `RequestContext<CallToolRequestParams>`; each tool method builds the SDK progress and passes `progress.ToEngineProgress()` as `TypePlacementTools` already does. `CommentingService.BulkCommentTool` drops its unused parameter. `McpProgressAdapter` and `McpProgressExtensions` move to `Tools.Core` with `MoveFile` (`namespaceHandling: update`).
- Done when: `Build` 0 errors; `Search` for `ModelContextProtocol` in the four services returns nothing; the tool-surface golden tests (`ToolSurfaceGoldenTests` family in `Tests.Server`, found with `Search`) pass unchanged; the service tests that pass a request context in `Tests.Services.*` compile. No new progress test: the change is a mechanical parameter swap covered by the build and the existing tool tests, and a service-level progress test needs a compiled solution (not justified).
- Defaults: a test that built a fake `RequestContext` for a service is retargeted to pass `null` or an `IProgress<EngineProgress>` fake; a service method with progress only inside commented-out code keeps no parameter.
- Effort: M (sweep lane, 13 methods in 4 files)

### Step 5 - Retarget and move the tests (text-neutral)
- Done: 6bde697b6, a414b0b6d (extra: 3f0840edb)
- Files: `RoslynSentinel.Tests.Common/AppliedChangeSummaryWireShapeTests.cs` (to `Tests.Server`), `RoslynSentinel.Tests.Common/FileLineChangeTests.cs`, `RoslynSentinel.Tests.Common/ResultErrorFactsTests.cs`, `RoslynSentinel.Tests.Tools.Basic/ToolSignatureCatalogReflectionTests.cs` (to `Tests.Server`), `RoslynSentinel.Tests/ToolCallHintTests.cs` (to `Tests.Server`), `RoslynSentinel.Tests/NearMissRejectionTests.cs`, `RoslynSentinel.Tests/NearMissDisplayTests.cs`, `RoslynSentinel.Tests/ResponseHintsWireShapeTests.cs`, `RoslynSentinel.Tests.Services.Basic/ChangeNamespaceToolTests.cs`, `RoslynSentinel.Tests.Tools.Basic/BatteryTwentyTests.cs`, `RoslynSentinel.Tests.Tools.Basic/DocumentationWireShapeTests.cs`, `RoslynSentinel.Tests.Ratchets/LayeringRatchetTests.cs`
- Depends on: Steps 2 and 3 (the `WireJson` retargets need Step 2; the moved tests install the Step 3 hooks). The `LayeringRatchetTests` namespace update is made in Step 6 together with the move, because the old namespace still holds until then; Step 5 leaves that assertion unchanged.
- Effect: text-neutral (tests only).
- Change: the eight helper-class files use `WireJson` instead of the factory options; the three about-the-type files move to `Tests.Server` (`MoveFile`, `namespaceHandling: update`); `LayeringRatchetTests` is not touched here (Step 6). Tests that call `ToolCallHint` without setting `ToolCallHint.Current` (the reflected fallback catalog; found with `Search(mode: references)` over the test projects, about 25 files) and sit in a project without a `Server.Advanced` reference (for example `Tests.Services.Basic/CallableToolHintTests`) either set `ToolCallHint.Current` from a small fixture catalog (when they need a few tool names) or move to `Tests.Server` (when they need the real catalog); the same for tests that call `ActiveToolSurface.DeclaringClassByTool` or `Passthrough` with an SDK type. Hook tests that set statics are `[NonParallelizable]` with a comment (process-wide statics).
- Done when: `Build` 0 errors; `RunTest` on the moved and retargeted classes passes (`ToolCallHintTests`, `ToolSignatureCatalogReflectionTests`, `AppliedChangeSummaryWireShapeTests`, `FileLineChangeTests`, `ResultErrorFactsTests`, `NearMissRejectionTests`, `NearMissDisplayTests`, `ResponseHintsWireShapeTests`, `ChangeNamespaceToolTests`, `DocumentationWireShapeTests`; not `BatteryTwentyTests` as a whole, one run of its serializer test only).
- Defaults: a test that stays in its project and cannot use `WireJson` (it needs a feature the SDK options add) is a RESCOPE, not a project reference.
- Effort: M

### Step 6 - Move the closure to Server.Advanced (text-neutral)
- Done: e0b7bc9f3
- Files: the 12 files of the closure plus `ParameterSurface.cs` (one `MoveType` of `StrippedToolParameters` first), destination `RoslynSentinel.Server.Advanced/ToolSurface/` (all `ToolSurface/` sources), `RoslynSentinel.Server.Advanced` csproj if needed
- Depends on: Steps 2, 3, 4 and 5 (tests retargeted and moved first, so the move call breaks no test)
- Effect: text-neutral.
- Change: `MoveType` `StrippedToolParameters` from `ParameterSurface.cs` to its own file; then one `MoveFile` call for the 13 files with `namespaceHandling: update`; the call is dry-run first and must succeed with an empty `leftBehind` (a file listed there is a finding, not a fallback to `movableSubsetOnly`). The `ToolSignatureCatalogReflection` namespace becomes the folder namespace; in the same slice `LayeringRatchetTests` asserts the new namespace (or, if the pilot assertion no longer has a meaning, is reduced to the rule it still enforces and the removed line is noted in the commit) and `RunTest` on `LayeringRatchetTests` passes.
- Done when: `Build` 0 errors; T8 passes; `Search(mode: text, query: "ModelContextProtocol", fileGlob: "RoslynSentinel.Common/**/*.cs")` returns zero hits, and `Common.csproj` still compiles with the package reference; `Search` for `ModelContextProtocol` and `AIContent` in the staying `Common/ToolSurface/` files returns nothing.
- Defaults: after the move the old SDK-backed fallbacks in `ActiveToolSurface`, `ToolCallHint` and `ToolResultMarshaller` are deleted (defaults become empty, T8 passes) and `RunTest` on the Step 5 test classes passes; `<see cref>` references to `SentinelToolFactory` in the staying `IToolResultMarshaller` and `ResultMarshallerOptions` files become plain `<c>` text (new CS1574 warnings are compared with `docs/known-build-warnings.*.txt`); `namespaceHandling: update`; if the dry run still lists a compile error bound to a file outside the move set, include that file in the move only when it uses the SDK, otherwise record a RESCOPE.
- Effort: M (`implementer-senior`; one tool call plus fix-ups)

### Step 7 - Drop the package from Common; ratchets R1-R3; close-out
- Done: 498920c9c, b4abe294c
- Files: `RoslynSentinel.Common/Common.csproj`, `RoslynSentinel.Tests.Ratchets/SdkReferenceRatchetTests.cs` (new), `RoslynSentinel.Tests.Ratchets/ProjectDirectionRatchetTests.cs` (new), `RoslynSentinel.Tests.Ratchets/AgentLoopReferenceRatchetTests.cs` (new), `docs/known-sdk-references-below-tools.txt`, `docs/known-project-direction-violations.txt`, `docs/known-agentloop-references.txt` (new, generated), `docs/current/plans/plan_roadmap_layering_and_project_splits.md`, `docs/current/references/reference_architecture_map.md`, `docs/current/TODO.md`
- Depends on: Steps 1 to 6
- Effect: text-neutral.
- Change: remove the `ModelContextProtocol` PackageReference from `Common.csproj`; fix any project that then misses a package by adding only these references: `Microsoft.Extensions.Options` or `Microsoft.Extensions.AI.Abstractions` to `Common` if the build asks for them, and the SDK to a test project only if it fails (every test project reaches `Tools.Core` through `Tests.Support.Basic`, which has the SDK from Step 1); any other missing type is a RESCOPE. Add R1, R2, R3 (test table T1-T4), baselines generated with `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`, each baseline line with a reason. R2 reads every non-test csproj, assigns each project a layer by name from one table in the test (an unlisted project fails the test), and fails a reference that points up; today's violations go into the baseline (one line each, with a reason) and get an XML comment `<!-- TODO: <violation> -->` beside the `ProjectReference`. Update the roadmap (Phase 6 row, "Interim today" SDK row, Status line), the architecture map and TODO.md; search for leftover stubs.
- Done when: `Build` 0 errors; T1-T4 pass; `Search(mode: text, query: "NotImplementedException", fileGlob: "RoslynSentinel.Common/Envelope/WireJson.cs")` returns nothing; `Search` of `Common.csproj` text for `ModelContextProtocol` returns nothing; the roadmap Phase 6 row names this plan.
- Defaults: a baseline entry stays only if the file is on the Q1 allowlist or the violation is listed in R2's baseline; an unexpected R1 hit is fixed, not baselined.
- Effort: M

## Test table

| # | Test (class.method) | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- | --- |
| T1 | `SdkReferenceRatchetTests.NoSdkNamespaceUseBelowTools` | ratchet | no `using ModelContextProtocol` or qualified SDK name in source of `Common`, `Git`, `Engines.*`, `Services.*`, `AgentLoop`, `Rendering` outside the baseline | file scan | set of offending files equals `docs/known-sdk-references-below-tools.txt` | equal; stale entries fail |
| T2 | `SdkReferenceRatchetTests.CommonProjectHasNoSdkPackageReference` | ratchet | `Common.csproj` has no `ModelContextProtocol*` PackageReference | csproj read | count == 0 | 0 |
| T3 | `ProjectDirectionRatchetTests.ReferencesPointDownTheLayerTable` | ratchet | every csproj ProjectReference points to the same or a lower layer | csproj read | violations equal `docs/known-project-direction-violations.txt`; every project has a layer | equal |
| T4 | `AgentLoopReferenceRatchetTests.NothingAtOrBelowServicesReferencesAgentLoop` | ratchet | no project below `Tools.*` references `AgentLoop` | csproj read | offenders equal `docs/known-agentloop-references.txt` | equal (baseline: `Services.Advanced`) |
| T5 | `WireJsonTests.SerializesLikeSdkWireOptions` | unit (`Common` type, test in `Tests.Server`) | `WireJson` options and `SentinelToolFactory.WireSerializerOptions` produce identical JSON for sample DTOs (an envelope, a nullable-heavy DTO, a string with non-ASCII) | in-memory samples; in `Tests.Server` (sees the factory) | JSON strings equal | equal |
| T6 | `ContentBudgetTests.WireLengthDefaultMatchesSdkOptions` | engine | `ContentBudget.WireLength(s)` equals the length measured with the SDK options for the same string | in-memory | lengths equal | equal |
| T7 | `ServerStartupHooksTests.InstallsToolSurfaceHooks` | server | after server composition `ActiveToolSurface`, `ToolCallHint` and `ToolResultMarshaller` hooks are installed and return the SDK-backed results (declared tools non-empty; catalog has tool names; an SDK `CallToolResult` passes through) | existing `Tests.Server` composition fixture | non-empty and pass-through flags | true |
| T8 | `ToolSurfaceHookDefaultsTests.UnsetHooksUseSafeDefaults` | unit | unset hooks: `DeclaringClassByTool` is empty, `ToolCallHint` fallback is an empty catalog, `Passthrough` passes only null and string | in-memory, hooks reset in TearDown; `[NonParallelizable]` (process-wide statics) | counts and flags | as stated |

Every Decision-log behaviour maps to a test: Q4 to T1-T4; Q3 to T7, T8 and the existing marshaller tests; Q2 and the test treatment to the Step 6 done-when
lists; the defaults (progress, hooks, `WireJson`) to T5-T8 and the existing tool-surface goldens (a `Search` for the golden test class in `Tests.Server` is the first action of Step 4). The staying `Common/ToolSurface` files (`ToolSurfaceFilter`, `ToolSurfaceStartupRequest`, `ToolSurfaceSnapshot`, `ToolsetFileLoader`, `ToolsetResolver`, `ToolsetModels`, `ParameterRules`, `HintGaps`) keep their namespace; moved files take the folder namespace under `Server.Advanced`. Fixtures are in-memory except T7 (composition
root, existing); T1-T4 read files only.
Size: blast radius from the probe: `SentinelToolFactory` 9+ non-test users, `ToolSignatureCatalogReflection` 5+, `ActiveToolSurface` 22 compile errors; tests that
assert the old behaviour are the 14 files of the test-treatment entry. Schema or description size: none (no tool schema or description changes).

## Out of scope
6c hub move, 6d delivery move beyond what the SDK cut needs (`ToolResultMarshaller`, `ToolCallContext`, `WirePaths`, `EnvelopeWire`, pagers, envelope types), 6f SubAgent feature move and the `AgentLoop` interface, the single-data wire layout, ratchets R4 (Flavor for `Server.Advanced`/`Rendering`) and R5 (no new files in `ToolSurface`/`AgentLoop`).

## Risks and open decisions
1. R2 baseline size is unknown until the first run; violations found are baselined with a `// TODO:`, not fixed here. If the baseline exceeds about 20 lines, report it and cut the layer table to the rule it can enforce (Services up, Engines up) rather than delaying R1 and R3.
2. `WireJson` byte-identity with the SDK-built options is a hypothesis guarded by T5; fallback in Step 2 Defaults.
3. Whether `ModelContextProtocol.Core` alone holds `McpClient` (would let `AgentLoop` reference the smaller package) is unverified; Step 1 uses the full package.
4. `ToolCallHintTests` may be movable without `Tests.Server` if it installs a fake catalog through the new hook; Step 6 moves it unless that is a one-line change.
5. The 6d draft assumed the factory options carry no SDK type; its Step 1 is superseded by this plan's Step 2 and the 6d draft needs revising when it is re-planned (note for the 6d re-plan, not a step here).
6. The planned `ToolSignatureCatalogReflection` namespace (`Services.Core.Hints` today) changes with the move; the Decision entry of the namespace-first pilot is history.

# Plan: Pilot the exception channel (Phase 4.1b): exceptions carry facts, the Services layer writes the hint text

**Status:** IMPLEMENTED 2026-12-02. a3c3100b, ab244125, 6135a6a8, 8d688c5f, 60fdff25, 6120371a, 01ca0a91, 0feab836, aee5ea57, ea7dfad3. Full run at aee5ea57: only the 5 failures that predate the plan (INBOX 2026-12-01 23:30).

## Problem

Phase 4.1 proved the fact channel for results (`DocTrailerEngine` reports facts, `Services.Core` renders them). Exceptions still write tool text
themselves (`ToolCallHint.Call` inside the message passed to a `ToolException`), and the mapper that turns them into wire text
(`ToolErrorMapper.ToResultError`, `ToErrorMessage`, `Common/ToolErrorMapper.cs`, namespace `RoslynSentinel.Services.Core`) sits in `Common` with no
render step. Source: roadmap [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md), "Phase 4.1b"; design basis
D-Q38, D-Q61, D-Q99, D-Q110, D-Q111 in
[proposal_engines_report_facts_tool_layer_writes_text.md](../../proposals/proposal_engines_report_facts_tool_layer_writes_text.md).

Goal: the mapper moves to the `Services.Core` project and renders the facts an exception carries; the exception base gains an `init`
`EngineHints` slot; one exception site (`ThreadSafetyEngine.cs:131`) is converted end to end with unchanged wire text; every route from an exception
to wire text is inventoried in a reference doc.

Non-goals: converting more than one site (Phase 5), git hints (4.1c), renaming `ToolException`, the `EngineError` fold (D-Q57), the rethrow of the two
`Common` catches (proposal S1a), the batch path, any wire text change.

"It worked": pins through the tool unchanged (T0, T8); the converted site carries a fact, not tool text; the route inventory exists.

## Decision

- **2026-12-02, Q6 = A (owner). D-Q6: one plan, two slices.** Plumbing (mapper kernel, move, render step) first and text-neutral; then the exception slot use and the converted site.
- **2026-12-02, Q1 = A (owner). D-Q1: only the mapper routes render.** Routes: the 146 tool catches, `CallToolFailureHandler.cs:78`, `ValidateAndApplyService` (per D-Q3, un-rendered), `ToErrorMessage`. Others are classified (Appendix A): tool/server-layer text (allowed), engine text bypassing the mapper (accepted gap, Phase 5), Build/RunTest (deferred to 4.2).
- **2026-12-02, Q7 = B (owner). D-Q7: the inventory is a reference doc** `references/reference_exception_wire_routes.md`, written in Step 2; no drift test.
- **2026-12-02, Q2 = A (owner). D-Q2: the converted site is `ThreadSafetyEngine.cs:131`** (`ConvertLockToSemaphoreSlimAsync`, method has no block body). Evidence: pin `Tests.Server/ThreadSafetyEngineMissTests.cs:69-79` goes through `ToResultError`; no engine-level test asserts the message (investigation Q18, 2026-12-02: callers at `BatteryTwentyThreeTests.cs:240,249`, `ThreadSafeLockGotchaTests.cs:123`, `BH05_ConvertLockOverloadBugTests.cs:118` assert code only).
- **2026-12-02, Q8 = A (owner). D-Q8: names** `ThreadSafetyHint(ThreadSafetyHintKey Key, string FilePath, string MethodName)`, `ThreadSafetyHintKey.MethodHasNoBlockBody` (both `Engines.Basic`, mirroring `DocHint`), `ThreadSafetyHintRendering` (`Services.Basic`, mirroring `DocTrailerHintRendering`).
- **2026-12-02, Q5 = A (owner). D-Q5: re-throw sites untouched.** D-Q110 is reworded: no wrapping constructors exist (the base has only `ctor(string)`); a re-throw copies `EngineHints` when its area converts (Phase 5); the sites (about 9, for example `BuildEngine.cs:339`, `TestRunEngine.cs:173,228`, `SymbolNavigationEngine.cs:1640,2015`) are listed in the inventory doc.
- **2026-12-02, Q4 = default (owner confirmed). D-Q4:** `IReadOnlyList<IEngineHint> EngineHints { get; init; } = []` on `ToolException`, no `HintsRendered` flag (D-Q110, D-Q121); exceptions are not wire DTOs, so no `[JsonIgnore]` test.
- **2026-12-02, Q3 = E (owner). D-Q3: a render-less kernel stays in `Common`.** The 2 `ValidateAndApplyService` catches (`:76,136`) call the kernel; the `Services.Core` mapper wraps the kernel and renders. Rethrow rejected for this plan: investigation Q21 (2026-12-02) found it changes control flow in `TestCategoryApplyEngine.cs:150-157` (the project loop would abort and lose earlier projects' ChangeIds; the engine cannot call the mapper) and `QualifyCrefsService.cs:180` (OCE would propagate instead of a `Cancelled` result); that refactor is its own plan (TODO at `ValidateAndApplyService.cs:72,132`). The 2 catches stay un-rendered (accepted gap; they wrap I/O and validation-engine exceptions that carry no facts: reading, not yet tested). Q20 dropped.
- **2026-12-02, Q9 = A (owner). D-Q9: `Services.Core` reference only.** Each project adds `Services.Basic` when its area converts. Readiness round 1 (2026-12-02) found `Tests` and `Tests.Basic` already reach `Services.Core` transitively (`Tests.Support.Basic` -> `Tools.Basic` -> `Services.Basic` -> `Services.Core`, no `PrivateAssets`), so the direct edits shrink to `Tools.Advanced` and `Tools.Experimental`; `Tests`/`Tests.Basic` get a direct line only if `Build` says otherwise. `Tests.Server` and `Tests.Tools.Basic` already see it.
- **2026-12-02, Q22 = approved (owner). D-Q22: item-11 exception for test T0.** A full-sentence wording pin through the tool (the wording is what the move must leave unchanged); built from `ToolCallHint.Call` for the call fragment and one tail constant, so the only literal is the tail.
- **2026-12-02, Q15-Q17 = implementer defaults (investigation).** Q15: the move is one `MoveFile` call (`namespaceHandling: keep`, `addProjectReferences: true`) after `Common` stops referencing the mapper; project references for callers are `.csproj` `Edit`s (no add-reference tool exists, `McpServerStatus` 2026-12-02). Q16: remove baseline line `docs/known-services-namespace-users.txt:27` AND the `using RoslynSentinel.Services.Core;` at `ValidateAndApplyService.cs:9` in Step 4b (the ratchet counts any `RoslynSentinel.Services.` using, `LayeringRatchetTests.cs:226-233`, and fails on an entry that no longer matches, `:51`); the `ThreadSafetyEngine.cs` baseline line (`:71`) stays (the unconverted sites at `:50,136` still use `ToolCallHint`); regenerate `docs/generated/architecture_projects.md` after the reference edits (`Tests.Server/ArchitectureDocFreshnessTests.cs:160-167`). Q17: `ServicesHintInfrastructureTests.ProductionAssemblies` already lists `Engines.Basic` and `Services.*` (`:19-26`), so `ThreadSafetyHint` is covered with no change.
- **Tool probe, 2026-12-02: `MoveFile` dry run** `Common/ToolErrorMapper.cs` -> `Services.Core/ToolErrorMapper.cs` (`keep`, `addProjectReferences: true`): refused, "would close a project cycle ... Common references ToolErrorMapper" (`ValidateAndApplyService.cs:76,136`; `Common` also has the cref at `DocumentLookup.cs:48`). Design change: Steps 4a/4b cut the `Common` references first; Step 5 starts with a dry run of the same call.
- **2026-12-02, readiness round 1 (explore-tier2, sonnet), NOT CLEAN, 10 findings applied:** 4b also removes the using; the fact and the renderer land in one step (a fact without a renderer fails `EveryFactType_HasExactlyOneRenderer`); the mapper wrapper pattern-matches `ToolException`; two csproj edits dropped; T5 asserts no tail literal; both test classes `[NonParallelizable]`; the test table exists; Step 1 names its usings; stale anchors fixed.
- **2026-12-02, Readiness (plan-design): independent review clean at 83e8ba30.** Round 2 added N1-N3 (Step 5 runs T0; PlacementGraphTests left alone; Step 3 creation order), round 3 clean.

## Current design

Built:
- `ToolException.EngineHints` (`init`, default `[]`, no flag). `ThreadSafetyHint` and `ThreadSafetyHintKey` (`Engines.Basic`); `ThreadSafetyHintRendering : IEngineHintRenderer<ThreadSafetyHint>` (`Services.Basic`) rendering `ToolCallHint.Call("GetMethodSource", ("filePath", f), ("methodName", m)) + " shows the method as declared."` when `HintRenderContext.IsCallable("GetMethodSource")` (it uses `Call`, not `Next`, which prefixes "Next: ").
- Kernel in `Common`: `ToolErrorDetail.ToResultError(Exception, string context)` and `ToErrorMessage(Exception, string context)` (the moved bodies of today's mapper, including the missing-target side channel and `ToCodeAndMessage`). `ToolErrorMapper` moves to `Services.Core` (same namespace, same signatures `ToResultError(Exception, ISolutionProvider, string)` and `ToErrorMessage(...)`, so the 146 call sites and the handler do not change), calls the kernel, then, for a `ToolException` with facts, appends `HintDiscovery.RenderHints(toolEx.EngineHints)` joined by one space (append-only, D-Q100); with no facts no discovery call is made (hot path, failure path only).
- `ThreadSafetyEngine.cs:128-132` throws the shortened message plus the fact; wire text identical on an unrestricted surface; where `GetMethodSource` is not callable the sentence is omitted (D-Q92).
- Reference doc `reference_exception_wire_routes.md` (Appendix A).
Left out: rethrow of the 2 `Common` catches; batch path; re-throw sites; Build/RunTest routes; further converted sites; `Services.Basic` references for `Tools.*`.
Exceptions: item 11 (D-Q22). Item 4 is a justification only: the kernel is moved code in the existing `Common/ToolErrorDetail.cs` (19 lines), no net growth in `Common`.

Design review (checklist 1-7), 2026-12-02: 1 pass (named types, no tuples, no new wire DTO); 2 pass (sentence tail only in the renderer, tool name one const, hint key an enum); 3 pass (reuses `HintDiscovery.RenderHints`, `IEngineHintRenderer<T>`, `HintRenderContext`, the `DocHint` pattern; `DocTrailerHintRendering.AppendSentences` is private and Docs-specific, so the mapper has its own 5-line append); 4 pass with justification (kernel is moved code; mapper lands in its layer; no touched file over 1500 lines; `plan_unknown_parameter_rejection_reduction` also edits `ToolException.cs`, see Execution rules); 5 pass (146 mapper call sites plus the handler need no source change; the next converted site is one fact, one renderer entry, one throw edit); 6 pass (typed `FilePath`/`MethodName`, no text read); 7 simplest version: render inside `Common` is impossible (the renderer is above it); the next simplest, rethrow of the 2 catches, changes control flow (Q21), so kernel plus wrapper is the smallest text-neutral route.

## Test table (checklist 8-11)

All tests are in-process (items 9, 10); the fake `ISolutionProvider` is `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs` (the mapper ignores it; existing tests also pass `null!`).

| # | Test (class.method) | Project | Behaviour | Asserts | Pass criterion |
| --- | --- | --- | --- | --- | --- |
| T0 | `ThreadSafetyEngineMissTests.ConvertLockToSemaphoreSlim_ExpressionBodiedMethod_PinsFullSentence` (Step 1) | Tests.Server | wire text of the no-block-body miss (D-Q22 exception) | message ends with `ToolCallHint.Call(...)` plus the tail constant, contains the factual sentence | green before Step 5 and after Step 6 |
| T1 | `ToolErrorMapperRenderTests.ToResultError_AppendsRenderedFact` (Step 5t) | Tests.Tools.Basic | the mapper appends a rendered fact | `Message` equals kernel message + one space + `HintDiscovery.RenderHints(facts)[0]`; `Code` equals the exception's `ErrorCode` | equal |
| T2 | `...ToResultError_NoHints_EqualsKernel` | Tests.Tools.Basic | no facts, no change | `ResultError` equals the kernel's (code, message, detail) | equal |
| T3 | `...ToResultError_RestrictedSurface_OmitsSentence` | Tests.Tools.Basic | a not-callable tool drops the sentence | `Message` equals the kernel message | equal |
| T4 | `...ToErrorMessage_AppendsRenderedFact` | Tests.Tools.Basic | string form renders too | as T1 on the string | equal |
| T5 | `ThreadSafetyHintRenderingTests.Render_Callable_StartsWithCallFragment`, `Render_NotCallable_ReturnsNull`, `Render_UnknownKey_ReturnsNull` | Tests.Tools.Basic | renderer output | starts with `ToolCallHint.Call("GetMethodSource", ...)` and is longer than it (the tail is present; no tail literal outside T0); null cases | pass |
| T6 | `ToolExceptionHintsTests.EngineHints_DefaultsEmpty_InitSets` (Step 3t) | Tests.Basic | the slot | count 0 by default; count 1 and the same fact instance after `init` | pass |
| T7 | existing `ServicesHintInfrastructureTests.EveryFactType_HasExactlyOneRenderer` (`:49`) | Tests.Tools.Basic | one renderer per fact | picks up `ThreadSafetyHint` unchanged | green from Step 3 on |
| T8 | existing `ThreadSafetyEngineMissTests` pin (`:69-79`) and engine callers (`BatteryTwentyThreeTests`, `ThreadSafeLockGotchaTests`, `BH05_ConvertLockOverloadBugTests`, `AmbiguousNameTargetStep9Tests`) | Tests.Server / Tests.* | unchanged behaviour through the tool | unchanged | green after Step 6 |

Every Decision maps to a test: D-Q1 (T1-T4), D-Q2 (T0, T8), D-Q3 (T2, `LayeringRatchetTests`), D-Q4 (T6), D-Q8 (T5, T7), D-Q9 (`Build`), D-Q22 (T0). Contract-changing blast radius: direct mapper tests are 17 call lines in `ResultStatusTests`, `ErrorPolicyMissingTargetTests`, `SolutionLoadTimeoutExceptionTests` (none asserts hint text); the `LayeringRatchetTests` mentions at `:76`, `:207`, `:212` assert only the namespace and stay green after the move.

## Execution rules

Run mode: Batched (10 step rows, two pairing opportunities, a project move needing supervision).

- Build gate: `Build` 0 errors before each commit; one `Build`/`RunTest` at a time; the dispatcher builds, lanes edit. Test baseline: the known failures in `docs/current/references/reference_known_failing_tests.md` are not new; every other failure is.
- Overlap: no peer session holds files in this area (`ListAgents` 2026-12-02: peers on the roadmap plan (idle), Git tests parallelization, modeleval script). `plan_unknown_parameter_rejection_reduction.md` (IN PROGRESS, Step 4b) edits `ToolException.cs`; before Step 3 run `Git(status)` and `Search` the file for `TODO`; if `ToolException.cs` is dirty, ask the owning session (`WHOAREYOU`/`OWNS`). Baseline pin: HEAD 83e8ba30 (a modeleval-script commit touching no file in this plan; no baseline-dependent measurement).
- No tool description, parameter or response change, so no schema-budget delta.
- Tool routes (probes): `MoveFile` (Step 5; probe above), `Edit` on `.csproj` (non-C#, allowed), `CreateFile` for new `.cs`/`.md`, `Member`/`ReplaceSnippet` for edits. If `MoveFile` is inactive: `McpServerStatus(toolListing: inactive, toolNameFilter: MoveFile)` then `McpToolsetControl`.
- ASCII only in code comments and docs. New test files: no global using of a `RoslynSentinel.Services.*` namespace (`LayeringRatchetTests.cs:158`); add the using per file.

Sizing (`.claude/implementer-tiers.json`: depth tier D1 = 3 files, 10 edits, 25 tool calls):

| Step | Files | Edits | Call sites | Projects | Limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 1 | 1 | 0 | 1 | D1 | test-writer |
| 2 | 1 (md) | 1 | 0 | 0 | n/a | dispatcher (doc) |
| 3 | 3 | 5 | 0 | 3 | D1 | implementer |
| 3t | 1 | 1 | 0 | 1 | D1 | test-writer |
| 4a | 2 | 5 | 0 | 1 | D1 | implementer |
| 4b | 3 (one txt) | 4 | 2 | 1 | D1 | implementer |
| 5 | 3 (1 move, 2 csproj) + regenerated doc | 5 | 146 unchanged | 5 | new route | implementer-senior |
| 5t | 2 | 2 | 0 | 1 | D1 | test-writer |
| 6 | 1 | 1 | 1 production, 17 test | 1 | D1 | implementer |
| 7 | 3 (md) | 3 | 0 | 0 | n/a | dispatcher (docs) |

## Steps

Pairs (disjoint files, different projects): Step 1 with Step 3; Step 3t with Step 4a. The dispatcher builds once per pair.

### Step 1 - Pin today's full sentence through the tool (T0)
- Done: a3c3100b
- Files: `RoslynSentinel.Tests.Server/ThreadSafetyEngineMissTests.cs` (class `ThreadSafetyEngineMissTests : CodeTransformMissFixtureBase`, existing pin at `:69-79`).
- Depends on: none
- Effect: text-neutral (a new test only).
- Change: add `using RoslynSentinel.Services.Core.Hints;` to the file (a global using of it is banned) and the test `ConvertLockToSemaphoreSlim_ExpressionBodiedMethod_PinsFullSentence` beside the existing one (same fixture and call: `Tools.ApplyMethodCodeTransform("miss test", path, "Read", "convert_lock_to_semaphore_slim")` through `AssertNotFound`, with `path` built exactly as the existing test builds it). Assert the returned message ends with `ToolCallHint.Call("GetMethodSource", ("filePath", path), ("methodName", "Read"))` followed by one private tail constant `" shows the method as declared."` and contains `"holds no lock statement to convert."`.
- Done when: `RunTest` filter `ThreadSafetyEngineMissTests` passes on unchanged production code.
- Defaults: if the filePath in the message differs from `path` (check the failing output), assert against the form the message holds, never loosen to `Contain`; unspecified extras are a RESCOPE.
- Effort: S

### Step 2 - Write the route inventory reference doc (D-Q7)
- Done: ab244125
- Files: `docs/current/references/reference_exception_wire_routes.md` (new; follow `docs/current/templates/README.md`, references folder).
- Depends on: none
- Effect: text-neutral (docs only).
- Change: dispatcher writes the doc from Appendix A below, re-verifying each anchor with `Search`/`GetFileOutline` first (anchors drift) and recording the class (mapper renders / tool-or-server text, allowed / engine text bypassing the mapper, accepted gap for Phase 5 / Build-RunTest, deferred to 4.2). Also list the re-throw sites (D-Q5) and state that the 155 production `ex.Message` hits (2026-12-02) are mostly logs and `ResultError` builds, not an exhaustive list of DTO flows.
- Done when: the file exists, is not git-ignored (checked: `git check-ignore` exits 1), and each Appendix A row has a verified `file:line`.
- Defaults: a row whose anchor no longer resolves is recorded as "moved, see <new anchor>"; no new routes are added without a class.
- Effort: S

### Step 3 - Contract: the exception slot, the fact type and its renderer
- Done: 6135a6a8
- Files: `RoslynSentinel.Common/ToolException.cs` (add `using RoslynSentinel.Common.EngineHints;`; add the property to `public abstract class ToolException : Exception, IOperationError` after `StructuredDetail`, `:32`); `RoslynSentinel.Engines.Basic/ThreadSafetyHint.cs` (new, namespace `RoslynSentinel.Engines.Basic`); `RoslynSentinel.Services.Basic/ThreadSafetyHintRendering.cs` (new, namespace `RoslynSentinel.Services.Basic`).
- Depends on: none. Pairs with: Step 1.
- Effect: text-neutral (new members, nothing throws the fact yet).
- Change: (1) in `ToolException` add `public IReadOnlyList<IEngineHint> EngineHints { get; init; } = [];` with a doc comment: facts the Services layer renders into sentences; a re-throw copies it when its area converts. (2) `ThreadSafetyHint.cs`: `public enum ThreadSafetyHintKey { MethodHasNoBlockBody }` and `public sealed record ThreadSafetyHint(ThreadSafetyHintKey Key, string FilePath, string MethodName) : IEngineHint;` mirroring `DocHint.cs` (summary comments; names are situations, not wording). (3) `ThreadSafetyHintRendering.cs`: `public sealed class ThreadSafetyHintRendering : IEngineHintRenderer<ThreadSafetyHint>` (public, parameterless constructor so `HintDiscovery` finds it; layout and usings as `DocTrailerHintRendering.cs`: `Common.EngineHints`, `Engines.Basic`, `Services.Core`, `Services.Core.Hints`), with `private const string ToolName = "GetMethodSource";` and `private const string Tail = " shows the method as declared.";`; `Render(ThreadSafetyHint fact)` returns `null` when `!HintRenderContext.IsCallable(ToolName)`, otherwise for `MethodHasNoBlockBody` returns `ToolCallHint.Call(ToolName, ("filePath", fact.FilePath), ("methodName", fact.MethodName)) + Tail`; an unknown key returns `null`. The fact and the renderer land in this one step because `EveryFactType_HasExactlyOneRenderer` fails for a fact without a renderer. Order (definitions before users, each write compile-green): `ToolException.cs` (one `batchEdits` call), then `CreateFile` `ThreadSafetyHint.cs`, then `CreateFile` `ThreadSafetyHintRendering.cs`.
- Done when: `Build` 0 errors; `RunTest` filter `ServicesHintInfrastructureTests` passes (T7).
- Defaults: no constructor change on any subclass (D-Q110); no `[JsonIgnore]`; the tail is exactly today's wording (`ThreadSafetyEngine.cs:131`); do not use `ToolCallHint.Next` (it prefixes "Next: "); unspecified behaviour is a RESCOPE.
- Effort: S

### Step 3t - Test the slot (T6)
- Done: 8d688c5f
- Files: `RoslynSentinel.Tests.Basic/ToolExceptionHintsTests.cs` (new).
- Depends on: Step 3. Pairs with: Step 4a.
- Effect: text-neutral.
- Change: `EngineHints_DefaultsEmpty_InitSets`: `new ToolNotFoundException("m")` has `EngineHints.Count == 0`; with `{ EngineHints = [fact] }` where `fact = new ThreadSafetyHint(ThreadSafetyHintKey.MethodHasNoBlockBody, "F.cs", "M")` it has count 1 and `Is.SameAs(fact)` for the first element. `Tests.Basic` references `Engines.Basic` and `Common` (as `ResultStatusTests`); namespace `RoslynSentinel.Tests.Basic`.
- Done when: `RunTest` filter `ToolExceptionHintsTests` passes (NUnit 5: `Assert.That`).
- Defaults: unspecified assertions are a RESCOPE.
- Effort: S

### Step 4a - The kernel in Common
- Done: 60fdff25
- Files: `RoslynSentinel.Common/ToolErrorDetail.cs` (19 lines, `public static class ToolErrorDetail`, namespace `RoslynSentinel.Common`); `RoslynSentinel.Common/ToolErrorMapper.cs` (74 lines).
- Depends on: none. Pairs with: Step 3t.
- Effect: text-neutral.
- Change: move the bodies of `ToolErrorMapper.ToResultError`, `ToErrorMessage` and the private `ToCodeAndMessage` into `ToolErrorDetail` as `public static ResultError ToResultError(Exception ex, string context)`, `public static string ToErrorMessage(Exception ex, string context)` and a private `ToCodeAndMessage(Exception, string)` (the unused `ISolutionProvider` parameter is dropped there; keep the `ToolCallContext.Current?.RecordMissingTarget(...)` side channel and the `extraDetail` logic exactly; everything used is public in `Common`). Then `ToolErrorMapper.ToResultError(ex, wm, context)` and `ToErrorMessage(...)` keep their signatures and delegate to the kernel (`wm` stays unused, as today). Doc comment on the kernel: render-less; the mapper in the Services layer adds hints.
- Done when: `Build` 0 errors; `RunTest` filters `ResultStatusTests`, `ErrorPolicyMissingTargetTests` pass unchanged.
- Defaults: behaviour identical to today; unspecified behaviour is a RESCOPE; no new type in `Common`.
- Effort: S

### Step 4b - Cut the Common references to the mapper
- Done: 6120371a
- Files: `RoslynSentinel.Common/ValidateAndApplyService.cs` (`:9` using, `:76`, `:136`; the TODO comments at `:72`, `:132` stay and move up one line); `RoslynSentinel.Common/DocumentLookup.cs` (`:48` cref); `docs/known-services-namespace-users.txt` (line 27, `RoslynSentinel.Common/ValidateAndApplyService.cs`).
- Depends on: Step 4a
- Effect: text-neutral (same code, same message text: the kernel builds the identical `ResultError`).
- Change: replace `ToolErrorMapper.ToResultError(ex, workspaceManager, $"{operationName} pre-image read")` with `ToolErrorDetail.ToResultError(ex, $"{operationName} pre-image read")` and the same for `pre-validate`; delete `using RoslynSentinel.Services.Core;` at `:9` if nothing else in the file needs it (the ratchet counts it, `LayeringRatchetTests.cs:226-233`); in `DocumentLookup.cs:48` change `<see cref="ToolErrorMapper"/>` to `<c>ToolErrorMapper</c>`; delete baseline line 27. `DocumentLookup.cs` keeps its using and stays in the baseline.
- Done when: `Build` 0 errors; `Search(mode: text, query: "ToolErrorMapper", fileGlob: "RoslynSentinel.Common/**")` finds only `ToolErrorMapper.cs` itself and comments naming it; `RunTest` filter `LayeringRatchetTests` passes.
- Defaults: if `ServicesNamespaceUsers_BelowTheServicesLayer_AreInTheBaseline` or `Baseline_OnlyShrinks...` names another file, that is a RESCOPE (report, do not edit more baseline lines).
- Effort: S

### Step 5 - Move the mapper to Services.Core and add the render step
- Done: 01ca0a91
- Files: `RoslynSentinel.Common/ToolErrorMapper.cs` (moves to `RoslynSentinel.Services.Core/ToolErrorMapper.cs`, then edited); `RoslynSentinel.Tools.Advanced/RoslynSentinel.Tools.Advanced.csproj` and `RoslynSentinel.Tools.Experimental/RoslynSentinel.Tools.Experimental.csproj` (add `<ProjectReference Include="..\RoslynSentinel.Services.Core\RoslynSentinel.Services.Core.csproj" />` each); then (dispatcher) `docs/generated/architecture_projects.md` regenerated.
- Depends on: Step 4b, Step 3
- Effect: text-neutral (no exception carries facts yet, so the render step appends nothing; the 146 call sites keep the type name and namespace).
- Change: (1) add the two project references. (2) `MoveFile` dry run, then for real: `moves: [{sourcePath: "RoslynSentinel.Common/ToolErrorMapper.cs", destinationPath: "RoslynSentinel.Services.Core/ToolErrorMapper.cs"}]`, `namespaceHandling: keep`, `addProjectReferences: true`; a refusal for a reason not listed in this plan is a RESCOPE. (3) In the moved file change both bodies: `ToResultError(ex, wm, context)` calls `ToolErrorDetail.ToResultError(ex, context)`; when `ex is ToolException { EngineHints.Count: > 0 } toolEx` and `HintDiscovery.RenderHints(toolEx.EngineHints)` returns sentences, return `result with { Message = result.Message + " " + string.Join(" ", sentences) }`, else the kernel result unchanged; `ToErrorMessage` does the same on the string; keep the XML doc comments and the signatures `public static ResultError ToResultError(Exception ex, ISolutionProvider workspaceManager, string context)` and `public static string ToErrorMessage(Exception ex, ISolutionProvider workspaceManager, string context)`; add a one-line comment that the `ISolutionProvider` parameter is kept for call-site compatibility. (4) Dispatcher: `scripts/Generate-ArchitectureMap.ps1` and `RunTest` `ArchitectureDocFreshnessTests`.
- Done when: `Build` 0 errors and no new warning versus `docs/known-build-warnings.*.txt`; `RunTest` filters `ResultStatusTests`, `ErrorPolicyMissingTargetTests`, `SolutionLoadTimeoutExceptionTests`, `LayeringRatchetTests` (`:207`, `:212` assert only the namespace), `ArchitectureDocFreshnessTests`, `CallToolFailureFilterTests`, `ThreadSafetyEngineMissTests` (T0, the pin that proves the move left the wording unchanged) pass.
- Defaults: `Tests`, `Tests.Basic`, `Tests.Server` and `Tests.Tools.Basic` get no csproj edit (they reach `Services.Core` transitively or directly); if `Build` names another project missing the reference, add the same line there and report it; `Tests.Basic/PlacementGraphTests.cs:23-34` is a hand-built, intentionally partial edge list (nine projects, no `Services.*` key, no `Tools.Experimental`): leave it alone; a failure that is not a missing reference is a RESCOPE.
- Effort: M (`implementer-senior`)

### Step 5t - Test the mapper render and the renderer (T1-T5)
- Done: 0feab836
- Files: `RoslynSentinel.Tests.Tools.Basic/ToolErrorMapperRenderTests.cs` (new), `RoslynSentinel.Tests.Tools.Basic/ThreadSafetyHintRenderingTests.cs` (new). Both reference `Services.Core` and `Services.Basic` already (`Tests.Tools.Basic.csproj:49-50`).
- Depends on: Step 5, Step 3
- Effect: text-neutral.
- Change: both classes `[NonParallelizable]` with a comment (`HintRenderContext` is an `AsyncLocal` ambient; convention at `RestrictedSurfaceHintTests.cs:8-12`) and each test restores the previous `HintRenderContext.Current`. `ToolErrorMapperRenderTests`: T1 `ToResultError_AppendsRenderedFact` (a `ToolNotFoundException("m") { EngineHints = [fact] }`: `Message` equals `ToolErrorDetail.ToResultError(ex, ctx).Message + " " + HintDiscovery.RenderHints(ex.EngineHints)[0]`; `Code` equals `ex.ErrorCode`); T2 `ToResultError_NoHints_EqualsKernel` (code, message, detail equal the kernel's); T3 `ToResultError_RestrictedSurface_OmitsSentence` (`HintRenderContext.Current` returns false for `GetMethodSource`: `Message` equals the kernel message); T4 `ToErrorMessage_AppendsRenderedFact`. `ThreadSafetyHintRenderingTests` (T5): `Render_Callable_StartsWithCallFragment` (`Does.StartWith(ToolCallHint.Call("GetMethodSource", ...))` and longer than it; no tail literal), `Render_NotCallable_ReturnsNull`, `Render_UnknownKey_ReturnsNull` (cast an undefined enum value). Use `FakeWorkspaceManager` or `null!` for the ignored `ISolutionProvider`; wording appears only through the shared pieces. Add `using RoslynSentinel.Services.Core;`, `...Core.Hints;`, `...Basic;` per file.
- Done when: `RunTest` filters `ToolErrorMapperRenderTests`, `ThreadSafetyHintRenderingTests`, `ServicesHintInfrastructureTests` pass.
- Defaults: unspecified assertions are a RESCOPE; if a test needs a member that is not `public`, report instead of adding `InternalsVisibleTo`.
- Effort: S

### Step 6 - Convert the exception site
- Done: aee5ea57
- Files: `RoslynSentinel.Engines.Basic/ThreadSafetyEngine.cs` (`:128-132`, in `ConvertLockToSemaphoreSlimAsync`).
- Depends on: Step 1, Step 3, Step 5
- Effect: text-neutral on an unrestricted surface (the wire text is identical, pinned by T0 and the existing pin); on a restricted surface where `GetMethodSource` is not callable the sentence is omitted (D-Q92).
- Change: replace the throw with `throw new ToolNotFoundException($"Method '{methodName}' in '{filePath}' has no block body (it is abstract, extern or expression-bodied), so it holds no lock statement to convert.", MissingTargetKinds.MethodBody, methodName) { EngineHints = [new ThreadSafetyHint(ThreadSafetyHintKey.MethodHasNoBlockBody, filePath, methodName)] };` (constructor `ToolNotFoundException(string message, string? missingTargetKind = null, string? missingTargetName = null, SnippetFailureDetail? snippet = null, IReadOnlyList<AmbiguousCandidate>? candidates = null)`, `ToolException.cs:75-81`; `filePath` converts implicitly to `string`, `FilePathWrapper.cs:145`). The other two `ToolCallHint.Call` sites in the file (`:50`, `:136`, unreachable per `ThreadSafetyEngineMissTests.cs:7`) stay.
- Done when: `Build` 0 errors; `RunTest` filters `ThreadSafetyEngineMissTests` (T0 and the pin at `:69-79`), `ThreadSafeLockGotchaTests`, `BH05_ConvertLockOverloadBugTests`, `BatteryTwentyThreeTests`, `AmbiguousNameTargetStep9Tests`, `CodeTransformToolsOutcomeTests`, `ServicesHintInfrastructureTests` pass; `Search(mode: text, query: "GetMethodSource", fileGlob: "RoslynSentinel.Engines.Basic/ThreadSafetyEngine.cs")` no longer matches the `has no block body` throw.
- Defaults: the message keeps exactly today's factual text up to and including `to convert.`; no other site is converted (D-Q1); unspecified behaviour is a RESCOPE.
- Effort: S

### Step 7 - Docs and close-out
- Done: ea7dfad3
- Files: `docs/current/plans/plan_roadmap_layering_and_project_splits.md` (Phase 4.1b status and Done lines; Phase 4.1c and 4.2 keep their text); `docs/current/proposals/proposal_engines_report_facts_tool_layer_writes_text.md` (reword D-Q110 per D-Q5, note the moved anchors: `ValidateAndApplyService.cs:76,136`, `BatchEditFailure` at `ToolException.cs:342` built in `DeclarationModifierEngine.cs`, render context at `ServiceRegistrationExtensionsBasic.cs:1032`); `docs/current/references/reference_exception_wire_routes.md` (final check, status CURRENT).
- Depends on: Steps 2, 6
- Effect: text-neutral.
- Change: dispatcher edits; add the INBOX line for the un-rendered pair of catches and the S1a pointer if not present (`docs/current/INBOX.md`, format in its header); `Search(mode: text, query: "NotImplementedException", ...)` over this plan's new files finds none (the contract step has no stubs). Optional live check (out-of-run, owner's call): `LaunchTestInstance` and one `ApplyMethodCodeTransform` call on an expression-bodied method, compare the message with T0.
- Done when: the three docs are updated, `Build` 0 errors, full `RunTest` introduces no failure beyond the known list.
- Defaults: unspecified edits are a RESCOPE.
- Effort: S

## Out of scope

Converting more sites; git hints (4.1c); Build/RunTest (4.2) routes; the batch path and its 24 `BatchEditFailure` sites; the re-throw sites; rendering in the two `Common` catches; rethrow instead of result (S1a, TODO at `ValidateAndApplyService.cs:72,132`); `ToolException` rename; `EngineError` fold; a drift test for the route list (D-Q7); the serializer-options modifier (D-Q125); CLAUDE.md edits; `docs/generated/todo_markers.md` (goes stale when the two TODO lines move; no test covers it).

## Risks and open decisions

- No open owner questions. Hypotheses carried: the two `Common` catches wrap I/O and validation exceptions that never carry facts (reading only); `MoveFile` accepts the move after Step 4b (probe refused it before, for the listed reason only; how `addProjectReferences: true` interacts with the pre-added references is untested); `plan_unknown_parameter_rejection_reduction` may have `ToolException.cs` dirty (Step 3 guard).
- Behaviour note: a swallowed throw at a converted site no longer records guidance (`ToolGuidanceCollector.Record` fires at render time, failure path only): the over-counting the collector doc admits goes away; no test pins it (investigation Q14).
- Stale anchors found in grounding are corrected in Step 7.

## Appendix A - route inventory (source for Step 2; anchors verified 2026-12-02, re-verify in Step 2)

| Route | Class |
| --- | --- |
| 146 tool-level catches calling `ToolErrorMapper.ToResultError` (Tools.Basic 75, Tools.Advanced 61, Tools.Experimental 10) | mapper renders |
| `Server.Advanced/CallToolFailureHandler.cs:78` (WorkspaceNotLoaded filter) | mapper renders |
| `Tools.Advanced/AsyncifyTools.cs:3955` (`ToErrorMessage`, stored in `OperationItemRecord.Reason`) | mapper renders (string form) |
| `RefactoringStructuralService.cs:709,809,928` (`ToResultError` then a tool-layer hint appended) | mapper renders; tool-layer hint allowed |
| `Common/ValidateAndApplyService.cs:76,136` (kernel, D-Q3) | accepted gap: un-rendered, no facts expected |
| `CallToolFailureHandler.cs:75` (`JsonException` branch, `ex.Message` direct), `UnknownToolError` (`:99-142`, `ToolCallHint.Call` at `:116,117,131,142`) | tool/server text, allowed |
| `WorkspaceReadNavigationService.cs:292` (`BuildAmbiguousMethodError`), `:405` (container miss) | tool text, allowed |
| `AsyncifyTools.cs:160,260` (`new ResultError(InvalidArgument, ex.Message)`), `ScanTools.cs:1149`, `WholeFileWriteService.cs:942`, `RefactoringSignatureService.cs:546`, `WorkspaceProjectManagementService.cs:283,875` | tool text or engine text without hints, accepted gap (Phase 5) |
| `RefactoringStructuralService.cs:304,435,563` -> `AddEngineFailures` (`:177-190`, `perEditErrors.Add(ex.Message)` at `:189`) -> `BatchFailureMessage.Compose` at `:318,466,577`; `BatchEditFailure` record `ToolException.cs:342`, 24 sites in `Engines.Basic/DeclarationModifierEngine.cs` (for example `:313,320,337`) | engine text bypassing the mapper, accepted gap (Phase 5); hints are lost twice (per-edit catch builds a string, the tool layer re-catches) |
| Re-throws with `ex.Message`: `SymbolNavigationEngine.cs:1640,2015`, `WorkspaceFileEditService.cs:1936,1941`, `TestInstanceLauncher.cs:327`, `TestRunEngine.cs:173,228`, `BuildEngine.cs:339`, `CodeGenerationEngine.cs:1273` | accepted gap (D-Q5): copy `EngineHints` when the area converts |
| `WorkspaceBuildTestService.cs:492,497,596,601`, Build/RunTest throw texts | deferred to Phase 4.2 |
| `SubAgentService.cs:106`, `SubAgentEvalService.cs:91` (`SubAgentLaunchException`, not a `ToolException`) | out of the family, no action |

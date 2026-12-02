# Plan: Phase 4.1 pilot - the docs engine reports facts, the Services layer writes the text

**Status:** IMPLEMENTED 2026-12-02. All 17 step rows done: Steps 1-4, 5a, 5at, 5b, 5bt, 6, 6t, 7, 7t, 8, 8t, 9, 10 in (7cb9b358, fc917e7c, e45fac07, 65b5250a, 23190878, 5916cd5e, 8e82a8ef, c63d7e38, 11f2d54d, 96131ea5, e3f7ee5f, 6d8e5e46, 054ec91b, 6832e09a, 1018e881, 571aa184). Step 11 in the closing commit. Full run at e45fac07: the only failures are the 6 that also fail at 46d44909 (INBOX); live check D27 passed. Independent readiness review was clean at dd501012 (round 4).

## Problem

Phase 4.1 of [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md) ("Pilot: the docs engine"). `DocTrailerEngine`
(`RoslynSentinel.Engines.Basic/DocTrailerEngine.cs`, 1,028 lines) writes tool-naming hint text itself at three sites (`:313` in `ValidateId`, `:407` in
`CloseDocCore`, `:813` in `InvalidIdMessage`), which is the inverted layering the roadmap fixes. The pilot proves the target layering (engines report typed facts;
the Services layer writes the text and names the tools) on the smallest area and creates the shared tool-layer projects `RoslynSentinel.Services.Core`
and `RoslynSentinel.Services.Basic` (the earlier name `Impl.*` is now `Services.*`). Design source:
[proposal_engines_report_facts_tool_layer_writes_text.md](../../proposals/proposal_engines_report_facts_tool_layer_writes_text.md) (D-Q numbers are its).

Grounding at HEAD 19fafd59 (2026-12-01; Phases 4.0 and 4.0b done):
- None of `IHasEngineHints`, `HintsRendered`, `ApplyHints`, `IResultHintApplier`, `ErrorFold`, the shared builder, `HintRenderContext` or the D-Q122/124/125
  tests exist. No `Services.*` project existed before the Q12 probe.
- `ToToolResult` is `DocumentationTools.cs:650` (1 caller, `ProjectDocTool` `:643`); `ProjectDocCore` (`:437`, bare `object`) has 25 test callers
  (24 in `DocumentationToolsTests.cs`, 1 at `Tests.Asyncify/MigrationScanResultTests.cs:614`); `new DocumentationTools(...)` has 5 test construction sites
  (`DocumentationToolsTests.cs:39,443,462`, `ProjectDocMissTests.cs:31`, `Tests.Asyncify/MigrationScanResultTests.cs:609`).
- `DocTrailerEngine` results reach the wire today (`ToToolResult` `ToSuccess(t)` sets `SuccessData = t`); `DocTrailerIdResult` has no status field (only
  `Error` string, `Exists`, `Matches`, `Message`).
- The `SuccessData` accessor is an auto-property at `Common/SentinelCallToolResult.cs:341-344` on `record SentinelCallToolResult<TSuccess, TError>`
  (`:279`); 421 production `SuccessData =` initializer sites need no edit when it gets a body (object-initializer syntax is unchanged). A `with` copy does
  not run the accessor. Only `:341` declares `SuccessData` (no derived record hides it). The envelope fails closed (`_isError = true` by default).
- Dev server and tests both run Debug (`scripts/roslynsentinel-mcp-launch.ps1:584,659`, `scripts/build.ps1:66`).
- Every outcome of `ReadFile` (`DocumentationTools.cs` `:193-314`) that is a miss sets `Error`: path-qualified miss (`NotFound`), ambiguous basename (2 branches,
  `Ambiguous`), final miss (`NotFound` or, on a path-guard failure, `InvalidArgument`); `DocMissFacts` (`:324`) already ends each `NotFound` message with the
  `ProjectDoc(action: list)` sentence. So the `ToToolResult` branch for `r.Error is null && !r.Found` (`:655-657`) is unreachable.

## Decision

Dated entries; later entries do not override earlier ones unless they say so.

- **2026-12-01, Q16 (owner): D16: owner-approved checklist item 4 exception** - new code in `Common`: `IEngineHint`, `IHasEngineHints`, the
  `HintsRendered` property contract, `HintRenderingGuard`, and the forgotten-render check in the `SuccessData` init accessor of
  `SentinelCallToolResult<TSuccess, TError>`. Why: `Engines.Basic` can only see `Common`, and the accessor is the one choke point every result passes
  through (D-Q124, D-Q106: no kernel project before Phase 6). Placement (readiness finding 1): new family folder `RoslynSentinel.Common/EngineHints/`,
  namespace `RoslynSentinel.Common.EngineHints` (the 4.0b convention; `CommonFamilyNamespaceRatchetTests.RootNamespaceFiles_AreExactlyTheBaseline` forbids new
  root-namespace files). Moves with the result envelope family in Phase 6.
- **2026-12-01, Q2 (owner): D2: option A+ with one shared `DocumentationOutcome` enum.** The `:313` hint renders through
  `DocTrailerHintRendering.ApplyHints(DocTrailerIdResult)` appending to `Message` (the error rule returns null, so wire shape is unchanged). In addition,
  `DocTrailerScanResult`, `DocTrailerIdResult` and `DocCloseResult` each get a `[JsonIgnore]` `DocumentationOutcome Outcome` property (one shared enum in
  `RoslynSentinel.Engines.Basic`), set by the engine at every return; tests branch on it (the error rules do not, see D26). Existing `Error` and `Exists` stay (replacing
  them is a follow-up). Why: engines elsewhere carry typed outcomes (`MoveBindOutcome`, `TestRunOutcome`, `SnippetMatchOutcome`); these three results are
  string-only and serialized to the wire as the `SuccessData` itself, so the slot is `[JsonIgnore]`. Error outcomes map to `ToolErrorCode.InvalidArgument` as today. (Amended by D26: the error rules key on `Error is not null`, not on `Outcome`.)
- **2026-12-01, Q3 (owner): D3: the proposal's example names.** `DocHintKey` and `DocHint` in `RoslynSentinel.Engines.Basic` beside `DocTrailerEngine`;
  renderer `DocTrailerHintRendering` in `Services.Basic` implementing `IResultHintApplier<T>` per result type, per-fact `IEngineHintRenderer<DocHint>`;
  role-table entry `DocTrailers` (tool `ProjectDoc`, `action: "trailers"`); `IEngineHint`, `IHasEngineHints`, `HintsRendered` in `Common`; builder, role
  table, render context and discovery in `Services.Core`.
- **2026-12-01, Q17 (owner): D19 (replaces the earlier D6): delete the dead read-miss branch.** In Step 8, `ToToolResult`'s `r.Error is null && !r.Found` branch (its
  hand-written `ToolCallHint.Call("ProjectDoc", ("action","list"))` sentence) is not carried into the service rules; the real miss text stays direct tool-layer
  naming inside `DocMissFacts` (not changed). Why: every miss sets `Error` (Problem, last bullet), so the branch is unreachable and duplicates `DocMissFacts`.
  Step 1 pins the reachable miss (`Pin_ReadMiss_Sentence`) instead. The hand-built `DocReadResult` in `ToolsBasicResultStatusTests.cs:107` tests the DTO's
  `Status`/`Code` contract and is unaffected.
- **2026-12-01, Q15 (owner): D15: static flag, on in tests.** The forgotten-render check (D-Q121, D-Q124) in the `SuccessData` init accessor throws when
  `HintRenderingGuard.Strict` is on and calls `HintRenderingGuard.Warn` when off; test setup turns `Strict` on, teardown resets it. Why: dev server and tests both run
  Debug, so a Debug-only throw would fail live calls. The flag is in a non-generic static class (a static on the generic record is per closed type). The check
  covers `SuccessData` only: results folded into `ErrorData` never reach it, and are covered by the builder-calls-`ApplyHints` test and the tool-level pins
  (proposal `:563-564`, readiness finding 18, accepted).
- **2026-12-01, Q1 (owner): D1: Step 9 edits the CLAUDE.md layering line and the map's "planned layer" note** to add `Services`.
- **2026-12-01, Q18 (owner): D20: guidance hygiene postponed.** Step 9 adds only the layer chain (about 16 bytes, an overshoot of about 7) to the CLAUDE.md layering line; CLAUDE.md is
  15,351 of 15,360 bytes, so `scripts/Test-GuidanceHygiene.ps1` will report an overshoot (about 7 bytes; Step 9 accepts up to 12). Step 9's Done-when accepts that; Step 11 adds an INBOX
  and a `TODO.md` line pointing to `tidy-guidance`. If a commit hook blocks the overshoot, the implementer reports it (does not trim).
- **2026-12-01, Q19 (owner, after the constants question): D21: owner-approved checklist item 11 exception.** The Step 1 pins state the wording literally, with the
  call fragment built by `ToolCallHint.Call(...)` (the precedent is `SurfaceAwareHintsBuildTestingTests.cs:18-33`), not against renderer constants. Why:
  extracting the clauses to constants would keep hint wording in the engine, force Step 8 to re-point the pins in the slice they prove unchanged, and let Step 10
  change wording by one constant without a pin failing. The proposal's D-Q114 approves the same exception.
- **2026-12-01, Q5 (owner): D5: `Tools.Experimental` gets no `Services.Basic` reference until a tool needs one.**
- **2026-12-01, Q7 (owner): D7: one plan, four slices** (pins; extraction; fact channel; wording defect), text-neutral slices first.
- **2026-12-01, Q12 tool probe (CreateProject), owner-directed in the live repo:** `CreateProject(projectName: RoslynSentinel.Services.Core,
  projectType: classlib)` returned `outcome: Modified` and registered its files for drift. Effects: untracked `RoslynSentinel.Services.Core/Class1.cs` and a bare
  csproj (net10.0, ImplicitUsings, Nullable; no `Configurations`, no `Common` reference, no `<Using Include="RoslynSentinel.Common" />`), plus a `.slnx` entry
  `<BuildType Solution="DebugVisualStudio|*" Project="Debug" />` (same shape as `Engines.Core`). `CreateProject` is in toolset `projectAdmin`
  (`ToolsetCatalog.cs:55`, enable with `McpToolsetControl`). The other tool routes (`ExtractClassWithForwarders`, toolset `moveExtract`, `ChangeNamespace`,
  `MoveMember`) were tested earlier by the owner (owner instruction 2026-12-01); Step 2's `dryRun: true` is the probe record for the extraction on this class.
  Static checks (readiness round 1): `DocumentationTools` has one constructor, no base list, and is not partial, nested or generic, so it passes
  `RefuseUnsupportedClassShape` (`MemberExtractionEngine.cs:215-250`); the pass-through constructor behaviour (`ExtractionSolutionOps.cs:160-161`) supports "no DI change".
- **2026-12-01, Q13: D13: pins use `Is.EqualTo(...)`, not `Does.Contain`.** `MessageTextRatchetTests.LongMessagePins_NeverExceedTheBaseline`
  (`RoslynSentinel.Tests.Basic/MessageTextRatchetTests.cs:29-66`) counts only `Does.Contain` pins of 35+ characters on a `Message`/`Error`/`Hint`-style member; a
  count above `docs/known-long-message-pins.txt` fails. `Is.EqualTo` is not counted, so no baseline edit. In `OperatingMode.Testing` `ProjectDocCore` refuses
  `trailers`, `validate` and `close`, so the fixture uses a non-Testing mode. Readiness round 1: none of `:313`, `:407`, `:813` runs git before returning, so no git fixture is needed.
- **2026-12-01, Q4 (implementer default, proposal Q126): D4: the builder resolves the applier by the result's runtime type** (map keyed by type), so
  `ProjectDocCore`'s bare `object` still renders; the error rules for all six result types move into the rules passed to the builder.
- **2026-12-01, Q14 (investigation):** the wrap plan's Steps 1-8 are committed in `295c2227`; `ProjectDocTool` (`DocumentationTools.cs:625`) already returns
  `SentinelCallToolResult<object>`. Only its Step 8 live check remains (no source change), so there is no ordering constraint.
- **2026-12-01, wording (owner-approved with the slice map): D17: policy clause removal (D-Q55).** Drop only the trailing policy clause: `:313` "... to list the docs
  and trailer IDs in use, then correct the ID." loses ", then correct the ID"; `:407` loses ", then retry with the exact ID". The call and its purpose stay.
- **2026-12-01, lane choice (owner-approved with the slice map): D18:** Steps 4 and 8 run as `implementer-senior` (over the D-tier 3-file limit).
- **2026-12-01, readiness round 1 defaults (plan-level, no owner question needed): D22.**
  - Logging in the check: `HintRenderingGuard` has `static Action<string>? Warn`; `Server.Advanced` wires it to its logger at registration (Step 7); tests wire a collector.
  - Close mapping: `CloseDocCore` at `:402` sets `InvalidDocId` when `!IsValidId(id.Trim())`, else `DocsTreeUnreadable`; `TryFindDocPaths` keeps its signature (tests at `DocTrailerEngineTests.cs:359-366`).
  - Server set point: one site, `Server.Advanced/ServiceRegistrationExtensionsBasic.cs` (~`:1014`, the async lambda that calls `AgentIdentityCapture.Enter`), set after `Enter`; the `AsyncLocal` flows to the awaited `next`.
  - Engine tests that assert "ProjectDoc" in engine output (`DocTrailerEngineTests.cs:301`, `DocCloseTests.cs:378`) change in Step 8 to assert the fact (`EngineHints` contains the key) and `Outcome` (proposal Q69).
  - Suite: `DocTrailerEngineTests` and `DocCloseTests` are `[Category("OutOfProcess")]`; Steps 5a, 5b and 8 run `RunTest` with `suite: full`.
  - Accessibility: every `Services.Core` and `Services.Basic` type named in Step 4 is `public` (the Services csprojs have no `InternalsVisibleTo`; `Tests.Tools.Basic`, `Tests.Basic` and `Server.Advanced` use them).
  - Discovery API (readiness round 3): `HintDiscovery` exposes enumerating lookups `IReadOnlyList<object> FindAppliers(Type resultType)` and `IReadOnlyList<object> FindRenderers(Type factType)` (the uniqueness tests assert `Count == 1`); the builder and `RenderHints` take the single entry and, on a duplicate, call `Warn` and use the first in type-name order. Each applier is also cached as a delegate `Func<object, object>` (built with `MakeGenericType`/`CreateDelegate`), and `RenderHints` invokes `IEngineHintRenderer<TFact>.Render` the same way, both held in a `ConcurrentDictionary<Type, ...>`.
  - Discovery loads `RoslynSentinel.Services.Basic` by name with `Assembly.Load` (not only from already loaded assemblies); a failed load logs once through `Warn`.
  - Infrastructure tests live in `Tests.Tools.Basic` (it sees `Engines.Basic` and `Tools.Basic`); Step 3 gives that project direct `ProjectReference`s to `Services.Core` and `Services.Basic` (round 2, finding 1; this also puts the `Services.Basic` DLL in its output for the by-name `Assembly.Load`). The render-check tests live in `Tests.Basic`.
  - `ErrorFold` is not created: the builder's error rule returns the existing `ResultError` (same shape `(code, message)`, already what `ToToolResult.ToError` builds). Intentional deviation from the proposal's D-Q123 type name (checklist items 3 and 7); comment it in `ToolResultBuilder.cs`.
  - Namespaces: Services.Core types in `RoslynSentinel.Services.Core`, Services.Basic types in `RoslynSentinel.Services.Basic`, new Engines.Basic types in `RoslynSentinel.Engines.Basic`, `Common` types in `RoslynSentinel.Common.EngineHints`. `ToolCallHint` stays in `RoslynSentinel.Services.Core.Hints`.
  - Line numbers in Steps 5a, 5b and 8 are valid at HEAD 19fafd59 only (Step 4 edits the result records and shifts them); implementers anchor by branch and snippet.
  - `DocumentationOutcomeTests` is not created: outcome assertions go into the existing `DocTrailerEngineTests` (Steps 5a) and `DocCloseTests` (5b), reusing their private git-fixture helpers (checklist item 3). Three branches have no testable seam and are set by inspection only: `LinkScanTimedOut` (regex timeout), `DestinationAppeared` (file race), `WriteInterrupted` (IO fault).
  - The dispatcher enables toolset `moveExtract` before spawning Step 2; the main session enables `projectAdmin` itself for Step 3 (D23). No numeric tier exists for `test-writer`; its slices are kept to at most 4 files.
  - `SuccessDataRenderCheckTests` is `[NonParallelizable]` with the required comment (both test assemblies set `Parallelizable(ParallelScope.Fixtures)` and the flag is global).
  - The wire guard drives `new ToolResultMarshaller(logger).MarshalAsync(toolName, method, result, returnType, serializerOptions, ct)` (`Passthrough`, `ToolResultMarshaller.cs:617-627`) and asserts `engineHints`, `hintsRendered` and `outcome` are all absent. Members are `[JsonIgnore]` per type, so no serializer-options modifier is added (D-Q125's modifier is a second layer, out of scope).
  - Performance (checklist item 5, hot path): the check adds one type test (`value is IHasEngineHints`) per envelope construction; no probe needed.
  - `Tools.Basic.csproj` gets its `Services.Basic` reference in Step 8 (not Step 3), so Steps 2 and 3 touch different projects.
  - `ApplyHints` returns the same instance when `EngineHints` is empty; a missing applier warns only for an `IHasEngineHints` result with `EngineHints.Count > 0` (proposal Q126: the builder applies only to `IHasEngineHints` types; reads, writes, lists and scans never warn).
  - The builder invokes a closed-generic applier held as `object` through a cached reflection delegate per result type (built in `HintDiscovery`); no `dynamic`.
  - D-Q65 test method: scan the return types of `Tools.Basic` `[McpServerTool]` methods and every `IHasEngineHints` implementer; fail when a public property whose type is, or holds, an `IEngineHint` (`EngineHints`), or is named `HintsRendered` or `Outcome`, lacks `[JsonIgnore]`. (`DocHint.Key` is a member of a fact type, never of a wire result, so it is not flagged.) Q104: the discovery test records the first-scan time in test output, asserts no threshold (none is measured), and asserts the second call is served from cache.
- **2026-12-01, readiness round 3 (owner): D23-D27.**
  - **D23 sizing:** Step 3 (csproj, `.slnx`, `Class1.cs` deletes, generated-doc regeneration; no C# source) is done directly by the main session, not an agent; the owner prefers this because it is smaller than dispatching. Steps 5a and 5b each split into an engine slice (`implementer`) and a test slice (`test-writer`: 5at, 5bt), so no slice exceeds D1.
  - **D24 (grounding, checklist item 3):** engines already get `ActiveToolSurface.IsCallable` as an injected `Func` (`EngineServiceCollectionExtensionsBasic.cs:73`, used by `BuildEngine`). It is not reused here because the applier and renderers are static and discovered by reflection (no constructor injection), and the engines under this design must not name tools at all; the proposal's D-Q99 chose an ambient context set once per call for that reason.
  - **D24:** `HintRenderContext` is real code in Step 4 (about 10 lines: `AsyncLocal`, `Current`, `IsCallable`); Step 7 only wires the server set point, and the Step 6t/`HintContextAndDiscoveryTests` D-Q99 test is valid from Step 6t on.
  - **D25 outcome coverage:** 23 situations (3 scan, 6 validate, 14 close). 16 have existing cases; Steps 5at and 5bt add 4 cases for the seams that have none (`ValidateId` `:298` and `:320`, close docs-tree-unreadable `:402`-else, close doc-unreadable `:439`), so 20 are asserted. 3 have no seam (`LinkScanTimedOut`, `DestinationAppeared`, `WriteInterrupted`) and are set by inspection. A new case that needs more than the existing helpers is reported as inspection-only (a RESCOPE note), not forced.
  - **D26 (amends D2's last sentence): the error rules decide error versus success by `Error is not null`,** the rule `ToToolResult` uses today. `Outcome` is for tests and engine consumers; a hand-built result has `Outcome == Unspecified`, so branching on it would turn a hand-built error into a success.
  - **D27 server wiring check:** the `HintRenderContext.Current` set point in `ServiceRegistrationExtensionsBasic.cs` gets a live smoke check in Step 11 (`McpServerControl(operation: LaunchTestInstance)` from HEAD, then `ProjectDoc(action: validate, docType: plan, name: <unknown>)` by raw JSON-RPC). It proves the wiring does not throw and the sentence still renders on the full surface. It cannot prove the restriction (the hint is only reachable through the tool it names); that stays covered by `RestrictedSurfaceHintTests` (7t).
  - **D28 (owner, 2026-12-01): Steps 9 and 11 are done directly by the main session** (markdown and comment edits, no C#), above the CLAUDE.md "about 3 edits in 2 files" cap.
- **2026-12-01, Readiness (plan-design): independent review clean at dd501012** (round 4, fresh `explore-tier2` sonnet; rounds 1-3 findings fixed; round-4 minor notes applied; the plan file was uncommitted at review and is committed with this entry).

Checklist item 7 (simplicity): the simplest version keeps rendering in `Tools.Basic` and creates no `Services.*` project; it fails the roadmap's purpose
(proving the pattern, creating the shared homes). The chosen design is that plus one enum and one flag.

## Execution rules

Run mode: Batched. 17 step rows across 8 projects with two lanes and several `implementer-senior` slices need supervision (implement-plan, phase 3).

- One `Build`/`RunTest` at a time; the lanes edit, the dispatcher builds once per pair.
- Test baseline: 0 failures (CLAUDE.md). Build warnings compared with `docs/known-build-warnings.*.txt`. Final gate: `scripts/build.ps1 -Flavor Solution`.
- Overlap: none found at HEAD 19fafd59. The Q12 probe (`Services.Core` project, `Class1.cs`, its `.slnx` entry) and this plan draft are committed in `8d804d8b`; the roadmap file
  `plan_roadmap_layering_and_project_splits.md` is modified by another session, so Step 11 re-checks `Git(status)` before editing it. Baselines are pinned to the HEAD at the time of each step, not to a HOLD message.
- Order: the main session runs Step 3 first, before spawning any agent (D23). Why: `docs/generated/architecture_projects.md` has no `Services.Core` row since `8d804d8b`, so `ArchitectureDocFreshness` is red until Step 3 regenerates it, and project-file edits during Step 2's `ExtractClassWithForwarders` call could trigger a workspace reload or drift event. Run only filtered `RunTest` calls before Step 3 finishes.
- NEW-DTO justifications (dto-conventions), written in the Step 4 skeleton calls:
  - `NEW-DTO: DocHint (Fact, Engines.Basic)`. Evaluated: `ToolCallHint` - renders text, engines must not call it; `DocMissFacts` - tool-layer, not an engine fact. Wire impact: none.
  - `NEW-DTO: DocumentationOutcome (Enum, Engines.Basic)`. Evaluated: `OperationOutcome` - operation ledger shape, wrong vocabulary; `TestRunOutcome`, `MoveBindOutcome` - other areas. Wire impact: none (`[JsonIgnore]`).
  - `NEW-DTO: HintRoleEntry (Table row, Services.Core)`. Evaluated: `ToolParameterSpec` - describes a parameter, not a role. Wire impact: none.
  - (No `ErrorFold` type: the error rule returns the existing `ResultError`, D22.)
- Sizing table (`.claude/implementer-tiers.json`: depth D1 = 3 files, 15 edits, 35 tool calls; sweep S3):

| Step | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 1 new test file | 4 tests | 0 | 1 | test-writer | test-writer |
| 2 | 2 (`DocumentationTools.cs`, new `DocumentationService.cs`) | 1 tool call + fixes | 0 (5 construction sites unchanged) | 1 | D1 | implementer |
| 3 | 8 non-C# files (`Services.Core.csproj`, `Services.Core/Class1.cs` delete, `Services.Basic.csproj` + its `Class1.cs` delete, `Server.Advanced.csproj`, `Tests.Tools.Basic.csproj`, `.slnx`, generated doc) | about 12 | 0 | 5 | no tier (csproj edits, no C# source) | main session directly (D23) |
| 4 | 13 files (3 `Common` new, 2 `Engines.Basic` new + `DocTrailerEngine.cs` edit, 6 `Services.Core` new, 1 `Services.Basic` new) | 13 file writes | 0 | 4 | over D1 | implementer-senior (D18) |
| 5a | 1 (`DocTrailerEngine.cs`) | 8 return statements (nine outcomes) | 0 | 1 | D1 | implementer |
| 5at | 1 (`DocTrailerEngineTests.cs`) | about 9 asserts + 2 new cases | 0 | 1 | test-writer | test-writer |
| 5b | 1 (`DocTrailerEngine.cs`) | 14 edits (13 returns + `CloseFail` signature) | 12 `CloseFail` calls | 1 | D1 (edits at the limit: about 14 + call-site reorder) | implementer |
| 5bt | 1 (`DocCloseTests.cs`) | `AssertRefusedWithoutWriting` signature + 7 callers, about 8 asserts, 2 new cases | 7 | 1 | test-writer | test-writer |
| 6 | 3 (`ToolResultBuilder.cs`, `HintDiscovery.cs`, `SentinelCallToolResult.cs`) | about 8 | 0 | 2 | D1 | implementer |
| 6t | 4 (`SuccessDataRenderCheckTests.cs` in `Tests.Basic`, `HintContextAndDiscoveryTests.cs` in `Tests.Tools.Basic`, 2 `LeakDetectorSetUp.cs`) | about 8 | 0 | 2 | test-writer (4 files) | test-writer |
| 7 | 2 (`DocTrailerHintRendering.cs`, `ServiceRegistrationExtensionsBasic.cs`) | about 6 | 0 | 2 | D1 | implementer |
| 7t | 2 new test files (`RestrictedSurfaceHintTests.cs`, `ServicesHintInfrastructureTests.cs`) | 6 tests | 0 | 1 | test-writer | test-writer |
| 8 | 6 (engine, service, `Tools.Basic.csproj`, baseline, 2 engine tests) | about 25 | 1 | 3 | over D1 | implementer-senior (D18) |
| 8t | 2 new test files | about 12 tests | 0 | 1 | test-writer | test-writer |
| 9 | 4 docs/comment files | 4 | 0 | 0 | direct | main session |
| 10 | 3 (renderer, engine only if needed, pins) | about 6 | 0 | 3 | D1 | implementer |
| 11 | 4 docs (roadmap, TODO, INBOX x1, hygiene note) + the D27 live check | 4 | 0 | 0 | direct | main session |

## Steps

Skeleton rule (plan-writer, section 2): Steps 3 and 4 are the contract; later steps find every signature fixed. Step 11 fails if any `TODO implement (Step` stub remains.

### Step 1 - Full-wording pins through `ProjectDocTool` (text-neutral)
- Done: 65b5250a
- Files: `RoslynSentinel.Tests.Tools.Basic/DocumentationPinTests.cs` (new)
- Depends on: none
- Effect: text-neutral (test only).
- Change: four tests, each through `DocumentationTools.ProjectDocTool` (not `ProjectDocCore`), asserting `Is.EqualTo(<full sentence>)` on the structured field
  (`SuccessData.Message` or `ErrorData` message): `Pin_ValidateUnknownId_Sentence` (`:313`), `Pin_CloseUnknownId_Sentence` (`:407`), `Pin_InvalidDocId_Sentence`
  (`:813`, via `validate`), `Pin_ReadMiss_Sentence` (a missing name through `action: read`; the `NotFound` message including the `DocMissFacts` list sentence). Wording is a
  literal; the `ProjectDoc` call fragment is built with `ToolCallHint.Call(...)` as in `SurfaceAwareHintsBuildTestingTests.cs:18-33` (owner-approved item-11 exception, D21). `ToolCallHint.Next` prefixes "Next: " (`ToolCallHint.cs:137-141`), so a pin for a sentence the engine builds with `Next` carries that prefix in its literal. `Pin_ReadMiss_Sentence` overlaps `ProjectDocMissTests` (`:69`, `Read_Misspelt*`): if one of those already asserts the whole sentence with `Is.EqualTo`, omit this test and report which one covers it; otherwise it pins the full text those tests only partly check. Capture
  today's sentences by running the tool and record them in the step report. Fixture: the `DocumentationToolsTests.BuildTools` shape (`FakeWorkspaceManager`, temp docs root,
  `SentinelHostOptions`, logger) with `OperatingMode` not `Testing` (those engine actions are refused in Testing). No git fixture (D13).
- Done when: `Build` 0 errors; `RunTest` filter `DocumentationPinTests` passes on unchanged source; `MessageTextRatchetTests` still passes (no baseline edit).
- Defaults: a site not reachable through the tool without extra setup is a RESCOPE reported with the branch and why.
- Effort: S

### Step 2 - Extract `DocumentationService` (text-neutral)
- Done: 23190878
- Files: `RoslynSentinel.Tools.Basic/DocumentationTools.cs`, `RoslynSentinel.Tools.Basic/DocumentationService.cs` (new)
- Depends on: Step 1
- Effect: text-neutral (a move; `ProjectDocCore` stays a forwarder so its 25 test callers and the 5 construction sites stay valid).
- Change: enable the tool (`McpToolsetControl` toolset `moveExtract`), run `ExtractClassWithForwarders` with `dryRun: true`, then for real:
  `filePath: RoslynSentinel.Tools.Basic/DocumentationTools.cs, className: DocumentationTools, methodNames: ["ProjectDocTool", "ProjectDocCore"],
  targetClassName: DocumentationService, stripAttributes: "Produces"` (parameters per `CoreRefactoringTools.cs:70`). `McpServerToolType`, `McpServerTool` and `Description` are always
  stripped. Companions (`ToToolResult`, `DocMissFacts`, `ReadFile`, `WriteFile`, `TryGetDocsRoot`, constants) travel with the listed methods. `DocumentationTools` keeps its
  constructor and constructs the service itself (no DI change); `DocumentationService` stays in `Tools.Basic` (D-Q66: it moves in Phase 5.2). Fix leftovers the tool reports
  (known: unused usings in the service copy; double indentation of attribute and signature lines unconfirmed at `TODO.md:52`).
- Done when: `Build` 0 errors; `RunTest` filters `DocumentationPinTests`, `DocumentationToolsTests`, `ProjectDocMissTests` pass unchanged; `DocumentationTools` declares only the `[McpServerTool]` method and forwarders.
- Probe record (readiness round 3): only static checks cover this route so far (Decision log, Q12); the `dryRun: true` call inside this step is the probe, and its result goes in the step report before the real call. The dispatcher has enabled toolset `moveExtract` before the spawn.
- Defaults: a compile error or duplicated companion in the dry run is a TOOL-GAP report (do not hand-edit around it).
- Effort: S

### Step 3 - Create and wire the `Services.*` projects (text-neutral)
- Done: 5916cd5e
- Files: `RoslynSentinel.Services.Core/RoslynSentinel.Services.Core.csproj`, `RoslynSentinel.Services.Core/Class1.cs` (delete via `DeleteFile`), `RoslynSentinel.Services.Basic/RoslynSentinel.Services.Basic.csproj` (new via `CreateProject`), `RoslynSentinel.Services.Basic/Class1.cs` (delete), `RoslynSentinel.Server.Advanced/RoslynSentinel.Server.Advanced.csproj`, `RoslynSentinel.Tests.Tools.Basic/RoslynSentinel.Tests.Tools.Basic.csproj`, `RoslynSentinel.slnx`, `docs/generated/architecture_projects.md` (regenerated by the dispatcher)
- Depends on: none (runs first, before Steps 1 and 2 are spawned; see Execution rules, Order)
- Lane: the main session does this step directly (D23): csproj and `.slnx` edits with `Edit`, `CreateProject` for `Services.Basic`, `DeleteFile` for the two `Class1.cs`, then the generated-doc regeneration. No agent.
- Effect: text-neutral (two empty projects).
- Change: `Services.Core`: delete `Class1.cs`; csproj gets `<Configurations>Debug;Release;DebugVisualStudio</Configurations>`, `ProjectReference` to `Common`, `<Using Include="RoslynSentinel.Common" />` (the shape of `Engines.Core`). `Services.Basic`: `CreateProject(projectName: RoslynSentinel.Services.Basic, projectType: classlib)`
  (enable toolset `projectAdmin` first with `McpToolsetControl`), delete its `Class1.cs`, same csproj shape, `ProjectReference`s to `Services.Core` and `Engines.Basic`.
  `Server.Advanced` gets a `ProjectReference` to `Services.Core` (D-Q113). `Tests.Tools.Basic` gets direct `ProjectReference`s to `Services.Core` and `Services.Basic` (D22). Do not edit `Tools.Basic.csproj` (Step 8), `Common.csproj`, `ErrorPolicyKindRatchetTests` or `PlacementGraphTests` (no test requires the new projects there).
  Layer check: `Services.Core -> Common`; `Services.Basic -> Services.Core, Engines.Basic`. Then run the generated-docs regeneration `scripts/Generate-ArchitectureMap.ps1` (it runs tests) and commit `docs/generated/architecture_projects.md` with this step.
- Done when: `Build` 0 errors for the solution (`scripts/build.ps1 -Flavor Solution`); `ArchitectureDocFreshness` (`Tests.Server`) and `LayeringRatchetTests` pass; `Git(status)` shows no changed files besides this step's, Step 2's, and files already dirty before the run (the roadmap file, this plan).
- Defaults: no global `<Using>` for a family namespace; unreferenced project references are not added.
- Effort: S

### Step 4 - Contract (text-neutral, new members with no callers)
- Done: 8e82a8ef
- Files (13; all new unless stated): `RoslynSentinel.Common/EngineHints/IEngineHint.cs`, `RoslynSentinel.Common/EngineHints/IHasEngineHints.cs`, `RoslynSentinel.Common/EngineHints/HintRenderingGuard.cs`, `RoslynSentinel.Engines.Basic/DocHint.cs` (`DocHint`, `DocHintKey`), `RoslynSentinel.Engines.Basic/DocumentationOutcome.cs`, `RoslynSentinel.Engines.Basic/DocTrailerEngine.cs` (edit: result records only), `RoslynSentinel.Services.Core/IResultHintApplier.cs`, `RoslynSentinel.Services.Core/IEngineHintRenderer.cs`, `RoslynSentinel.Services.Core/HintRoleEntry.cs` (`HintRoleEntry`, `HintRole`, `HintRoles`), `RoslynSentinel.Services.Core/HintRenderContext.cs`, `RoslynSentinel.Services.Core/ToolResultBuilder.cs` (`ToolResultBuilder`), `RoslynSentinel.Services.Core/HintDiscovery.cs`, `RoslynSentinel.Services.Basic/DocTrailerHintRendering.cs`
- Depends on: Step 3
- Effect: text-neutral (compile-green; no callers).
- Change: one `CreateFile` per new file and one `batchEdits` call for `DocTrailerEngine.cs`, definitions before users. `HintRenderingGuard`, `HintRenderContext` (D24), `HintRoles` and the enums/records are real code; the rest have final signatures and bodies
  `throw new NotImplementedException(); // TODO implement (Step n)`. Contract (proposal lines in parentheses; the implementer confirms each; an irreconcilable signature is a RESCOPE, not a guess):
  - `Common.EngineHints`: `interface IEngineHint`; `interface IHasEngineHints { IReadOnlyList<IEngineHint> EngineHints { get; } bool HintsRendered { get; } }` (D-Q109, D-Q121);
    `static class HintRenderingGuard { static bool Strict { get; set; } static Action<string>? Warn { get; set; } static void CheckRendered(object? value) }`, body real: `value is IHasEngineHints { EngineHints.Count: > 0, HintsRendered: false }` throws `InvalidOperationException` when `Strict`, else calls `Warn?.Invoke(...)` (D-Q124, D15, D22). `CheckRendered` is wired into the accessor in Step 6.
  - `Engines.Basic`: `sealed record DocHint(DocHintKey Key) : IEngineHint`; `enum DocHintKey { InvalidDocId, IdNotFound, CloseIdNotFound }` (situation names; `IdNotFound` is the `:313` fact, `CloseIdNotFound` the `:407` fact, two keys because their sentences differ until Step 10);
    `enum DocumentationOutcome { Unspecified = 0, DocsTreeUnreadable, GitHistoryUnreadable, Scanned, InvalidDocId, IdNotFound, IdFound, IdAmbiguous, LinkScanTimedOut, StatusTextInvalid, AmbiguousIdRefused, AlreadyClosed, NotGenreChild, DestinationExists, DocUnreadable, StatusLineMissing, DestinationAppeared, WriteInterrupted, Closed }`.
    `DocTrailerScanResult`, `DocTrailerIdResult`, `DocCloseResult` each gain `[JsonIgnore] public DocumentationOutcome Outcome { get; init; }`; `DocTrailerIdResult` and `DocCloseResult` also implement `IHasEngineHints` with `[JsonIgnore] public IReadOnlyList<IEngineHint> EngineHints { get; init; } = [];` and `[JsonIgnore] public bool HintsRendered { get; init; }`. `DocTrailerScanResult` carries no hints.
  - `Services.Core`: `interface IResultHintApplier<TResult> where TResult : IHasEngineHints { TResult ApplyHints(TResult result); }` (D-Q122); `interface IEngineHintRenderer<in TFact> where TFact : IEngineHint { string? Render(TFact fact); }` (returns null when the role is not callable; D-Q61, Q103);
    `enum HintRole { DocTrailers }`; `sealed record HintRoleEntry(string ToolName, IReadOnlyDictionary<string, string> FixedArguments)`; `static class HintRoles { static HintRoleEntry Get(HintRole role); }` with its table real in this step (`DocTrailers` -> `ProjectDoc`, `{ "action": "trailers" }`; D-Q113);
    `static class HintRenderContext { static Func<string, bool>? Current { get; set; } static bool IsCallable(string toolName); }` backed by an `AsyncLocal`, null means everything callable (D-Q99); real code in this step (D24), `IsCallable` returns true when `Current` is null, else `Current(toolName)`;
    `static class ToolResultBuilder { static SentinelCallToolResult<object> Build<T>(T result, Func<T, ResultError?> error) where T : class }` (D-Q117, D-Q123, Q126; the error rule returns the existing `ResultError`, D22; the success envelope sets `IsError = false`);
    `static class HintDiscovery { static IReadOnlyList<object> FindAppliers(Type resultType); static IReadOnlyList<object> FindRenderers(Type factType); static IReadOnlyList<string> RenderHints(IReadOnlyList<IEngineHint> hints); }` (D-Q61, D-Q113, D-Q118; loads `RoslynSentinel.Services.Basic` by name; `RenderHints` omits a fact with no renderer after a `Warn`, and omits a null sentence silently).
  - `Services.Basic`: `sealed class DocTrailerHintRendering : IResultHintApplier<DocTrailerIdResult>, IResultHintApplier<DocCloseResult>, IEngineHintRenderer<DocHint>`.
  - Write the three NEW-DTO justifications (Execution rules) in the calls that create the types.
- Done when: `Build` 0 errors for `Common`, `Engines.Basic`, `Services.Core`, `Services.Basic`, then `scripts/build.ps1 -Flavor Solution`; `Search(mode: text, query: "TODO implement \(Step", fileGlob: "RoslynSentinel.Services.*/**")` lists only Step 6 stubs (`ToolResultBuilder`, `HintDiscovery`) and the Step 7 stub (`DocTrailerHintRendering`); dispatcher: `LayeringRatchetTests` and `CommonFamilyNamespaceRatchetTests` pass.
- Defaults: ties go to the type in the lowest layer that needs it (item 3); any signature or name not listed above is a RESCOPE.
- Effort: M

### Step 5a - Engine `Outcome`: `ScanTrailers` and `ValidateId` (text-neutral)
- Done: c63d7e38
- Files: `RoslynSentinel.Engines.Basic/DocTrailerEngine.cs`
- Depends on: Step 4
- Effect: text-neutral (`Outcome` is `[JsonIgnore]`; `Error`/`Exists`/`Message` unchanged).
- Change: set `Outcome` in the nine outcomes (eight return statements; line numbers are HEAD-only, anchor by branch). `ScanTrailers`: `:233` `DocsTreeUnreadable`, `:239` `GitHistoryUnreadable`, `:269` `Scanned`. `ValidateId`: `:291` `InvalidDocId`, `:298` `DocsTreeUnreadable`, `:307` `IdNotFound` (success path: `Exists` false, `Error` null), `:320` `GitHistoryUnreadable`, `:325` `IdFound` when exactly one doc matched and `IdAmbiguous` when more (one statement, two outcomes). The asserts are Step 5at.
- Done when: `Build` 0 errors; `RunTest` (`suite: full`) filter `DocTrailerEngineTests` still passes (the class is `[Category("OutOfProcess")]`).
- Defaults: success warnings (`Warnings` strings at `:462`, `:469`, `:495`, `:501`, `:581`, `:774`, `:781`) get no outcome; a branch not listed is a RESCOPE.
- Effort: S

### Step 5at - `Outcome` asserts for Step 5a (test-writer, text-neutral)
- Done: 11f2d54d
- Files: `RoslynSentinel.Tests.Tools.Basic/DocTrailerEngineTests.cs`
- Depends on: Step 5a (pairs with Step 5b: disjoint files)
- Effect: text-neutral (tests).
- Change: add `Assert.That(result.Outcome, Is.EqualTo(DocumentationOutcome.<X>))` to the existing cases for each Step 5a outcome that has one (reuse the class's private git helpers; no new fixture), and add new cases for the two `ValidateId` seams with none today: docs tree unreadable (`:298`) and git history unreadable (`:320`) (D25). A seam that needs more than the existing helpers is reported as inspection-only, not forced.
- Done when: `Build` 0 errors; `RunTest` (`suite: full`) filter `DocTrailerEngineTests` passes; no `Unspecified` in a tested branch.
- Defaults: asserts are the enum value, never message text (item 11).
- Effort: S

### Step 5b - Engine `Outcome`: `CloseDoc` / `CloseDocCore` (text-neutral)
- Done: 96131ea5
- Files: `RoslynSentinel.Engines.Basic/DocTrailerEngine.cs`
- Depends on: Step 5a (same engine file; pairs with Step 5at: disjoint files)
- Effect: text-neutral.
- Change: add a required `DocumentationOutcome outcome` parameter to `CloseFail(string id, string error, List<string> warnings, string? from = null, string? to = null)` (`:802`, 12 call sites in `CloseDoc`/`CloseDocCore`), placed after `warnings` (a required parameter cannot follow the `from`/`to` defaults, CS1737), so the new signature is `CloseFail(string id, string error, List<string> warnings, DocumentationOutcome outcome, string? from = null, string? to = null)`; call sites that pass `from`/`to` positionally switch to named arguments `from:`/`to:`. Set `Outcome` in the 13 `DocCloseResult` returns (HEAD line numbers, anchor by branch): `:388` `LinkScanTimedOut`, `:397` `StatusTextInvalid`, `:402` `InvalidDocId` when `!IsValidId(id.Trim())` else `DocsTreeUnreadable` (`TryFindDocPaths` keeps its signature), `:407` `IdNotFound`, `:412` `AmbiguousIdRefused`, `:419` `AlreadyClosed`, `:424` `NotGenreChild`, `:433` `DestinationExists`, `:439` `DocUnreadable`, `:446` `StatusLineMissing`, `:607` `DestinationAppeared`, `:626` `WriteInterrupted`, `:629` `Closed`. `LinkScanTimedOut`, `DestinationAppeared` and `WriteInterrupted` have no test seam and are set by inspection. The asserts are Step 5bt.
- Done when: `Build` 0 errors; `RunTest` (`suite: full`) filter `DocCloseTests` still passes.
- Defaults: as Step 5a.
- Effort: S

### Step 5bt - `Outcome` asserts for Step 5b (test-writer, text-neutral)
- Done: e3f7ee5f
- Files: `RoslynSentinel.Tests.Tools.Basic/DocCloseTests.cs`
- Depends on: Step 5b (pairs with Step 6: disjoint files)
- Effect: text-neutral (tests).
- Change: `AssertRefusedWithoutWriting` (`DocCloseTests.cs:277`) gains a `DocumentationOutcome expectedOutcome` parameter and asserts it; its 7 calling test methods pass the outcome (`Close_AlreadyClosed...`, `Close_AmbiguousId...`, `Close_NoStatusLine...`, `Close_EmptyOrMultiLineStatusText...`, `Close_NotADirectChildOfAGenreFolder...`, `Close_UnknownId...`, `Close_InvalidId...`). Two tests call `CloseDoc` inline and get their own asserts: `Close_DestinationAlreadyExists_RefusesWithoutWriting` (`:319`) reaches `AmbiguousIdRefused`, `Close_DestinationIsADirectory` (`:332`) reaches `DestinationExists`. Add `Outcome` asserts to the other existing cases (their fixtures are already out-of-process; no new justification), and new cases for the two seams with none today: close docs-tree-unreadable (`:402` else-branch) and doc-unreadable (`:439`) (D25). Coverage of Steps 5at and 5bt together: 23 situations, 16 existing cases + 4 new = 20 asserted, 3 inspection-only.
- Done when: `Build` 0 errors; `RunTest` (`suite: full`) filter `DocCloseTests` passes; no `Unspecified` in a tested branch.
- Defaults: asserts are the enum value, never message text; a seam that needs more than the existing helpers is reported as inspection-only.
- Effort: S

### Step 6 - Builder, discovery and the forgotten-render check (text-neutral, no callers)
- Done: 6d8e5e46
- Files: `RoslynSentinel.Services.Core/ToolResultBuilder.cs`, `RoslynSentinel.Services.Core/HintDiscovery.cs`, `RoslynSentinel.Common/SentinelCallToolResult.cs`
- Depends on: Step 4 (pairs with Step 5bt: disjoint files)
- Effect: text-neutral (no builder callers; `Strict` is off and `Warn` unset outside tests).
- Change: implement `ToolResultBuilder.Build` (find the applier by the result's runtime type through `HintDiscovery.FindAppliers`, invoking it through the `Func<object, object>` delegate that `HintDiscovery` caches per result type (private to `HintDiscovery`, exposed only through an `internal` `GetApplierInvoker(Type)` that `ToolResultBuilder` calls; both are in Services.Core); only an `IHasEngineHints` result with `EngineHints.Count > 0` and no applier calls `HintRenderingGuard.Warn` and returns unrendered; then apply the `error` rule returning `ResultError?` (comment the deviation from the proposal's `ErrorFold` name); null means `SuccessData = result` with `IsError = false`) (D-Q117, D-Q122, D-Q123, Q126). Implement `HintDiscovery` (lazy cached reflection scan of `RoslynSentinel.Services.Core` and `RoslynSentinel.Services.Basic` loaded by name; `FindAppliers`/`FindRenderers` enumerate every match, a duplicate warns and the first in type-name order wins; `RenderHints` per the Step 4 contract). Give `SuccessData`
  (`SentinelCallToolResult.cs:341-344`) an `init` with a body and a manual backing field that calls `HintRenderingGuard.CheckRendered(value)` (precedent for explicit-body `init`: `IsError` and `Findings` in the same record).
- Done when: `Build` 0 errors; `RunTest` filter `ResultStatusTests` passes; `scripts/build.ps1 -Flavor Solution` clean.
- Defaults: where the proposal and source disagree on a cite, source wins (`SentinelToolFactory.cs:185` for `MarshalAsync`; wire options are `SentinelToolFactory.WireSerializerOptions`, `:73`, not `SharedJsonOptions`).
- Effort: S

### Step 6t - Tests for the builder, discovery and check (test-writer)
- Done: 054ec91b
- Files: `RoslynSentinel.Tests.Basic/SuccessDataRenderCheckTests.cs` (new), `RoslynSentinel.Tests.Tools.Basic/HintContextAndDiscoveryTests.cs` (new; it uses `Services.Core` types, which only `Tests.Tools.Basic` references), `RoslynSentinel.Tests.Basic/LeakDetectorSetUp.cs`, `RoslynSentinel.Tests.Tools.Basic/LeakDetectorSetUp.cs`
- Depends on: Step 6
- Effect: text-neutral (tests; the flag is turned on in these two projects only).
- Change: `SuccessDataRenderCheckTests` (`[NonParallelizable]`, commented why): `Strict` on throws for an unrendered fact-carrying value, `Strict` off calls `Warn` and does not throw, a rendered or empty-hints value passes. `HintContextAndDiscoveryTests` (`Tests.Tools.Basic`; `[NonParallelizable]` with the same comment, because it sets the static `HintRenderingGuard.Warn`; its teardown restores the previous `Warn` and `Strict`, which is true): no render context means all callable (D-Q99; `HintRenderContext` is real since Step 4, D24); the discovery test records the first-scan time in test output without a threshold and asserts the second call is served from cache (Q104); a fact type with no renderer is omitted from `HintDiscovery.RenderHints` with a `Warn` (D-Q113; a test-local fake `IEngineHint`). The tests that need the real `DocTrailerHintRendering` (renderer and applier uniqueness, D-Q65, builder-calls-`ApplyHints`) are written in Step 7t, not here (no `Assert.Ignore` anywhere). Add `HintRenderingGuard.Strict = true` to both `LeakDetectorSetUp` setups and reset in teardown.
- Done when: `Build` 0 errors; `RunTest` filters `SuccessDataRenderCheckTests`, `HintContextAndDiscoveryTests` pass.
- Defaults: no test asserts hint text (item 11); asserts are types, counts and times.
- Effort: S

### Step 7 - Renderer, role entry and server wiring (text-neutral, no readers yet)
- Done: 6832e09a
- Files: `RoslynSentinel.Services.Basic/DocTrailerHintRendering.cs`, `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`
- Depends on: Steps 4 and 6
- Effect: text-neutral (the server sets the context and wires `Warn`; nothing reads either yet).
- Change: implement `DocTrailerHintRendering`: `ApplyHints(DocTrailerIdResult)` and `ApplyHints(DocCloseResult)` append the sentences from `HintDiscovery.RenderHints(result.EngineHints)` for the result's `DocHintKey` to `Message` (`IdNotFound`) or `Error` (`InvalidDocId`, `CloseIdNotFound`) and set `HintsRendered = true`, returning the same instance when `EngineHints` is empty or `HintsRendered` is already true (D-Q121); the sentence comes from the `DocTrailers`
  role entry (`ProjectDoc`, `action: "trailers"`), dropped when `HintRenderContext.IsCallable("ProjectDoc")` is false (D-Q92, D-Q63), with the wording of `:313`, `:407`, `:813` exactly as Step 1 captured, including ", then correct the ID" and ", then retry with the exact ID" (D17 changes them in Step 10); `IEngineHintRenderer<DocHint>.Render` returns the same sentence, or null when the role's tool is not callable. (`HintRenderContext` already exists from Step 4, D24.) In `ServiceRegistrationExtensionsBasic.cs` (the async lambda
  whose `AgentIdentityCapture.Enter(` call is at ~`:1014`, HEAD) set `HintRenderContext.Current` from `ActiveToolSurface.IsCallable` (D-Q64) after `Enter` (each call overwrites; D-Q99); obtain the surface and an `ILoggerFactory` through `context.Server.Services?.GetService<T>()` like the neighbouring lines (the implementer confirms the surface is registered; otherwise use what the lines next to it use),
  and set `HintRenderingGuard.Warn ??= <logger warning>` in the same lambda. `Server.Advanced` already references `Common` directly.
- Done when: `Build` 0 errors; `scripts/build.ps1 -Flavor Solution` clean.
- Defaults: a second set point needed in the server is a RESCOPE.
- Effort: S

### Step 7t - Restricted-surface and infrastructure tests (test-writer)
- Done: 1018e881
- Files: `RoslynSentinel.Tests.Tools.Basic/RestrictedSurfaceHintTests.cs` (new), `RoslynSentinel.Tests.Tools.Basic/ServicesHintInfrastructureTests.cs` (new)
- Depends on: Steps 6t and 7 (`Strict` is turned on in `Tests.Tools.Basic` by 6t)
- Effect: text-neutral (tests).
- Change: `RestrictedSurfaceHintTests` (`[NonParallelizable]`, setup/teardown reset `HintRenderContext.Current` to null; it is an `AsyncLocal` set from synchronous NUnit code, so each test sets and clears it itself): two tests with a restricted-surface fake built from `ActiveToolSurface` (as `CallableToolHintTests.Surface` does) assigned to `HintRenderContext.Current`: the rendered sentence is present on the full surface and absent when `ProjectDoc` is not callable (D-Q92, D-Q63); assert presence by the role-table tool name (`HintRoles.Get(HintRole.DocTrailers).ToolName`), not a literal. `ServicesHintInfrastructureTests`: every `IEngineHint` type has exactly one renderer (D-Q61); every `IHasEngineHints` type has exactly one `IResultHintApplier` (D-Q122) (both scans cover production assemblies only: `Common`, `Engines.Basic`, `Tools.Basic`, `Services.*`, so the Step 6t test-local fake is not counted); no fact type is reachable from a wire schema, by the D22 method (D-Q65); the builder calls `ApplyHints` for every fact-carrying type (D-Q117). `Strict` is on in this project (Step 6t), so a forgotten render fails.
- Done when: `Build` 0 errors; `RunTest` filters `RestrictedSurfaceHintTests`, `ServicesHintInfrastructureTests` pass.
- Defaults: the fake lives in the test file (a helper used by one class stays there).
- Effort: S

### Step 8 - The switch: facts from the engine, text from the service (text-neutral against the Step 1 pins)
- Done: 7cb9b358
- Files: `RoslynSentinel.Engines.Basic/DocTrailerEngine.cs`, `RoslynSentinel.Tools.Basic/DocumentationService.cs`, `RoslynSentinel.Tools.Basic/RoslynSentinel.Tools.Basic.csproj`, `docs/known-services-namespace-users.txt`, `RoslynSentinel.Tests.Tools.Basic/DocTrailerEngineTests.cs`, `RoslynSentinel.Tests.Tools.Basic/DocCloseTests.cs`
- Depends on: Steps 2, 5at, 5bt, 6, 6t, 7, 7t (it edits the same two engine test files as 5at and 5bt)
- Effect: text-neutral; wire text must not change (Step 1 pins unchanged).
- Change: in `DocTrailerEngine` (HEAD line numbers; anchor by snippet) replace the three `ToolCallHint` sites (`:313`, `:407`, `:813`) with the factual part only plus `EngineHints = [new DocHint(<key>)]`; `:813`'s fact attaches in both callers (`ValidateId` at `:291` and `CloseDocCore` at `:402` when `!IsValidId`); `CloseFail` gains an `IReadOnlyList<IEngineHint>? hints = null` parameter for the close sites; remove `using RoslynSentinel.Services.Core.Hints` if unused. `Tools.Basic.csproj` gets a `ProjectReference` to `Services.Basic`. In `DocumentationService` replace `ToToolResult` with `ToolResultBuilder.Build(core, rules)` where
  the rules are an `internal static` `Fold` method reproducing today's mapping: `DocReadResult`/`DocWriteResult`/`DocListResult` use their own `Code`/`Message` for errors and the DTO as `SuccessData` otherwise; `DocTrailerScanResult`, `DocTrailerIdResult` and `DocCloseResult` errors return `ToolErrorCode.InvalidArgument` (decide error versus success by `Error is not null`, the rule `ToToolResult` uses today, D26; never from message text and not from `Outcome`, which is `Unspecified` on hand-built results); the unrecognized-result default returns `ToolErrorCode.Exception` "ProjectDoc returned an unrecognized result."; the dead read-miss branch is not carried (D19). Delete `ToToolResult`. Delete the
  `Engines.Basic/DocTrailerEngine.cs` line from `docs/known-services-namespace-users.txt` (line 49 at HEAD 19fafd59). Change `DocTrailerEngineTests.cs:301` and `DocCloseTests.cs:378` to assert the fact (`EngineHints` contains the expected `DocHintKey`) and `Outcome` instead of "ProjectDoc" in engine text (proposal Q69). The engine tests build no envelope, so `Strict` does not guard them; a forgotten render is caught by the Step 1 pins and `ServicesHintInfrastructureTests` (both go through `SuccessData`/the builder). After the `Tools.Basic.csproj` edit the dispatcher runs `scripts/Generate-ArchitectureMap.ps1` (it runs tests, so not an implementer) and commits the regenerated `docs/generated/architecture_projects.md` with this step (`ArchitectureDocFreshnessTests` fails otherwise, `:165`).
- Done when: `Build` 0 errors; `RunTest` (`suite: full`) filters `ArchitectureDocFreshness`, `DocumentationPinTests`, `DocumentationToolsTests`, `ProjectDocMissTests`, `DocTrailerEngineTests`, `DocCloseTests`, `ServicesHintInfrastructureTests`, `RestrictedSurfaceHintTests`, `LayeringRatchetTests`, `ToolHintRatchetTests` pass; `Search(mode: text, query: "ToolCallHint", fileGlob: "RoslynSentinel.Engines.Basic/DocTrailerEngine.cs")` returns none and no `"ProjectDoc"` literal remains in that file; `DocumentationService.ToToolResult` no longer exists.
- Defaults: a pin that differs by whitespace only is fixed in the renderer (the pin is the contract); any wording change is a RESCOPE.
- Effort: M

### Step 8t - Mapping and wire-shape tests (test-writer)
- Done: fc917e7c
- Files: `RoslynSentinel.Tests.Tools.Basic/DocumentationResultMappingTests.cs` (new), `RoslynSentinel.Tests.Tools.Basic/DocumentationWireShapeTests.cs` (new)
- Depends on: Step 8
- Effect: text-neutral (tests).
- Change: `DocumentationResultMappingTests` (in-process, via `DocumentationService.Fold`, visible through the existing `InternalsVisibleTo Tests.Tools.Basic`): each of the six result types, success and error variants, and the unrecognized-object default: assert `IsError`, error code, and `SuccessData` identity for the non-hint types (fields for `DocTrailerIdResult`/`DocCloseResult`, whose `ApplyHints` returns the same instance only when `EngineHints` is empty); `IsError == false` on success. Include a `DocTrailerIdResult { Error = "x" }` case with `Outcome == Unspecified` (maps to an error: D26) and the hand-built `DocReadResult { Found = false, Error = null }` case (maps through `Code`/`Message` after the dead branch is removed). `DocumentationWireShapeTests` (D-Q125): for each of `DocTrailerScanResult`, `DocTrailerIdResult` and `DocCloseResult` (rendered, with hints where the type has them), a `SentinelCallToolResult<object>` goes through
  `new ToolResultMarshaller(logger).MarshalAsync(toolName: "ProjectDoc", method: typeof(DocumentationTools).GetMethod("ProjectDocTool"), result, returnType: typeof(SentinelCallToolResult<object>), serializerOptions: SentinelToolFactory.WireSerializerOptions, ct)` (`SentinelToolFactory.cs:73`; `ToolResultMarshaller.cs:617-627`) and the serialized JSON has no property named `engineHints`, `hintsRendered` or `outcome` (the options use camel case; the test first asserts a known control property is present so absence is not vacuous: `id` for `DocTrailerIdResult` and `DocCloseResult`, `docsScanned` for `DocTrailerScanResult`).
- Done when: `Build` 0 errors; `RunTest` filters `DocumentationResultMappingTests`, `DocumentationWireShapeTests` pass.
- Defaults: asserts are structured fields and property presence, never message text (item 11).
- Effort: S

### Step 9 - Guidance and doc edits (docs)
- Done: 571aa184
- Files: `CLAUDE.md` (layering line `:170`), `docs/current/references/reference_architecture_map.md` (`:14`, "Planned layer" note `:16-20`, layer table `:22`), `docs/current/references/reference_common_family_map.md` (new family row `EngineHints`), `RoslynSentinel.Tests.Basic/LayeringRatchetTests.cs` (header comment `:12-14`)
- Depends on: Steps 3 and 4 (Step 4 creates `Common/EngineHints`, the family-map row; pairs with Step 8: disjoint files)
- Effect: documentation only.
- Change: the CLAUDE.md layering chain becomes `Common` <- `Git` <- `Engines.*` <- `Services.*` <- `Tools.*` <- `Server.*` and nothing else is added (D20; the insertion is about 16 bytes, an overshoot of about 7 of the 15,360-byte budget); the map's note becomes a `Services` row (`Services.Core -> Common`; `Services.Basic -> Services.Core, Engines.Basic`); the family map gets one row for `Common/EngineHints`; the ratchet comment no longer says the layer is namespace-only.
- Done when: `Build` 0 errors; `scripts/Test-GuidanceHygiene.ps1` reports a CLAUDE.md overshoot of at most 12 bytes and no other failure (D20); the map no longer says "planned".
- Defaults: ASCII only; no history, dates or commit hashes in CLAUDE.md; a commit hook blocking the overshoot is reported, not worked around.
- Effort: S

### Step 10 - Policy wording defect (behaviour-changing, D-Q55, D17)
- Done: e45fac07
- Files: `RoslynSentinel.Services.Basic/DocTrailerHintRendering.cs`, `RoslynSentinel.Engines.Basic/DocTrailerEngine.cs` (only if a clause is left there), `RoslynSentinel.Tests.Tools.Basic/DocumentationPinTests.cs`
- Depends on: Step 8
- Effect: behaviour-changing: the `:313` and `:407` sentences lose their trailing policy clause (", then correct the ID", ", then retry with the exact ID"). A caller still sees the call and its purpose. The `:813` sentence is unchanged unless Step 1 captured policy wording there (then report it, do not change it).
- Change: edit the two renderer sentences; update `Pin_ValidateUnknownId_Sentence` and `Pin_CloseUnknownId_Sentence` to the new wording; leave `DocHintKey` as is (the two keys may be merged in a follow-up).
- Done when: `Build` 0 errors; `RunTest` filter `DocumentationPinTests` passes with the new wording; `Search(mode: text, query: "then correct the ID", includeTests: true)` and `"then retry with the exact ID"` (also `includeTests: true`) return none (the old wording lives in `DocumentationPinTests.cs` until this step).
- Defaults: wording beyond dropping the clause is a RESCOPE.
- Effort: S

### Step 11 - Close-out (docs and gates)
- Files: `docs/current/plans/plan_roadmap_layering_and_project_splits.md` (Phase 4.1 status, header NEXT line), `docs/current/TODO.md`, `docs/current/INBOX.md`
- Depends on: Steps 9 and 10
- Effect: documentation only.
- Change: live check (D27): `McpServerControl(operation: LaunchTestInstance)` from HEAD, then drive the instance with raw JSON-RPC using the paste-ready requests the launch result returns (a test instance is not callable through this session's MCP connection; procedure: `reference_live_server_freshness.md:102-105`): call `ProjectDoc` with `action: validate`, `docType: plan`, `name: <an unknown id>` and a `reason`, and confirm the reply carries the `ProjectDoc` list sentence with the Step 10 wording and the call does not fail (proves the server wiring does not throw and renders on the full surface; the restricted case is `RestrictedSurfaceHintTests`). Run `Git(status)` (another session had the roadmap file modified); stub check `Search(mode: text, query: "TODO implement \(Step", fileGlob: "RoslynSentinel.*/**")` must return none; mark Phase 4.1 done in the roadmap with commit hashes; update the roadmap's NEXT line, its stale `:312/:406/:812` cite and any "questions open" count it carries for Phase 4.1; add the INBOX and `TODO.md` lines for the CLAUDE.md budget overshoot (`tidy-guidance`; the stale `Impl.*` naming in `.md` files was already recorded in INBOX at approval). Full gate: `scripts/build.ps1 -Flavor Solution` and a full `RunTest`.
- Done when: no stubs; solution build 0 errors; full test run 0 failures (baseline 0); `Test-RepoHygiene.ps1` clean; the live check passed (a failure is reported, not worked around).
- Defaults: a failing full run reports each failing test as new (CLAUDE.md); the roadmap item is not closed while one fails.
- Effort: S

## Test table

| Test (class.method) | Behaviour | Fixture | Asserts | Pass criterion |
| --- | --- | --- | --- | --- |
| `DocumentationPinTests` x4 (Step 1, updated Step 10) | four current sentences through `ProjectDocTool` | `FakeWorkspaceManager` + temp docs root, no git | `Is.EqualTo(wording + ToolCallHint.Call fragment)` (D21) | green before and after Steps 2, 8; new wording after Step 10 |
| `DocTrailerEngineTests` / `DocCloseTests` `Outcome` asserts (Steps 5at, 5bt) | each engine branch with a testable seam sets its `Outcome` | existing engine fixtures (git for close: already out-of-process) | enum value; never `Unspecified` | 20 of 23 outcome situations asserted (16 existing cases + 4 new, D25); `LinkScanTimedOut`, `DestinationAppeared`, `WriteInterrupted` set by inspection (no seam) |
| `SuccessDataRenderCheckTests` x3 (Step 6t, `Tests.Basic`): `StrictOn_UnrenderedFacts_Throws`, `StrictOff_UnrenderedFacts_CallsWarnOnly`, `RenderedOrEmptyHints_Passes` | `Strict` on throws; off calls `Warn`; rendered passes | in-process, `[NonParallelizable]` | exception type, `Warn` count | green |
| `HintContextAndDiscoveryTests` x3 (Step 6t, `Tests.Tools.Basic`): `NoRenderContext_AllToolsCallable`, `Discovery_SecondCallServedFromCache`, `RendererLessFact_OmittedWithWarn` | D-Q99 (no context means all callable), Q104 (first-scan time recorded, cached second call), D-Q113 (renderer-less fact omitted with `Warn`) | in-process, test-local fake fact | booleans, call identity, `Warn` count | green |
| `ServicesHintInfrastructureTests` x4 (Step 7t, `Tests.Tools.Basic`): `EveryFactType_HasExactlyOneRenderer`, `EveryHintResult_HasExactlyOneApplier`, `NoHintMemberReachableFromWireSchema`, `Builder_CallsApplyHints_ForEveryFactCarryingType` | D-Q61, D-Q65, D-Q117, D-Q122 | in-process | types, counts | green |
| `RestrictedSurfaceHintTests` x2 (Step 7t): `Sentence_PresentOnFullSurface`, `Sentence_AbsentWhenProjectDocNotCallable` | sentence present on the full surface, dropped when `ProjectDoc` is not callable | restricted-surface fake from `ActiveToolSurface` | presence by role-table tool name | green |
| `DocumentationResultMappingTests` (Step 8t): `Fold_<ResultType>_Success`, `Fold_<ResultType>_Error` per six types, `Fold_ErrorWithUnspecifiedOutcome_IsError`, `Fold_UnrecognizedObject_IsException` | six result types, success and error, plus the unrecognized default | in-process | `IsError`, code, `SuccessData` identity | green |
| `DocumentationWireShapeTests` (Step 8t): `WireShape_<ResultType>_OmitsEngineHintsHintsRenderedOutcome` x3 | each of the three trailer results serializes without `engineHints`, `hintsRendered`, `outcome` through `WireSerializerOptions` | `ToolResultMarshaller` with a test logger (in-process) | JSON property absence, plus a present-property control | green |
| `DocTrailerEngineTests` / `DocCloseTests` (changed in Step 8) | engine reports the fact and `Outcome`, not tool text | existing (git, out-of-process for close) | `EngineHints` key, `Outcome` | green |

Existing tests reading the three results' `.Error`/`.Exists`/`.Message`/`.Matches` (37 reads in 3 files) stay valid: the change is additive.

Baseline: 0 failing tests and the known build warnings at HEAD 19fafd59 (2026-12-01). Size: no tool description, parameter or response-shape change, so no schema-budget delta and no
claude-lean headroom use; `docs/generated/architecture_projects.md` regenerates in Step 3 (dispatcher). `known-untyped-tool-returns.txt:23` is unchanged (`ProjectDocTool` still returns an untyped envelope).

## Out of scope

Wire text changes other than Step 10, the exception channel (4.1b), git hints (4.1c), other `Common` families (4.0b), replacing `Error`/`Exists` with `Outcome`, converting any `ProjectDoc` miss text to facts (Q96),
merging the two close-id hint keys, `Tools.Experimental` references, error rules covering exception-channel results (4.1b), a serializer-options modifier for `IHasEngineHints` members (D-Q125's second layer), CLAUDE.md budget trimming (D20), stale `Impl.*` naming in `.md` files (Step 11 records it).

## Risks and open decisions

- No open owner decisions. Hypotheses verified by Step 1 (each hint site reachable through `ProjectDocTool`) and Step 2 (one `ExtractClassWithForwarders` call handles `DocumentationTools`; a dry run first; TOOL-GAP if not).
- `Tools.Experimental` may need `Services.Basic` later (D5).
- The server set point for `HintRenderContext` (Step 7) is the lambda in `ServiceRegistrationExtensionsBasic.cs`; an unexpected structure there is a RESCOPE.
- The `SuccessData` check cannot see error-folded results (D15); only the builder test and the pins cover them.

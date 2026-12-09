# Plan: Build/RunTest engines report facts; the tool layer writes the tool-surface text (Phase 4.2)

**Status:** IMPLEMENTED 2026-12-09. 4466a99f 59c1bcfe 4c46c1b0 635a5014 9981e3a3 262d7043 b4cc0293 875d747c 2bcbf75f 239633fb a969c2e1 4db3e5bb 8093fc0a e0194e1e 1d5729a7 f4f4617f 1bf29d7d 25acbcc3 2729ccdf 3a6a2505; full run 14425 tests, 0 failed.

**Part of:** [roadmap](../plan_roadmap_layering_and_project_splits.md), Phase 4.2 (Build/RunTest extraction).

## Problem

Source: roadmap "Phase 4.2 - Build/RunTest extraction" and Appendix D rows for 4.2; inventory and Q33-Q39 decisions in the on-hold
[plan_isolate_build_test_area_into_own_project.md](../plan_isolate_build_test_area_into_own_project.md); target design
[proposal_engines_report_facts_tool_layer_writes_text.md](../../proposals/proposal_engines_report_facts_tool_layer_writes_text.md).

The Build/RunTest engines (`BuildEngine`, `TestRunEngine`, `TestInstanceLauncher`, `TestSuiteFilter`, `FullTestMarkerStore`, ...) name MCP tools in
the text they write (the roadmap's 24 sites S1-S24, re-derived 2026-12-08 as about 19 distinct texts in four channels: exception message 15, result field naming a tool 1, returned string 2, finding 1) and `BuildEngine`
takes two `isCallable` parameters. That blocks the Phase 4.3 move into `RoslynSentinel.Engines.BuildTest` (a mechanical move must not carry the
inversion along) and entrenches the layering inversion.

Goal: engines report typed facts; the tool layer (Services/Tools/Rendering, following the Phase 4.1/4.1b/4.1r/4.1c pilots) writes the text. Done when
pins are unchanged on the full surface and `Search` for `ToolCallHint` and `isCallable` in the Build/RunTest files returns nothing. The Appendix D
defects for 4.2 get their own slices after the extraction slices (D-Q55).

Non-goals: the move (Phase 4.3), DTO shape changes (Phase 4.2b), envelope changes (Phase 4.1e), wording changes beyond the D-Q92 restricted-surface
allowance.

## Decision

Dated entries; later entries do not override earlier ones unless they say so.

- **2026-12-08, intake (owner): simplicity beats an exact match.** The goal and non-goals are confirmed. Surface, wire shape and text
  changes are acceptable when keeping an exact match to the pins would need awkward or complex plumbing; a simple, clean design matters more. The
  planner flags each such case (what changes, what the exact-match alternative would cost) and the owner decides case by case. This
  widens the roadmap's "text-neutral" Effect for this phase: a deviation is allowed only as an owner-decided case, recorded here.
- **2026-12-08, Q1 one plan (owner).** One plan, ordered slices: Build, RunTest and marker store, launcher, then the defect slices. Why: Q11 B made
  the launcher route small. Evidence: investigation Q11 (Risks section).
- **2026-12-08, Q2 shared builder out (owner).** `SolutionNotLoadedMessage` stays as it is (`BuildEngine.cs:249`, `TestRunEngine.cs:183`,
  `TestInstanceLauncher.cs:548`); the Phase 5 shared builders own it. The Done-when stays "no `ToolCallHint` and no `isCallable` in the Build/RunTest
  files". Direct `LoadSolution` hints (`BuildEngine.cs:211, 216`, `TestInstanceLauncher.cs:556`) are in scope.
- **2026-12-08, Q3 three fact records (owner).** `BuildHint`, `TestRunHint`, `TestInstanceHint`, each with only its own fields, each with one renderer
  in `Rendering/` (exactly one renderer per `IEngineHint` class, `FactRendererCoverageTests`).
- **2026-12-08, Q4 listing hint renders as separate sentences (owner; wire wording change accepted).** E1-E3 render `Next: LoadSolution() ...` and
  `Next: ListAll(kind: all) ...` as separate appended sentences; the renderer keeps `ListAll ?? ListSolutionItems` per sentence and drops the sentence
  when neither is callable. The composed "X, or Y" prose is not reproduced (the exact-match renderer was rejected as awkward plumbing). The 12
  literal pins in `SurfaceAwareHintsBuildTestingTests` are rewritten; old versus new text is compared once in a before/after table.
- **2026-12-08, Q5 zero-match and all-skipped notes become facts (owner; wire change accepted).** `TestSuiteFilter` keeps the decision logic and returns
  `TestRunHint` facts (zero match, all skipped) carrying `Suite`, `Filter`, `Scope`, `ScopeName` on `TestRunResult.Facts` (`[JsonIgnore]`); a `TestRunHint`
  renderer writes the `Next:` sentences into `hints[]`. The text leaves `successData.otherData`; the informational lead-in ("nothing ran and nothing was
  verified") folds into the hint purposes. `ZeroMatchHint` and `AllSkippedNote` are deleted; `TestSuiteFilterTests` assert facts, renderer tests pin the
  sentences.
- **2026-12-08, Q6 stop clause becomes a fact (owner; wire change accepted).** `HowToCall.Note` keeps only the explanation; `LaunchedTestInstance` gains a
  `[JsonIgnore] Facts` carrying `TestInstanceHint(StopWhenDone, Pid)`, rendered as `Next: McpServerControl(operation: StopTestInstance, pid: N) ...` in
  `hints[]`. The PowerShell snippets (`McpServerStatus` on the launched instance) stay as data.
- **2026-12-08, Q25 stale-marker warning drops the call (owner; wording change accepted).** `FullTestMarkerStore.Describe` no longer names a tool:
  "Full suite last run 3 days / 52 fast runs ago. Run the full test suite before committing." The Warning finding stays in the same place
  (`StaleFindings` -> `GitService.cs:191`); no fact, no renderer, no `GitResult.Facts` hook. Why (owner): the marker is a repo-specific feature baked into the
  server and may become a documented supported feature or move out; the cheapest change keeps both futures open. CLAUDE.md and the skills do not mention the
  warning, so no doc change. Finalize adds an INBOX line: "full-suite staleness marker is repo-specific behaviour baked into the server; decide supported
  feature vs move out". Pins `FullTestMarkerStoreTests:291-334` are updated.
- **2026-12-08, Q24 not-found kinds (owner; item-4 exception: two constants added to existing Common class `MissingTargetKinds`).** The three
  `TestInstanceException(NotFound)` throws (`TestInstanceLauncher.cs:357, 443, 629`) become `ToolNotFoundException` with two new unmapped kinds in
  `MissingTargetKinds.UnmappedKinds` (working names `TestInstance` for an untracked pid, `BuildOutput` for a missing server binary or build output), so the
  recorded data is accurate with no wire effect. Why (owner): more accurate data even without wire effect. Why in Common: `MissingTargetKinds` is the one
  shared vocabulary read by `ErrorPolicyClassifier`; no other home exists. Tests `TestInstanceLauncherTests:146, :480` change to `ToolNotFoundException`;
  the kind ratchet then enforces the kind. This is the slice after the extraction (D-Q55).
- **2026-12-09, Q23 gate-busy typed slots through `StructuredDetail` (owner; wire addition accepted; revisit later).** `BuildNotRunException` and
  `TestRunNotRunException` take an optional detail constructor argument and override `StructuredDetail`; a new small DTO `GateBusyDetail(InFlightOperation,
  InFlightStartedUtc, RequestedOperation)` in Engines.Basic (NEW-DTO justification at the step) is set in the two re-wraps (`BuildEngine.cs:339-341`,
  `TestRunEngine.cs:236-238`). The message and the error code stay; no fact, no renderer. Why (owner): typed access to the holder and start time
  (checklist item 6). `BuildGateBusyException` and its tests stay. Follow-up, not in this plan: INBOX 2026-12-09 09:10 (own `BuildGateBusy` error code
  that drops both re-wraps; a typed operation enum instead of the string labels); the slice leaves a `// TODO:` marker pointing at it. This is the
  slice after the extraction (D-Q55).
- **2026-12-09, Q27 launcher solution-not-loaded tail (implementer default, from the readiness review).** Q2 leaves the shared `SolutionNotLoadedMessage`
  text alone, but `TestInstanceLauncher.cs:549` appends its own `ToolCallHint.Call("LoadSolution")` to it; that direct call is in scope like `:556`. First design (superseded): a new
  `TestInstanceHintKey.SolutionNotLoaded` fact. Final, after the second review (N5): `SolutionNotLoadedMessage.Plain` already says "Call LoadSolution() ...", so a fact would only render a second
  `Next: LoadSolution()` sentence; no fact and no `SolutionNotLoaded` key: the duplicate appended call at `TestInstanceLauncher.cs:549` is simply deleted (one
  `LoadSolution` sentence remains, from the shared builder).
- **2026-12-09, Q28 gate-busy test (owner chose A; guards investigated).** `GateBusyDetail.From(BuildGateBusyException)` plus an in-process unit test; the two
  re-wrap lines are not exercised by a test. No injectable gate, no shorter default wait. Why: a shorter default (for example 30 s) would not make the test fast
  (a held `BuildGate.Shared` still blocks every parallel build or test) and would make a `Build` queued behind a running `RunTest` fail where it now waits; there is
  no wait parameter on `Build` or `RunTest` (a schema change). The owner also asked whether the gate could lock by output path. Investigation 2026-12-09
  (explore-tier2): `<instance>` is per server process (`BuildIsolation.cs:87-125`), shared by every throwaway Build, RunTest, `GetDiagnostics` and
  `GetWorkspaceHealth` verify, and the LaunchTestInstance rebuild, so a lock keyed by that path is the same single lock; only worktree runs and the tests'
  temp solutions would become disjoint; the gate is in-process only and the cross-process protection is the fullBuild probe (check-then-start, fails open).
  Deferred, not in this plan: INBOX 2026-12-09 (gate narrowing and a probe of two concurrent throwaway builds into separate artifacts dirs).

- **2026-12-09, Readiness (plan-design): independent review clean at 4156f424.** Fresh `explore-tier2` (Sonnet) reviews of 2026-12-09 (first against HEAD c8a68cfa: 11 findings, all fixed; two narrow re-checks: 8 + 6 findings, all fixed except one harmless clause now removed; last round: CLEAN). No file of this plan changed in the commits between (resolver foundation plan only; roslynsentinel-63 holds none of them). `/implement-plan` skips re-settling.

## Current design (2026-12-09, after all owner decisions and the design review)

Built:
- Fact records in Engines.Basic: `BuildHint` (no projects in scope, with and without `LoadSolution`; scope miss), `TestRunHint` (zero match, all skipped),
  `TestInstanceHint` (untracked pid, ineligible target, build output missing, build failed, stop when done). Renderers
  in `Rendering/`, auto-registered; typed `CallArgs` in Tools.Basic for Build, RunTest, ListAll, ListSolutionItems, Search, McpServerControl.
- Facts ride `ToolException.Facts` (E1-E3, E7, E9-E12) or `Facts` on `TestRunResult` / `LaunchedTestInstance`. `Facts = ex.Facts` on the two
  `WorkspaceBuildTestService` catches and on the re-wraps at `TestRunEngine.cs:183`, `TestInstanceLauncher.cs:328`. `AdminTools` keeps the `ResultError`
  (result-returning variant, Q7 default).
- `BuildEngine` loses both `isCallable` parameters last (ChangeSignature refuses while the body uses the parameter: probe Q15), after the body sites became facts.
- Then the defect slices: Q24 (`ToolNotFoundException` + two unmapped kinds), Q23 (`GateBusyDetail` through `StructuredDetail`).
- Q25: `FullTestMarkerStore.Describe` drops the call (no fact).

Left out: `SolutionNotLoadedMessage` (Phase 5), the move (4.3), DTO shapes (4.2b), E15 vocabulary text and the parameter-only texts (no tool call).

Wire changes accepted (owner cases): E1-E3 render as separate `Next:` sentences (Q4); zero-match and all-skipped text moves from `otherData` to `hints[]` (Q5);
the stop clause moves from `howToCall.note` to `hints[]` (Q6); the stale-marker warning loses its call (Q25); busy errors gain `structuredDetail` (Q23).

Exceptions: item 4 (two constants into Common `MissingTargetKinds`, Q24); NEW-DTO `GateBusyDetail` (Q23, justified at its step).

Simplest alternative (checklist item 7): delete every tool-call clause from the texts and add no facts, renderers or `CallArgs`. It loses the surface-aware
(callable-checked) next steps that the target layering requires and the Phase 4.1 to 4.1c pilots already built; the chosen design reuses their pattern and
takes the simple path wherever the owner chose it (Q25 drops the call, Q23 adds only typed slots, Q2 leaves the shared builder, Q28 adds no injection seam).

## Test table (checklist items 8-11)

| Test (class.method) | Project | Behaviour (Decision) | Fixture | Asserts |
| --- | --- | --- | --- | --- |
| `BuildHintRendererTests` (cases per `BuildHintKey`, not-callable, every-key) | Tests.Server | Q3, Q4: `Next:` sentences, `ListAll ?? ListSolutionItems` | in-process | tool, arguments, purpose |
| `TestRunHintRendererTests` | Tests.Server | Q3, Q5 | in-process | tool, arguments (scope only when not solution), purpose |
| `TestInstanceHintRendererTests` | Tests.Server | Q3, Q6, Q27 | in-process | tool, arguments (pid), purpose |
| `LaunchedTestInstanceRenderSeamTests.Marshal_LaunchedTestInstanceWithStopFact_AddsTheStopHintToHints` | Tests.Server | Q6: the typed launch payload's fact reaches `hints[]` | in-process, `RenderingResultMarshaller` | hint tool, operation, pid |
| `SurfaceAwareHintsBuildTestingTests` (3 fact tests) | Tests.Tools.Basic | Q4: facts on the thrown exceptions | existing fake workspace | exception type, kind, fact key |
| `BuildToolFactsRouteTests.Build_QuickBuildZeroProjects_ErrorDataCarriesTheBuildHintFact` | Tests.Tools.Basic | Q11 A: the catch keeps `Facts` | existing fake workspace | `ErrorData.Facts` |
| `TestSuiteFilterTests` (13 rewritten) | Tests.Engines.Basic | Q5: decision logic returns facts | in-process | fact fields, null cases |
| `RunTestIncompleteHintTests.RunTest_FilterMatchesZeroTests_ZeroMatchIsAFactOnTheResultNotOtherDataAsync` | Tests.Tools.Basic.BuildRunTest | Q5 on the real run path | existing OutOfProcess fixture (proves the real run) | `Facts`, no `otherData` item |
| `FullTestMarkerStoreTests.Describe_*` (2 renamed) | Tests.Engines.Basic | Q25 | in-process | age text, `Does.EndWith(RunFullSuiteAdvice)` (wording under test, shared constant) |
| `TestInstanceLauncherTests` (4 updated + end-to-end) | Tests.Tools.Basic | Q24, Q6, Q27, Q7 | existing; end-to-end OutOfProcess | exception type, kind, facts, payload property names |
| `AdminToolsTests`, `TestInstanceStopMissTests` (updated) | Tests.Tools.Basic | Q7, Q24 | in-process | code, `ErrorData.Facts` |
| `AdminToolsTests.LaunchedTestInstance_EnvelopeAndLegacySerialization_HaveTheSamePropertyNames` | Tests.Tools.Basic | Q7: the typed launch payload keeps the wire shape | in-process, a sample with every nullable field set | JSON property-name sets equal |
| `GateBusyDetailTests.From_CopiesTheThreeSlots`, `From_NullInFlight_KeepsTheNulls` | Tests.Engines.Basic | Q23, Q28 | in-process | field equality |
| `FactRendererCoverageTests`, `CallArgsCatalogTests`, `ErrorPolicyKindRatchetTests`, `MissingTargetKindsTests`, `LayeringRatchetTests`, `ToolHintRatchetTests` | existing | one renderer per hint; call args match the catalog; kinds carried; baselines shrink | existing | existing |

## Execution rules

Run mode: Batched (an orchestrator per wave): 20 steps, two lanes at most, shared files (`BuildEngine.cs`, `TestRunEngine.cs`,
`WorkspaceBuildTestService.cs`) touched by several steps in a fixed order.

- One `Build`, `RunTest` or `ChangeSignature` call at a time; lanes edit, the dispatcher builds once per wave. Implementers never run tests; the dispatcher runs the
  tests each step names.
- Baseline pin: Step 1 records the HEAD hash and the full-run result; later regressions are compared with that run (a commit, not a HOLD message).
- Overlap: no session holds these files (roslynsentinel-63 answered `OWNS` 2026-12-08: none of `BuildEngine`, `TestRunEngine`, `TestInstanceLauncher`,
  `TestSuiteFilter`, `FullTestMarkerStore`, `WorkspaceBuildTestService`, `AdminTools`, `Rendering/`). Its later steps edit `RoslynSentinel.slnx`; this plan adds no project.
  `plan_concurrent_runtest_solution_scope.md` (DRAFT) edits `BuildEngine`, `TestRunEngine`, `FullTestMarkerStore`: it rebases on this plan (Step 20 adds the line to it).
  `plan_full_suite_nightly_and_tail_shard.md` (PARKED) also edits `FullTestMarkerStore.cs` and pins `FullTestMarkerStoreTests:291, :313`: Step 12 changes those pins; the parked plan is told at Step 20 (a Risks line), no hold needed.
- Commit units: a producer step and its test step land together (Steps 7+8, 10+11, 13+14+15, 17+18; Step 6 renderer tests and Step 12 carry their own). The dispatcher runs the named
  tests only at the end of a unit; between a producer and its test step the build is green and those tests are expected red. Intermediate commits inside a unit are allowed.
- `reason` text for every `CreateFile`/`Member` that declares a new type: hint records, `*CallArgs` and `*Renderer` classes carry
  `DTO-EXEMPT: <name> is an engine fact record / typed call-args builder / fact renderer, not a data DTO`; `GateBusyDetail` carries NEW-DTO (Step 16). The dto-justification hook (`.claude/hooks/enforce-dto-justification.ps1`) blocks a type-creating call without one.
- A step that removes the last `ToolCallHint` use from a file also removes `using RoslynSentinel.Services.Core.Hints;` there and that file's line in
  `docs/known-services-namespace-users.txt` (`LayeringRatchetTests` fails on a stale baseline line); a baseline never grows.
- No `NotImplementedException` stubs: the contract is final code (records with key enums, `CallArgs` factories) that has no behaviour of its own. A hint type
  is created in the same step as its renderer, so `FactRendererCoverageTests` (one renderer per `IEngineHint` class) is never red between steps.
- Wire-visible changes (owner cases, Decision log): Q4, Q5, Q6, Q23, Q25. Every other text is unchanged on the full surface; the `Next:` sentences render
  only after the producer steps (7, 10, 14).
- Tool routes (probes 2026-12-09): `ChangeSignature` removing `isCallable` refuses while the body uses it (Step 9 therefore comes after Steps 7 and 8); it
  is active on this surface. `CreateFile`, `Member`, `ReplaceSnippet` are the normal routes.
- DTO conventions: a new hint record is `DTO-EXEMPT: engine fact record (IEngineHint), same pattern as DocHint` in the creating call's `reason`; `GateBusyDetail` carries the
  NEW-DTO block in Step 16.
- Test baseline is 0 failures; the build-warning list is `docs/known-build-warnings.*.txt`.

Sizing (`.claude/implementer-tiers.json`: depth tier 1 = 3 files, 10 edits, 25 tool calls; sweep tier 3 = 25 files, 100 call sites, 3 projects):

| Step | Files | Edits | Call sites | Projects | Tier | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 0 | 0 | 0 | 0 | - | dispatcher |
| 2, 3 | 3 new each | 3 | 0 | 1 | depth 1 | implementer |
| 4, 5, 6 | 3 new each | 3 | 0 | 3 | depth 1 | implementer |
| 7 | 3 (incl. baseline) | about 12 | 0 | 2 | over depth 1 | implementer-senior |
| 8 | 2 (1 new) | 12 rewrites, 4 new tests | 0 | 1 | over depth 1 | test-writer |
| 9 | 3 (`BuildEngine.cs`, `WorkspaceBuildTestService.cs`, `WorkspaceHealthMiscService.cs`) | 2 operations | 6 | 2 | sweep 2 | implementer-sweep |
| 10 | 4 (incl. baseline) | 11 | 0 | 2 | over depth 1 | implementer-senior |
| 11 | 2 | 13 methods + 1 | 0 | 2 | over depth 1 | test-writer |
| 12 | 3 (incl. baseline) | 6 | 0 | 2 | depth 1 | implementer |
| 13 | 2 (`AdminTools.cs`, `TestInstanceModels.cs`) | 6 (one restructured method) | 0 | 2 | over depth 1 | implementer-senior |
| 14 | 3 (incl. baseline) | about 15 | 0 | 2 | over depth 1 | implementer-senior |
| 15 | 4 (1 new) | about 10 | 0 | 2 | over depth 1 | test-writer |
| 16 | 2 (1 new) | 4 | 0 | 2 | depth 1 | implementer |
| 17 | 2 | 4 | 0 | 1 | depth 1 | implementer |
| 18 | 1 (new) | 1 | 0 | 1 | depth 1 | test-writer |
| 19, 20 | docs and baselines | - | - | - | - | dispatcher |

Waves (pairs touch disjoint files): 1 | 2 with 3 | 4 with 5 | 6 with 7 | 8 with 10 | 11 with 12 | 9 with 13 | 14 with 16 | 15 with 17 | 18 | 19 | 20.
Steps 7, 9 and 17 all edit `BuildEngine.cs`; Steps 7, 10 and 9 edit `WorkspaceBuildTestService.cs`; Steps 10 and 17 edit `TestRunEngine.cs`. The wave order above is the order in each file.

## Steps

### Step 1 - Baseline
- Files: none.
- Depends on: none.
- Effect: text-neutral.
- Change: `Build` (fullBuild, 0 errors) then one `RunTest(suite: full)`. Record HEAD hash, the failure count (baseline 0) and the warnings compared with `docs/known-build-warnings.*.txt` in this plan's Risks line "Baseline".
- Done when: build 0 errors, 0 failing tests, hash recorded.
- Defaults: any failure is reported as new, not a known red.
- Effort: S
- Done: baseline 640c0d68: build 0 errors 275 warnings, full run 14405 tests 0 failed

### Step 2 - CallArgs for Build, RunTest, ListAll
- Files: (new) `RoslynSentinel.Tools.Basic/BuildCallArgs.cs`, `RunTestCallArgs.cs`, `ListAllCallArgs.cs`, beside `LoadSolutionCallArgs.cs` (namespace `RoslynSentinel.Tools.Basic`, `using RoslynSentinel.Tools.Core.CallArgs;`, `: IToolCallArgs`, `public static string ToolName`, factories returning `CallArg<T>`).
- Depends on: none. Pairs with: Step 3.
- Effect: text-neutral (no callers).
- Change: `BuildCallArgs` ("Build"): `Level(BuildVerifyLevel)` -> `new("level", value.ToString())`, `Scope(ToolScope)`, `ScopeName(string)`. `RunTestCallArgs` ("RunTest"): `Suite(TestSuite)`, `Filter(string)`, `Scope(ToolScope)`, `ScopeName(string)`. `ListAllCallArgs` ("ListAll"): `Kind(string)` -> name `kind` (a string factory, because `ListAllKind.enumMember` has the wire value "enum member" and `CallArgsCatalogTests` would reject `ToString()`; callers pass `"all"`). Parameter names and enums verified 2026-12-09 (`WorkspaceTools.cs:239, :255`, `WorkspaceReadNavigationTools.cs:55`; enums in `Common/ToolEnums.cs`).
- Done when: `Build` 0 errors; after Step 3 the dispatcher runs `CallArgsCatalogTests` (`Tests.Server`) green.
- Defaults: every `CreateFile` `reason` carries `DTO-EXEMPT: ... typed call-args builder`; no other factories than the ones listed; a catalog failure on another factory is fixed by taking a `string` instead of the enum.
- Effort: S
- Done: 4466a99f

### Step 3 - CallArgs for ListSolutionItems, Search, McpServerControl
- Files: (new) `RoslynSentinel.Tools.Basic/ListSolutionItemsCallArgs.cs`, `SearchCallArgs.cs`, `McpServerControlCallArgs.cs`.
- Depends on: none. Pairs with: Step 2.
- Effect: text-neutral.
- Change: `ListSolutionItemsCallArgs` ("ListSolutionItems"): `Kind(SolutionItemsKind)`. `SearchCallArgs` ("Search"): `Mode(string)` (only `method` is used; the `SearchMode.enumMember` value would fail the catalog check as in Step 2), `Query(string)`. `McpServerControlCallArgs` ("McpServerControl"): `Operation(AdminTools.McpServerControlOperation)` (nested public enum, `AdminTools.cs:415`), `Pid(string)` (the tool parameter is `int?`; the catalog test supplies only string or enum parameters).
- Done when: `Build` 0 errors; `CallArgsCatalogTests` green (run once after Steps 2 and 3).
- Defaults: as Step 2; no extra factories.
- Effort: S
- Done: 59c1bcfe

### Step 4 - Build fact family: `BuildHint`, its renderer and test
- Files: (new) `RoslynSentinel.Engines.Basic/BuildHint.cs`; (new) `RoslynSentinel.Rendering/BuildHintRenderer.cs`; (new) `RoslynSentinel.Tests.Server/BuildHintRendererTests.cs`.
- Depends on: Steps 2, 3. Pairs with: Step 5.
- Effect: text-neutral (no producer yet).
- Change: `public enum BuildHintKey { ScopeResolvedNothing, SolutionHasNoProjects }` and `public sealed record BuildHint(BuildHintKey Key) : IEngineHint;` (shape of `DocHint.cs`; `using RoslynSentinel.Common.EngineHints;`). `BuildHintRenderer : FactRenderer<BuildHint>` (shape of `DocHintRenderer`): `ScopeResolvedNothing` -> `Listing(context, "to see valid project/file names.")`; `SolutionHasNoProjects` -> `CallBuilder.Call(context, "with a populated .slnx/.sln.", LoadSolutionCallArgs...)` plus `Listing(context, "to inspect the current workspace.")`; `Listing` = `CallBuilder.Call(context, purpose, ListAllCallArgs.Kind("all")) ?? CallBuilder.Call(context, purpose, ListSolutionItemsCallArgs.Kind(SolutionItemsKind.all))`, null dropped (Decision Q4). `LoadSolution` has no zero-argument factory: pass no arguments (`CallBuilder.Call<LoadSolutionCallArgs>(context, purpose)`). Default arm throws `ArgumentOutOfRangeException` (as `GitHintRenderer`).
  Tests (`BuildHintRendererTests`, pattern `GitHintRendererTests`: `CaseKeys`, render, not-callable, every-key tests): full surface; `ListAll` not callable -> `ListSolutionItems`; neither callable -> no listing sentence; `LoadSolution` not callable -> omitted; every `BuildHintKey` has a case.
- Done when: `Build` 0 errors; `BuildHintRendererTests` (methods `Render_Key_CallsToolsWithArguments`, `Render_ListAllNotCallable_FallsBackToListSolutionItems`, `Render_NothingCallable_OmitsTheListingSentence`, `Render_EveryKey_HasACase`) and `FactRendererCoverageTests` green.
- Defaults: sentence text follows the old wording where it fits, as separate `Next:` sentences (Decision Q4); do not compose "X, or Y" prose.
- Effort: S
- Done: 4c46c1b0

### Step 5 - RunTest fact family: `TestRunHint`, its renderer and test
- Files: (new) `RoslynSentinel.Engines.Basic/TestRunHint.cs`; (new) `RoslynSentinel.Rendering/TestRunHintRenderer.cs`; (new) `RoslynSentinel.Tests.Server/TestRunHintRendererTests.cs`.
- Depends on: Steps 2, 3. Pairs with: Step 4.
- Effect: text-neutral (no producer yet).
- Change: `enum TestRunHintKey { ZeroMatch, ZeroMatchFastSuite, AllSkipped }` and `sealed record TestRunHint(TestRunHintKey Key, string Filter, ToolScope Scope = ToolScope.solution, string? ScopeName = null) : IEngineHint`. Renderer: `ZeroMatch` -> `Search(mode: method, query: "<TestMethodName>")` "to confirm the test name exists, or drop the filter."; `ZeroMatchFastSuite` -> the same plus `RunTest(suite: full, filter, [scope, scopeName when scope is not solution])` "to include the [Category(\"OutOfProcess\")] fixtures the fast suite skips."; `AllSkipped` -> the `RunTest` full-run call "to run the filter as written; the fast suite adds `TestSuiteFilter.ExcludeOutOfProcess`, which can keep the test adapter from treating the filter as an explicit selection of [Explicit] fixtures." Reference the constants `TestSuiteFilter.OutOfProcessCategory` / `ExcludeOutOfProcess` (public, `TestSuiteFilter.cs:16, :19`), never copies of the strings. The informational lead-in ("nothing ran and nothing was verified") folds into the first purpose (Decision Q5).
  Tests: each key renders its calls; scope and scopeName present only when the scope is not solution; `Search` not callable -> omitted; every key covered.
- Done when: `Build` 0 errors; `TestRunHintRendererTests` (methods `Render_Key_CallsToolsWithArguments`, `Render_ScopeNotSolution_AddsScopeAndScopeName`, `Render_ToolNotCallable_OmitsThatCall`, `Render_EveryKey_HasACase`) and `FactRendererCoverageTests` green.
- Defaults: wording follows the old sentences in `TestSuiteFilter.cs:69-124` where it fits the `Next:` form.
- Effort: S
- Done: 635a5014

### Step 6 - Launcher fact family: `TestInstanceHint`, its renderer and test
- Files: (new) `RoslynSentinel.Engines.Basic/TestInstanceHint.cs`; (new) `RoslynSentinel.Rendering/TestInstanceHintRenderer.cs`; (new) `RoslynSentinel.Tests.Server/TestInstanceHintRendererTests.cs`.
- Depends on: Steps 2, 3. Pairs with: Step 7.
- Effect: text-neutral (no producer yet).
- Change: `enum TestInstanceHintKey { InstanceNotTracked, NotDevelopmentSolution, BuildOutputMissing, BuildFailed, StopWhenDone }`, `sealed record TestInstanceHint(TestInstanceHintKey Key, int? Pid = null) : IEngineHint`. Renderer: `InstanceNotTracked` -> `McpServerControl(operation: ListTestInstances)` "to list the tracked test instances."; `NotDevelopmentSolution` -> `LoadSolution` "with the RoslynSentinel solution."; `BuildOutputMissing` -> `Build` (no arguments) plus the launch alternative `McpServerControl(operation: LaunchTestInstance)` "with build: Auto to build first." (see the old text at `TestInstanceLauncher.cs:629-631`); `BuildFailed` -> `Build` "to see the full error list, then launch again."; `StopWhenDone` -> `McpServerControl(operation: StopTestInstance, pid: N)` "to stop the instance when done." (Decision Q6).
  Tests: keys render, `Pid` formatted into the call, not-callable omitted, every key covered.
- Done when: `Build` 0 errors; `TestInstanceHintRendererTests` (methods `Render_Key_CallsToolsWithArguments`, `Render_PidKeys_FormatThePidIntoTheCall`, `Render_ToolNotCallable_OmitsThatCall`, `Render_EveryKey_HasACase`) and `FactRendererCoverageTests` green.
- Defaults: wording follows the old sentences at `TestInstanceLauncher.cs:334-336, 443-444, 554-556, 629-631, 771`.
- Effort: S
- Done: 9981e3a3

### Step 7 - Build producers: facts on the exceptions and the two catches
- Files: `RoslynSentinel.Engines.Basic/BuildEngine.cs`; `RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs`; `docs/known-services-namespace-users.txt` (the `BuildEngine.cs` line).
- Depends on: Step 4. Pairs with: Step 6.
- Effect: behaviour-changing (Decision Q4): the three zero-project errors end with separate `Next:` sentences rendered at the top layer.
- Change: in `BuildEngine`, E1 (`:95-101` quick build) throws `NoProjectsException` / `ToolNotFoundException` with the message "Quick build compiled zero projects. Scope '{scope}' with scopeName '{scopeName}' resolved to nothing -- no compile verdict is available." and `Facts = [new BuildHint(BuildHintKey.ScopeResolvedNothing)]`; E2 (`NoProjectsMessage`, `:204-224`) becomes the `Head` text only with `Facts = [new BuildHint(BuildHintKey.SolutionHasNoProjects)]`; E3 (`:295-298`) the scope-miss message without the listing sentence and `Facts = [ScopeResolvedNothing]`. Delete `ListingCall`, `ListingSentence` and `NoProjectsMessage` (replace the last with a `private const string NoProjectsHead = "Full build compiled zero projects. The loaded solution contains no projects -- no compile verdict is available.";`; the `isCallable` parameters stay until Step 9 and are now unused). Remove `using RoslynSentinel.Services.Core.Hints;` from `BuildEngine.cs:11` if nothing else in the file needs it, and the file's line from `known-services-namespace-users.txt`. In `WorkspaceBuildTestService`, both `catch (ToolException ex)` blocks (Build `:465-468`, RunTest `:574-577`) add `Facts = ex.Facts` to the `ResultError` (no prefix, not through `ToolErrorMapper`).
- Done when: `Build` 0 errors; `Search` for `ToolCallHint` in `BuildEngine.cs` returns nothing; `Search` for `Services.Core` in `BuildEngine.cs` returns nothing or only what the file still needs.
- Defaults: keep all other message text as is. The `Facts = ex.Facts` edit goes on both catches for consistency (re-throws copy facts); the RunTest catch has no producer in this plan and no test, by design.
- Effort: S
- Done: 262d7043

### Step 8 - Build producer tests
- Files: `RoslynSentinel.Tests.Tools.Basic/SurfaceAwareHintsBuildTestingTests.cs` (rewrite); (new) `RoslynSentinel.Tests.Tools.Basic/BuildToolFactsRouteTests.cs`.
- Depends on: Step 7. Pairs with: Step 10.
- Effect: text-neutral (tests).
- Change: `SurfaceAwareHintsBuildTestingTests` has 13 tests; 12 pin sentences: the ten at `:19-241` (`RunQuickBuildAsync_ZeroProjects_FullSurfaceMessageMatchesHead`, `RunFullBuildAsync_NoProjects_FullSurfaceMessageMatchesHead`, `RunFullBuildAsync_UnknownProjectScope_FullSurfaceMessageMatchesHead`, the three `*_AllCallablePredicateMatchesHead`, the three `*_LeanSurface*`, `RunBuildAsync_ZeroProjects_NothingCallableEndsWithoutListingCall`) plus `Build_QuickBuildZeroProjectsNoSurface_NamesListAll` (`:243`) and `Build_QuickBuildZeroProjectsLeanSurface_NamesOnlyCallableListing` (`:260`). `GetWorkspaceHealth_QuickBuildLeanSurface_OneProjectBuildsAndEmptySolutionSkipsBuild` (`:290`) stays (drop any `isCallable` argument). Delete the 12 and add three fact tests on the same in-process fixture (a quick build with an unknown project name never reaches the zero-projects check: `DiagnosticEngine.GetProjectDiagnosticsAsync` throws `ProjectNotFound` first, so that case gets no fact test): `RunQuickBuildAsync_ZeroProjectsSolutionScope_ThrowsNoProjectsWithScopeResolvedNothingFact`, `RunFullBuildAsync_NoProjects_ThrowsNoProjectsWithSolutionHasNoProjectsFact`, `RunFullBuildAsync_UnknownProjectScope_ThrowsToolNotFoundWithScopeResolvedNothingFact` (each asserts exception type, `MissingTargetKind` where it applies, and the single `BuildHint` key). Surface variants are covered by the Step 4 renderer tests. `BuildToolFactsRouteTests`: one method `Build_QuickBuildZeroProjects_ErrorDataCarriesTheBuildHintFact`: run `WorkspaceBuildTestService` Build as `Build_QuickBuildZeroProjectsNoSurface_NamesListAll` (`:243`) does and assert `ErrorData.Facts` holds one `BuildHint` with `ScopeResolvedNothing`.
- Done when: the two classes green (the dispatcher runs them at the end of the Steps 7+8 unit).
- Defaults: assert exception type, kind, fact type and key only; no message text and no tool-name literal (checklist item 11); the "no tool named in the message" check is Step 7's Done-when search. The RunTest catch has no producer and no test (Step 7 Defaults).
- Effort: M
- Done: b4cc0293

### Step 9 - Remove the two `isCallable` parameters from `BuildEngine`
- Files: `RoslynSentinel.Engines.Basic/BuildEngine.cs`; `RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs` (`:99-100`, `:432-433`); `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceHealthMiscService.cs` (`:203-204`). After Step 8 no test passes `isCallable`.
- Depends on: Steps 7, 8. Edits `WorkspaceBuildTestService.cs` after Step 10 (wave order), but needs nothing from it. Pairs with: Step 13.
- Effect: text-neutral.
- Change: dry run first, then `ChangeSignature(filePath: "RoslynSentinel.Engines.Basic/BuildEngine.cs", methodName: "RunQuickBuildAsync", parameters: [{originalIndex: 0}, {originalIndex: 1}, {originalIndex: 2}], oldSignature: "remove")` and `ChangeSignature(... "RunFullBuildAsync", parameters: [{originalIndex: 0}, {originalIndex: 1}, {originalIndex: 2}, {originalIndex: 3}, {originalIndex: 4}, {originalIndex: 6}], oldSignature: "remove")`. The probe of 2026-12-09 only showed the refusal while the body used the parameter; whether the tool rewrites the named `isCallable:` arguments (`isCallable: CallableCheck`) is proven by this step's dry run: a refusal is a TOOL-GAP report, with the six sites (4 in `WorkspaceBuildTestService`, 2 in `WorkspaceHealthMiscService`) then hand-edited. Remove the `<param name="isCallable">` doc lines. Remove `CallableCheck` in `WorkspaceHealthMiscService` (`:30`); if `_activeToolSurface` is then never read, keep it and add `// TODO: _activeToolSurface unused after Phase 4.2` (no constructor change). `WorkspaceBuildTestService.CallableCheck` stays (used at `:391` for `GitRemote`).
- Done when: `Build` 0 errors, no new warning against `docs/known-build-warnings.*.txt`; `Search(mode: text, query: "isCallable")` over `BuildEngine.cs` returns nothing; `SurfaceAwareHintsBuildTestingTests` and `BuildToolResultShapeTests` green.
- Defaults: `oldSignature: remove`; a caller the tool cannot migrate is reported, not bulk-edited.
- Effort: S
- Done: 239633fb

### Step 10 - RunTest producers: facts instead of `ZeroMatchHint` / `AllSkippedNote`
- Files: `RoslynSentinel.Engines.Basic/TestSuiteFilter.cs`; `RoslynSentinel.Engines.Basic/TestRunEngine.cs`; `RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs`; `docs/known-services-namespace-users.txt` (the `TestSuiteFilter.cs` line).
- Depends on: Steps 5, 7. Pairs with: Step 8.
- Effect: behaviour-changing (Decision Q5): the zero-match and all-skipped text moves from `successData.otherData` to `hints[]`.
- Change: `TestRunResult` (`TestRunEngine.cs:51`, a positional record already implementing `IOperationResult`) gains `[System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<IEngineHint> Facts { get; init; } = [];` (declaration copied from `DocTrailerEngine.cs:110-111`; `TestRunResultProjector.Project` and `WithoutTailsWhenClean` use `with`, so it survives). `TestSuiteFilter`: replace `ZeroMatchHint` (`:69`) and `AllSkippedNote` (`:115`) with `public static TestRunHint? ZeroMatchFact(TestSuite suite, string? filter, int totalCount, ToolScope scope = ToolScope.solution, string? scopeName = null)` and `AllSkippedFact(TestSuite suite, string? filter, int passedCount, int failedCount, int skippedCount, ToolScope scope = ToolScope.solution, string? scopeName = null)` (same null conditions; `ZeroMatchFastSuite` when `suite == TestSuite.fast` and `!IsExactSingleTestFilter(filter)`, else `ZeroMatch`); delete private `FullRunArguments` and every `ToolCallHint` use; remove `using RoslynSentinel.Services.Core.Hints;` and the file's baseline line. `WorkspaceBuildTestService` (`:542-549`): replace the two `OtherDataItem` additions with `projected = projected with { Facts = [...] }` from the two methods. `TestRunEngine.cs:183` re-wrap: `{ Facts = ex.Facts }` on the new `SolutionNotLoadedException`.
- Done when: `Build` 0 errors; `Search` for `ToolCallHint` in `TestSuiteFilter.cs` returns nothing.
- Defaults: the decision conditions of the old methods are kept exactly; only the output type changes; `TestRunEngine.cs:183` has no producer and no test (as Step 7).
- Effort: M
- Done: 875d747c

### Step 11 - RunTest producer tests
- Files: `RoslynSentinel.Tests.Engines.Basic/TestSuiteFilterTests.cs` (rewrite the 13 zero-match and all-skipped methods, `:82-203`); `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/RunTestIncompleteHintTests.cs` (`:59`, the zero-match test).
- Depends on: Step 10. Pairs with: Step 12.
- Effect: text-neutral (tests).
- Change: `TestSuiteFilterTests` (29 references to the two old methods) assert the returned `TestRunHint` (`Key`, `Filter`, `Scope`, `ScopeName`) and null in the old null cases: `ZeroMatchFact_FastWithFilterAndZeroTests_ReturnsZeroMatchFastSuiteFact`, `ZeroMatchFact_FullSuiteWithFilterAndZeroTests_ReturnsZeroMatchFact`, `ZeroMatchFact_ExactSingleTestFilter_ReturnsZeroMatchFact`, `ZeroMatchFact_NoFilterOrSomeTestsMatched_IsNull`, `ZeroMatchFact_ScopedFilter_CarriesScopeAndScopeName`, `ZeroMatchFact_DefaultScope_CarriesNoScopeName`, `AllSkippedFact_FastWithFilterAllSkipped_ReturnsAllSkippedFact`, `AllSkippedFact_ScopedFilter_CarriesScopeAndScopeName`, and the existing `*_IsNull` cases (full suite, no filter, some passed, some failed, none skipped). `RunTest_FilterMatchesZeroTests_ZeroMatchHintAppearsOnceInOtherDataAsync` becomes `RunTest_FilterMatchesZeroTests_ZeroMatchIsAFactOnTheResultNotOtherDataAsync`: no `otherData` item carries it and `Facts` holds the `TestRunHint` (OutOfProcess, kept: it proves the real run path).
- Done when: `TestSuiteFilterTests` green; `RunTestIncompleteHintTests` green with the full run in Step 20.
- Defaults: no sentence is asserted here (Step 5 tests pin sentences).
- Effort: M
- Done: 875d747c

### Step 12 - Stale-marker warning drops the tool call
- Files: `RoslynSentinel.Engines.Basic/FullTestMarkerStore.cs`; `RoslynSentinel.Tests.Engines.Basic/FullTestMarkerStoreTests.cs`; `docs/known-services-namespace-users.txt` (the `FullTestMarkerStore.cs` line).
- Depends on: none. Pairs with: Step 11.
- Effect: behaviour-changing (Decision Q25): the finding says "Run the full test suite before committing." with no tool call.
- Change: add `public const string RunFullSuiteAdvice = "Run the full test suite before committing.";` to `FullTestMarkerStore`; `Describe` (`:161-168`) uses it and loses `ToolCallHint.Call("RunTest", ...)`, the `ToolCallHint` mention in its XML summary, and `using RoslynSentinel.Services.Core.Hints;`. Add `// TODO: decide whether the full-suite staleness marker becomes a documented supported feature or leaves the server (INBOX 2026-12-09 09:10)` above `StaleFindings`. Tests `Describe_StaleRun_NamesAgeFastRunsAndTheFullRunCall` (`:286`) and `Describe_NoRecordedRun_SaysSo` (`:296`) are renamed `Describe_StaleRun_NamesAgeFastRunsAndTheAdvice` and `Describe_NoRecordedRun_SaysSoAndGivesTheAdvice`; they assert the age text and `Does.EndWith(FullTestMarkerStore.RunFullSuiteAdvice)` (the wording is under test, against the shared constant; `MessageTextRatchetTests` counts a matcher only when the actual value is message-like (`Message`, `Detail`, `Hint`, ... or a local initialised from one), and `var line = FullTestMarkerStore.Describe(...)` is not, so no baseline change). The `StaleFindings_*` tests (`:304-328`) stay.
- Done when: `FullTestMarkerStoreTests` green; `Search` for `ToolCallHint` in `FullTestMarkerStore.cs` returns nothing.
- Defaults: the age text ("3 days / 52 fast runs ago") is unchanged.
- Effort: S
- Done: 2bcbf75f

### Step 13 - `AdminTools` keeps the `ResultError` and the typed launch payload
- Files: `RoslynSentinel.Tools.Basic/AdminTools.cs`; `RoslynSentinel.Engines.Basic/TestInstanceModels.cs`.
- Depends on: none. Pairs with: Step 9.
- Effect: text-neutral in intent (Decision Q7 default; wire shape is a hypothesis verified by Step 15).
- Change: `LaunchedTestInstance` (`TestInstanceModels.cs:35`) becomes `: IHasFacts` and gains `[JsonIgnore] public IReadOnlyList<IEngineHint> Facts { get; init; } = [];` (without `IHasFacts` the marshaller reads nothing from it: `SentinelCallToolResult.Facts` takes `SuccessData as IHasFacts`). `AdminTools`: add `ControlTestInstancesResultAsync` (same parameters as `ControlTestInstancesAsync`, `:446`) returning `SentinelCallToolResult<object>`: a `ToolException` keeps the `ResultError` object from `ToolErrorMapper.ToResultError` (`:484`, `Facts` intact); the `LaunchTestInstance` success returns the typed `LaunchedTestInstance` as `SuccessData`; the Stop and List successes keep today's serialize-and-parse (`TestInstanceJson`, `FromTestInstanceText`) with their local `new { stopped, note }` / `new { instances, note }` projections unchanged. `McpServerControlTool` (`:~566`) calls the new method. `ControlTestInstancesAsync` becomes a thin wrapper that serializes the result with `TestInstanceJson`: `SuccessData` at the root, `{isError, errorData}` for errors (`TestInstanceError`), so the string-based tests still parse, with `// TODO: retire the string-returning wrapper once the tests assert the envelope (Phase 4.2)`.
- Done when: `Build` 0 errors; `AdminToolsTests` and the string-method tests (`TestInstanceLauncherTests:319, 335, 349, 362`, `TestInstanceStopMissTests:30`) are expected green except the assertions Step 15 changes.
- Defaults: the launch payload JSON must equal today's text (the envelope serializer is `SentinelToolFactory.WireSerializerOptions`, `TestInstanceJson` is the old one: a camelCase or enum difference is a RESCOPE, found by Step 15's `LaunchedTestInstance_EnvelopeAndLegacySerialization_HaveTheSamePropertyNames`). Make `TestInstanceJson` (`AdminTools.cs:32`, `private static readonly`) `internal` so that test can read it (`Tools.Basic` has `InternalsVisibleTo` for `Tests.Tools.Basic`); the sample in that test sets every nullable field so null omission is exercised.
- Effort: M
- Done: a969c2e1

### Step 14 - Launcher: kinds, facts, stop clause
- Files: `RoslynSentinel.Common/MissingTargetKinds.cs`; `RoslynSentinel.Engines.Basic/TestInstanceLauncher.cs`; `docs/known-services-namespace-users.txt` (the `TestInstanceLauncher.cs` line).
- Depends on: Steps 6, 13. Pairs with: Step 16.
- Effect: behaviour-changing (Decisions Q6, Q24, Q27): the stop clause moves to `hints[]`; the three not-found throws become `ToolNotFoundException` with an unmapped kind.
- Change: `MissingTargetKinds`: add `public const string TestInstance = "test instance";` and `public const string BuildOutput = "build output";` and add both to `UnmappedKinds` (`:115`). `TestInstanceLauncher`: `:357` -> `ToolNotFoundException(message, MissingTargetKinds.BuildOutput)`; `:443` -> `ToolNotFoundException` kind `TestInstance` with `Facts = [new TestInstanceHint(InstanceNotTracked, pid)]` and the message without the `McpServerControl(...)` call; `:629` -> `ToolNotFoundException` kind `BuildOutput` with `Facts = [BuildOutputMissing]` and no call in the message; `:548-549` keep `SolutionNotLoadedMessage.Plain` and drop the duplicate appended `ToolCallHint.Call("LoadSolution")` (no fact: the shared builder already names `LoadSolution`, Decision Q27); `:554-556` `ToolTargetIneligibleException` message without the `LoadSolution` call, `Facts = [NotDevelopmentSolution]`; `:334-336` `TestInstanceException` `BuildFailed` message without "(Build shows the full list) ... call LaunchTestInstance again", `Facts = [BuildFailed]`; `:326-329` re-wrap `{ Facts = ex.Facts }`; `BuildHowToCall` (`:754-773`) drops the "stop it with ..." clause and the `ToolCallHint` use (the PowerShell snippets keep `McpServerStatus`: it is a request to the launched instance); the `LaunchedTestInstance` construction adds `Facts = [new TestInstanceHint(StopWhenDone, pid)]`. Remove `using RoslynSentinel.Services.Core.Hints;` and the file's baseline line.
- Done when: `Build` 0 errors; `Search` for `ToolCallHint` in `TestInstanceLauncher.cs` returns nothing.
- Defaults: kind strings are the values above; a bare tool name that names the tool as the subject of its own refusal stays (Decision Q26); the shared `SolutionNotLoadedMessage` text stays (Decision Q2).
- Effort: M
- Done: 4db3e5bb

### Step 15 - Launcher tests
- Files: `RoslynSentinel.Tests.Tools.Basic/TestInstanceLauncherTests.cs`; `RoslynSentinel.Tests.Tools.Basic/AdminToolsTests.cs`; `RoslynSentinel.Tests.Tools.Basic/TestInstanceStopMissTests.cs`; (new) `RoslynSentinel.Tests.Server/LaunchedTestInstanceRenderSeamTests.cs` (pattern `GitHintRenderSeamTests`, which uses `RenderingResultMarshaller`).
- Depends on: Steps 13, 14. Pairs with: Step 17.
- Effect: text-neutral (tests).
- Change: `TestInstanceLauncherTests`: `DecideRebuild_SkipWithoutOutput_ThrowsNotFoundNamingBuild` (`:143-150`) -> `DecideRebuild_SkipWithoutOutput_ThrowsToolNotFoundWithBuildOutputKindAndFact` (type `ToolNotFoundException`, kind `BuildOutput`, `BuildOutputMissing` fact); `StopTestInstance_UnknownPid_ReturnsNotFoundNamingListTestInstances` (`:329-341`) -> `..._ReturnsNotFoundWithInstanceNotTrackedFact` through `ControlTestInstancesResultAsync` (code `NotFound`, `ErrorData.Facts`); the solution-not-loaded launch test (`:319-327`) asserts `Does.Contain("LoadSolution")`, which the shared builder's text still satisfies: no change; `BuildHowToCall_CarriesUrlBothAcceptValuesContentTypeSseRecipeAndStopHint` (`:270-297`) -> `..._CarriesUrlBothAcceptValuesContentTypeAndSseRecipe` (drop the stop-hint assertion); the end-to-end `TestInstanceLauncher_EndToEnd_LaunchListToolsAndStop` (`:448-521`, OutOfProcess, ignores itself when no server build exists) also asserts the `LaunchedTestInstance` returned by `LaunchFromOutputAsync` carries a `StopWhenDone` fact with its pid. `AdminToolsTests.McpServerControl_StopTestInstanceUnknownPid_MapsIsErrorJsonToErrorEnvelope` (`:246-255`): replace the message assertion with the error code and `ErrorData.Facts` holding `InstanceNotTracked`; the `Is.TypeOf<JsonElement>()` assertion (`:238-245`) changes to the typed payload only if its operation is `LaunchTestInstance`. `TestInstanceStopMissTests.StopTestInstance_UnknownPidAndNothingTracked_StatesThePidAndTheEmptyFactAsync` (`:24-43`, message assert at `:35`): call `ControlTestInstancesResultAsync` and assert code `NotFound` and the `InstanceNotTracked` fact (its text pins on the pid and the tracked-pids sentences become the fact and code asserts). New in-process `AdminToolsTests.LaunchedTestInstance_EnvelopeAndLegacySerialization_HaveTheSamePropertyNames`: serialize one sample `LaunchedTestInstance` with `SentinelToolFactory.WireSerializerOptions` and with the legacy `TestInstanceJson` options and compare the JSON property-name sets recursively (the wire-equivalence check for Step 13, without a real launch). `LaunchedTestInstanceRenderSeamTests.Marshal_LaunchedTestInstanceWithStopFact_AddsTheStopHintToHints`: wrap a `LaunchedTestInstance` with `Facts = [new TestInstanceHint(StopWhenDone, 777)]` in `SentinelCallToolResult<object>`, marshal through `RenderingResultMarshaller`, assert a hint with tool `McpServerControl`, operation `StopTestInstance` and pid `777`.
- Done when: the four classes green (the end-to-end test is OutOfProcess because it proves a real launch returns the `StopWhenDone` fact; the serialization-equivalence and seam tests are in-process).
- Defaults: no sentence is asserted (renderer tests pin them); a test that asserts a fact calls `ControlTestInstancesResultAsync` (the string wrapper drops facts); a test that asserts only the code may stay on the string method.
- Effort: M
- Done: 8093fc0a (fixes 8a8abafd, 9818cb94)

### Step 16 - `GateBusyDetail` and the not-run exception constructors
- Files: (new) `RoslynSentinel.Engines.Basic/GateBusyDetail.cs`; `RoslynSentinel.Common/ToolException.cs` (`BuildNotRunException` `:146`, `TestRunNotRunException` `:159`).
- Depends on: none. Pairs with: Step 14.
- Effect: text-neutral (no caller yet).
- Change: `public sealed record GateBusyDetail(string? InFlightOperation, DateTime? InFlightStartedUtc, string RequestedOperation);` (`reason`: `NEW-DTO: GateBusyDetail (Item, Engines.Basic.BuildTest)`; `Evaluated: BuildGateBusyException - an Exception, not wire-safe; ResultError.StructuredDetail - the carrier it rides in, not a shape`; `Wire impact: new tool output field(s)` (`structuredDetail` on busy errors)). `GateBusyDetail` also declares `public static GateBusyDetail From(BuildGateBusyException busy) => new(busy.InFlightOperation, busy.InFlightStartedUtc, busy.RequestedOperation);` (the one place the three slots are copied; Decision Q28). Both exceptions get an optional second constructor parameter `IReadOnlyList<object>? structuredDetail = null` and `public override IReadOnlyList<object>? StructuredDetail => _structuredDetail;`. Placement: the exceptions live in Common and move with the area in Phase 4.3; `GateBusyDetail` stays in Engines.Basic and is passed as a boxed object.
- Done when: `Build` 0 errors.
- Defaults: no behaviour change; the one-argument constructors stay valid for all other callers.
- Effort: S
- Done: e0194e1e

### Step 17 - Gate-busy re-wraps carry the detail
- Files: `RoslynSentinel.Engines.Basic/BuildEngine.cs` (`:339-341`); `RoslynSentinel.Engines.Basic/TestRunEngine.cs` (`:236-238`).
- Depends on: Steps 9, 16. Pairs with: Step 15.
- Effect: behaviour-changing (Decision Q23): busy errors gain `errorData.structuredDetail`.
- Change: `throw new BuildNotRunException(busy.Message, [GateBusyDetail.From(busy)]);` and the `TestRunNotRunException` equivalent. Above each: `// TODO: gate-busy still re-wrapped by hand; consider an own BuildGateBusy error code and a typed operation enum (INBOX 2026-12-09 09:10)`.
- Done when: `Build` 0 errors.
- Defaults: message and error code unchanged. The two re-wrap lines have no test (Decision Q28: the gate is hard-wired to `BuildGate.Shared` with a 10-minute wait, so an engine-level busy test would block every parallel build or test); `GateBusyDetail.From` is tested in Step 18.
- Effort: S
- Done: 1d5729a7

### Step 18 - Gate-busy detail test
- Files: (new) `RoslynSentinel.Tests.Engines.Basic/GateBusyDetailTests.cs`.
- Depends on: Step 16 (`From`).
- Effect: text-neutral (tests).
- Change: `From_CopiesTheThreeSlots` (`new BuildGateBusyException("RunTest", someUtc, "Build (fullBuild)")` -> detail fields equal) and `From_NullInFlight_KeepsTheNulls` (`new BuildGateBusyException(null, null, "Build (fullBuild)")`). In-process; no gate, no process.
- Done when: `GateBusyDetailTests` green.
- Defaults: no message text is asserted.
- Effort: S
- Done: f4f4617f

### Step 19 - Baselines and generated docs
- Files: the baseline file of any ratchet that fails: expected `docs/known-long-message-pins.txt` (pin counts for `TestSuiteFilterTests` 20, `FullTestMarkerStoreTests` 11, `TestInstanceLauncherTests` 14) in the same file (it is the baseline of `MessageTextRatchetTests`; `SurfaceAwareHintsBuildTestingTests` 7); a decrease only warns, so shrink every count the rewritten tests lowered; possibly `docs/known-exception-code-uses.txt` (only if a `ToolErrorCode.Exception` literal went from `AdminTools.cs`); `docs/generated/todo_markers.md`. The `known-services-namespace-users.txt` lines are removed by Steps 7, 10, 12 and 14, not here.
- Depends on: Steps 1-18.
- Effect: text-neutral.
- Change: run `LayeringRatchetTests`, the long-message-pin and message-text ratchets, the exception-code ratchet, `ToolHintRatchetTests`, `ErrorPolicyKindRatchetTests`, `MissingTargetKindsTests` and shrink the baselines that fail to the new counts. Regenerate `todo_markers.md` with `pwsh -NoProfile -File scripts/Get-TodoMarkers.ps1` (new `// TODO:` markers from Steps 9, 12, 13, 17).
- Done when: the ratchet tests green; a baseline never grows.
- Defaults: a ratchet that wants a baseline to grow is a finding, not an edit.
- Effort: S
- Done: 1bf29d7d, 25acbcc3

### Step 20 - Verification and close
- Files: this plan; `docs/current/plans/plan_roadmap_layering_and_project_splits.md`; `docs/current/references/reference_exception_wire_routes.md`; `docs/current/plans/plan_concurrent_runtest_solution_scope.md`.
- Depends on: Step 19.
- Effect: text-neutral.
- Change: (1) `Build` 0 errors, then one `RunTest(suite: full)`: 0 failures against the Step 1 baseline. (2) `Search(mode: text, query: "ToolCallHint")` and `"isCallable"` over `BuildEngine.cs`, `BuildIsolation.cs`, `BuildGate*.cs`, `TestRunEngine.cs`, `FullTestMarkerStore.cs`, `TestSuiteFilter.cs`, `TestRunResultProjector.cs`, `TestRunOutcome.cs`, `TestInstanceLauncher.cs`, `TestInstanceModels.cs`, `KillOnCloseJob.cs` return nothing. (3) Append the before/after table of every changed text (old pin versus new renderer `Cases` line) to this plan. (4) Roadmap: Phase 4.2 row done, correct the Appendix D rows (message mismatch fixed `3bf895ef`; `GetWorkspaceHealth` check fixed `2a460127`; "advice twice" fixed `63d423a1` with the leftover under 4.2b; gate-busy `GateBusyDetail`; not-found kinds); update `reference_exception_wire_routes.md` Build/RunTest rows to the current anchors; add the rebase line to `plan_concurrent_runtest_solution_scope.md` Risks and a Risks line to `plan_full_suite_nightly_and_tail_shard.md` (`FullTestMarkerStore.Describe` text changed, Step 12). (5) Close the plan (`ProjectDoc(action: close)`).
- Done when: all five items done; `Closes: plan_build_runtest_facts_extraction` on the final commit.
- Defaults: a hit in (2) is a defect of the step that missed it, fixed there.
- Effort: S
- Done: 2729ccdf (final full run: 14425 tests, 0 failed, 393 skipped), 3a6a2505 (docs)

## Out of scope

- Phase 4.3 (the move), Phase 4.2b (DTOs without the two envelope slots), Phase 4.1e envelope work.

## Risks and open decisions

Open decisions: none (all owner questions settled, see Decision; Q7, Q9, Q10, Q17-Q21, Q26 are implementer defaults).

Risks (hypotheses, each with its check):
- Wire shape of `McpServerControl` is unchanged by Step 13 (hypothesis from code): Step 15's `LaunchedTestInstance_EnvelopeAndLegacySerialization_HaveTheSamePropertyNames` and the existing `AdminToolsTests` check it; a difference is a RESCOPE.
- `CallArgsCatalogTests` may reject an enum factory whose wire value differs from `ToString()` (`ListAllKind.enumMember`, `SearchMode.enumMember`): Steps 2 and 3 default to a string factory.
- `Rendering` sees `Engines.Basic` only transitively through `Tools.Basic`; after the Phase 4.3 move the fact records change project, not namespace role (hypothesis).
- Pre-existing, not touched here: `TestRunEngine.IsInvalidFilterDetail(detail)` selects a hint by matching message text (checklist item 6; `WorkspaceBuildTestService.cs:~482`), and an incomplete RunTest repeats `Detail` in `errorData.message`, `successData.detail` and `projectSummaries[].detail`. Both belong to Phase 4.2b.
- Baseline: recorded by Step 1 (commit hash, failure count, warning comparison).
- `CallableCheck` in `WorkspaceHealthMiscService` may be unused after Step 9; the step removes it and reports anything else it finds.

Grounding 2026-12-08 (explore-tier2, HEAD 1c083d5f), the facts the questions rest on:
- File set: ten Engines.Basic files, 3,332 lines (none over 1500); `BuildGate*` split out in `babeb8f5`; `BuildResultProjector` in Common/BuildModel.
- Sites re-derived: 13 `ToolCallHint` call lines in 4 files (`BuildEngine` 4, `TestInstanceLauncher` 5, `TestSuiteFilter` 3,
  `FullTestMarkerStore` 1); about 19 distinct texts, not 24. Channels now: exception message 15 (E1-E13, E15; E14 parameter-only),
  result field naming a tool 1 (R1 `LaunchedTestInstance.HowToCall`), returned string 2 (T1 `ZeroMatchHint`, T2 `AllSkippedNote`),
  finding 1 (F1 `StaleFindings`, shares text with `Describe`). `isCallable` only in `BuildEngine` (:49, :240; 4 production callers
  pass `CallableCheck`, the launcher passes none).
- Appendix D defects: 3 of 5 already fixed (`BuildEngine` message mismatch `3bf895ef`; `GetWorkspaceHealth` callable check `2a460127`;
  `SuggestedTool` deleted). Open: `TestInstanceException` not-found has no kind (`TestInstanceLauncher.cs:357, 443, 629`); gate-busy re-wraps drop facts
  (`BuildEngine.cs:339-341`, `TestRunEngine.cs:236-238`). "Advice on the wire twice" probably fixed (`63d423a1`), untested.
- Blockers not in the roadmap: (1) `WorkspaceBuildTestService` `catch (ToolException)` at `:465-468`, `:574-577` builds `ResultError`
  without `Facts`; (2) `AdminTools.ControlTestInstancesAsync` round-trips `ResultError` through JSON text (`Facts` is `[JsonIgnore]`);
  (3) `BuildGateBusyException` is a plain `Exception`; (4) shared Common builder `SolutionNotLoadedMessage` names `LoadSolution` for E4, E6, E8, E9;
  (5) the `ListAll`-else-`ListSolutionItems` fallback (E1-E3) has no role mechanism (D-Q92 role table never built).
- Mechanisms to reuse: `IEngineHint` / `IHasFacts` / `IOperationResult.Facts` (`BuildResult`, `TestRunResult` already implement it),
  `ToolException.Facts`, `DocHint` / `GitHint` (record with Key enum), `Rendering/` (`FactRenderer<T>`, `FactRenderDispatcher`, `CallBuilder`,
  `RenderContext`, auto-registered), `<Tool>CallArgs` in Tools.Basic (missing for Build, RunTest, ListAll, ListSolutionItems, Search,
  McpServerControl, LaunchTestInstance).
- Pins: `SurfaceAwareHintsBuildTestingTests` (12 literal sentences; calls `isCallable` directly, must be rewritten), `TestSuiteFilterTests` (26 refs),
  `FullTestMarkerStoreTests` (`:291-334`), `TestInstanceLauncherTests` (`:144-150, 271-292, 330-340`), `TestInstanceStopMissTests`, `AdminToolsTests:247-254`,
  `RunTestIncompleteHintTests`, `BuildIsolationTests:292-299`. E5, E6, E11, E12 unpinned.
- Overlaps: `plan_concurrent_runtest_solution_scope.md` (DRAFT 2026-12-07) edits `BuildEngine`, `TestRunEngine`, `FullTestMarkerStore`; Phase 4.2b and
  Phase 4.1e step 7 edit `WorkspaceBuildTestService`. Peers: roslynsentinel-63 (Plan_resolver_foundation implementation, busy; files not yet known),
  roslynsentinel-06 (idle). Working tree clean except this plan.
  Q14 settled 2026-12-08: roslynsentinel-63 (resolver foundation run) holds none of the Build/RunTest, `WorkspaceBuildTestService`, `AdminTools` or
  `Rendering/` files and plans none; its dirty files are Engines.Basic `MemberEditEngine`, `SymbolNavigationEngine`, `SyntaxTargetResolver`,
  `SyntaxTargetMessages`, Services.Basic `WorkspaceReadNavigationService` and three Tests.Engines.Basic files; its later steps touch Engines.Basic/Core,
  Services.Basic Refactoring, Tools.Basic Member tools, a new Tests.Resolution project and `RoslynSentinel.slnx` (shared file; a new project from this
  plan would need to coordinate on `.slnx`).
- Stale anchors to correct in the roadmap and `reference_exception_wire_routes.md` (last checked 2026-12-02): `GitTools.cs:224` -> `GitService.cs:191`,
  `Impl` paths -> `Services.Basic/BuildTest/`, the `:299`, `:333-336`, `:223-226`, `:154-156` anchors.

Question inventory (phase 3): numbers stay fixed. Owner accepted the classification "as recommended" (2026-12-08): Q1-Q10 owner decisions,
Q11-Q14 investigations, Q15-Q16 probes, Q17-Q21 implementer defaults.

Investigations Q11 and Q12 done 2026-12-08 (explore-tier2):
- Q11 A: `WorkspaceBuildTestService` `catch (ToolException)` (`:465-468`, `:574-577`) returns `new ResultError(code, message, StructuredDetail)`; adding
  `Facts = ex.Facts` is the whole fix, no wire change (do not route through `ToolErrorMapper`: it adds a "Build failed:" prefix). `RenderingResultMarshaller`
  then appends sentences to `errorData.message` (`SentinelCallToolResult.Facts` takes SuccessData facts, else ErrorData facts).
- Q11 B: `AdminTools.ControlTestInstancesAsync` returns JSON text only because `295c2227` (2026-11-05) wrapped the tool in the envelope with a minimal-diff
  adapter (`FromTestInstanceText`); not a design. Minimal route: a result-returning variant keeping the `ResultError`; the string method stays as a thin
  wrapper (`// TODO`), five test call sites (`TestInstanceLauncherTests:319, 335, 349, 362`, `TestInstanceStopMissTests:30`) stay valid. Wire unchanged
  (hypothesis, from code).
- Q11 C: `BuildGateBusyException` (plain `Exception`; one throw `BuildGate.cs:40`; two re-wraps `BuildEngine.cs:339-341`, `TestRunEngine.cs:236-238` into
  `BuildNotRunException` / `TestRunNotRunException`) and `BuildGate` contain no `ToolCallHint` or `isCallable`; tool names enter only as operation labels
  ("RunTest", "Build (level)"). Outside the Done-when search.
- Q11 D: the three `TestInstanceException(NotFound)` throws (`:357, :443, :629`) carry no kind; `ToolNotFoundException` has `missingTargetKind` strings
  (`Common/MissingTargetKinds.cs`; no kind for a pid or test instance); a file-mapped kind would add error-policy text to the wire; exact-type tests
  `TestInstanceLauncherTests:146, :480` assert `TestInstanceException`.
- Q11 E: `new X(msg) { Facts = old.Facts }` works on every `ToolException` subclass today; re-wraps that can drop facts: `TestRunEngine.cs:183`,
  `TestInstanceLauncher.cs:328` (two more once the gate-busy exception carries facts). `RunVerificationBuildAsync` (`:320-324`) puts `ex.Message` into a
  success-payload finding: facts cannot reach a render point there, so text moved into a fact leaves that finding shorter (pinned by
  `BuildVerificationNotRunTests:65, :78`).
- Q12: Rendering references only Tools.Basic; all six real tools are in Tools.Basic, so CallArgs types sit there and Rendering sees them. LaunchTestInstance is
  not a tool (`McpServerControlOperation.LaunchTestInstance`, `AdminTools.cs:419`). New CallArgs: Build (`Level`, `Scope`), RunTest (`Suite`, `Filter`,
  `Scope`, `ScopeName`), ListAll and ListSolutionItems (`Kind`), Search (`Mode`, `Query`), McpServerControl (`Operation`, `Pid` as string);
  `CallArgsCatalogTests` accepts only string or enum factory parameters (bool = parameterless factory; `SearchMode.enumMember` / `ListAllKind.enumMember` carry
  `[JsonStringEnumMemberName]` and may fail the value check: hypothesis). A CallArgs type is not required by any test; hand-written `ToolCallHint.Call` literals
  still pass (`ToolHintRatchetTests`). `FactRendererCoverageTests` needs exactly one renderer per `IEngineHint` class; enum-key coverage is per-renderer
  tests (`GitHintRendererTests.Render_EveryKeyExceptNone_HasACase`). Each renderer hint is its own `Next: Tool(args) purpose` sentence appended after the message;
  `CallBuilder.Call` returns null when the tool is not callable, so `A ?? B` is expressible per sentence, composed prose (`Call X with ..., or Y to inspect`) is not.
  `BuildResult` and `TestRunResult` need a `[JsonIgnore] Facts` property (they only inherit the empty default). Build, RunTest and McpServerControl all return
  `SentinelCallToolResult<object>` (an `IErrorItemsEnvelope`). T1, T2, F1 and R1 have no render point today.

Status of the inventory (2026-12-08, after Group A): Q1-Q4, Q11, Q12, Q14 settled. Open:
- Q5 (owner): T1 `ZeroMatchHint` and T2 `AllSkippedNote`, where the sentences are written. Both builders are static engine helpers
  (`TestSuiteFilter.cs:70-124`) taking the caller's `suite`, `filter`, `scope`, `scopeName` and the result counts; the service puts them in
  `successData.otherData` (`WorkspaceBuildTestService.cs:~536-548`).
- Q25 (owner, new): F1 `FullTestMarkerStore.StaleFindings` / `Describe` (`:161-179`): a Warning finding on Git commit holding the staleness
  information and the `RunTest(suite: full)` call; consumer `GitService.cs:191`.
- Q6 (owner): R1 `LaunchedTestInstance.HowToCall.Note` (`TestInstanceLauncher.cs:~776-778`) mixes an explanation with a `StopTestInstance` call; the two
  PowerShell snippets call `McpServerStatus` on the launched instance (another server), not on the caller's surface.
- Q7 -> implementer default (flagged): result-returning `AdminTools` variant keeping the `ResultError`; the launch success payload is wrapped
  typed (not serialized to text and parsed back) so its `Facts` survive (hypothesis: wire shape unchanged, verified by a golden).
- Q23 (owner; Q8 reframed): gate-busy.
- Q24 (owner; was implementer default Q21): kind for the three `TestInstanceException` not-found throws.
- Q22 settled by evidence: no `BuildNotRunException` site carries a `ToolCallHint` sentence (`BuildEngine.cs:264, 303, 314, 341, 359` name parameters or
  labels only), so the `RunVerificationBuildAsync` finding is unchanged; `NoProjectsException` on that route reaches the mapper catch with facts.
- Q9, Q10 settled as implementer defaults (owner accepted the recommendations): Q9 4.2 runs first and the concurrent-runtest plan is told to rebase
  on the new `BuildEngine` / `TestRunEngine` signatures (Risks line added to that plan at finalize); Q10 engine tests assert facts, renderer tests pin the
  sentences in a `Cases` table (Git pilot pattern), one before/after table compares old and new text once.
- Q15 probe done 2026-12-09: `ChangeSignature(RunQuickBuildAsync, parameters [0,1,2], oldSignature: remove, dryRun: true)` and the same for
  `RunFullBuildAsync` (keep indexes 0-4 and 6) refuse with `TargetIneligible`: "the body still uses it at BuildEngine.cs:95" / ":255, :296". So the
  parameter removal is the LAST BuildEngine step, after the body uses became facts; the tool then updates the 35 call sites. Re-run the dry run in that step.
- Q16 probe dropped: the design deletes `ZeroMatchHint` / `AllSkippedNote` and `Describe` text instead of moving them; no `MoveMember` route is relied on.
- Q13 investigation done 2026-12-09: both cited duplicates are fixed (`63d423a1`, `56867256`; pins `BuildVerificationNotRunTests:75-85`,
  `RunTestIncompleteHintTests:57-70`, closed in `docs/current/archive/closed_2026-11.md:235-249`); the Appendix D row only needs its anchors corrected. One
  related repeat remains by reading the code: an incomplete RunTest (`WorkspaceBuildTestService.cs:~530-532`) puts `Detail` in `errorData.message`,
  `successData.detail` and `successData.projectSummaries[].detail` (rejected-filter and no-TRX advice sentences). That is the "both envelope slots set" defect:
  Phase 4.2b owns it, not this plan.
- Q26 implementer default (flagged to the owner): a tool naming itself as the subject of its own refusal ("scope=file is not supported by RunTest",
  `TestRunEngine.cs:149`; "RunTest needs a loaded solution", `:183`) is not a hint and stays; a sentence that tells the caller to call another tool or
  the same tool again becomes a fact (E11 "call LaunchTestInstance again" -> `TestInstanceHint(BuildFailed)`).
- Q17-Q20 defaults confirmed by the checklist pass (below).

## Before/after text table

Old text from `Git show 640c0d68:<file>` (old source or pins), new text from the source now and the renderer `Cases` tables (BuildHintRendererTests, TestRunHintRendererTests, TestInstanceHintRendererTests); `Next: Tool(args) purpose` is the renderer sentence appended at the top layer, calls abbreviated (`ListAll(kind: all)` is rendered `ListAll(reason: "<why you call this>", kind: all)`).
Wire: yes = the caller sees different text or fields, no = same on the wire; Decision ids as in the Decision section.

| Site | Old text | New text | Wire | Decision |
| --- | --- | --- | --- | --- |
| E1 `BuildEngine.RunQuickBuildAsync` zero projects (NoProjectsException or ToolNotFoundException) | `Quick build compiled zero projects. Scope 'X' with scopeName 'Y' resolved to nothing -- no compile verdict is available. Call ListAll(kind: all) to see valid project/file names.` (listing tool `ListAll`, else `ListSolutionItems`, else no sentence) | message ends at `... no compile verdict is available.`; fact `BuildHint(ScopeResolvedNothing)`; `Next: ListAll(kind: all) to see valid project/file names.` (`ListSolutionItems(kind: all)` if `ListAll` not callable; no sentence if neither) | yes (separate `Next:` sentence) | Q4 |
| E2 `BuildEngine.RunFullBuildAsync` no projects (NoProjectsException) | `Full build compiled zero projects. The loaded solution contains no projects -- no compile verdict is available. Call LoadSolution() with a populated .slnx/.sln, or ListAll(kind: all) to inspect the current workspace.` (four variants by callability) | message is `NoProjectsHead` only (`Full build compiled zero projects. The loaded solution contains no projects -- no compile verdict is available.`); fact `BuildHint(SolutionHasNoProjects)`; `Next: LoadSolution() with a populated .slnx/.sln.` and `Next: ListAll(kind: all) to inspect the current workspace.` (each dropped when not callable) | yes (two `Next:` sentences, no "X, or Y" prose) | Q4 |
| E3 `BuildEngine.RunFullBuildAsync` scope miss (ToolNotFoundException) | `Full build compiled zero projects. Scope 'project' with scopeName 'Nope' resolved to no project in the loaded solution -- no compile verdict is available. Call ListAll(kind: all) to see valid project/file names.` | message ends at `... -- no compile verdict is available.`; fact `BuildHint(ScopeResolvedNothing)`; `Next: ListAll(kind: all) to see valid project/file names.` | yes | Q4 |
| T1 `TestSuiteFilter.ZeroMatchHint` (`successData.otherData`) | `No test matched the filter, so nothing ran and nothing was verified. Confirm the test name exists with Search(mode: method, query: <TestMethodName>), or drop the filter.` plus, fast suite and non-exact filter: ` The fast suite also skips [Category("OutOfProcess")] fixtures; if the test lives in one, Next: RunTest(suite: full, filter, [scope, scopeName]) to include them.` | no text in `otherData`; `TestRunResult.Facts` = `TestRunHint(ZeroMatch or ZeroMatchFastSuite, Filter, Scope, ScopeName)`; in `hints[]`: `Next: Search(mode: method, query: <TestMethodName>) to confirm the test name exists, or drop the filter. No test matched the filter, so nothing ran and nothing was verified.` and (fast suite only) `Next: RunTest(suite: full, filter: F[, scope, scopeName]) to include the [Category("OutOfProcess")] fixtures the fast suite skips.` | yes (moves from `otherData` to `hints[]`, reworded) | Q5 |
| T2 `TestSuiteFilter.AllSkippedNote` (`successData.otherData`) | `Every test the filter matched was skipped (N skipped, 0 passed). The fast suite adds <ExcludeOutOfProcess> to the filter, which can keep the test adapter from treating the filter as an explicit selection of [Explicit] fixtures; Next: RunTest(suite: full, filter, [scope, scopeName]) to run the filter as written.` | no text in `otherData`; fact `TestRunHint(AllSkipped, ...)`; `Next: RunTest(suite: full, filter: F[, scope, scopeName]) to run the filter as written; the fast suite adds <ExcludeOutOfProcess>, which can keep the test adapter from treating the filter as an explicit selection of [Explicit] fixtures.` (the "N skipped, 0 passed" count is no longer stated) | yes (moves to `hints[]`, count dropped) | Q5 |
| R1 `TestInstanceLauncher.BuildHowToCall` `howToCall.note` | `... answers HTTP 406 unless Accept lists both application/json and text/event-stream; stop it with McpServerControl(operation: StopTestInstance, pid: N).` | note ends `... application/json and text/event-stream.`; `LaunchedTestInstance.Facts` = `TestInstanceHint(StopWhenDone, pid)`; `Next: McpServerControl(operation: StopTestInstance, pid: N) to stop the instance when done.` (`pid` parameter of `BuildHowToCall` now unused, TODO marker) | yes (clause moves to `hints[]`) | Q6 |
| F1 `FullTestMarkerStore.Describe`, stale run (Git commit Warning finding) | `Full suite last run 3 days / 52 fast runs ago. Run RunTest(suite: full) before committing.` | `Full suite last run 3 days / 52 fast runs ago. ` + `FullTestMarkerStore.RunFullSuiteAdvice` = `Run the full test suite before committing.` (no tool named; no fact) | yes (call dropped) | Q25 |
| F1 `FullTestMarkerStore.Describe`, no recorded run | `No full suite run recorded. Run RunTest(suite: full) before committing.` | `No full suite run recorded. Run the full test suite before committing.` | yes | Q25 |
| `TestInstanceLauncher` untracked pid (`:443`) | `TestInstanceException(NotFound)`: `No test instance with pid N is tracked by this server. <tracked pids sentence>. McpServerControl(operation: ListTestInstances) lists the running ones.` | `ToolNotFoundException` kind `TestInstance` (code `NotFound` unchanged): `No test instance with pid N is tracked by this server. <tracked pids sentence>`; fact `TestInstanceHint(InstanceNotTracked, pid)`; `Next: McpServerControl(operation: ListTestInstances) to list the tracked test instances.` | yes (call becomes a `Next:` sentence; kind not wire-visible) | Q24, Q3 |
| `TestInstanceLauncher` skip without build output (`:629`) | `TestInstanceException(NotFound)`: `build: Skip but there is no server build output at '<rel path>'. Run Build() (its default level writes there) and retry, or call LaunchTestInstance with build: Auto.` | `ToolNotFoundException` kind `BuildOutput`: `build: Skip but there is no server build output at '<rel path>'.`; fact `TestInstanceHint(BuildOutputMissing)`; `Next: Build() (its default level writes the server build output) and retry.` and `Next: McpServerControl(operation: LaunchTestInstance) with build: Auto to build first.` | yes | Q24, Q3 |
| `TestInstanceLauncher` no server dll or apphost (`:357`) | `TestInstanceException(NotFound)`: `No <dll> or apphost in the build output '<dir>'.` | `ToolNotFoundException` kind `BuildOutput`: same text, no fact | no (text and code same; kind is data only, `MissingTargetKinds.UnmappedKinds`) | Q24 |
| E11 `TestInstanceLauncher` build failed (`:335`) | `TestInstanceException(BuildFailed)`: `The build needed for the test instance failed with N error(s). First: <3 errors>. Fix them (Build shows the full list) and call LaunchTestInstance again.` | `... First: <3 errors>. Fix them.`; fact `TestInstanceHint(BuildFailed)`; `Next: Build() to see the full error list, then launch again.` | yes | Q26 default, Q3 |
| `TestInstanceLauncher` ineligible target (`:554`) | `ToolTargetIneligibleException`: `LaunchTestInstance is for developing this server: the loaded solution has no '<project>' project, so there is no server to build and launch. Load the RoslynSentinel solution (LoadSolution()) to use it.` | message ends `... no server to build and launch.`; fact `TestInstanceHint(NotDevelopmentSolution)`; `Next: LoadSolution() with the RoslynSentinel solution.` | yes | Q3 |
| `TestInstanceLauncher` solution not loaded (`:549`) | `SolutionNotLoadedMessage.Plain + " LaunchTestInstance needs the RoslynSentinel solution loaded: call LoadSolution() with its .slnx path first."` (second `LoadSolution` call on top of the shared builder's) | `SolutionNotLoadedMessage.Plain` only (shared builder text unchanged, still says to call LoadSolution); no fact | yes (duplicate sentence removed) | Q27, Q2 |
| `TestInstanceLauncher` / `TestRunEngine` re-wraps (`TestInstanceLauncher.cs:328`, `TestRunEngine.cs:183`) | message kept, `Facts` dropped | message unchanged, `{ Facts = ex.Facts }` | no (facts only reach the renderer) | Q11 E |
| gate busy re-wraps (`BuildEngine.cs:303`, `TestRunEngine.cs:243`) | `BuildNotRunException(busy.Message)` / `TestRunNotRunException(busy.Message)`, no detail | same message and code; `errorData.structuredDetail` = `GateBusyDetail(InFlightOperation, InFlightStartedUtc, RequestedOperation)` | yes (new field only) | Q23 |
| `WorkspaceBuildTestService` Build/RunTest `catch (ToolException)` | `ResultError` without `Facts` | `ResultError { Facts = ex.Facts }`: E1-E3 `Next:` sentences reach `errorData.message` | yes (carrier for the E1-E3 rows) | Q4, Q11 A |
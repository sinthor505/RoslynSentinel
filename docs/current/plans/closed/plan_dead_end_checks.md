# Plan: Dead-end checks for rendered hints (roadmap Phase 5.0)

**Status:** IMPLEMENTED 2026-12-16. 5f462dc39, 2cfdebe7b, 89f609949, be38ffc8e, 892345e17, fbc5788e6, 8828950bd, ed4c87e40, fa573c626, 31c464e2c, e7d61be46, 8209d40e6, bf45e84c0, dc87cbdf4, 4a0e6e13e; Step 10 in the closing commit. One open owner question (the `subagent` toolset's 11 baselined gaps) is in `docs/known-hint-surface-gaps.txt`.

**Part of:** [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md), Phase 5.0 (dead-end checks).

## Problem

Roadmap Phase 5.0 (sketch, not decided) asks for a generated "tool can emit hint key" map, a test that no exposed tool can emit a
fact whose renderer names only uncallable tools (strict at the end of Phase 5), and a live check at startup and on every
`McpToolsetControl` change that logs gaps. Origin: layering proposal group 6, Q93-Q96
([proposal_engines_report_facts_tool_layer_writes_text.md](../../proposals/proposal_engines_report_facts_tool_layer_writes_text.md)).

Grounding (2026-12-16, explore-tier2):
- Nothing for Phase 5.0 exists in code.
- Stale premises in the sketch: R8 is fixed (`ActiveToolSurface.IsCallable`, `Common/ActiveToolSurface.cs:77-81`, counts
  runtime-enabled tools; e622f7cb, b4661b98, 2026-11-24). "Q97 in force" contradicts roadmap line 202 (Q97 dropped); no test enforces
  it.
- `CallBuilder.Call` returns null for an uncallable tool (`Rendering/CallBuilder.cs:18-21`), so a rendered hint never names an
  uncallable tool. Renderers are pure functions of the fact and `RenderContext` (which carries `IsCallable`).
- 9 fact types and 9 renderers in `RoslynSentinel.Rendering`; a text search for `CallBuilder\.Call` finds 27 matches in the 9 renderer
  files (2026-12-16; `GitHintRenderer` funnels its calls through 3), naming about 12 tools (LoadSolution, Build, RunTest, ListAll,
  ListSolutionItems, GetFileOutline, ReadFile, Search, Member, ProjectDoc, Git, GitRemote). One fallback ladder:
  `BuildHintRenderer.Listing` (`ListAll ?? ListSolutionItems`). Each call carries tool-specific typed arguments. All 9 fact types
  have an enum `Key` property; only `GitHintKey` has a `None` member.
- Render sites: `RenderingResultMarshaller.MarshalAsync` (`RenderingResultMarshaller.cs:41-44`, envelopes that carry facts; for an
  error envelope `SentinelCallToolResult.Facts` falls back to `ErrorData.Facts`) and `CallToolFailureHandler.RenderFacts` (exceptions
  that escape the tool method). `ToolCall.RunAsync`/`Run`/`RunPagedAsync` (`Tools.Core/ToolCall.cs:34, 58, 83`) and
  `CallToolFailureHandler.ToFailureResult` (`:86`, through the 3-argument overload) all map exceptions through
  `ToolErrorMapper.ToResultError` (`Services.Core/ToolErrorMapper.cs`), which copies the exception's `Facts` onto `ResultError.Facts`.
- 30 shipped toolsets (`Common/ToolSurface/Shipped/`); `McpServerStatus` (`Tools.Basic`) sits below `Rendering` and has no gap list.
- `Rendering` references only `Tools.Basic` (typed call args exist only for Basic tools).
- A text search finds about 380 `ToolCallHint` matches in about 100 production files (2026-12-16); Phase 5 converts them; a
  fact-based check cannot see them.
- Phase 5 still adds fact types (`SolutionNotLoadedMessage`, `SymbolNotFoundDetail`, `BatchFailureMessage`); Phase 5.3
  ([plan_exception_taxonomy.md](plan_exception_taxonomy.md)) organizes exceptions by kind of failure.

## Original intent

Owner-confirmed 2026-12-16.
- **Goal:** find, before a caller does, the cases where a tool fails or reports a fact and the caller gets no next-step hint.
- **Two scenarios (owner, 2026-12-16):** (1) engines, services or tools that dead-end because the hint is generic or missing: these
  need code fixes; (2) dead-ends because every candidate tool is unavailable on the active tool surface: these are fixed as they
  surface. Tool errors likely cluster in a few categories (not found, ambiguous, snippet anchoring).
- **Non-goals:** tool roles (dropped 2026-12-15); fixing individual gaps (toolset or renderer edits, later); the generic not-found
  fallback is in scope (owner, 2026-12-16, direction check after Q6); direct tool naming in the tool layer (Q3).
- **Hard requirements:** nothing below `Rendering` learns about tools. Wire changes: only the not-found fallback hints and the
  `McpServerStatus` gap list.
- **Aims:** the strict test passes at the end of Phase 5; the live check reports no gap on the primary toolsets.
- **Parent target state:** `Rendering` is the only place that turns facts into tool calls; engines and services carry typed facts only.

## Decision

- **2026-12-16, Q1, meaning of dead-end:** a fact whose rendering yields zero hints on a given surface (the caller gets a diagnosis and
  no next step), computed per toolset. Why: a hint naming an uncallable tool cannot occur, `CallBuilder` drops it.
- **2026-12-16, Q2, which surfaces must be gap-free:** a named list of primary toolsets; every other toolset gets a documented
  allow-list entry or a shrink-only baseline. Why: the tool surface is too large to cover every situation (owner).
- **2026-12-16, Q3, direct tool naming in the tool layer (layering proposal Q96):** out of scope. The check covers facts only;
  direct naming stays under `ToolHintRatchetTests`.
- **2026-12-16, Q4, how the tools a hint may name are configured:** in renderer code, as today; the check derives "fact key to
  candidate tools" by running each renderer with a recording `IsCallable`. A fallback that recurs becomes one named ladder in
  `Rendering`. No per-tool matrix, no roles (the 2026-12-15 drop stands). Why: the typed calls carry per-tool arguments, so the
  renderer already is the declaration; only one ladder exists today.
- **2026-12-16, Q5, where "tool T can emit key K" comes from (layering Q93):** nowhere; no emitter data. A full-surface test
  (every key of every fact type renders at least one hint with everything callable; known gaps per Q13), a shared-facts test (each
  primary toolset renders at least one hint for every key of the fact types declared in `Common` or `Engines.Core`, derived from the
  assembly), and area facts checked live only: a fact rendering zero hints is re-rendered against the full surface to tell a
  surface gap from a missing hint. Why (owner): most tools edit and either refuse with the reason in the message or fail to find the
  target; only a small set of lookup tools is named by most hints.
- **2026-12-16, Q10, enum-literal guardrail (layering Q97):** stays dropped; settled by Q5 (no static emitter analysis).
- **2026-12-16, Q11, are the Phase 5.3 kinds the categories of scenario 1 (investigation, done):** yes.
  [plan_exception_taxonomy.md](plan_exception_taxonomy.md) is APPROVED 2026-12-15 with kinds `NotFoundException`,
  `InvalidArgumentException`, `AmbiguousTargetException`, `TargetIneligibleException`; every new `NotFoundException` passes a
  `MissingTargetKinds` constant (enforced by `ErrorPolicyKindRatchetTests`). `MissingTargetKinds` (`Common/NotFound/MissingTargetKinds.cs`)
  groups its constants (35 at 2026-12-16; `Directory`, `StoredResult`, `Operation` are in `UnmappedKinds`, so they map to key `Other`) into `FileKinds`, `SymbolKinds` (includes `GitTarget`) and `UnmappedKinds` (statement, snippet, expression
  and similar). The error policy (`Server.Advanced/ErrorPolicyFilter.cs`) appends prompt-rule text, not tool calls; it is not a hint
  source.
- **2026-12-16, Q6, scenario 1 for errors with no fact:** detection plus a generic not-found fallback hint in `Rendering`. A
  `NotFound`-kind error that renders zero hints gets one call picked by its target kind: symbol kinds
  `Search(mode: symbol, query: <name>)`; file kinds the `ListAll` then `ListSolutionItems` ladder. A specific fact always
  wins. Refusal kinds (`TargetIneligible`, `InvalidArgument`) never count as gaps; `Ambiguous` already renders a retry of the
  calling tool. Why (owner): a small set of lookup tools covers most not-found hints, so one fallback closes most of scenario 1;
  the detector reports the rest. Scope addition accepted by the owner. Wire change toward the target: hints appear on not-found
  errors that had none. Mechanism: see "Readiness round 1".
- **2026-12-16, direction check after Q6 (owner):** accepted; the generic not-found fallback is in scope; Original intent reworded.
- **2026-12-16, Q7, live check reporting (layering Q95):** each distinct gap is logged once per process as a warning and listed in a
  `hintGaps` list in the tool-surface section of `McpServerStatus` (omitted when empty): fact type, key, gap kind (`SurfaceGap` or
  `MissingHint`), the candidate tools, count. The shared-facts check also runs at startup and on every `McpToolsetControl` change
  (predicted gaps, count 0). The recorder interface sits in a `Common.ToolSurface` sub-namespace (Phase 6 moves it up with
  `McpServerStatus`). Why: shows gaps where the owner already looks. Follow-up if needed to address gaps effectively: a JSON-lines
  file under the scratch root collecting gaps across eval runs (not in this plan).
- **2026-12-16, Q8, primary toolsets:** `claude`, `claude-lean`, `subagent`, `subagent-child`, `eval-lean`, `eval-full`, `all`. Why
  (owner): about 20 tools are in primary use; the other toolsets are single-purpose add-ons whose likely need is a miss, which the
  not-found fallback covers.
- **2026-12-16, Q9, strictness (layering Q94):** both tests are strict from the first commit. Known code gaps per Q13; the
  shared-facts test keeps a shrink-only baseline file. "Strict at the end of Phase 5" means the remaining markers and baseline lines
  are documented "no real next step" entries.
- **2026-12-16, Q12, marking known gaps:** a code-level pending marker, not a tool. A renderer branch with no next step yet calls a
  named marker in `Rendering` that renders nothing on the wire and reports a `MissingHint` gap with its reason, so known gaps are
  searchable in code and listed in `hintGaps`. Rejected: a placeholder tool on the surface (callers would get a call they cannot
  make, breaking Q1). Why (owner): identify gaps for the long-term rollout.
- **2026-12-16, design review (items 1-7, 13, 14), decided and reported:** sample facts are a virtual member on
  `FactRenderer<TFact>` with an empty default (one fact per key), shared by the tests and the startup check; T1 enforces key
  coverage (abstract would force all renderers into one non-sliceable edit); the "shared fact" rule (declared in `Common`
  or `Engines.Core`) is one helper in `Rendering`; the listing ladder (`ListAll`, then `ListSolutionItems`) becomes one named helper
  used by `BuildHintRenderer` and the fallback (text-neutral enabling step); `FileNotFoundHintRenderer` keeps its single
  `ListSolutionItems` call (no text change). New types: `HintGap` (item DTO; evaluated `ConfigurationProblem`, a configuration
  problem, wrong role), `HintGapKind` enum, `IHintGapRecorder`.
- **2026-12-16, Q13, where known code gaps are listed (reopens Q9 for the full-surface test):** in code only. Pending markers on
  renderer branches are the single list. The full-surface test fails when a key renders no hint and carries no marker, and when a
  marked key renders a hint (stale marker). A generated review file, `docs/generated/hint_gaps.md`, is written from the markers the
  test observes; a freshness test fails when the file is stale, so it cannot drift. Surface gaps on the primary toolsets (T3) keep
  their shrink-only baseline file: they are toolset gaps, not code gaps. Why (owner): markers in code are seen during code review; a
  baseline file is forgotten.
- **2026-12-16, Q14, form of the marker (owner asked: method, constant or attribute):** an internal method,
  `NextSteps.Pending(context, reason)`, called in the renderer branch, with the reason as a string at the call site; no wire output.
  T1 (every key has a sample) and T2 (zero hints if and only if marked) make the count of `Pending` call sites reached by samples
  equal the count of gaps; `Search(mode: references)` on `Pending` gives the number for review. Rejected: an attribute on the key
  enum member (puts a `Rendering` concern on engine enums and is not tied to the branch); a constants class (a second place to edit
  per gap, and the generated file already lists all reasons). Confirmed by the owner 2026-12-16.
- **2026-12-16, mechanics, decided and reported:** `ToolSurfaceController` has no change event; the startup and toolset-change check
  runs in `ToolSurfaceStartup.StartAsync` (after `Refresh("startup")`, `Server.Advanced/ToolSurfaceStartup.cs:18`) and on the
  existing public event `ToolsetService.RuntimeNamesChanged` (`Common/ToolsetService.cs:25`, type
  `Action<IReadOnlyList<string>, IReadOnlyList<string>>`; the controller refreshes the surface before the event fires,
  `ToolSurfaceController.cs:207`). The plan runs after Phase 5.3 closes (roadmap order).
- **2026-12-16, decided and reported:** the plan fixes the stale R8 and Q97 text in the roadmap, the layering proposal, `TODO.md`
  and the architecture map, drops the roles and fallback-ladder wording from the Phase 5.0 sketch, and rewords the Phase 5.0
  "no wire text change" line.
- **2026-12-16, readiness round 1 (independent review), decided and reported.** Fixes, all toward the parent target state:
  - **The fallback travels as a fact.** A new shared fact `TargetNotFoundHint(TargetNotFoundHintKey Key, string? MissingTargetKind,
    string? MissingTargetName)` (key from the kind group: `Symbol`, `File`, `GitTarget`, `Other`), attached by
    `ToolErrorMapper.ToResultError` when the exception is a `NotFoundException` with a kind. It reaches both render sites through
    `ResultError.Facts`, and its renderer `TargetNotFoundHintRenderer` is the fallback. Why: most thrown errors are caught by
    `ToolCall` and render at the marshaller, and `ResultError` has no kind or name; reading exception fields in the failure handler
    would have reached almost nothing and opened a second input channel beside facts.
  - **"A specific fact wins"** is one dispatcher rule: a fact type marked `IFallbackHint` renders only when the other facts of the
    same call rendered zero hints.
  - **The detector lives in `FactRenderDispatcher`** (optional `IHintGapRecorder` constructor parameter), not in a new class wrapped
    around it, so neither the `RenderingResultMarshaller` constructor (8 test and 1 production construction sites) nor the 13 test
    `new FactRenderDispatcher(...)` calls change. A fact type with no renderer is skipped, not recorded (`FactRendererCoverageTests`
    guards it). Candidate tools come from a recording `IsCallable` on the active-surface render.
  - **`GitTarget`** gets a pending marker, not `Search(mode: symbol)` (a tag or branch is not a symbol). A symbol kind with a null
    name also gets a pending marker; name coverage at throw sites is unmeasured and the marker makes the count visible.
  - **Predicted gaps are replaced, not accumulated:** `IHintGapRecorder.SetPredicted` replaces the previous startup or toolset-change
    result, so a gap fixed by enabling a tool disappears.
  - **`hintGaps` has no `toolListing` gate:** present whenever non-empty, as Q7 says.
  - **Facts-only detection is the intended scope:** errors without facts are refusals (their message carries the reason, owner Q6),
    not-found errors carry `TargetNotFoundHint` once this plan lands, and ambiguous errors render retry calls.
  - `GitHintKey.None` (a sentinel the renderer does not render) is excluded from samples.
- **2026-12-16, readiness round 2 (independent review), decided and reported:**
  - **One key helper:** `FactKeys` in `Rendering` (`KeyOf(IEngineHint)` and `SampleKeys(Type factType)`: the enum values of the
    fact's `Key` property minus members named `None`, reflection cached per type). The dispatcher, `SharedFactSurfaceCheck`, T1 and
    T2 all use it. A fact type with no `Key` enum property (test fakes) is recorded with its type name as the key.
  - **No copied test helpers:** the new tests call the generated-file helpers qualified. Superseded 2026-12-16 (staleness review at
    run start): the helpers were already moved to `GeneratedDocFile` (`Tests.Server/GeneratedDocFile.cs`, commit b10db9d22, after
    the MoveMember fixes), so the new tests call `GeneratedDocFile.*` (not `ArchitectureDocFreshnessTests.*`); only `GetRepoRoot`
    (`private static`, needed by `BaselineFile.ReadSet`) is widened to `internal`; `DescribeDifferences`, `RegenerateWhenRequested`,
    `AssertCommittedFileIsFresh`, `ShippedToolsetNames`, `ResolvedToolsetNames` are already `internal static`. The logging assert uses the existing top-level `CapturingLogger`
    (`Tests.Server/ToolTelemetryFlusherTests.cs:344`) through a new generic `CapturingLogger<T>` beside it. The shrink-only baseline
    reader is one new `internal static class BaselineFile` (`ReadSet(string repoRelativePath)`) in `Tests.Server`.
    `scripts/Generate-ArchitectureMap.ps1` gains one more `dotnet test` block for `FullSurfaceHintTests`, in the same form as its
    existing blocks; `RegenerateHint` already names that script, so a stale `hint_gaps.md` points the reader to it.
  - **`TargetNotFoundHint` placement:** `Common/NotFound`, beside `MissingTargetKinds` (which `From` reads) and `FileNotFoundHint`;
    being in `Common` makes it a shared fact, so T3 checks the not-found fallback on every primary toolset. Attaching it in
    `ToolErrorMapper` (`Services.Core`) is interim until Phase 5.4 moves response building to `Server`; the attach moves with the
    mapping. When Phase 5's `SymbolNotFoundDetail` fact lands, it is a specific fact and suppresses the fallback.
  - **Extra renders never break the response:** an exception in the recording or full-surface render is caught and recorded as
    `MissingHint` with reason `render failed: <exception type>`; the normal render path is unchanged.
  - **T8b corrected:** the four `ThreadSafetyEngineMissTests` misses come from `MemberRefactoringNotFound.Method`
    (`Engines.Basic/MemberRefactoringNotFound.cs:114-117`, kind `method`, with a name). The two "no similar" tests (lines 82, 112)
    also carry a `DeclarationNotFoundHint`, so with `DeclarationNotFoundHintRenderer` registered they keep `GetFileOutline` and the
    fallback is suppressed; lines 67 and 97 get `Search`.
  - **Overlap:** the overnight orchestrator session ("Overnight Orchestrator 12-16") runs Phase 5.3 and then this plan; 5.3 Step 5
    edits `ToolErrorMapper.cs`, `CallToolFailureHandler.cs`, `ToolCall.cs` and wire goldens. Steps edit by member, never by line, and
    Step 7 re-checks the names first. This session holds no files.
- **2026-12-16, run start (implement-plan), owner rulings:** presence Away; mode Batched, no worktree, commits to master. Staleness
  review after Phase 5.3 closed (dc7723d96): the anchors hold; `CallToolFailureHandler.ToFailureResult` now calls the mapper at
  `:94` (not `:86`); the test-helper change above. Decided and reported, no owner question.
- **2026-12-16, Readiness (plan-design): independent review clean at 19ff88a0d** (round 1 fresh reviewer; rounds 2-4 a second fresh
  reviewer, resumed: 17 of 17 findings and 7 follow-ups fixed, no blocker or fix left). Final direction check: the design moved from
  the original intent only where the owner accepted it (the generic not-found fallback, direction check after Q6); the interim
  placements (`Common.ToolSurface` recorder, the fact attach in `ToolErrorMapper` until Phase 5.4) are named; the parent roadmap's
  Phase 5.0 entry is updated in the same commit.

## Current design

- Built: (1) full-surface test over every fact key with a sample fact; (2) shared-facts test per primary toolset; (3) gap
  classification inside `FactRenderDispatcher`: a zero-hint fact is re-rendered on the full surface (surface gap versus missing
  hint); (4) a generic not-found fallback as the shared fact `TargetNotFoundHint` (symbol: `Search`; file: listing ladder; git
  target and others: pending marker), suppressed when another fact rendered hints; (5) a hint-gap recorder: log once per gap,
  `hintGaps` list in `McpServerStatus`, shared-facts check at startup and on toolset change; (6) a pending marker for known gaps in
  renderer code (Q12, Q14); (7) a generated review file of all pending markers, `docs/generated/hint_gaps.md`, kept fresh by a test
  (Q13).
- Left out: emitter data of any kind, roles, a per-tool matrix, the enum-literal guardrail, direct tool naming in the tool layer, a
  cross-run gap file (Q7 follow-up), a fallback for errors carried by `ResultErrorException` (Phase 5.3 converts the inline ones).
- Simplest alternative (checklist item 7): the full-surface test plus a log line. The shared-facts test is cheap and covers the
  high-volume categories ahead of time; the fallback (Q6), the status list (Q7) and the markers (Q12-Q14) are owner decisions. The
  detector adds no class: it is a branch in the dispatcher.
- Interim: `IHintGapRecorder` and `HintGap` sit in `Common` (namespace `RoslynSentinel.Common.ToolSurface`) because
  `McpServerStatus` (`Tools.Basic`) sits below `Rendering`; Phase 6 moves them up with the tool-surface family. The fact attach in
  `ToolErrorMapper` is interim until Phase 5.4.

## Execution rules

Run mode: Batched (orchestrator per batch) - 17 slices across `Common`, `Services.Core`, `Rendering`, `Server.Advanced`,
`Tools.Basic`, tests and docs.

- **Starts after Phase 5.3 closes** ([plan_exception_taxonomy.md](plan_exception_taxonomy.md)); the overnight orchestrator runs 5.3
  first. Exception names follow the 5.3 rename table (`NotFoundException` with `MissingTargetKind` and `MissingTargetName`). At the
  start of Step 7, confirm those names and that `ToolErrorMapper.ToResultError` is still the mapping point used by `ToolCall` and
  `CallToolFailureHandler.ToFailureResult`; if 5.3 moved it, attach the fact at the new single mapping point and say so in the report.
  No baseline-dependent measurement, so nothing to pin. Edit by member name, not by line number (5.3 shifts lines).
- Test baseline is 0 failures. The dispatcher runs tests per step with `RunTest` filtered to the step's classes; never unfiltered.
  Implementers never run tests.
- New DTOs carry a `NEW-DTO:` block in the creating call's `reason` (Step 2 gives both).
- Tool error and hint text rules (plan-design, "Tool authoring rules"): the fallback's purpose strings and the marker reasons state
  facts and options only, no policy words; each purpose string is one `const`.
- Tool routes: only `CreateFile`, `Member`, `ReplaceSnippet` and `Build`/`RunTest`; no step moves members.
- Schema budget: no tool description or parameter changes; `McpServerStatus` has no output schema
  (`Common/SentinelToolFactory.cs:243-247`), so `ClaudeLeanSchemaBudgetTests` is unaffected.
- Hot path: the dispatcher adds one count check per rendered fact; the recording and full-surface renders run only for a fact that
  rendered zero hints (error path).
- Pairs: at most two lanes at once; the dispatcher builds once after both lanes finish.

| Step | Files | Edits | Projects | Tier limit (depth 1: 3 files, 10 edits) | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 3 | 3 | 1 | within | implementer |
| 2 | 8 | 8 writes | 2 | over: senior | implementer-senior |
| 3a | 1 | 1 | 1 | within | implementer |
| 3b | 3 | 3 | 1 | within | implementer |
| 3c | 3 | 3 | 1 | within | implementer |
| 3d | 2 | 2 | 1 | within | implementer |
| 4a | 1 + 1 test + 1 test helper | 2 | 1 | within | implementer, test-writer |
| 4b | 2 + 2 tests | 2 | 1 | within | implementer, test-writer |
| 5 | 2 + 1 test | 2 | 2 | within | implementer, test-writer |
| 6a | 3 new tests, 3 test helpers, 1 script | about 8 | 1 | test-writer | test-writer |
| 6b | none (runs T2, T3; inventory) | 0 | - | dispatcher | dispatcher |
| 6c | renderer files from the 6b inventory, 3 per slice | 1 marker per key | 1 | within per slice | implementer |
| 6d | 2 data files | 2 | - | dispatcher | dispatcher |
| 7 | 2 + 1 updated test + 2 new tests | 4 | 3 | over files: split 7a production, 7b tests | implementer, test-writer |
| 8 | 1 + 1 test file (existing) | 2 | 1 | within | implementer, test-writer |
| 9 | 1 + 1 test | 2 | 1 | within | implementer, test-writer |
| 10 | docs + 1 `.cs` comment | about 8 | - | main session for docs | main session, implementer |

Pairs (disjoint files): 3a with 3b, then 3c with 3d; 4a with 5; 8 with 9. Order: 1, 2, 3*, 4a+5, 4b, 6a-6d, 7a, 7b, 8+9, 10.
Commits: one per step, except 6a-6d (one commit after 6d, since 6a's tests fail until then) and 7a-7b (one commit after 7b, since
7a changes wire output the 7b tests and goldens pin).

## Tests

| # | Test (class.method) | Layer, project | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- | --- |
| T1 | `FactRendererSampleTests.EveryRendererSamplesCoverEveryKey` (new) | Rendering, `Tests.Server` | Q5, design review | `new ServiceCollection().AddRendering()` as in `FactRendererCoverageTests.cs:35` | per renderer, the set of sample keys equals `FactKeys.SampleKeys(FactType)` | all 10 renderers |
| T2 | `FullSurfaceHintTests.EverySampleRendersAHintOrIsMarked` (new) | Rendering, `Tests.Server` | Q5, Q13 | same | per sample with `IsCallable = _ => true` and an `OnPending` sink: hints > 0 xor a pending reason was reported | no unmarked zero-hint key, no marked key with hints |
| T2b | `FullSurfaceHintTests.GapFile_WhenUpdateEnvVarSet_RegeneratesFile` and `FullSurfaceHintTests.GapFile_WhenCommittedFileExists_MatchesRegeneratedContent` (new) | Rendering, `Tests.Server` | Q13 | calls `GeneratedDocFile.RegenerateWhenRequested` / `AssertCommittedFileIsFresh` (already `internal`) | `docs/generated/hint_gaps.md` equals the text built from the observed markers (one line per fact type, key, reason, sorted) | equal |
| T3 | `SharedFactSurfaceTests.SharedFactsRenderOnEveryPrimaryToolset` (new, 7 cases) | Rendering + toolsets, `Tests.Server` | Q2, Q8, Q9 | `GeneratedDocFile.ResolvedToolsetNames(name)` (already `internal`) | gaps from `SharedFactSurfaceCheck.Check` per toolset are a subset of `BaselineFile.ReadSet("docs/known-hint-surface-gaps.txt")`, and every baseline line is still a gap | both |
| T4 | `TargetNotFoundHintRendererTests` (new): `SymbolKey_RendersSearchSymbolWithName`, `FileKey_RendersListAll`, `FileKey_ListAllNotCallable_RendersListSolutionItems`, `SymbolKey_NullName_ReportsPending`, `GitTargetKey_ReportsPending`, `EveryMissingTargetKind_MapsToAKey` | Rendering, `Tests.Server` | Q6, readiness rounds 1-2 | in-process `RenderContext` | hint `Tool` and argument values against the renderer's `const` values; pending reason reported; the last iterates the `const string` fields of `MissingTargetKinds` by reflection (as `ErrorPolicyKindRatchetTests` does) and checks `TargetNotFoundHint.From` maps each to the key of its group | all |
| T5 | `HintGapRecorderTests` (new): `Record_RepeatedGap_IncrementsCountLogsOnce`, `SetPredicted_ReplacesPreviousPredictions` | Rendering, `Tests.Server` | Q7 | `HintGapRecorder` with `CapturingLogger<HintGapRecorder>` | `Count`; `WarningCount == 1`; snapshot contents | both |
| T5b | `FactRenderDispatcherGapTests` (new): `ZeroOnActive_HintOnFull_RecordsSurfaceGap`, `ZeroOnFull_RecordsMissingHint`, `PendingMarker_RecordsReason`, `FallbackFact_SuppressedWhenAnotherFactRendered`, `ExtraRenderThrows_RecordsRenderFailed`, `NoRecorder_RendersAsBefore` | Rendering, `Tests.Server` | Q5, Q6, Q12, readiness round 2 | fake renderers + `HintGapRecorder` | `HintGap.Kind`, `Reason`, `Tools`; hint list | all |
| T6 | `SharedFactSurfaceCheckTests` (new): `IsSharedFact_CommonAndEnginesCoreOnly`, `Check_ReturnsPredictedGapsWithCountZero` | Rendering, `Tests.Server` | Q5, Q7 | in-process | bool per fact type; returned gaps have `Count == 0`, `Kind == SurfaceGap` | both |
| T7 | `McpServerStatusHintGapsTests` (new): `ListsRecordedGaps_DefaultCall`, `OmitsHintGapsWhenEmpty` | tool, `Tests.Tools.Basic` | Q7, readiness round 1 | fake `IHintGapRecorder` | `ToolSurface.HintGaps` count and fields on a default call (no `toolListing` argument); null when empty | both |
| T8 | `TargetNotFoundFallbackWireTests` (new): `ToolCallNotFound_SymbolKind_GetsSearchHint`, `NotFoundWithSpecificFact_NoFallback`, `EscapingNotFound_GetsFallbackHint` | server, `Tests.Server` | Q6 | `ToolCall.RunAsync` with a lambda that throws a `NotFoundException`, marshalled by `RenderingResultMarshaller`; `CallToolFailureHandler.ToFailureResult` for the escaping case; `AddRendering()` and `AddLogging()` | hint `Tool` values | all |
| T8b | `ThreadSafetyEngineMissTests` (existing) | server, `Tests.Server` | Q6, readiness round 2 | existing; register `DeclarationNotFoundHintRenderer` and `TargetNotFoundHintRenderer` beside the two it lists | the tests at lines 67 and 97 assert one `Search` hint; 82 and 112 assert `GetFileOutline` and no `Search`; assert messages updated | all four |
| T10 | `ToolErrorMapperTargetNotFoundTests` (new): `NotFoundWithKind_AppendsFactAfterOwnFacts`, `NotFoundWithoutKind_AppendsNothing`, `ResultErrorException_Unchanged` | services, `Tests.Server` (beside `ToolErrorMapperFactsTests`) | Q6 | in-process | `ResultError.Facts` types and order | all |
| T9 | `McpToolsetControlTests.EnablingAToolset_ReplacesPredictedGaps` (new method in the existing class, which owns the private `LiveServer` fixture, `McpToolsetControlTests.cs:288`) | server, `Tests.Server` | Q7 | `LiveServer` (runs hosted services); the toolset an existing test in the class already enables | resolve the server's `IHintGapRecorder`, seed `SetPredicted([sentinel gap "Sentinel|Sentinel"])`, enable the toolset through `McpToolsetControl`; then the sentinel is gone and the predicted gaps equal `SharedFactSurfaceCheck.Check` over the post-enable surface | both |

Existing tests rerun unchanged: the 9 `*HintRendererTests` classes, `FactRendererCoverageTests`, `FactRenderDispatcherTests`,
`RenderSeamTests`, `ArchitectureDocFreshnessTests`, `McpServerStatusToolListingTests`, `ToolErrorMapperFactsTests`,
`ErrorPolicyMissingTargetTests`, `WireGoldenTests` (Step 7, see its Defaults). No eval or live measurement; nothing is judged
against a number.

## Steps

### Step 1 - Listing ladder and pending marker
- Done: 5f462dc39
- Files: `RoslynSentinel.Rendering/NextSteps.cs` (new), `RoslynSentinel.Rendering/RenderContext.cs`, `RoslynSentinel.Rendering/BuildHintRenderer.cs`
- Depends on: none
- Effect: text-neutral.
- Change:
  - `RenderContext` (`public sealed record RenderContext(string? ToolName, Func<string, bool> IsCallable)`): add a third positional
    parameter `Action<string>? OnPending = null` (the 18 test and 2 production construction sites keep compiling).
  - New `public static class NextSteps` with `public static ResponseHint? ListSolution(RenderContext context, string purpose)`, the
    body of `BuildHintRenderer.Listing` (`CallBuilder.Call(context, purpose, ListAllCallArgs.Kind("all")) ?? CallBuilder.Call(context,
    purpose, ListSolutionItemsCallArgs.Kind(SolutionItemsKind.all))`), and
    `internal static ResponseHint? Pending(RenderContext context, string reason)` that calls `context.OnPending?.Invoke(reason)` and
    returns null.
  - Delete the private `BuildHintRenderer.Listing`; its two callers call `NextSteps.ListSolution`.
- Done when: `Build` 0 errors; `BuildHintRendererTests` pass.
- Defaults: `FileNotFoundHintRenderer` is not touched. Ties go to the lower-risk option; behaviour not specified is a RESCOPE.
- Effort: S. Lane: implementer.

### Step 2 - Contract skeleton
- Done: 2cfdebe7b
- Files: `RoslynSentinel.Common/ToolSurface/HintGaps.cs` (new), `RoslynSentinel.Common/EngineHints/IFallbackHint.cs` (new),
  `RoslynSentinel.Common/NotFound/TargetNotFoundHint.cs` (new), `RoslynSentinel.Rendering/FactRenderer.cs`,
  `RoslynSentinel.Rendering/FactKeys.cs` (new), `RoslynSentinel.Rendering/HintGapRecorder.cs` (new),
  `RoslynSentinel.Rendering/TargetNotFoundHintRenderer.cs` (new), `RoslynSentinel.Rendering/SharedFactSurfaceCheck.cs` (new)
- Depends on: Step 1
- Effect: text-neutral (nothing emits the new fact yet).
- Change (one write per file, definitions first):
  - `HintGaps.cs`, namespace `RoslynSentinel.Common.ToolSurface`: `public enum HintGapKind { SurfaceGap, MissingHint }`;
    `public sealed record HintGap(string FactType, string Key, HintGapKind Kind, IReadOnlyList<string> Tools, string? Reason, int Count);`
    `public interface IHintGapRecorder { void Record(string factType, string key, HintGapKind kind, IReadOnlyList<string> tools, string? reason); void SetPredicted(IReadOnlyList<HintGap> predicted); IReadOnlyList<HintGap> Snapshot(); }`.
    Reason: `NEW-DTO: HintGap (Item, Common.ToolSurface)` / `Evaluated: ConfigurationProblem - a startup configuration problem, wrong role; McpServerStatusDeclaredTool - one tool row, no fact or key` / `Wire impact: new tool output field(s)`.
  - `IFallbackHint.cs`, namespace `RoslynSentinel.Common.EngineHints`: `public interface IFallbackHint : IEngineHint { }` (a fact
    rendered only when no other fact of the call rendered a hint).
  - `TargetNotFoundHint.cs`, namespace `RoslynSentinel.Common.NotFound`: `public enum TargetNotFoundHintKey { Symbol, File, GitTarget, Other }`;
    `public sealed record TargetNotFoundHint(TargetNotFoundHintKey Key, string? MissingTargetKind, string? MissingTargetName) : IFallbackHint`
    with `public static TargetNotFoundHint From(string missingTargetKind, string? missingTargetName)` (stub).
    Reason: `NEW-DTO: TargetNotFoundHint (Item, Common.NotFound)` / `Evaluated: FileNotFoundHint - file paths and candidate files, no symbol kind; DeclarationNotFoundHint - needs a file path the not-found exception does not carry; SymbolNotFoundDetail (Phase 5, planned) - a specific fact that will suppress this fallback` / `Wire impact: none (rendered to existing hints)`.
  - `FactRenderer.cs`: `IFactRenderer` gains `IReadOnlyList<IEngineHint> Samples { get; }`; `FactRenderer<TFact>` gains
    `protected virtual IReadOnlyList<TFact> SampleFacts => [];` and the explicit `Samples` bridge.
  - `FactKeys.cs`: `public static class FactKeys` with `public static string KeyOf(IEngineHint fact)` and
    `public static IReadOnlyList<string> SampleKeys(Type factType)` (stubs).
  - `HintGapRecorder.cs`: `public sealed class HintGapRecorder(ILogger<HintGapRecorder>? logger = null) : IHintGapRecorder` (stubs).
  - `TargetNotFoundHintRenderer.cs`: `public sealed class TargetNotFoundHintRenderer : FactRenderer<TargetNotFoundHint>` (stub `Render`;
    discovered by `AddRendering()`, satisfies `FactRendererCoverageTests`).
  - `SharedFactSurfaceCheck.cs`: `public static class SharedFactSurfaceCheck` with `public static bool IsSharedFact(Type factType)` and
    `public static IReadOnlyList<HintGap> Check(IEnumerable<IFactRenderer> renderers, Func<string, bool> isCallable)` (stubs).
  - Stub bodies: `throw new NotImplementedException(); // TODO: implement (Step <n>)`.
- Done when: `Build` 0 errors; `FactRendererCoverageTests` pass.
- Defaults: `Rendering` gets `Microsoft.Extensions.Logging` transitively; add a direct package reference only if the build needs it.
  Ties go to the lower-risk option; behaviour not specified is a RESCOPE.
- Effort: M. Lane: implementer-senior.

### Step 3 - Sample facts per renderer (slices 3a-3d; 3a with 3b, then 3c with 3d)
- Done: 3a 89f609949, 3b be38ffc8e, 3c 892345e17, 3d fbc5788e6 (`GitHintKey` has 47 keys besides `None`, not 46)
- Files: 3a `GitHintRenderer.cs`; 3b `FileNotFoundHintRenderer.cs`, `DeclarationNotFoundHintRenderer.cs`, `SnippetHintRenderer.cs`;
  3c `ThreadSafetyHintRenderer.cs`, `DocHintRenderer.cs`, `BuildHintRenderer.cs`; 3d `TestInstanceHintRenderer.cs`,
  `TestRunHintRenderer.cs` (all in `RoslynSentinel.Rendering/`)
- Depends on: Step 2
- Effect: text-neutral.
- Change: override `SampleFacts` with one fact per value of the fact's `Key` enum (`GitHintKey`, `FileNotFoundHintKey`,
  `DeclarationNotFoundHintKey`, `SnippetHintKey`, `ThreadSafetyHintKey`, `DocHintKey`, `BuildHintKey`, `TestInstanceHintKey`,
  `TestRunHintKey`), except members named `None`.
- Done when: `Build` 0 errors.
- Defaults: every field the key's branch reads gets a non-null placeholder of its type (strings `"Sample"`, paths `"Sample.cs"`,
  hashes `"0000000"`, enums their first member; for `GitHint`, `Operation` is the first `GitRemoteOperation` member and `Hash`,
  `Name`, `Path` are set). One sample per key; a branch only a specific payload reaches is a low-likelihood edge: take the branch the
  placeholder selects. Behaviour not specified is a RESCOPE.
- Effort: S each. Lane: implementer.

### Step 4a - Recorder
- Done: 8828950bd
- Files: `RoslynSentinel.Rendering/HintGapRecorder.cs`; test helper `RoslynSentinel.Tests.Server/ToolTelemetryFlusherTests.cs` (add
  `internal sealed class CapturingLogger<T> : ILogger<T>` beside `CapturingLogger`, delegating to one); test
  `RoslynSentinel.Tests.Server/HintGapRecorderTests.cs` (new)
- Depends on: Step 2. Pairs with: Step 5.
- Effect: text-neutral (no callers yet).
- Change: thread-safe map of observed gaps keyed by (factType, key, kind); `Record` adds or increments `Count` and logs one
  `LogWarning` (fact type, key, kind, tools; no policy words) the first time a key is seen; `SetPredicted` replaces the whole predicted
  set (each with `Count` 0); `Snapshot` returns observed then predicted entries, ordered by factType, key (a predicted entry also
  observed is listed once, as observed).
- Tests: T5.
- Done when: `Build` 0 errors; `HintGapRecorderTests` pass.
- Defaults: a null logger logs nothing. Behaviour not specified is a RESCOPE.
- Effort: S. Lane: implementer, then test-writer.

### Step 4b - Gap classification in the dispatcher, key helper, shared-fact check
- Done: fa573c626 (adds an internal `GapProbe` record shared by the dispatcher and `SharedFactSurfaceCheck`)
- Files: `RoslynSentinel.Rendering/FactRenderDispatcher.cs`, `RoslynSentinel.Rendering/FactKeys.cs`,
  `RoslynSentinel.Rendering/SharedFactSurfaceCheck.cs`; tests `RoslynSentinel.Tests.Server/FactRenderDispatcherGapTests.cs` (new),
  `RoslynSentinel.Tests.Server/SharedFactSurfaceCheckTests.cs` (new)
- Depends on: Steps 1, 4a
- Effect: text-neutral (no production recorder registered until Step 7a; with no recorder the output equals today's except the
  `IFallbackHint` rule, which no fact uses yet).
- Change:
  - `FactKeys.KeyOf`: the `Key` property's value as a string (reflection, cached per type); the type name when there is no enum `Key`
    property. `FactKeys.SampleKeys`: the enum's value names minus `None`; empty when there is no enum `Key` property.
  - `FactRenderDispatcher(IEnumerable<IFactRenderer> renderers, IHintGapRecorder? recorder = null)` (the existing constructor gains
    the optional parameter). `Render`: render the non-`IFallbackHint` facts in order; render `IFallbackHint` facts only when those
    produced zero hints. With a recorder: for each rendered fact that produced zero hints, render it again with a recording
    `IsCallable` over the active one (the candidate tool names) and an `OnPending` that captures the reason; then once with
    `IsCallable = _ => true`; record `SurfaceGap` when the full surface has hints, else `MissingHint` with the reason. An exception
    in either extra render is caught and recorded as `MissingHint` with reason `render failed: <exception type name>`. A fact type
    with no renderer is skipped as today. A suppressed fallback fact is not recorded.
  - `SharedFactSurfaceCheck.IsSharedFact`: the fact type's assembly name is `RoslynSentinel.Common` or `RoslynSentinel.Engines.Core`.
    `Check`: for each renderer of a shared fact type, render each sample with `isCallable`; a sample with zero hints that has hints
    on the full surface yields a predicted `HintGap` (`SurfaceGap`, `Count` 0, candidate tools recorded as above).
- Tests: T5b, T6.
- Done when: `Build` 0 errors; `FactRenderDispatcherGapTests`, `SharedFactSurfaceCheckTests`, `FactRenderDispatcherTests`,
  `RenderSeamTests`, the 9 `*HintRendererTests` pass.
- Defaults: `RecordGuidance` is unchanged. Behaviour not specified is a RESCOPE.
- Effort: M. Lane: implementer, then test-writer.

### Step 5 - The not-found fallback fact and its renderer
- Done: ed4c87e40
- Files: `RoslynSentinel.Common/NotFound/TargetNotFoundHint.cs`, `RoslynSentinel.Rendering/TargetNotFoundHintRenderer.cs`; test
  `RoslynSentinel.Tests.Server/TargetNotFoundHintRendererTests.cs` (new)
- Depends on: Steps 1, 2. Pairs with: Step 4a.
- Effect: text-neutral (nothing emits the fact until Step 7a).
- Change:
  - `TargetNotFoundHint.From`: key `GitTarget` when the kind equals `MissingTargetKinds.GitTarget`; `Symbol` for other
    `MissingTargetKinds.SymbolKinds`; `File` for `MissingTargetKinds.FileKinds`; `Other` for `UnmappedKinds` and unknown kinds.
  - Renderer: `Symbol` with a non-empty name -> `CallBuilder.Call(context, <purpose const>, SearchCallArgs.Mode(<SymbolMode const = "symbol">),
    SearchCallArgs.Query(name))`; `File` -> `NextSteps.ListSolution(context, <purpose const>)`; `Symbol` with no name, `GitTarget`
    and `Other` -> `NextSteps.Pending(context, <reason const>)` with `// TODO: no lookup tool for this target kind yet` (for
    `GitTarget`: a Git listing operation could serve). `SampleFacts`: one per key (`Symbol` with name `"Sample"`).
- Tests: T4.
- Done when: `Build` 0 errors; `TargetNotFoundHintRendererTests`, `FactRendererCoverageTests` pass.
- Defaults: purpose strings are facts and options only ("to find where the symbol is declared."). Behaviour not specified is a
  RESCOPE.
- Effort: S. Lane: implementer, then test-writer.

### Step 6a - Full-surface and shared-facts tests and their helpers
- Done: 31c464e2c (6a-6d one commit)
- Files: tests `RoslynSentinel.Tests.Server/FactRendererSampleTests.cs` (new), `RoslynSentinel.Tests.Server/FullSurfaceHintTests.cs`
  (new), `RoslynSentinel.Tests.Server/SharedFactSurfaceTests.cs` (new); helpers `RoslynSentinel.Tests.Server/BaselineFile.cs` (new),
  `RoslynSentinel.Tests.Server/GeneratedDocFile.cs` (`GetRepoRoot` only, `private` to `internal`, nothing else);
  `scripts/Generate-ArchitectureMap.ps1` (after the `ArchitectureDocFreshness` block, add
  `dotnet test "$repoRoot\RoslynSentinel.Tests.Server" --filter FullSurfaceHintTests -v minimal` with the same `$LASTEXITCODE`
  check, and name `docs/generated/hint_gaps.md` in the `.DESCRIPTION`)
- Depends on: Steps 3, 4b, 5
- Effect: text-neutral (tests only; T2 and T3 fail until 6c and 6d, so 6a-6d land as one commit after 6d, never alone).
- Change: write T1, T2, T2b, T3 and `BaselineFile.ReadSet` (one line per entry, `#` comments and blank lines skipped, repo-relative
  path through `GeneratedDocFile.GetRepoRoot`). T3 turns `ResolvedToolsetNames(name)` (one `\n`-joined string) into a
  set by splitting on `\n` and uses `set.Contains` as `isCallable`.
- Done when: `Build` 0 errors; `FactRendererSampleTests` and `ArchitectureDocFreshnessTests` pass.
- Defaults: primary toolsets are one `static readonly string[]` in `SharedFactSurfaceTests` (`claude`, `claude-lean`, `subagent`,
  `subagent-child`, `eval-lean`, `eval-full`, `all`). Both data paths are not git-ignored (checked 2026-12-16). Behaviour not
  specified is a RESCOPE.
- Effort: M. Lane: test-writer.

### Step 6b - Gap inventory (dispatcher)
- Done: 31c464e2c. Inventory: 0 unmarked zero-hint keys; 19 primary-toolset surface gaps (claude 0, all 0, claude-lean 3, eval-lean 1, eval-full 1, subagent 11, subagent-child 3).
- Files: none
- Depends on: Step 6a
- Effect: none.
- Change: run `FullSurfaceHintTests.EverySampleRendersAHintOrIsMarked` and `SharedFactSurfaceTests`; list every unmarked zero-hint
  key (fact type, key, renderer file) and every primary-toolset gap. Slice the unmarked keys by renderer file, 3 files per 6c slice.
- Done when: the inventory is in the tracker with its slice map.
- Effort: S. Lane: dispatcher.

### Step 6c - Pending markers (slices from 6b)
- Done: nothing to do (the 6b inventory found no unmarked key; the only markers are Step 5's two)
- Files: the renderer files the 6b inventory names, 3 per slice
- Depends on: Step 6b
- Effect: text-neutral.
- Change: in each listed branch, `NextSteps.Pending(context, "<fact: why there is no next step>")` with a `// TODO: no next-step
  tool for this key yet`.
- Done when: `Build` 0 errors.
- Defaults: the reason states the fact ("no tool lists stash entries"), no policy words. Behaviour not specified is a RESCOPE.
- Effort: S per slice. Lane: implementer.

### Step 6d - Generated file and baseline (dispatcher)
- Done: 31c464e2c
- Files: `docs/generated/hint_gaps.md` (generated), `docs/known-hint-surface-gaps.txt` (new)
- Depends on: Step 6c
- Effect: doc only.
- Change: run `FullSurfaceHintTests.GapFile_WhenUpdateEnvVarSet_RegeneratesFile` with `ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1`; write
  the 6b primary-toolset gaps into the baseline, one line per `toolset|factType|key`.
- Done when: `FactRendererSampleTests`, `FullSurfaceHintTests`, `SharedFactSurfaceTests`, `FactRendererCoverageTests` pass.
- Effort: S. Lane: dispatcher.

### Step 7a - Emit the fallback fact and register the recorder
- Done: e7d61be46 (committed with 7b)
- Files: `RoslynSentinel.Services.Core/ToolErrorMapper.cs`, `RoslynSentinel.Rendering/RenderingServiceCollectionExtensions.cs`
- Depends on: Steps 4b, 5, 6d; Phase 5.3 closed
- Effect: behaviour-changing: a not-found error with a kind and no specific hint now carries one fallback hint (symbol kinds:
  `Search`; file kinds: `ListAll` or `ListSolutionItems`); zero-hint facts are logged and recorded.
- Change:
  - `ToolErrorMapper.ToResultError(Exception ex, string context)`: when `ex` is a `NotFoundException` with a non-null
    `MissingTargetKind`, append `TargetNotFoundHint.From(kind, name)` to the `Facts` it sets, after the exception's own facts. The
    `ResultErrorException` early return is unchanged. Callers: `ToolCall` (3 sites), the 3-argument overload (about 70 call sites in
    services, tools and tests, all funnelled through this method); no test asserts the `Facts` list of a `NotFoundException` with a
    kind (round-2 review).
  - `AddRendering()`: `services.TryAddSingleton<IHintGapRecorder, HintGapRecorder>()` before the dispatcher; the dispatcher's optional
    parameter is then resolved by DI.
- Done when: `Build` 0 errors.
- Defaults: behaviour not specified is a RESCOPE.
- Effort: S. Lane: implementer.

### Step 7b - Wire tests for the fallback
- Done: e7d61be46. Nine goldens gained the fallback hint (the five candidates plus `Shape.A.ReadFile.miss`, `Stale.GetMethodSourceMiss`, `Stale.latch1`, `Stale.latch2`); `CodeTransformMissFileClassTests.AssertFileCandidate` asserted the facts of a kinded `NotFoundException` and now expects the appended `TargetNotFoundHint`. Follow-up 8209d40e6 marked two `FactRenderDispatcherGapTests` methods `MessageTextSubject` and shrank `docs/known-long-message-pins.txt`.
- Files: tests `RoslynSentinel.Tests.Server/TargetNotFoundFallbackWireTests.cs` (new),
  `RoslynSentinel.Tests.Server/ToolErrorMapperTargetNotFoundTests.cs` (new), `RoslynSentinel.Tests.Server/ThreadSafetyEngineMissTests.cs`;
  wire goldens under `RoslynSentinel.Tests.Server/Resources/Golden/wire/` that change
- Depends on: Step 7a
- Effect: tests only.
- Change: T8, T10, T8b as in the test table. Run `WireGoldenTests`; if it fails on a not-found golden, regenerate with
  `ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS=1` (`WireGoldens/WireGoldenTests.cs:24`; update mode rewrites every golden), then
  `Git(operation: diff)` over `RoslynSentinel.Tests.Server/Resources/Golden/wire/` and keep only changes that add a fallback hint to
  a not-found golden (likely candidates: `A.GetMethodSource.miss`, `A.ReadFile.miss`, `ErrorPolicy.ReadFile.miss`, `Latch.miss1`,
  `Latch.miss2`; which ones change depends on the rig surface and Phase 5.3). `A.ReplaceSnippet.notFound.txt` (snippet kind, key
  `Other`, no hint) must stay unchanged.
- Done when: `TargetNotFoundFallbackWireTests`, `ToolErrorMapperTargetNotFoundTests`, `ThreadSafetyEngineMissTests`, `WireGoldenTests`,
  `RenderSeamTests`, `DeclarationNotFoundHintReachesResponseTests`, `FileNotFoundHintReachesResponseTests`, `ToolErrorMapperFactsTests`,
  `ErrorPolicyMissingTargetTests` pass.
- Defaults: any golden change that is not an added fallback hint on a not-found golden, or any change to
  `A.ReplaceSnippet.notFound.txt`, stops the step for a report. Behaviour not specified is a RESCOPE.
- Effort: S. Lane: test-writer.

### Step 8 - Shared-facts check at startup and on toolset change
- Done: bf45e84c0
- Files: `RoslynSentinel.Server.Advanced/ToolSurfaceStartup.cs`; test `RoslynSentinel.Tests.Server/McpToolsetControlTests.cs` (new
  method T9)
- Depends on: Steps 4a, 4b, 7a
- Effect: logs and status only (predicted surface gaps for the active surface).
- Change: `ToolSurfaceStartup` (a hosted service, `AddHostedService<ToolSurfaceStartup>()`, `ServiceRegistrationExtensionsBasic.cs:438`;
  no registration change) takes `IHintGapRecorder`, `IEnumerable<IFactRenderer>`, `ActiveToolSurface` (registered at
  `ServiceRegistrationExtensionsBasic.cs:414`) and `ToolsetService` through its constructor beside the existing `ToolSurfaceController`.
  After `Refresh("startup")` and in a handler `(_, _) => ...` subscribed to `ToolsetService.RuntimeNamesChanged`
  (`Action<IReadOnlyList<string>, IReadOnlyList<string>>`), it calls
  `recorder.SetPredicted(SharedFactSurfaceCheck.Check(renderers, activeSurface.IsCallable))`.
- Tests: T9.
- Done when: `Build` 0 errors; `McpToolsetControlTests` pass.
- Defaults: an exception in the check is caught and logged at Debug (a diagnostic must not break startup); unsubscribe in
  `StopAsync`. `ActiveToolSurface` is the live singleton (built with `WithLiveFilter` and `WithLiveSnapshot`,
  `ServiceRegistrationExtensionsBasic.cs:414-429`), the same instance `RenderingResultMarshaller` uses. Behaviour not specified is a
  RESCOPE.
- Effort: S. Lane: implementer, then test-writer.

### Step 9 - `hintGaps` in `McpServerStatus`
- Done: dc87cbdf4; follow-up 4a0e6e13e updated `AdminToolsTests.McpServerControl_StopTestInstanceUnknownPid_MapsIsErrorJsonToErrorEnvelope`, which pinned one fact and now sees the appended `TargetNotFoundHint` (Step 7a effect)
- Files: `RoslynSentinel.Tools.Basic/ServerStatusTools.cs`; test `RoslynSentinel.Tests.Tools.Basic/McpServerStatusHintGapsTests.cs` (new)
- Depends on: Step 2. Pairs with: Step 8.
- Effect: behaviour-changing: `McpServerStatus` output gains `toolSurface.hintGaps` when any gap is recorded.
- Change: `McpServerStatusToolSurface` gets `IReadOnlyList<HintGap>? HintGaps = null` (last, optional); the `ServerStatusTools`
  constructor gains `IHintGapRecorder? hintGapRecorder = null` as its last parameter (the existing `new ServerStatusTools(` calls in
  tests keep compiling); the tool sets the list from `Snapshot()`, null when empty, with no `toolListing` or snapshot gate.
- Tests: T7.
- Done when: `Build` 0 errors; `McpServerStatusHintGapsTests`, `McpServerStatusToolListingTests` pass.
- Defaults: behaviour not specified is a RESCOPE.
- Effort: S. Lane: implementer, then test-writer.

### Step 10 - Stale text, roadmap, stub check
- Done: the closing commit (this Status line carries its hash). The proposal's R8/Q97 mentions got dated notes rather than rewrites; the stub search over `Rendering` and `Common` returns no `NotImplementedException`.
- Files: `docs/current/plans/plan_roadmap_layering_and_project_splits.md` (Phase 5.0 entry and Progress row: rewritten at approval;
  set them to done with the commit range), `docs/current/proposals/proposal_engines_report_facts_tool_layer_writes_text.md` (every R8 and Q97 mention, by content),
  `docs/current/TODO.md` (the Phase 5.0 line), `docs/current/references/reference_architecture_map.md` (the R8 lines),
  `docs/current/findings/closed/finding_hand_kept_tool_classification_lists.md` (the R8 line),
  `RoslynSentinel.Tests.ModelEval/EvalSurfaceCallabilityTests.cs` (stale comment "IsCallable does not read the live snapshot yet")
- Depends on: Steps 1-9
- Effect: doc only.
- Change: R8 is fixed (e622f7cb, b4661b98); Q97 and roles are dropped (proposal, TODO, map, finding, test comment); the roadmap's
  Phase 5.0 entry and Progress row are marked done. `Search(mode: text, query: "throw new NotImplementedException")`
  over the plan's files returns no stub.
- Done when: the search returns zero hits in the plan's files; `Build` 0 errors.
- Defaults: edit by content, not line numbers. Behaviour not specified is a RESCOPE.
- Effort: S. Lane: main session (docs), implementer (the `.cs` comment).

## Out of scope

- Direct tool naming in tool-layer code (Q3).
- Converting the remaining `ToolCallHint` sites (Phase 5).
- Fixing individual gaps the checks find (beyond the pending markers Step 6c adds).
- A cross-run gap file under the scratch root (Q7 follow-up, only if needed).
- A fallback for errors carried by `ResultErrorException` (Phase 5.3 converts the inline ones to typed throws).

## Risks and open decisions

- Sample payloads may not exercise every renderer branch; a branch only a specific payload reaches is not checked (low-likelihood
  edge, accepted).
- Name coverage at not-found throw sites is unmeasured; a symbol-kind miss with no name gets a pending marker, so T2 and `hintGaps`
  show how often that happens.
- The number of 6c marker slices is known only after the 6b inventory (`GitHintKey` alone has 46 keys besides `None`).
- Phase 5.3 renames and moves the exception family and edits the same mapper and goldens; Step 7a verifies names and the mapping
  point first (Execution rules).

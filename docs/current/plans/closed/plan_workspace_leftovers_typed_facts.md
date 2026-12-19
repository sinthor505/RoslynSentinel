# Plan: Workspace and leftover engines and services report typed facts; CandidateCallRenderer moves to Rendering

**Status:** IMPLEMENTED 2026-12-19. 7a55249c6, bb640ddda, 755655555, 7df6276bf, d1d094572, d2393cd34, 4cd7ee2db, 4efed2f1d, 6899795da, 7e14171da, 70b16037b, 0157d6a0c, 543e7dbc2, 2ca0808ad, 7502e7d7e, 0a15a21af, bf0a7db52, 71349fc45, 87f2c1672.

**Part of:** [roadmap: layering and project splits](../plan_roadmap_layering_and_project_splits.md), Phase 5, area plan 1 (Workspace and leftovers).

## Problem

After the [navigation plan](plan_navigation_typed_facts.md), the workspace, not-loaded, halt, drift, ledger, load, health,
build, docs and Git leftovers below the tool layer still write tool calls or advice, and `CandidateCallRenderer` still lives in
`Common`. The roadmap's "21 hint lines, 4 `ResultErrorException`" has no file list; most of this area's tool-naming text is in
`Common` and several carriers are plain strings.

## Original intent

Confirmed by the owner 2026-12-19. Only the owner changes this section.

- **Goal:** the area-1 engines and services report typed facts and typed exceptions and never name a tool or take a callable check;
  `RoslynSentinel.Rendering` writes the next steps, including the candidate retry calls.
- **Non-goals:** the other Phase 5 areas; splitting large classes; moving `Common` types beyond what this conversion needs (Phase 6);
  removing the `Engines.Basic` references (area plan 8).
- **Hard requirements:** same information reaches the caller (error code, diagnosis facts, next steps; wording free); no extra round
  trip for a strong caller; every refusal keeps a verified one-call retry or a block reason; each step builds.
- **Why:** Phase 6 waits for Phase 5.
- **Parent target state:** [roadmap "Target state"](../plan_roadmap_layering_and_project_splits.md): engines and services are a library
  that knows nothing about tools; only `Rendering` turns facts into tool calls and advice.

## Decision

Owner:
- 2026-12-19, Q1 (as recommended): `WorkspaceProjectManagementService` and `WorkspaceHealthMiscService` are converted whole here.
  Why: `LoadSolution` is the core workspace tool and each file is edited once. Area 5 shrinks by 10 hint lines and 5
  `ResultErrorException` sites.
- 2026-12-19, Q16 (as recommended): a successful write's finding carries its next step as a wire-ignored fact on `OtherDataItem`.
  Why: both ready calls survive with no new wire key.
- 2026-12-19, Q17 (as recommended): `ExternalFileDrift` returns a typed result (file lists, ledger entries as the existing records,
  facts). Why: the output changes and its tests are rewritten anyway.
- 2026-12-19, Q18 (option A): the not-loaded error keeps a `LoadSolution` hint without a path when none is known, and adds
  `ListWorkspaceSolutions` when callable. Why (owner): loading a solution is the only action available then, and all the error can
  do is point at which solutions might be loaded. This is an exception to the navigation plan's "advice that is not a ready call
  is dropped", for this one error only.
- 2026-12-19, not-loaded candidates (owner: "add it"): the error lists solution files the server finds as ready
  `LoadSolution(solutionPath)` calls (step 5b). Why: `ListWorkspaceSolutions` is not callable in claude-lean.

Designer (investigations, probes and defaults, 2026-12-19):
- One plan; no part depends on another's measured result.
- The dead drift-halt latch was removed by the TODO-marker wave (commit 7c6931251); no step here does it.
- `ReadTargetHint` moves from `Engines.Core` to `Common.NotFound` so the workspace manager can produce it. Probe:
  `MoveFile(namespaceHandling: update)` dry run is clean (8 files, 22 references).
- `IOtherDataResult` gains `List<OtherDataItem>? OtherData { get; }`. Probe: `ReplaceSnippet(action: validate)`, 0 diagnostics.
- `ToolErrorDetail.ToResultError` (`Common`) copies `Facts`.
- Candidate rows: `CallToolFailureHandler` renders thrown rows in every mode; `RenderingResultMarshaller` renders returned rows
  and needs a public `IErrorItemsEnvelope.WithStructuredDetail(IReadOnlyList<object>)` (no wire key). With
  `ROSLYNSENTINEL_RESULT_MARSHALLER=off` there is no marshaller, so returned rows arrive without `call`; accepted, as that mode
  already shows no hints (default is on). A low-likelihood edge under CLAUDE.md.
- Probe: `MoveFile` of `CandidateCallRenderer.cs` to `Rendering` is refused only for the two `Common` callers
  (`ToolErrorDetail.cs:25`, `ToolResultMarshaller.cs:214`), a missing `using RoslynSentinel.Common.Utilities;` and
  `MemberReadDefaultTests.cs:40`. `ChangeSignature` parameter removal and `ReplaceSnippet` batches: probed by the navigation plan
  (delete body uses first).
- `LoadSolution(forceReload: true)` hints carry `solutionPath`; it is a required parameter, so today's texts are not valid calls.
- Call args for server-control tools (`McpServerStatus`, `ResetMutationBreaker`) go in `Tools.Core`, as `Rendering` does not
  reference `Tools.Advanced` and the [server-control tools plan](plan_server_control_tools_move.md) uses the same home.
- A recovery or halt text is never null: it is the block reason plus any rendered calls.
- The orientation breaker refuses `Search`, so its fact never falls back to it.
- `GitFailedException : OperationBlockedException` keeps code and detail. `SymbolValidator` (no references) is deleted;
  `SymbolNotFoundDetail.BuildAsync` was removed by the TODO-marker wave (commit 405ea32ad).

Losses accepted under existing rules (2026-12-19):
- A call to a tool that is not callable is dropped and the block reason stays (earlier owner decision D-Q92). In claude-lean:
  `ListWorkspaceSolutions`, `ListSolutionItems`, `ProjectDoc`, `GitRemote`, `ResetMutationBreaker`, `ListAll`.
- Low-likelihood edges (CLAUDE.md): rare load failures get plain text with no new fact; `BatchResultSummary.Directive` (Advanced,
  breaker tripped) and `Tools.Experimental` paths without a carrier keep the block reason and a `// TODO:`.
- The raw JSON-RPC example in `TestInstanceLauncher` (~:784) names `McpServerStatus` as data for an HTTP client; it stays with a
  `// TODO:`.

Design review (checklist items 1-7, 13-15): pass. Item 4: `PersistentWorkspaceManager.cs` is over 1500 lines; this plan only removes
text and sets facts there. Item 7, simplest version: facts only where a next call exists, plain text elsewhere; that is the design.

Direction check 2026-12-19: no drift. Related growth: typed drift result, the envelope member, the invalid-`LoadSolution`-call fix,
solution candidates in the not-loaded error. `ListWorkspaceSolutions` requires `workspacePath`, so a call without it is invalid
too.

- 2026-12-19, final direction check: no drift from "Original intent" or the parent's target state. Growth, related and listed:
  typed drift result, `IErrorItemsEnvelope` member, invalid `LoadSolution` and `ListWorkspaceSolutions` calls fixed, solution
  candidates in the not-loaded error (owner approved). Exception: the path-less `LoadSolution` hint (Q18).
- 2026-12-19, Readiness (plan-design): independent review clean at ba7efa43c (round 1: 12 blocking; round 2: 2 blocking; round 3:
  none, five minor items fixed).

## Execution rules

Run mode: Batched (orchestrator per batch); 17 slices across 12 product projects.

- `Build` 0 errors after every slice; the dispatcher runs tests, implementers do not. Test baseline: 0 failures.
- Every converting slice removes its own lines from `docs/known-service-tool-names.txt`,
  `docs/known-result-error-exceptions.txt`, `docs/known-services-namespace-users.txt` and `docs/known-handwritten-tool-hints.txt`
  (a stale line fails a ratchet).
- A new fact satisfies `FactRendererCoverageTests`, `FullSurfaceHintTests` (regenerate `docs/generated/hint_gaps.md`) and
  `SharedFactSurfaceTests` (`docs/known-hint-surface-gaps.txt`).
- Messages may name their own method's parameters; they name no tool.
- Every new `Facts` property is `[JsonIgnore]`: no new wire key.
- Call-args parameters are strings or enums (`CallArgsCatalogTests`).
- Line numbers are anchors at 8131a6f72; the member names are authoritative (the TODO-marker wave moved lines).
- Overlap: the [server-control tools plan](plan_server_control_tools_move.md) ran first (2026-12-19): `ServerStatusTools` and
  `LargeResultReader` are now in `Server.Advanced/ServerControl/`; re-anchor steps 3, 5 and 6b.

| Step | Lane | Files (approx.) | Edits (approx.) | Effort | Pairs with |
|---|---|---|---|---|---|
| 1 move `ReadTargetHint` | implementer-senior (one call, 6 projects) | 8 | 1 | S | - |
| 2 carriers | implementer-senior | 4 | 8 | M | - |
| 3 facts and renderers | implementer-senior | 20 | 24 | M | - |
| 4a write refusals and findings | implementer-senior | 4 | 12 | M | 9a |
| 4b stale workspace and ledger block | implementer-senior | 7 | 10 | M | 9a |
| 5 not loaded and timeouts | implementer-senior | 16 | 26 | M | - |
| 5b solution candidates | implementer-senior | 8 | 12 | M | - |
| 6a breakers | implementer-senior | 7 | 14 | M | 9b |
| 6b halt rendering and status | implementer-senior | 5 | 8 | S | - |
| 7 drift result | implementer-senior | 8 | 25 | M | 9a |
| 8a load and path resolver | implementer-senior | 6 | 18 | M | 8b |
| 8b health | implementer | 2 | 6 | S | 8a |
| 9a Git errors | implementer-senior | 5 | 8 | S | 4a, 4b, 7 |
| 9b docs | implementer-senior | 4 | 10 | S | 6a |
| 9c build, test, launcher | implementer-senior | 8 | 10 | S | - |
| 10a render candidate rows above Common | implementer-senior | 5 | 10 | M | - |
| 10b move the renderer | implementer-senior | 4 | 6 | S | - |
| 11 close-out | dispatcher | docs | - | S | - |

Tier limits (`.claude/implementer-tiers.json`): only step 8b uses `implementer` (limit 3 files, 10 edits); `implementer-senior`
has none. Call sites: step 1 has 22 references and step 5 about 25 uses; the other steps are edits, not call-site sweeps.

Tests for each step: `test-writer`, one test project per slice.

## Steps

### Step 1 - Move `ReadTargetHint` into Common
- Files: `RoslynSentinel.Engines.Core/NotFound/ReadTargetHint.cs` -> `RoslynSentinel.Common/NotFound/ReadTargetHint.cs`.
- Depends on: none
- Effect: text-neutral.
- Change: one `MoveFile(namespaceHandling: update)` call.
- Done when: `Build` 0 errors.
- Defaults: no other edits.
- Effort: S
- Done: 7a55249c6

### Step 2 - Carriers for facts
- Files: `Common/ToolErrorDetail.cs`, `Common/EditApplication/ApplyChangesResult.cs`, `Common/OtherDataItem.cs`,
  `Rendering/RenderingResultMarshaller.cs`.
- Depends on: none
- Effect: text-neutral (no producer yet).
- Change: `ToResultError` copies `Facts`; `ApplyChangesResult` implements `IHasFacts` with a property `Facts`
  (`[JsonIgnore]`, default empty); `OtherDataItem` gains `[JsonIgnore] IEngineHint? Fact { get; init; }`; `IOtherDataResult` gains
  `List<OtherDataItem>? OtherData { get; }`. The marshaller renders, for a success payload, its `IHasFacts` facts plus the facts of
  its `IOtherDataResult.OtherData` items (today it fires only on `IHasFacts`).
- Done when: `Build` 0 errors; T1, T2 pass.
- Defaults: no wire key changes.
- Effort: M
- Done: bb640ddda

### Step 3 - New facts, renderers and call args (no producers)
- Files: call args `Tools.Core/CallArgs` (`McpServerStatusCallArgs`, `ResetMutationBreakerCallArgs`), `Tools.Basic`
  (`ExternalFileDriftCallArgs`, `ListWorkspaceSolutionsCallArgs`, `LoadSolutionCallArgs.TimeoutSeconds`); one record file and one
  `Rendering/<Fact>Renderer.cs` per fact; `Engines.BuildTest/TestRunHint.cs`, `Git/GitHint.cs` and their renderers.
- Depends on: 1
- Effect: text-neutral.
- Change (each a `sealed record ... : IEngineHint` with a `<Name>Key` enum where it has keys):
  - `Common/NotFound`: `SolutionNotLoadedHint(SolutionNotLoadedHintKey Key, int? TimeoutSeconds = null,
    string? SolutionPath = null)`: `NotLoaded` -> `LoadSolution` (with `solutionPath` when known, else no argument and a purpose
    that says it needs the .sln, .slnx or .csproj path); step 5b adds the found candidates (Q18),
    `WaitTimedOut` -> `McpServerStatus()`, `CancelledAfterTimeout` ->
    `LoadSolution(solutionPath, timeoutSeconds)`. `SolutionSearchHint(string? WorkspacePath)` ->
    `ListWorkspaceSolutions(workspacePath)`, nothing when null.
  - `Common/WorkspaceManagement`: `WorkspaceReloadHint(string? SolutionPath)` -> `LoadSolution(solutionPath, forceReload: true)`,
    nothing when null. `DriftHint(DriftHintKey Key)`: `ListFiles` -> `ExternalFileDrift(operation: List)`, `AcknowledgeAll` ->
    `(operation: Acknowledge, acknowledgeScope: ConfirmAll)`, `BuildMayBeStale` -> List plus `Git(operation: status)`.
  - `Common/CallGuards`: `HaltHint(HaltHintKey Key)`: `ListWorkspace` -> `NextSteps.ListSolution`, `ResetMutationBreaker`.
  - `Common/OperationLedger`: `LedgerHint(LedgerHintKey Key, string? EntryId = null)`: `List` ->
    `ExternalFileDrift(operation: LedgerList)`, `Fix` -> `(LedgerFix, entryIds)`, `Release` -> `(LedgerRelease)`.
  - `Services.Basic/ProjectAdmin`: `SolutionItemsHint()` -> `ListSolutionItems(kind: solutionItems)`.
    `Services.Basic/Docs`: `ProjectDocListHint(string DocType)` -> `ProjectDoc(action: list, docType)`.
  - `TestRunHintKey.RerunFirstFailure` -> `RunTest(filter)`; `GitHintKey.ListWorktrees` ->
    `GitRemote(operation: worktree, action: list)`.
- Done when: `Build` 0 errors; T3 passes.
- Defaults: `ReadTargetHint` is reused for re-reads; reword its purpose constant to fit both uses. Reuse `RetryInputsHint`,
  `GitCallArgs`, `ReadFileCallArgs`.
- Effort: M
- Done: 755655555

### Step 4a - Write refusals and findings
- Files: `Engines.Core.Workspace/PersistentWorkspaceManager.cs` (stale read ~:2298, concurrent edit ~:2754,
  `BuildUnobservedTargetFinding`, `CheckFoldPendingAsync`), `Common/EditApplication/WriteRefusal.cs`,
  `Engines.Basic/SmallRefactors/MsToolAugmentEngine.cs` (`SortAndDeduplicateUsingsAsync`, `FormatDocumentSafeAsync`,
  `UsingsCleanupResult`, `AddUsingsPreview`), `Tools.Experimental/CodeTransformTools.cs` (~:234, :370, which rebuild
  `ResultError` and must copy `Facts`), test fake `FakeWorkspaceManager`.
- Depends on: 2, 3
- Effect: behaviour-changing: the calls move from text into `hints`.
- Change: `Refuse()` sets `ApplyChangesResult.Facts`; `TryMap` copies them in every branch and drops its own call text; the two
  named methods copy them onto their results, which implement `IHasFacts`. Stale-read and concurrent-edit refusals carry one
  `ReadTargetHint` per file, at most 3 (the cap `ExternalFileDriftService` uses per name). The unobserved-target finding carries
  `ReadTargetHint` for its first target; the fold warning carries `WorkspaceReloadHint` with the loaded solution path.
- Done when: `Build` 0 errors; T4, T5 pass.
- Defaults: both stale-read texts convert.
- Effort: M
- Done: 7df6276bf

### Step 4b - Stale workspace and ledger block
- Files: `PersistentWorkspaceManager.cs` (stale workspace ~:2103, ledger block ~:2124),
  `Common/WorkspaceManagement/WorkspaceReloadFailure.cs` (`WorkspaceStaleText`), `Services.Basic/FileEdits/WorkspaceFileEditService.cs`
  (~:1035-1042), `Server.Advanced/Response/StampStages.cs` (stale stamp), `ResponseTransport.cs` (~:79),
  `Common/OperationLedger/ScopedOperationLedgerEngine.cs` (~:17, :54), `Services.Basic/Refactoring/CoreRefactoringService.cs` (~:715).
- Depends on: 4a
- Effect: behaviour-changing.
- Change: the recovery text loses its call; its producers attach `WorkspaceReloadHint`, including `ResultError.Facts` at ~:1042.
  `ResponseTransport` writes the stamp only when reason and recovery are non-null, so recovery stays the block sentence plus any
  rendered calls, in every mode. Ledger refusals: the engine string loses its calls; the workspace manager and
  `CoreRefactoringService` attach `LedgerHint(List)`.
- Done when: `Build` 0 errors; T6, T19 pass.
- Defaults: no stamp key changes.
- Effort: M
- Done: d1d094572 (`ResponseTransport` needed no change: the stale stamp stage renders the call)

### Step 5 - Solution not loaded and load timeouts
- Files: `Common/NotFound/SolutionNotLoadedMessage.cs`, `Common/ErrorVocabulary/SentinelException.cs` (~:64-88),
  `Common/WorkspaceManagement/WorkspaceHealthReport.cs`, and the users: `BuildEngine`, `TestInstanceLauncher`,
  `PersistentWorkspaceManager`, `WorkspaceProjectManagementService`, `WholeFileWriteService` (~:146, :219, :273, :1279, :1385),
  `WorkspaceFileEditService`, `SymbolNavigationService`, `WorkspaceHealthMiscService`, `LargeResultReader`,
  `SubAgentEvalService`, `SubAgentService`, `SubAgentModelRun`, `SubAgentChildServerLauncher` (~:149), `CodeTransformTools`,
  `MsToolAugmentEngine`. Find every use with `Search(mode: references)` on `SolutionNotLoadedMessage` and
  `SolutionNotLoadedException` before editing.
- Depends on: 2, 3, 4b
- Effect: behaviour-changing.
- Change: messages keep the state sentence without calls; the `SolutionNotLoadedException` constructor sets the fact by default;
  timeout throws set it; `ResultError` sites and the `InvalidArgumentException` in `SymbolNavigationService` set `Facts`; `WorkspaceHealthReport` implements `IHasFacts`. The startup "still
  loading" state gets no hint. The stored load-failure string carries no call.
- Done when: `Build` 0 errors; T7 passes; no `ToolCallHint` in `SolutionNotLoadedMessage`.
- Defaults: a use that only quotes the message needs no edit; an Advanced or Experimental site without a carrier keeps the
  call-free sentence.
- Effort: M
- Done: d2393cd34

### Step 5b - Solution candidates for the not-loaded hint
- Files: `Common/WorkspaceManagement/ISolutionCandidateSource.cs` (new), `Engines.Core.Workspace/SolutionCandidateFinder.cs`
  (new), `PersistentWorkspaceManager.cs` (implements the source), `Rendering/RenderContext.cs`,
  `SolutionNotLoadedHintRenderer.cs`, `RenderingResultMarshaller.cs`, `Server.Advanced/CallToolFailureHandler.cs`,
  `ServiceRegistrationExtensionsBasic.cs`.
- Depends on: 3, 5
- Effect: behaviour-changing: the not-loaded error carries up to 3 ready `LoadSolution` calls.
- Change: the source returns `SolutionCandidates(string SearchDirectory, IReadOnlyList<string> Paths)`: the last solution path
  requested for load when it still exists (`SearchDirectory` is `string?`; add a field if the workspace manager keeps none after a failed load), then
  `*.sln`/`*.slnx` under `BaseRepoDirectory`, else under the current directory (the directory itself and two levels below,
  skipping `bin`, `obj` and hidden folders), shallowest first, at most 3. A drive root is never scanned and `SearchDirectory` is
  then null. `RenderContext` gains an optional `Func<SolutionCandidates?>? SolutionCandidates`, filled in
  `CallToolFailureHandler` and `RenderingResultMarshaller` (whose new constructor parameter is optional, as tests construct it);
  `SharedFactSurfaceCheck`, the third construction site, leaves it null. The renderer writes one `LoadSolution(solutionPath)`
  per candidate, or the path-less `LoadSolution` hint when there is none, and in both cases
  `ListWorkspaceSolutions(workspacePath: SearchDirectory)` when the directory is known and the tool callable.
  `NEW-DTO: SolutionCandidates (Result, Common.WorkspaceManagement)`; `Evaluated: SolutionFileInfo - one file, no search
  directory.` `Wire impact: none.`
- Done when: `Build` 0 errors; T24, T25 pass.
- Defaults: a directory that cannot be read is skipped; the scan runs only when this fact renders.
- Effort: M
- Done: 4cd7ee2db (the source is also registered as a workspace role in `Engines.Basic`)

### Step 6a - Breakers report state and facts
- Files: `Common/CallGuards/ICircuitBreaker.cs`, `HaltInfo.cs`, the three breakers in `Engines.Core.Workspace`,
  `Server.Advanced/Response/GuardStages.cs`, `Response/StampStages.cs` (it computes and passes `resetMutationBreakerActive`),
  test fake in `Tests/OperationBlobWriterTests.cs`; tests `HaltInfoTests`, `CallableToolHintTests`.
- Depends on: 3
- Effect: behaviour-changing.
- Change: `ICircuitBreaker : IHasFacts`; state messages name no tool; the `StateMessage(Func<string,bool>)` overload goes;
  `HaltInfo` gains `Facts` and loses the `resetMutationBreakerActive` parameter (the renderer's callable check replaces it);
  `ThrowIfOpen` sets `Facts = breaker.Facts` on `MutationBreakerOpenException`, so the refusal itself keeps the reset call;
  `GuardStages` builds an `OperationBlockedException` with today's code and the facts and returns it through
  `CallToolFailureHandler.ToFailureResult`. `BatchResultSummary.Directive` keeps the block reason with a `// TODO:`.
- Done when: `Build` 0 errors; T8 passes.
- Defaults: a block reason stays in the message whether or not the call renders.
- Effort: M
- Done: 4efed2f1d (one commit with step 9b: both lower `docs/known-long-message-pins.txt`)

### Step 6b - Halt rendering and status
- Files: `Server.Advanced` `BreakerFilters`, `HaltStamp`, `Response/StampStages.cs` (halt stamp),
  `PersistentWorkspaceManager.cs` (unrecoverable refusal ~:2083), `Server.Advanced/ServerControl/ServerStatusTools.cs`.
- Depends on: 6a
- Effect: behaviour-changing; wire shape unchanged.
- Change: facts render into `sessionHaltRecovery` after the block reason; `McpServerStatusResult` implements `IHasFacts`.
- Done when: `Build` 0 errors; T9, T20 pass.
- Defaults: no envelope key changes; `sessionHaltRecovery` is never empty.
- Effort: S
- Done: 70b16037b (`BreakerFilters` and `HaltStamp` needed no change)

### Step 7 - Typed `ExternalFileDrift` result and ledger text
- Files: `Services.Basic/FileEdits/ExternalFileDriftService.cs`, `ExternalFileDriftResult.cs` (new), `Tools.Basic/AdminTools.cs`,
  `Common` `DriftMessages`, `LedgerMessages`, `LedgerEntryBase.cs`, `WorkspaceBuildTestService.cs` (drift hint),
  `docs/known-untyped-tool-returns.txt`.
- Depends on: 3, 4b
- Effect: behaviour-changing: string result becomes an object; calls move to `hints`.
- Change: `ExternalFileDriftResult : IOperationResult, IHasFacts` with `Operation`, `TrackedFiles`, `ClearedFiles`,
  `UnmatchedNames` (lists of string), `LedgerOperation`, `OpeningChangeId` (string?), `LedgerEntries`
  (`IReadOnlyList<LedgerEntryBase>`, capped as today), `LedgerEntryTotal`, `UnresolvedCount`, `MarkedFixedCount`,
  `AbandonedCount` (int), `LedgerReleased` (bool), `Facts` (`[JsonIgnore]`). `AcknowledgeDrift` and `Ledger` return it.
  `LedgerEntryBase` gets `[JsonDerivedType(typeof(CallSiteLedgerEntry))]`; `CallSiteStatus` a string enum converter. Refusals
  stay thrown with `DriftHint`, `LedgerHint` or `RetryInputsHint`. The build drift hint is appended to the existing
  `BuildResult.Facts` assignment (~:406).
  `NEW-DTO: ExternalFileDriftResult (Result, Services.Basic.FileEdits)`; `Evaluated: LoadSolutionResult - message only;
  WorkspaceHealthReport - health fields, no drift or ledger lists.` `Wire impact: new tool output fields.`
- Done when: `Build` 0 errors; T10, T11 pass; `LedgerMessages` names no tool.
- Defaults: no summary sentence field unless a fact has no typed home; the tool description is not changed.
- Effort: M
- Done: 6899795da (a `Caveat` field carries the two ledger warnings, which have no typed home; `LedgerMessages` was deleted)

### Step 8a - Load and solution path
- Files: `Engines.Core.Workspace/SolutionPathResolver.cs`, `PersistentWorkspaceManager.cs` (resolver callers ~:395, :408, :781),
  `Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs`,
  `LoadSolutionResult.cs`, `Common/EditApplication/WriteRefusal.cs`.
- Depends on: 2, 3, 4a, 5
- Effect: behaviour-changing.
- Change: the resolver loses its callable check and its miss carries `SolutionSearchHint` (its base directory, else the current
  directory); `LoadSolutionResult` implements
  `IHasFacts` (`SolutionItemsHint`, `ProjectDocListHint`); reload advice uses `WorkspaceReloadHint` with the path. Exceptions:
  delete the listing catch (~:119); the load catch (~:819) becomes `OperationBlockedException(FailureCode.Exception, ...)`;
  ~:907 uses a new `WriteRefusal.ToException` (`EditRefusedException` with code, detail and facts).
- Done when: `Build` 0 errors; T12, T23, T27 pass.
- Defaults: `ChangeSignature` only after the body uses are deleted.
- Effort: M
- Done: 0157d6a0c (one commit with step 8b: both lower the same baselines. The missing-`baseRepoDir` refusal was converted too;
  a bad `timeoutSeconds` retries with `RetryInputsHint`, not a forced reload)

### Step 8b - Health
- Files: `Services.Basic/ProjectAdmin/WorkspaceHealthMiscService.cs`, `Common/WorkspaceManagement/WorkspaceHealthReport.cs`.
- Depends on: 5
- Effect: behaviour-changing: reload advice now renders `forceReload: true` with the path.
- Change: unknown rule names throw `InvalidArgumentException`; both messages that send the caller to the rule list (the
  unknown-rule `AnalyzerRules` call ~:89 and "Use action=list" ~:103) become a `RetryInputsHint` setting `action: list`. Reload
  advice becomes `WorkspaceReloadHint`.
- Done when: `Build` 0 errors; T26 passes.
- Defaults: none.
- Effort: S
- Done: 0157d6a0c (the "names is required" message keeps its "Use action=list" sentence, a parameter, not a call)

### Step 9a - Git errors
- Files: `Services.Basic/GitOps/GitResultErrors.cs`, `GitService.cs` (~:98, :212), `GitRemoteService.cs` (~:69, :123),
  `GitFailedException` (new, `Common/ErrorVocabulary`), `ToolErrorDetail.ToResultError` (detail hook).
- Depends on: 2
- Effect: text-neutral.
- Change: the four pass-ons and `RootNotFound` throw `GitFailedException : OperationBlockedException`, keeping code,
  `errorData.detail` and facts.
- Done when: `Build` 0 errors; T13 passes; `ExceptionFamilyShapeTests` passes.
- Defaults: if the kind refuses a Git code, derive from `SentinelException` and add the type to `DirectChildNames` in
  `ExceptionFamilyShapeTests`.
- Effort: S
- Done: 7e14171da

### Step 9b - Docs
- Files: `Services.Basic/Docs/DocumentationService.cs`, `DocReadResult.cs`, `DocWriteResult.cs`, `DocListResult.cs`.
- Depends on: 3, 5
- Effect: behaviour-changing.
- Change: the three results implement `IHasFacts` with `[JsonIgnore] Facts`, so `Fold` keeps them; not-loaded uses the fact;
  "did you mean" uses `RetryInputsHint`; the list call becomes `ProjectDocListHint`. At ~:538 map code to
  family: NotFound `NotFoundException`, Ambiguous `AmbiguousTargetException`, InvalidArgument `InvalidArgumentException`,
  SolutionNotLoaded `SolutionNotLoadedException`, EolChangeRefused and WriteFailed `EditRefusedException`, others
  `OperationBlockedException`, each with the code and facts.
- Done when: `Build` 0 errors; T14, T21 pass.
- Defaults: if `ErrorPolicyKindRatchetTests` wants a missing-target kind, use the document kind.
- Effort: S
- Done: 4efed2f1d

### Step 9c - Build, test and launcher
- Files: `Services.Basic/BuildTest/WorkspaceBuildTestService.cs`, `Engines.BuildTest/TestInstanceLauncher.cs`, `TestRunEngine.cs`
  (~:200), `BuildGate.cs` (~:59), `Services.Basic/GitOps/GitRemoteService.cs` (~:110, the caller of `GitEngine.StashAsync`),
  `Rendering/GitHintRenderer.cs`, `TestRunHintRenderer`.
- Depends on: 3, 7
- Effect: behaviour-changing.
- Change: rerun-first-failure uses `TestRunHintKey.RerunFirstFailure`; unrestored project uses `WorkspaceReloadHint`; unknown
  `repoPath` uses `GitHintKey.ListWorktrees` and loses its callable check. `StashChangedDisk` stops rendering `LoadSolution`; the
  service adds `WorkspaceReloadHint` with the loaded path. Launcher ~:235 drops "and serves only McpServerStatus"; the
  JSON-RPC example (~:784) stays. The `TestRunEngine` self-naming message is reworded without the name;
  `BuildGate.DescribeBusy` keeps saying which operation holds the gate, in plain words ("full build", "test run").
- Done when: `Build` 0 errors; T22 passes.
- Defaults: none.
- Effort: S
- Done: 543e7dbc2 (`StashChangedDisk` is a `Pending` row in `hint_gaps.md`, the service's reload fact carries its call;
  `StashCountMismatch` gets the reload call the same way, as its old one lacked `solutionPath`)

### Step 10a - Candidate rows render above Common
- Files: `Common/ToolErrorDetail.cs`, `Common/ToolResultMarshaller.cs`, `Common/SentinelCallToolResult.cs`,
  `Rendering/RenderingResultMarshaller.cs`, `Server.Advanced/CallToolFailureHandler.cs`.
- Depends on: 2, 5, 6b
- Effect: behaviour-changing for direct service callers (rows arrive raw) and for returned refusals in marshaller-off mode.
- Change: add `object WithStructuredDetail(IReadOnlyList<object> detail)` to `IErrorItemsEnvelope`; `Common` stops calling
  `CandidateCallRenderer`; the failure handler (every mode) and the marshaller fill raw `AmbiguousCandidate` rows, with or without
  facts; the marshaller adds the selection note. Marshaller registration is unchanged.
- Done when: `Build` 0 errors; T15, T16, T17 pass.
- Defaults: `Tools.Experimental` paths that bypass both keep raw rows with a `// TODO:`.
- Effort: M
- Done: 2ca0808ad (`IErrorItemsEnvelope` also got an unserialized `StructuredDetail` getter; new `Rendering/CandidateRowRendering.cs`;
  no path bypasses both renderers, so no Experimental `// TODO:`)

### Step 10b - Move the renderer
- Files: `Common/Resolution/CandidateCallRenderer.cs` -> `Rendering/CandidateCallRenderer.cs`, `Rendering/CallBuilder.cs`,
  `RetryTargetHintRenderer.cs`, the test project reference.
- Depends on: 10a
- Effect: text-neutral.
- Change: add `using RoslynSentinel.Common.Utilities;`, delete the unused `RenderHiddenFamilyNote` (log in
  `reference_removed_code.md`), then `MoveFile(namespaceHandling: update, addProjectReferences: true)`.
- Done when: `Build` 0 errors.
- Defaults: `TargetNameParameters` moves with the file.
- Effort: S
- Done: 7502e7d7e

### Fix-up - Lost retry calls and render-route tests (added 2026-12-19, after 10b)
- Restored the `ApplyDiff` diff-format `ReadFile` hint and the Advanced batch re-read call; `ConvertSwitch` reports a fact;
  removed the unused `WorkspaceTools._activeToolSurface` field (its constructor parameter is still used).
- Render-route tests: `RefusalRetryCallRenderingTests`, `FileToolHintRenderingTests`, `ServiceHintRenderingTests`. They found
  and fixed: `ReplaceSnippet`/`ReplaceRange` success findings rendered nothing, the `ProjectDoc` trailers hint lacked
  `docType`, the zero-project `Build` refusal rendered `LoadSolution` without `solutionPath`.
- Done: 0a15a21af, bf0a7db52, 71349fc45

### Step 11 - Close-out
- Files: `Common/Lookup/SymbolValidator.cs` (delete with `DeleteFile`), the ratchet baselines,
  `reference_removed_code.md`, `reference_architecture_map.md`, the carrier finding, the roadmap area table (area 5 loses the two
  ProjectAdmin files).
- Depends on: all above
- Effect: text-neutral.
- Change: add a `// TODO:` and an INBOX line at `ToolArgumentValidator` (~:467), which renders `ListWorkspaceSolutions()` without
  its required `workspacePath`; verify no `ToolCallHint` use or callable check is left in the members named by steps 4a-10b
  (`WorkspaceFileEditService`, `WholeFileWriteService` and `WorkspaceBuildTestService` are only partly converted: their edit
  validation text is area 2). Lower baselines; update docs.
- Done when: T18 passes; `Build` 0 errors.
- Defaults: a leftover site outside those members is listed, not converted.
- Effort: S
- Done: 87f2c1672 (leftover tool names and callable checks listed in the run report; none converted. Plan-close test runs
  passed at this commit; closing the plan is left to the main session)

## Tests

In-process only; no test runs another process. Asserts are on fact types, keys, call arguments and error codes, not text.
Fixture "fake" is `FakeWorkspaceManager` or plain objects; "updated" tests keep their fixtures.

| Id | Test (project) | Layer, fixture | Behaviour and pass criterion |
|---|---|---|---|
| T1 | `FactCarrierTests.ToResultError_CopiesFacts` (Tests.Common) | common, objects | exception facts reach `ResultError.Facts` |
| T2 | `FactCarrierTests.OtherDataFact_RendersAsHint` (Tests.Server) | server, objects | a finding's fact becomes one hint; no new JSON key |
| T3 | `FactRendererCoverageTests`, `FullSurfaceHintTests`, `SharedFactSurfaceTests` | server, reflection | every new fact and key renders or is baselined |
| T4 | `WriteRefusalTests` (updated, Tests.Common) | common, fake | stale-read refusal carries `ReadTargetHint` with the file |
| T5 | `FoldPendingGuardTests`, `StaleReadWriteToolsTests` (updated) | engine, existing | findings carry the reload and re-read facts |
| T6 | `ScopedOperationLedgerRefusalTests` (updated) | service, existing | ledger refusals carry `LedgerHint` |
| T7 | `SolutionNotLoadedFactTests` (Tests.Common) | common, objects | not loaded, wait timeout and cancelled each give their key |
| T8 | `OrientationBreakerTests`, `UnrecoverableBreakerTests`, mutation `ThrowIfOpen` test (updated) | engine, existing | halted states and the refusal exception give facts and name no tool |
| T9 | `HaltStampFilterTests` (updated, Tests.Server) | server, existing | recovery carries the call when callable, the reason always |
| T10 | `ExternalFileDriftServiceTests`, `ExternalFileDriftMissTests` (updated) | service, existing | typed fields and facts per operation |
| T11 | `ExternalFileDriftResultWireTests.LedgerEntries_KeepDerivedFields` (Tests.Server) | server, objects | entry JSON has `brokenExpression` and a string status |
| T12 | `LoadSolutionFactTests` (Tests.Services.Basic) | service, fake | reload hint carries `solutionPath` |
| T13 | `GitResultErrorsTests` (updated) | service, objects | code and detail survive |
| T14 | `ProjectDocMissTests` (updated) | tool, existing | miss carries retry and list facts |
| T15 | `CandidateRowRenderingTests.Thrown_RowsHaveCalls` (Tests.Server) | server, objects | rows have `Call` |
| T16 | `CandidateRowRenderingTests.Returned_RowsHaveCalls` (Tests.Server) | server, objects | a returned refusal's rows have `Call` |
| T17 | `CandidateRowRenderingTests.MarshallerOff_ThrownRowsHaveCalls` (Tests.Server) | server, objects | thrown rows have `Call` with the marshaller off |
| T18 | `ServiceToolNameRatchetTests`, `ResultErrorExceptionRatchetTests`, `LayeringRatchetTests` | ratchet, source | baselines only shrink |
| T19 | `WorkspaceStaleStampFilterTests` (updated) | server, existing | stamp present when the path is null or the call is not callable |
| T20 | `HaltStampFilterTests.Status_BreakerFacts_Render` (Tests.Server) | server, objects | `McpServerStatus` of a tripped breaker has the hint |
| T21 | `DocumentationResultMappingTests.WriteNotLoaded_KeepsFact` (updated) | service, fake | a folded write refusal keeps its fact |
| T22 | `BuildUnrestoredProjectFindingTests` (updated), `GitHintRendererTests` | service and server, existing | reload fact carries the path; worktree key renders |
| T23 | `SolutionPathMissTests` (updated) | engine, existing | a miss carries `SolutionSearchHint` |
| T24 | `SolutionCandidateFinderTests` (Tests.Common) | engine, temp directory | order, cap 3, depth, skipped folders, no drive root |
| T25 | `SolutionNotLoadedHintRendererTests` (Tests.Server) | server, fake source | a `LoadSolution` call per candidate; path-less hint when none |
| T26 | `WorkspaceHealthFactTests` (Tests.Services.Basic) | service, fake | unknown rule gives the `action: list` retry; reload hint has the path |
| T27 | `LoadSolutionFactTests.FailuresMapToFamily` (Tests.Services.Basic) | service, fake | load failure and write refusal give their exception types and facts |

Also updated where they pin old text or signatures: `SolutionNotLoadedMessageTests`, `ConvertedToolHintTests`,
`CallableToolHintTests`, `CallToolFailureFilterTests`, `HaltInfoTests`, `ReadFileTests`, `GetLargeResultTests`,
`DriftMessagesTests`, `WorkspaceStaleRefusalTests`, `ResponseTransportTests`, `AdminToolsTests`, `AdminToolsLedgerTests`,
`WorkspaceUnrestoredProjectHintTests`, `LoadSolutionForceReloadRestoreTests`, `FailureMessageNextStepTests`,
`SolutionPathResolverTests`, `WorkspaceLookupMissTests`, `TestInstanceLauncherTests` (~:296, :329), `DocumentationToolsTests`, `DocumentationPinTests`,
`CandidateCallRendererTests`, `SelectionNoteTests`, `ToolErrorDetailTests`, `GetMethodSourceTests`, and the `Stale.*`, `Halt.*`,
`Orient.*` and `Mutation.*` wire goldens.

No measurement or eval; no schema or description change, so no budget delta.

## Out of scope

- Phase 5 areas 2 to 8 (`WriteToolAdviceHelper` is area 2), class splits, the `Engines.Basic` references.
- Server-layer text that Phase 6 moves (`ToolLoopLatch`, `LargeResultHints`, `LaunchBuildMarker`, `AppliedChangeSummary`).
- A `BlockReason` fact (TODO.md "Ratchet: every refusal names a verified retry or a block reason").

## Risks and open decisions

- Test pin lists come from partly paged searches; a slice that finds more updates them.
- `new ResultError(code, message)` rebuilds drop facts; T4, T9 and T16 go through the wire to catch it.
- Open for the owner (2026-12-19): converted services still prefix messages with their own tool name (`LoadSolution: ...`,
  `ProjectDoc failed`, `AnalyzerRules: ...`, `MoveMember` finding source). They suggest no call. Recommendation: accept them
  under "never name a tool", as the `// hint-ok:` comments already do.

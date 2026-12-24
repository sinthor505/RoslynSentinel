# Plan: Shared text builders report typed facts; Rendering writes their next steps

**Status:** IMPLEMENTED 2026-12-16. Steps 1-42 done (D: 41 6bde8866b + 7483b0b52, 42 e5e5bf7a1; closing commit carries `Closes: plan_shared_text_builders_typed_facts`). Earlier: (A: 7a18f40a1, 61fa66995, 7363c272b, c57da18d7, 7a6281ef0, 73d6430af, 959c3d21d; B: see "Group B done"; C: 20 8c0c8675b, 21 d53027596, 22 83a312d23, 23 b449a27c8, 24 98d8e9dac, 25 be5261d41, 26 a70c9e7e6 + 7adba0189, 27 4dee25266, 28 9053bd409, 29 d74ce7773, 30 5374917a8, 31 62a922bb5, 32 6891c0831, 33 7544813e0, 34 3a0bd626f, 35 3b6e0ab78, 36 6af955656 + f30b1e85d, 37 5b2f14d5d, 38 489e10555 + 9f1e0c976 + 1cde4f3c2 + 6bb733e59 (baselines b539fe058), 39 5f4a1973b, 40 d64fb489..e6a7362a). The file-not-found, declaration-not-found and snippet builders report typed facts, carried on
every path, and `RoslynSentinel.Rendering` writes their next steps.

**Part of:** [roadmap: layering and project splits](../plan_roadmap_layering_and_project_splits.md), Phase 5, first plan (shared text builders).

**Measured 2026-12-14:** measured refusal sizes and recovery for the snippet and candidate-row builders this plan touches: [finding_ambiguous_refusals_in_practice_and_widening_coverage](../../findings/closed/finding_ambiguous_refusals_in_practice_and_widening_coverage.md).

## Problem

The shared not-found builders sit below the tool layer but name MCP tools and take a callable check: `FileNotFoundMessage`
(through `DocumentLookupResult`), `DeclarationNotFoundDetail` and `SnippetErrorFormatter`. Target layering (roadmap,
2026-11-26): engines report typed facts; only the tool layer names tools.

It worked when no builder names a tool or acts on a callable check, and callers still get the same error code, diagnosis facts
and next steps (next steps now in `hints`).

## Decision

All dated 2026-12-14, owner unless stated. Numbers are the design session's question labels.

- Q1: builders only. Out: ready retry calls, resolution trace, silent-empty lookups, throw-helpers redesign,
  `SolutionNotLoadedMessage` (Q6).
- Q2 and the roadmap's "wording and wire changes" entry: same information, wording free.
- Q3: next-step sentences move from `message` to `hints`.
- Q4: convert all 72 `DeclarationNotFoundDetail` sites.
- Q5 (revised): only sentences that name a tool move. Snippet candidate lines and parameter advice stay. This drops Q22 and
  Q26-Q29.
- Q7: one plan.
- Q9, Q20: facts are carried on every Basic, Advanced and Experimental path, including the string-only ones.
- Q19: explicit factory, edited by hand. Owner-approved exception to the tool-gap rule.
- Q21: migration flags written into source (`AsyncBatchEngine.cs:772`, `AsyncifyService.cs:3020,3036`) keep the diagnosis and
  lose the next step; `// TODO:`.
- Q24: copy facts path by path, one test per path; a typed per-item failure carrier is a follow-up (TODO.md:79).
- Q25: this plan goes before the `lineBefore`/`lineAfter` removal (TODO.md:32).
- Q18: test table below.
- Implementer defaults (design session and readiness review 1):
  - Order is contract, then carriers (copy `Facts`, text-neutral), then emission. No step removes a next step before its
    path can carry the fact.
  - The new factory is a new class in `Engines.Core`, so no tool name enters that project.
  - `includeOutlineCall` is kept (`BasicRefactoringEngine.cs:1080,1122,1543` pass false; their leads name the calls
    themselves). Those leads are advice outside the builders: unchanged, `// TODO:`.
  - `isCallable` parameters stay, ignored, until the cleanup step.
  - A new named record replaces the `(string TypeName, string FilePath)` tuple on the new `Compose` member.
  - Advice outside the builders stays, `// TODO:` (`BasicRefactoringEngine.cs:877`, `ImpactAnalyzer.cs:43,63`,
    `MemberEditEngine.cs:164`, `MsToolAugmentEngine.cs:1555`, `WorkspaceFileEditService.cs:2036`, the other tool-naming texts in
    `MemberRefactoringNotFound.cs`, the no-solution `LoadSolution` text in the two Advanced services).
  - `ClassifyUpliftSkipReason` results must not change. No model-eval run. Existing formatter TODOs stay.

- Readiness (plan-design): independent review clean at 754b4f128.
- 2026-12-15 anchor re-check at 8f88d52ae (owner, implement-plan): no step done, no premise broken; counts hold (72 `DeclarationNotFoundDetail`
  lines, 5 `Build` callers). Corrections: Step 9 `BatchEditFailure` is now `Common/EditApplication/BatchEditFailure.cs` (with `ToolBatchEditException`,
  namespace `RoslynSentinel.Common.EditApplication`), not `ToolException.cs :341`. Other exception types stay in `Common.ErrorVocabulary`;
  `IEngineHint`/`IHasFacts` stay in `Common.EngineHints`. Line anchors drifted: `BasicRefactoringEngine` +20/+26 (Step 34 sites now :511, :783,
  :1100, :1142, :1299, :1300, :1380, :1522, :1563, :1881; Step 13 `TryResolve` :820, :886), `SyntaxTargetResolver.ComposeFailure` :1100-1122,
  `WorkspaceFileEditService` +15/+17 (Step 20 `Describe` :2117), `CoreRefactoringService` error site :371, `CodeGenerationEngine` :1064, :1253,
  `AdvancedStructuralEngine` :811 and :2213, `MsToolAugmentEngine` file-miss :1991, `RefactoringStructuralService` `AddEngineFailures` :174-188.
  Step 13: the `BasicRefactoringEngine` :820 site is in an `[Obsolete RSDEAD001]` method with no production caller: convert it anyway (cheap), no test.
  Step 21: `WholeFileWriteService.DeleteFileMissTextAsync` (:210-255) names DeleteFile and Search through `ToolCallHint`: advice outside the
  builders, left as is, `// TODO:`. Member names are the anchors; re-read before each edit. `Search` failed in the review subagent (classifier hook):
  the `DeclarationMessage` caller count and `ToolCallHint` uses in `SnippetErrorFormatter` outside :164-169 are unverified.

**Simplest alternative (checklist item 7):** move the next step only on thrown paths and drop it on string-only paths. Rejected
by the owner (Q9, Q20). Typed per-item errors in batch results would remove the carriers but change the wire.

## Contract

- `RoslynSentinel.Common.NotFound`, `Common/NotFound/FileNotFoundHint.cs` (new):
  `enum FileNotFoundHintKey { IsDirectory, OutsideSolution, MovedByServer, Candidate, NoSimilarName }`;
  `sealed record FileNotFoundHint(FileNotFoundHintKey Key, string? Path = null) : IEngineHint`;
  `sealed record FileNotFoundText(string Message, IReadOnlyList<IEngineHint> Facts)`;
  `sealed record DeclaringTypeFile(string TypeName, string FilePath)` with
  `static IReadOnlyList<DeclaringTypeFile>? From(IReadOnlyList<(string TypeName, string FilePath)>? tuples)`, the one place the
  lookup's tuples are converted. `FileNotFoundMessage.Compose` and `DocumentLookupResult.DescribeWithFacts` both return
  `FileNotFoundText`.
- `RoslynSentinel.Engines.Core.NotFound`, `Engines.Core/NotFound/DeclarationNotFound.cs` (new):
  `enum DeclarationNotFoundHintKey { NoSimilarName, NoneDeclared }`;
  `sealed record DeclarationNotFoundHint(DeclarationNotFoundHintKey Key, string FilePath) : IEngineHint`;
  `sealed record DeclarationNotFoundText(string Message, IReadOnlyList<IEngineHint> Facts)`;
  `static class DeclarationNotFound`:
  `Describe(string kindLabel, string paramName, string wanted, IEnumerable<string> declaredNames, string filePath, bool includeOutlineCall = true)`,
  `DescribeNoneDeclared(string kindLabel, string filePath)` (both return `DeclarationNotFoundText`),
  `NotFound(string lead, string kindLabel, string paramName, string wanted, IEnumerable<string> declaredNames, string filePath, string? missingTargetKind = null, string? missingTargetName = null, bool includeOutlineCall = true)`,
  `NoneDeclared(string lead, string kindLabel, string filePath, string? missingTargetKind = null, string? missingTargetName = null)`
  (both return `ToolNotFoundException`, message `lead.TrimEnd() + " " + text`, `Facts` set).
- `RoslynSentinel.Engines.Core.SnippetMatching`, `SnippetHint.cs` (new):
  `enum SnippetHintKey { EditContentNoMatch, CandidateTruncated }`; `sealed record SnippetHint(SnippetHintKey Key) : IEngineHint`.
- `MemberRefactoringNotFound` new members: `DeclarationDetail(...)` and `BatchDetail(...)`, parameters exactly as
  `DeclarationMessage` (:192) and `BatchMessage` (:207), returning `DeclarationNotFoundText`.
- `RoslynSentinel.Tools.Basic` (new): `ReadFileCallArgs.FilePath(string)`, `GetFileOutlineCallArgs.FilePath(string)`,
  `MemberCallArgs.Operation(MemberAction)`; shape of `LoadSolutionCallArgs.cs`.
- `RoslynSentinel.Rendering` (new): `FileNotFoundHintRenderer`, `DeclarationNotFoundHintRenderer`, `SnippetHintRenderer`;
  shape of `ThreadSafetyHintRenderer.cs`; each sentence a `public const string`. Registration is by reflection.

| Fact | Hint (`CallBuilder.Call`) |
|---|---|
| `IsDirectory`, `NoSimilarName` | `ListSolutionItems(kind: all)`; `NoSimilarName` says a file not in that list does not exist |
| `OutsideSolution` (Path = load target) | `LoadSolution(solutionPath)`; says it replaces the loaded solution |
| `MovedByServer`, `Candidate` (Path = file) | `ReadFile(filePath)`, one hint per candidate |
| `DeclarationNotFoundHint` (both keys) | `GetFileOutline(filePath)` |
| `EditContentNoMatch` | `Member(replace)` and `Member(remove)` |
| `CandidateTruncated` | `ReadFile` with no arguments |

NEW-DTO: `FileNotFoundText`, `DeclarationNotFoundText` - a message and its facts returned together from a builder; no existing
type pairs them (`ResultError` carries an error code, `ToolException` is a throw). `DeclaringTypeFile` replaces a tuple on the
new member. The three hint records follow `ThreadSafetyHint`.

## Execution rules

Run mode: Batched - over 40 slices.

- Baseline: 0 test failures at the start commit (record it in the tracker); warnings against `docs/known-build-warnings.*.txt`.
- Overlap: other sessions share this tree; re-read each anchor before editing (line numbers are from 2026-12-14, re-checked 2026-12-15
  in the Decision section). Session c16bc2b6 (overnight TODO run) has finished (through 5d4a2bfe9). The Search-error-messages session's
  work is committed (ae1847707, 8f88d52ae); only its test files are dirty (`SearchModeTests.cs`, `SearchRetryProbeTests.cs`): leave them. The
  DRAFT `plan_central_engine_throw_and_lookup_helpers.md` targets the same sites; this plan goes first and that one is redesigned
  later.
- Tests after group C: the dispatcher runs the whole `Tests`, `Tests.Server`, `Tests.Tools.Basic`, `Tests.Tools.Advanced`,
  `Tests.Services.Basic`, `Tests.Services.Advanced`, `Tests.Engines.Basic`, `Tests.Engines.Advanced` and `Tests.Asyncify`
  projects, one at a time, because
  the named test lists are not proven complete. A failure on a builder sentence is repointed like the listed ones.
- Expected red: `FactRendererCoverageTests` from Step 1a to Step 3; `LayeringRatchetTests` from Step 41 to Step 42.
- Every step ends with `Build` 0 errors. Implementers never run tests; the dispatcher runs the named tests after each group.
- In group C, old sentence assertions fail until that area's test step. That is expected.
- Limits (implementer lane): 3 files, 15 edits, 1 acceptance. `test-writer` steps have no tier limit.
- CS0618 warnings from the staged `[Obsolete]` members are expected.
- Common Defaults: ties go to the lower-risk option; a message keeps every diagnosis fact and loses only the tool-call
  sentence; unspecified behaviour is a RESCOPE.
- A carrier copy is `{ Facts = x.Facts }` from a `ToolException`, or `(ex as IHasFacts)?.Facts ?? []` when the catch type is
  `Exception`. A new DTO member is `[JsonIgnore] public IReadOnlyList<IEngineHint> Facts { get; init; } = [];`.

Lanes: `implementer` unless a step says otherwise. Effect is stated per group; Defaults are the Common ones unless a step adds
to them.

Pairs: 8, 9, 10, 11, 12 with 14, 15, 16, 18; then 13 (after 11, 12), 17 (after 10), 19 (after 10, 15, 18). Factory steps 27 and
29-33 pair with each other; 28 runs after 27.

| Steps | Files per slice | Edits per slice | Projects | Lane |
|---|---|---|---|---|
| 1a, 2, 3 | 3 | 3 | 1-2 | implementer |
| 1b | 1 | 3 | 1 | implementer |
| 5, 6 | 1-2 | 2-5 | 1 | implementer |
| 7a, 7b, 8-15, 17 | 1-3 | 2-8 | 1-3 | implementer |
| 16, 18 | 2-3 | 8-14 | 2 | implementer-senior |
| 19a, 19b | 1 | 6, 10 | 1 | implementer-senior |
| 20-25 | 1-3 | 2-8 | 1-2 | implementer |
| 27-34 | 1-3 | 6-14 | 1 | implementer |
| 35, 36a, 36b, 37 | 1-3 | 3-10 | 1-2 | implementer |
| 39 | 1 | 10 | 1 | implementer-senior |
| 41 | deletions across the tree | - | all | implementer-senior |
| 42 | 3 docs | 3 | - | implementer |
| 4, 26, 38, 40 | tests | - | tests | test-writer |

## Steps

### Group A - contract (text-neutral)

**Step 1 - Fact records, factory, kind ratchet.** [S] Depends: none. 3 new files (`FileNotFoundHint.cs`,
`DeclarationNotFound.cs`, `SnippetHint.cs`) plus `Tests.Engines.Basic/ErrorPolicyKindRatchetTests.cs`; 2 slices: 1a the three
files, 1b the test. `DeclarationNotFound` copies `Engines.Basic/DeclarationNotFoundDetail.cs:18-45` without `ToolCallHint`.
Near names: same sentence, no fact. No near name: "No {kindLabel} declared in '{filePath}' has a similar name to '{wanted}'. "
+ `SpeculativeAdvice.Resolve("'{wanted}' is not declared in that file, so it does not exist there.")`, fact `NoSimilarName`
unless `includeOutlineCall` is false. None declared: "No {kindLabel} is declared in '{filePath}'.", fact `NoneDeclared`. 1b: the
scan's `IsFactoryCall` (near :105) hard-codes the `FactoryType` constant (:27); generalise it so it also counts
`DeclarationNotFound.NotFound` (kind = argument 6, `missingTargetKind`) and `NoneDeclared` (argument 3); floor 189 unchanged.
Done: `Build` 0 errors. - Done: 7a18f40a1 (1a), 7a6281ef0 (1b)

**Step 2 - CallArgs.** [S] Depends: none. `Tools.Basic/ReadFileCallArgs.cs`, `GetFileOutlineCallArgs.cs`,
`MemberCallArgs.cs` (new). Argument names `filePath`, `filePath`, `operation`; string or enum inputs only. Done: `Build` 0 errors. - Done: 61fa66995 (`MemberAction` is in `RoslynSentinel.Common`, `Common/ToolEnums.cs`)

**Step 3 - Renderers.** [S] Depends: 1a, 2. Three new files in `Rendering/`, per the table; a hint whose tool is not callable is
omitted. Done: `Build` 0 errors; dispatcher runs `FactRendererCoverageTests`, `CallArgsCatalogTests`. - Done: c57da18d7 (both green)

**Step 4 - Renderer tests (T1).** [S] `test-writer`. Depends: 3. Three new fixtures in `Tests.Server`. Effect: tests only.
Done: they pass. - Done: 959c3d21d (21 tests; gap: the `Member` replace/remove pair cannot be tested for per-tool callability, `RenderContext` checks by tool name only)

**Step 5 - `Compose` beside `Build`.** [S] Depends: 1a. `Common/NotFound/FileNotFoundMessage.cs`,
`Common/Lookup/DocumentLookup.cs`. `Compose` has the parameters of the `Build` overload at :67-73 minus `isCallable`, with
`IReadOnlyList<DeclaringTypeFile>?` for the tuple list; same branches, no `ToolCallHint`, one `FileNotFoundHint` where `Build`
wrote a call (project/solution-file and current-workspace no-candidates branches have none); candidate lines are "  - {path}".
Add `DocumentLookupResult.DescribeWithFacts()` (empty facts for the ambiguous text), converting tuples with
`DeclaringTypeFile.From` (created in Step 1a). Mark the `FileCandidate` overload of `Build` `[Obsolete]` (the string-list one
already is). Done: `Build` 0 errors. - Done: 73d6430af

**Step 6 - Wrapper detail members.** [S] Depends: 1a. `Engines.Basic/MemberRefactoringNotFound.cs`: add `DeclarationDetail`
and `BatchDetail` built on `DeclarationNotFound`; no caller changes. Done: `Build` 0 errors. - Done: 7363c272b

### Group B - carriers (text-neutral: the copied lists are empty until group C)

All depend on 1a. Each: `Build` 0 errors.

**Group B done 2026-12-15:** 7a f4d8d2128; 7b aadbcd7cd; 8 16b51a1e0; 9 1f3c47924 + 67bb6c42b (split: engine half, service half); 10 918577e88; 11 3aedcebb1; 12 ae38cf56d; 13 ecb695a99; 14 0e32ed85e; 15 012413412; 16 e61b68b86; 17 3f2433df6; 18 fe2b3f608; 19 a08f99cbb (19a) + 1d799a0dd (19b). `AsyncBatchEngine` never builds a `BatchResultSummary` (`AsyncifyService` does), so the summary wiring Step 18 names landed in Step 19. Q21 `// TODO:` markers: `AsyncBatchEngine.cs:794`, `AsyncifyService.cs:2996`, `:3038`. Also: `FlagPhase` drops facts (`MigrationEnvelope.cs`), `ExtractLocalVariableAsync` lead still names `GetFileOutline` (both in INBOX).

| Step | Files | Change | Effort |
|---|---|---|---|
| 7a | `Engines.Core/Resolution/SyntaxTargetResolver.cs` (`ComposeFailure` :1077-1098), `Engines.Basic/UsageTargetResolver.cs` (:210, :354), `Engines.Basic/SemanticRefactoringEngine.cs` (:74) | copy `Facts` on re-throw | S |
| 7b | `Engines.Basic/SignatureEditEngine.cs` (:508, :587), `Engines.Basic/SymbolNavigationEngine.cs` (:2662) | copy `Facts` on re-throw | S |
| 8 | `Services.Basic/FileEdits/WorkspaceFileEditService.cs` (:1611, :1616, :2146, :2224) | copy on re-throw; a `List<IEngineHint>` beside `perEditErrors`, distinct, set on the `ResultError` | S |
| 9 | `Common/EditApplication/BatchEditFailure.cs` (`BatchEditFailure`), `Engines.Basic/DeclarationModifierEngine.cs` (the `ex` catches in the three batches), `Services.Basic/Refactoring/RefactoringStructuralService.cs` (:338, :483, :591) | member on `BatchEditFailure`; `AddEngineFailures` gathers a distinct list onto each `ResultError` | S |
| 10 | `Engines.Basic/MsToolAugmentEngine.cs` (`MsAugmentResult` :22), `Services.Basic/Refactoring/RefactoringExtractionDocsService.cs` (:286), `Tools.Experimental/CodeTransformTools.cs` (:1475) | own `Facts` member; consumers copy it to the `ResultError` | S |
| 11 | `Engines.Basic/BasicRefactoringEngine.cs` (`ChangeSignatureResult` :56), `Services.Basic/Refactoring/CoreRefactoringService.cs` (:397) | member; service copies it | S |
| 12 | `Engines.Basic/UsageTargetResolver.cs` (`UsageTarget` :50), `Engines.Basic/SymbolNavigationEngine.cs` (:1753) | in-process `Facts`; attached at the throw | S |
| 13 | `Engines.Basic/BasicRefactoringEngine.cs` (:800, :877), `Engines.Basic/SymbolNavigationEngine.cs` (`SymbolHoverInfo` :33, :436), `Services.Basic/Navigation/SymbolNavigationService.cs` (`InspectSymbol`) | use the `bool SnippetLookup.TryResolve(..., out SnippetMatchResult)` overload (:50-55) with `SnippetErrorFormatter.Build`, same message, keep its `Facts` | S |
| 14 | `Engines.Advanced/AdvancedStructuralEngine.cs` (:775), `Engines.Advanced/CodeGenerationEngine.cs` (:1034, :1223) | same overload; `Facts` on the thrown exception | S |
| 15 | `Common/Migration/BatchTypes.cs` | `BatchResultSummary` (:70) member; `BridgeAsyncMethodsResult` (:416) and `UpliftCallersResult` (:447) `Facts` forwards `Summary`'s; `AsyncifyLoopResult` (:171) `Facts` gathers its `Iterations` (:194). Dispatcher runs `OperationResultFactsTests`. `// TODO:` at `MigrationEnvelope.cs:71` (`FlagPhase` drops facts) | S |
| 16 (`implementer-senior`) | `Engines.Advanced/CommentingEngine.cs` (`MemberCommentOutcome` :274, catch :350), `Common/Data/CommentingResult.cs`, `Services.Advanced` `CommentingService.cs` (`RunAsync`, :329) | member on both; `RunAsync` gathers distinct outcome facts onto `CommentingResult` | M |
| 17 | `Engines.Basic/MsToolAugmentEngine.cs` (`SwitchConversionAnalysis` :47, `ForeachLinqAnalysis` :67, :273, :324, :847) | both implement `IHasFacts`; catches copy | S |
| 18 (`implementer-senior`) | `Engines.Advanced/AsyncBatchEngine.cs` (`PropagateCtBatchResult` :389, :760, :1567, :1577, :2013, :2053, :2226; `UpliftSkippedInfo` :80), `Engines.Advanced/Migration/BridgeSkippedInfo.cs` | members (plain members: `UpliftSkippedInfo` and `BridgeSkippedInfo` do not implement `IHasFacts`); catches copy; `// TODO:` at :772 (Q21). Depends on 15 | M |
| 19 (`implementer-senior`) | `Services.Advanced/Asyncify/AsyncifyService.cs` (:987, :1128, :1185, :1346, :1502, :1612, :2197, :2270, :2555, :2680, :2834, :3036, :3076, :3333, :3462); two slices split at line 2000 | mappers and catches put facts on the summary that reaches the wire; `AsyncifyRunState` (:2027) gets a facts list for the :2197 failure; `// TODO:` at :3020, :3036 (Q21); skip reasons unchanged. Depends on 10, 15, 18 | M |

### Group C - emission (behaviour-changing: the next step moves to `hints`)

All depend on 3; each names the carriers it needs. Each: `Build` 0 errors.

**Step 20 - File-miss, `WorkspaceFileEditService`.** [S] Depends: 5, 8. `BuildFileNotFoundError` (:699) uses `Compose`; :2100
uses `DescribeWithFacts()` and adds to the facts list.

**Step 21 - File-miss, navigation and delete.** [S] Depends: 5. `WorkspaceReadNavigationService.cs` (:139),
`WholeFileWriteService.cs` (:153): use `Compose`, set `Facts` on the `ResultError`. Read the two argument lists first.

**Step 22 - File-miss, engines.** [S] Depends: 5, 10. `SemanticReplaceEngine.cs` (:1538), `NamedArgumentsEngine.cs` (:173):
set `Facts` from `DescribeWithFacts()` on the existing `ResultError` (not `ToResultError()`, which also records a missing
target). `InventoryEngine.cs` (:39, :64): facts on the thrown exception.

**Step 23 - File-miss, `ReadSourceAsync`.** [S] Depends: 5, 10. `MsToolAugmentEngine.cs` (:1972).

**Step 24 - File-miss, Advanced services.** [S] Depends: 5. `GenerationService.cs` (:74-81, :137-144),
`AdvancedRefactoringService.cs` (`GetFileNotInSolutionError` :53-67 becomes `Task<ResultError?>`; :173, :361, :383 throw
`new ResultErrorException(err)`). The no-solution branch keeps its text, no facts, `// TODO:`.

**Step 25 - Lookup errors.** [S] Depends: 20-24. `Common/Lookup/DocumentLookup.cs`: `GetDocumentOrThrow` and `ToResultError`
use `DescribeWithFacts()` and set `Facts`; `Describe()` returns `DescribeWithFacts().Message`; `isCallable` parameters stay,
ignored. `// TODO:` at `ImpactAnalyzer.cs:43`.

**Step 26 - File-miss tests (T2, T7a).** [M] `test-writer`. Depends: 25. `Tests`: `FileNotFoundMessageTests`,
`FileNotFoundCandidatesTests`, `FileMoveMemoryTests`, `SpeculativeAdviceTests`, `NotFoundInventoryTests`,
`FileNotFoundFactTests` (new). `Tests.Services.Basic`: `CallableToolHintTests`, `CallableToolHintLiveSurfaceTests`,
`FileNotFoundDeclaringTypeTests`. `FileNotFoundConsumerPathTests`, `ErrorPolicyDocumentLookupRouteTests`,
`CodeTransformMissFileClassTests` (:87), `RenameSymbolRenamesFileTests` (:369), `DiscoveryMissTests` (:102). The 37 `Build`
calls move to `Compose`; sentence asserts become fact or hint asserts; callable-check cases move to the renderer tests, so no
test passes `isCallable` afterwards. Includes T7a (one `ReadFile` hint reaches a response).

**Steps 27-33 - Factory sites, Advanced engines.** Depends: 3, and 16-19 for string paths. Recipe: replace
`throw new ToolNotFoundException(<lead> + DeclarationNotFoundDetail.Build(k, p, w, names, f), kind, name)` with
`throw DeclarationNotFound.NotFound(<lead>, k, p, w, names, f, kind, name)` and add `using RoslynSentinel.Engines.Core.NotFound;`
(text after the `Build` call joins the lead). Conditional recipe, for `AdvancedStructuralEngine.cs:2180`,
`InstrumentationEngine.cs:37,118`, `LogicOptimizationEngine.cs:75`: `var detail = <same condition> ? DeclarationNotFound.Describe(...) : null;`
then `throw new ToolNotFoundException(<lead> + (detail is null ? "" : " " + detail.Message), kind, name) { Facts = detail?.Facts ?? [] };`.
Done: `Build` 0 errors and no `DeclarationNotFoundDetail` in the slice's files.

| Step | Files (`Engines.Advanced/`) | Sites | Effort |
|---|---|---|---|
| 27 | `AdvancedStructuralEngine.cs`, lines up to 700 | 8 | S |
| 28 | `AdvancedStructuralEngine.cs`, the rest | 7 | S |
| 29 | `AsyncOptimizationEngine.cs` 10, `DocumentationEngine.cs` 1 | 11 | S |
| 30 | `CodeGenerationEngine.cs` 6, `LogicOptimizationEngine.cs` 6 | 12 | S |
| 31 | `ModernizationEngine.cs` 6, `TestingEngine.cs` 4 | 10 | S |
| 32 | `InstrumentationEngine.cs` 3, `AntiPatternEngine.cs` 2, `ApiGenerationEngine.cs` 2 | 7 | S |
| 33 | `DependencyInjectionEngine.cs` 2, `AdvancedRefactoringEngine.cs` 1, `CodeStyleEngine.cs` 1 | 4 | S |

**Step 34 - Factory sites, `BasicRefactoringEngine`.** [S] Depends: 3. 10 sites: :485, :763 (`NoneDeclared`), :1080, :1122,
:1279, :1280, :1360, :1502, :1543, :1861. :1080, :1122, :1543 pass `includeOutlineCall: false`, keep their leads, `// TODO:`.
:1278-1281: `var detail = ... ? DeclarationNotFound.DescribeNoneDeclared(...) : DeclarationNotFound.Describe(...);` then throw
with `detail.Message` and `Facts`. :1360, :1502, :1861 (interpolation holes): `NotFound` with the text before the hole as lead.

**Step 35 - Wrapper exception builders.** [S] Depends: 6. `MemberRefactoringNotFound.cs`: `Declaration`, `Class`, `Enum`,
`Namespace` use `DeclarationDetail` and set `Facts`; mark `DeclarationMessage` and `BatchMessage` `[Obsolete]`, forwarding
`.Message` of the new members.

**Step 36 - Wrapper callers, thrown.** [S] Depends: 6, 12. Two slices. 36a: `StructuralRefinementEngine.cs` (:60-72),
`SemanticRefactoringEngine.cs` (:225, no production caller). 36b: `SymbolNavigationEngine.cs` (:2529),
`UsageTargetResolver.cs` (:236, :415, into `UsageTarget.Facts`).

**Step 37 - Wrapper callers, results.** [S] Depends: 6, 9, 10, 11. `MsToolAugmentEngine.cs` (:130, :1315, :1541),
`DeclarationModifierEngine.cs` (:318-325, :455-462, :1087-1092, `BatchDetail`), `SignatureEditEngine.cs` (:1339,
`DeclarationNotFound.Describe` into `ChangeSignatureResult.Facts`).

**Step 38 - Declaration tests (T3, T7b).** [M] `test-writer`. Depends: 27-37. `Tests.Engines.Basic`: `DeclarationNotFoundFactoryTests`
(new), `MemberRefactoringNotFoundTests`, `MemberRefactoringTests` (:1623), `MsToolAugmentEncapsulateFieldMissTests`,
`SemanticRefactoringMissAdvancedTests`. `Tests.Tools.Basic`: the `MemberRefactoringMiss*` fixtures,
`StructuralRefinementMissAdvancedTests`. `Tests.Tools.Advanced`: `ExtractInterfaceNotFoundTests`,
`AmbiguousNameTargetToolTests` (:265). `Tests.Server`: `CodeTransformMissFileClassTests`, `CodeTransformMissMethodTypeTests`,
`CodeTransformToolsOutcomeTests` (:243), `SyntaxUpgradeEngineMissTests`, `MsToolAugmentGenerateToStringMissTests`.
`Tests.Asyncify`: `MsToolAugmentExtractMethodMissTests`. Also: `ThreadSafetyEngineMissTests` (:79-80, :109-110),
`SymbolNavigationMissAdvancedTests` (:76), `DiscoveryMissTests` (:144), `SymbolNavigationMissTests` (:92, :143, :190),
`BasicRefactoringNotFoundTests` (:34; the sentence now ends "does not exist there"). Includes T7b (one `GetFileOutline` hint
reaches a response).

**Step 39 - Snippet formatter.** [M] `implementer-senior`. Depends: 3, 7a, 8, 13, 14. `SnippetErrorFormatter.cs`: delete the
`Member` sentence (:163-169) and set `SnippetHint(EditContentNoMatch)` on the exceptions created at :181 and :192 when
`label == "oldContent"`; the truncation line (:951) becomes "({n} more line(s) of this candidate not shown)"; `RenderCandidate`
(:913) and `ListCandidates` (:880) get an `out bool truncated`; when true add `SnippetHint(CandidateTruncated)` at :192, :244,
:321, :353, :375. Signature, flags and parameter advice unchanged; `// TODO: parameter-name advice belongs in Rendering`.
Done: `Build` 0 errors; no `ToolCallHint` in the file.

**Step 40 - Snippet and carrier tests (T4, T7c, T8, T9).** [M] `test-writer`. Depends: 39. `Tests`: `SnippetFactTests` (new),
`SnippetErrorFormatterTests` (:780). Re-record `Tests.Server/Resources/Golden/wire/A.ReplaceSnippet.notFound.txt` with
`ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS`. Includes T7c (one `Member` hint reaches a response). One carrier case per route, in the
fixture named below.

| Route | Fixture (project) |
|---|---|
| 8, 20 | `ReplaceSnippetBatchTests` (Tools.Basic) |
| 22 | `NamedArgumentsMissTests`, `SemanticReplaceUnresolvedIdTests` (Tools.Basic) |
| 9, 37 | `ModifyModifierBatchTests`, `ModifyBaseTypeBatchTests` (Tools.Basic) |
| 10, 17 | the `MsToolAugment*Miss` fixtures; `AugmentToolsTests` (Engines.Basic) |
| 11 | `BasicRefactoringNotFoundTests` (Tools.Basic) |
| 12 | `UsageTargetSearchTests` (Engines.Basic) |
| 13 | `ExtractLocalVariableSnippetMissTests` (Tools.Basic), `ErrorPolicyInspectSymbolRouteTests` (Services.Basic) |
| 14 | `CodeGenerationTests`, `NewImplementationsTests` (Engines.Advanced) |
| 16 | `StaleReadCommentingTests` (Engines.Advanced) |
| 18, 19 | `AsyncBatchEngineFlagOutcomeTests`, `UpliftSkipClassificationTests`, `AsyncifyToolsTests` (Asyncify) |
| 24 | Advanced service fixtures (locate with `Search`) |

These fixtures call the route; most have no failing-path case yet, which is what the new case adds.

### Group D - close

**Step 41 - Remove the old members.** [S] `implementer-senior`. Depends: 1-40. `DeleteFile`
`Engines.Basic/DeclarationNotFoundDetail.cs`; remove both `FileNotFoundMessage.Build` overloads, `DeclarationMessage`,
`BatchMessage`, the `isCallable` parameters of `Describe`, `GetDocumentOrThrow`, `ToResultError` and of forwarders that only
passed it on (the files of Steps 20, 21 and 24 and their callers), and now-unused `using ... Services` lines; add the
`// TODO:` lines for the outside advice. Done: `Build` 0 errors
(solution); `Search` finds no `DeclarationNotFoundDetail`, `DeclarationMessage(`, or `ToolCallHint` in `FileNotFoundMessage.cs`,
`DeclarationNotFound.cs`, `SnippetErrorFormatter.cs`.

**Step 42 - Ratchet baseline and docs.** [S] Depends: 41. `docs/known-services-namespace-users.txt` (:10, :12, :43, :65: remove
lines that are now stale), `findings/finding_per_area_data_carrier_variants.md` (move these carriers to the followed-route
table), this plan (before/after table of each next step). Done: `LayeringRatchetTests` passes.

## Tests

| # | Class.method (new unless noted) | Layer, fixture | Passes when |
|---|---|---|---|
| T1 | `*HintRendererTests.<Key>_RendersCall`, `..._NotCallable_RendersNothing` | renderer; constructed facts | `Kind`, `Tool`, `Arguments` match; empty when not callable |
| T2 | `FileNotFoundFactTests.RequireDocument_Missing_ThrowsWithFact` | common; bare `AdhocWorkspace` | fact key and path |
| T3 | `DeclarationNotFoundFactoryTests.NearNames_NoFact`, `NoNearName_Fact`, `NoneDeclared_Fact`, `OutlineOff_NoFact` | engine (`Tests.Engines.Basic`); none | exception kind, name, facts |
| T4 | `SnippetFactTests.EditContentNoMatch_Fact`, `TruncatedCandidate_Fact`, `ComposeFailure_KeepsFacts` | engine core; source text | facts |
| T7a-c | one `..._HintReachesResponse` per builder (Steps 26, 38, 40) | tool; `InMemoryWorkspace` | hint `Kind` and `Tool` |
| T8 | one `..._KeepsFacts` per route in Step 40 | service; `InMemoryWorkspace` or `FakeWorkspaceManager` | `Facts` on the result |
| T9 | `UpliftSkipClassificationTests.BuilderText_SameReason` | service; fake | same `FailureReason` |

Assert structured fields, not sentences. Each renderer sentence is pinned once against its constant,
`[Category("MessageTextSubject")]`. No out-of-process work. No tool description or parameter changes: schema budget delta 0.

## Before and after

Old sentences are quoted shortly from the removed `FileNotFoundMessage.Build`/`BuildCore` and `DeclarationNotFoundDetail` (6bde8866b) and
the removed `SnippetErrorFormatter` sentences (5f4a1973b). The message keeps the diagnosis; the hint comes from `Rendering` and is omitted when the tool is not callable.

| Path | Message before (named the tool) | Now: fact -> hint |
|---|---|---|
| File miss, `IsDirectory` | "'{path}' is a directory, not a file. ... To list the files of the loaded solution call ListSolutionItems(kind: all)." | `FileNotFoundHint(IsDirectory)` -> `ListSolutionItems(kind: all)` |
| File miss, `NoSimilarName` | "No file in the solution has a similar name. A file read earlier ... may since have been renamed or moved. ListSolutionItems(kind: all) lists every file in the solution. A file not in that list does not exist in this solution." | `FileNotFoundHint(NoSimilarName)` -> `ListSolutionItems(kind: all)`, says a file not in that list does not exist |
| File miss, `OutsideSolution` | "'{path}' exists on disk but is outside the loaded solution... load the project that contains it with LoadSolution(solutionPath: ...) (this replaces the currently loaded solution)." | `FileNotFoundHint(OutsideSolution, Path = target)` -> `LoadSolution(solutionPath)`, says it replaces the loaded solution |
| File miss, `MovedByServer` | "File '{path}' was moved to '{new}' by an earlier {tool} call ... -> ReadFile(filePath: '{new}')" | `FileNotFoundHint(MovedByServer, Path = new)` -> `ReadFile(filePath)` |
| File miss, `Candidate` | "Did you mean one of these? - {path} -> ReadFile(filePath: '{path}') ..." per candidate | one `FileNotFoundHint(Candidate, Path)` per candidate -> `ReadFile(filePath)`; the candidate lines stay in the message as "  - {path}" |
| Declaration miss, `NoSimilarName` | "No {kind} declared in '{file}' has a similar name to '{wanted}'. To see what the file declares, call GetFileOutline(filePath: ...)." | `DeclarationNotFoundHint(NoSimilarName, FilePath)` -> `GetFileOutline(filePath)`; none with `includeOutlineCall: false` |
| Declaration miss, `NoneDeclared` | "No {kind} is declared in '{file}'. To see what the file declares, call GetFileOutline(filePath: ...)." | `DeclarationNotFoundHint(NoneDeclared, FilePath)` -> `GetFileOutline(filePath)` |
| Snippet, `EditContentNoMatch` | "Routes that need no text match: Member(operation: replace) replaces a whole member from its new source, and Member(operation: remove) deletes one." (only when the label is oldContent) | `SnippetHint(EditContentNoMatch)` -> `Member(replace)` and `Member(remove)` |
| Snippet, `CandidateTruncated` | "(N more line(s) of this candidate not shown; ReadFile returns the rest)" | "(N more line(s) of this candidate not shown)" + `SnippetHint(CandidateTruncated)` -> `ReadFile` with no arguments |
| String-only and per-item paths (Q9, Q20) | the same sentences inside `ex.Message` copied to a DTO field or summary string | `Facts` carried on the result, summary or `ResultError` (steps 8-19); Rendering writes the hint on the envelope |
| Advice kept outside the builders | tool names in leads and other texts (Q21 migration flags, no-solution `LoadSolution` text in the Advanced services, `DeleteFileMissTextAsync`, `MemberRefactoringNotFound` leads) | unchanged; `// TODO:` at each spot |

## Out of scope

Concentrated engine files (roadmap Appendix A), Phase 5.0, the rest of `Common`, tool schema changes, ready retry calls,
parameter-name advice in the formatter, the Q1 items, the Q24 follow-up.

## Risks and open decisions

- No open owner question.
- Line numbers drift; member names are the anchors where given.
- Some `AsyncifyService` anchors (:987, :1502, :1612, :2197, :2555, :2680, :3076) were not re-checked by the review.
- Catch sites at `MemberMoveEngine.cs:1999`, `CompilerErrorLookupHelper.cs:507`, `SymbolNavigationEngine.cs:856,2798` were not
  checked for builder errors; the Step 41 implementer reads them and copies `Facts` if one can reach there.

## Grounding (2026-12-14)

- `FileNotFoundMessage.Build` (`:67-73`): 5 production callers, 37 test calls in 5 files. `Describe` 12 production call sites
  (7 test), `GetDocumentOrThrow` 9 (2) plus `RequireDocument`, `ToResultError` 12 (7).
- `DeclarationNotFoundDetail`: 72 lines in 16 files, 59 Advanced; `DeclarationMessage` 13 callers, 5 inside the wrapper.
- Facts render into `hints` only (`RenderingResultMarshaller.cs:42-55`); renderers register by reflection; hint mode defaults
  to `On`; the dispatcher does not de-duplicate hints.
- `Rendering` sees `Engines.Core` transitively through `Tools.Basic`; `Engines.Core` tests live in `RoslynSentinel.Tests`.
- No per-item facts channel: a batch sends one flat list on its single `ResultError`.

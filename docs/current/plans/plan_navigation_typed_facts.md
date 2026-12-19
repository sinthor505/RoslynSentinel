# Plan: Navigation engines and services report typed facts; Rendering writes their next steps

**Status:** IN PROGRESS 2026-12-18. Run started (away, batched); gates closed; Steps 10, 11, 12 done (c3907213d, 762464791, f58c1053d, 3767baaf4, tests cbddcc3b4, 3bed17e63, 5e6e125d1; the member-view `DeclarationNotFound` container miss is deferred, `// TODO:` left); Steps 7, 8, 9 done (e9fb49925, 521d148ec, 698a6a5dc, tests 014e11931, e1b5d33c7); Steps 6a, 6b done (354ad7ab2, 7edb3b083, 375d2b817, ae8194fc7, tests e0c0de947, be3e60e92); Steps 4, 5a-5c done (b001e380f, 71ff32ad4, e25acd1af, 0de5a1c9a, e1401f03b, f1c5d74fd; `DeclarationNotFoundHint` moved to `Common/NotFound`); Steps 1a, 1b, 2a-2e, 3 done (c6bf76e5c, e40c58bf3, d2622fea4, b9f966086, 2693fc3d0, 27db3a216, f985fba84; fixes 2e70b7ed0, 0ef800e65). Navigation engines and services report four typed facts and `Rendering` turns them into the caller's own call, corrected.

**Note 2026-12-18 (class-split pilot Lane A, landed in 5fbb072b7..53b37771b):** `ConstructionReplacer` now holds one shared `UnresolvedAsync` (also used by `InvocationReplacer`), and both `PlanAsync` methods are phase-extracted orchestrators (`ConstructionReplacer.GetSkipReason` became the private `DecideSite`); line numbers in `ConstructionReplacer.cs` and `InvocationReplacer.cs` named by Step 5b have shifted ([plan](plan_class_split_pilot_small_engines.md)).

**Part of:** [roadmap: layering and project splits](plan_roadmap_layering_and_project_splits.md), Phase 5, second plan (first engine area: navigation).

## Problem

Navigation code below the tool layer still names MCP tools and takes callable checks. Measured 2026-12-18 by text search (lines, comments
included):

| File | `ToolCallHint` | `new ResultErrorException` | callable check |
| --- | --- | --- | --- |
| `Engines.Core/Navigation/SymbolNavigationEngine.cs` (3,090 lines) | 13 | 0 | 24 |
| `Engines.Core/Navigation/UsageTargetResolver.cs` | 0 | 0 | 10 |
| `Engines.Core/NotFound/` (3 of 4 files) | 13 | 0 | 0 |
| `Services.Basic/Navigation/WorkspaceReadNavigationService.cs` (1,707 lines) | 19 | 1 | 7 |
| `Services.Basic/Navigation/SymbolRelationshipService.cs` | 4 | 0 | 1 |
| `Services.Basic/Navigation/SymbolNavigationService.cs` | 3 | 5 | 1 |
| `Services.Basic/Navigation/SearchRetryProbe.cs` | 1 | 0 | 0 |

Phase 5 as a whole holds 164 such `ToolCallHint` lines in `Engines.*` and 120 in `Services.*`, 179 `new ResultErrorException` lines in both, and
four Advanced or Experimental projects that reference `Engines.Basic`. The roadmap asks for its effort to be re-estimated; no list of the remaining
area plans exists.

## Grounding (2026-12-18, two `explore-tier2` reports plus small reads)

- **The main carrier is outside the navigation folders:** `RoslynSentinel.Common/NotFound/SymbolNotFoundDetail.cs` (476 lines) writes "did you mean"
  text with a call per candidate and picks an orientation call by callable check. Callers: `SymbolNavigationEngine` (2), `SymbolNavigationService`,
  `Common/Lookup/SymbolWireResolver` (2).
- **`SearchService.cs`** (new, from the tool migration's Step 4a) has four `ToolCallHint` sites, marked `// TODO: Phase 5 converts hint text to facts`.
- **The callable check is wording only**, except in `SymbolNotFoundDetail.RenderNoCandidates` and the FindReferences-or-Search choice, where no call is
  written when nothing is callable. `CallBuilder.Call` already returns null in that case. Only one production site passes a real check to
  `SymbolNavigationEngine` (the DI factory); four pass null.
- **Facts render on both paths today:** thrown errors through `CallToolFailureHandler.RenderFacts`, success results through
  `RenderingResultMarshaller` when the DTO implements `IHasFacts`.
- **`RenderContext` has no call arguments.** The boundary has them (`ToolCallContext.Arguments`, read by `ToolErrorDetail.cs:25` and
  `ToolResultMarshaller.cs:214` for candidate rows), so a renderer could build "the same call with X corrected" once they are passed in.
- **`new ResultErrorException`:** 6 sites (`SymbolNavigationService` 5, `WorkspaceReadNavigationService` 1). Two depend on producers outside the folders
  (`DocumentLookupResult`, `ImpactAnalyzer`).
- **No ratchet covers `ToolCallHint` in `Services.*`.** `LayeringRatchetTests` covers engines and `Common` only.
- **Shared builders with callers in `Engines.Basic`:** `MemberNotFoundDetail`, `SyntaxTargetMessages`, `MemberRefactoringNotFound`.
- Stale: INBOX line 28 names the engine's old path; the carrier finding's line numbers for `WorkspaceReadNavigationService` are out of date.

## Original intent

Confirmed by the owner 2026-12-18. Only the owner changes this section.

- **Goal:** navigation engines and services report typed facts and typed exceptions and never name a tool or take a callable check;
  `RoslynSentinel.Rendering` writes their next steps. Second result: an ordered list of the remaining Phase 5 area plans, in the roadmap.
- **Non-goals:** the other Phase 5 areas; splitting `SymbolNavigationEngine` or `WorkspaceReadNavigationService` by size
  ([finding](../findings/finding_class_split_candidates_from_code_metrics.md), items 3 and 14); moving code to `Services.Core` or `Tools.Core`
  (Phase 5.5); the tool-boundary plans (Phase 5.4).
- **Hard requirements:** same information reaches the caller (error code, diagnosis facts, next steps; wording free); no extra round trip for a
  strong caller; every refusal keeps a verified one-call retry or a block reason; each step builds.
- **Aims:** patterns the later area plans can copy.
- **Why:** Phase 6 waits for Phase 5, and Phase 5.5 moves this same navigation code into the foundation projects.
- **Parent target state:** [roadmap "Target state"](plan_roadmap_layering_and_project_splits.md): engines and services are a library that knows
  nothing about tools; only `Rendering` turns facts into tool calls and advice.

## Decision

- 2026-12-18, scope of this session (owner): Phase 5, navigation first: re-measure Phase 5, list its remaining area plans in order, and write only
  the navigation plan in full. Why: Phase 6 waits for Phase 5, and Phase 5.5 later moves the same code.
- 2026-12-18, Q4 (investigation): the original call arguments can reach `Rendering`. `RenderContext` gains an optional `CallArguments`, filled from
  `ToolCallContext.Current?.Arguments` at its two real construction sites; `CallBuilder` gains one method that repeats the caller's own call with named
  values replaced or removed. The arguments are the caller's originals, before `ArgumentValidation` rewrites them, and are null in `TestCall` tests.
  Moving `CandidateCallRenderer` to `Rendering` is left to the first area plan after navigation: it has three callers in `Engines.Basic` and needs a new
  envelope operation. Here only the hidden-family note of `SymbolRelationshipService` becomes a fact.
- 2026-12-18, Q5 (investigation): navigation has one silent-empty lookup that reaches a caller. `LocateSymbolAsync` with an unknown `projectName` returns
  no rows; it will throw a not-found exception, as `FindExtensionMethodsAsync` already does. A live probe on 2026-12-18 (`Search(mode: class)` and
  `Search(mode: symbol)` with an unknown project) showed `ListAll` has the same gap: it says the class does not exist. Text mode refuses `projectName`.
- 2026-12-18, Q6 (investigation): `RecordMissingTarget` in `SymbolNavigationService` goes when `InspectSymbol` throws `NotFoundException` with
  `MissingTargetKinds.Symbol`: the recorded value and the error policy's result stay the same. Snippet misses keep kind `snippet`
  (`ErrorPolicyInspectSymbolRouteTests` pins both).
- 2026-12-18, Q1 (owner, as recommended): the remaining Phase 5 area plans and their order are the table in the roadmap, Phase 5. Why: Basic
  tools come first, and types change project only after their text is converted.
- 2026-12-18, Q2 (owner, as recommended): a service message may name the parameters of its own method in a diagnosis ("fileGlob 'X' matched 0
  documents"). Advice to change one ("rerun without it") is a fact that `Rendering` turns into a ready call. Why: an ordinary .NET library names its own
  parameters. The Target state gets one clarifying line, and every later area plan follows it.
- 2026-12-18, Q3 (owner, as recommended): advice that cannot be given as a ready call is dropped for good. A text search with no match keeps at most two
  calls: `Search(mode: symbol, query: <the text>)` when the text looks like a name, and `ListAll` (or `ListSolutionItems`). The `ProjectDoc` and
  `GetFileOutline` mentions and the tool list on truncated results go; "narrow the query" stays. Why: a tool name without arguments adds nothing to the
  tool list.
- 2026-12-18, tool probe (`ChangeSignature`, dry runs at daf120e13): removing the unused `callingTool` parameter of `GetMemberSourceAsync` validates and
  changes 2 files. Removing `isCallable` from the `SymbolNavigationEngine` constructor is refused while the body uses it (`TargetIneligible`, naming
  lines 188 and 189), so each removal step deletes the body uses first. A second probe (`ReplaceSnippet(action: validate,
  batchEdits)`, 9 edits in 5 files at 823542a10) dropped the parameter together with every call site in one call: all edits matched and the only compile error
  was `SymbolNavigationSurfaceHintTests.cs:43`, a file Step 7 deletes first.
- 2026-12-18, fact (`McpServerStatus`): `ListAll`, `ListSolutionItems`, `FindReferences` and `GetTypeInfo` are inactive on the `claude-lean` toolset, so
  there a miss with no similar name falls through to `GetFileOutline` or `Search`.
- 2026-12-18, contract settled after a check against every site (designer):
  - Four facts, not five. The changed-search and other-family-members facts are one case, "your own call with some inputs changed" (`RetryInputsHint`).
  - `RetryTargetHint` carries the existing `CandidateSelection` (gaining `LineBefore`) and uses the argument rules of `CandidateCallRenderer`, so there is
    one implementation of "repeat the call for this candidate".
  - A wrong id or container name is replaced by value: the renderer finds the argument equal to the value that failed. No parameter name enters the library. When no argument
    equals it (a list of ids), the hint is `Search(mode: symbol)`.
  - The retry template of `SyntaxTargetMessages` is deleted: the candidate rows of the same error already carry a retry call each.
  - A same-named non-method (`WorkspaceReadNavigationService`, `GetMethodSource` on a property) gets `ReadTargetHint` (`ReadFile`), not `Member(view)`.
  - "query is required" names the missing value and has no hint: an example call with a made-up name is not a ready call (Q3).
  - The zero-match text of `LocateSymbol` moves from a `Caveat` hint to `otherData`: it is a diagnosis, and services do not write hints.
  - `ImpactAnalyzer.AnalyzeImpactAsync` throws instead of returning an error in its report (one production caller, `InspectSymbol`).
- 2026-12-18, readiness round 1 (6 blocking and 8 other findings; designer, all settled):
  - **`subagent` toolset:** it holds only the subagent tools, so no shared fact can render there. `docs/known-hint-surface-gaps.txt` gains `subagent|` rows for the
    three new shared facts, next to the eleven it has. A new row for any other toolset is a RESCOPE.
  - **The corrected name is `Selection.Name`;** the fact has no second name. A tool that cannot express the selection (no name parameter) gets
    `Search(mode: symbol)`, and so does a repeated call equal to the one that failed. `LocateSymbol` joins `TargetNameParameters`.
  - **Two different `retryCall` uses:** only the mistyped-id retry is converted. The project-ambiguity retry (`RequireSingle("projectFilter", ...)`,
    `NameTargetLookup`, `ChangeSignatureMessages`, the Advanced engines) stays for area plans 3, 4, 6 and 7.
  - **No forced preview:** the semantic-replace id retry used to add a preview. It now repeats the caller's own flags, as the candidate rows of every write tool
    already do by owner decision (`CandidateCallRenderer`, "echoes every original argument").
  - **Top-level declarations:** the old text said to retry without the container. The candidate row selects the declaration by `contextSnippet` instead, or reads its
    lines when the tool has no such parameter. Either way there is one ready call.
  - **Unexpected failures of `AnalyzeImpactAsync`** leave it as exceptions. The boundary keeps code `Exception` and sends only the sanitized first line
    (`ToolErrorDetail.ToCodeAndMessage`).
  - **The error members of `ImpactReport` and `SymbolHoverInfo` stay** for now with a `// TODO:`: `ResultStatusTests` pins them as part of the shared result shape.
- 2026-12-18, readiness round 2 (2 blocking and 5 other findings; designer, all settled):
  - `RetryInputsHint` names inputs as the tool's caller writes them, through the `SelectorParameters` constants where a service parameter is called something else
    (`containingType` in the services, `containerName` on the wire). Interim: the name mismatch itself goes to area plan 3 as a `// TODO:`.
  - A verified retry removes every `Search` input its probe did not use, so "verified" stays true.
  - Only a missing target that is not a file gets the outline hint (`MissingTargetKinds.FileKinds`).
- 2026-12-18, readiness round 3: no blocking finding. Its notes are in Steps 6a and 10. A misspelt container name uses the replace-by-value rule of ids, so the
  two fields of `RetryTargetHint` are called `FailedValue` and `CorrectedValue`.
- 2026-12-18, Readiness (plan-design): independent review clean at 823542a10 (round 1: 6 blocking and 8 other findings; round 2: 2 and 5; round 3: 0 blocking).
- 2026-12-18, final direction check: no drift from "Original intent" or the parent's target state. Growth, related and listed: `SymbolNotFoundDetail`,
  `SymbolWireResolver` and `SearchService` are converted here (Q7), and an unknown project name becomes an error (Step 9). Text lost for good: advice with no ready
  call (Q3, owner). Interim: `CandidateCallRenderer` stays in `Common` until area plan 1, and project-ambiguity retries stay text until areas 3 to 7.
- 2026-12-18, simplest alternative (checklist item 7): put "did you mean" candidates into the existing candidate rows and add no retry fact. Rejected:
  `LocateSymbol` and `Search` with no match are successes, and a success has no candidate rows.

## Phase 5 area plans

The ordered list (Q1) is in the [roadmap](plan_roadmap_layering_and_project_splits.md), Phase 5.

## Contract

**One rule for retries:** when a lookup misses and the engine knows what the caller probably meant, the next call is the caller's own call with the target
corrected. The library reports the corrected target; `Rendering` repeats the call.

| Type (all new) | Home | Hint |
| --- | --- | --- |
| `record RetryTargetHint(CandidateSelection Selection, string? FailedValue = null, string? CorrectedValue = null) : IEngineHint` (`Selection.Name` is always set) | `Common/NotFound` (reported from `Common`) | the caller's own call for that target; else `Search(mode: symbol, query: Selection.Name)` |
| `record SymbolListHint(string Kind, string? ProjectName = null) : IEngineHint` | `Common/NotFound` | `ListAll(kind, projectName)`, else `Search(mode: kind, projectName)` |
| `record ReadTargetHint(string FilePath, string? MemberName = null, string? ContainerName = null, int? StartLine = null, int? EndLine = null) : IEngineHint` | `Engines.Core/NotFound` | `ReadFile` |
| `record RetryInputsHint(IReadOnlyDictionary<string, string> Set, IReadOnlyList<string> Remove, string? FirstHit = null) : IEngineHint` | `Services.Basic/Navigation` (only user) | the caller's own call with those inputs set or removed; the text names the first hit when the call was verified |
| `record NotFoundText(string Message, IReadOnlyList<IEngineHint> Facts, IReadOnlyList<AmbiguousCandidate>? Candidates = null)` | `Common/NotFound` | none: what the text builders return |

- Reused: `DeclarationNotFoundHint` (`GetFileOutline`), `TargetNotFoundHint` (`Search(mode: symbol)`), candidate rows.
- `RenderContext` gains `IReadOnlyDictionary<string, JsonElement>? CallArguments = null`.
- `CallBuilder` gains `static ResponseHint? SameCall(RenderContext context, string purpose, IReadOnlyDictionary<string, string> set, IReadOnlyCollection<string> remove)`.
  It returns null when the tool name or the arguments are unknown, the tool is not callable, or the tool lacks a parameter named in `set`. It drops
  `reason`, as today's `NextCall` hints do.
- `CandidateCallRenderer` gains public `SelectingArguments(...)` (the argument part of `SelectingCall`, which then calls it) and public `HasParameter`.
- `RetryTargetHint` renders in this order: (1) with `FailedValue` and `CorrectedValue` (a wrong id or a misspelt container), the one argument whose text equals `FailedValue` is replaced; (2) without `FailedValue`,
  `SelectingArguments` for `Selection`; (3) `Search(mode: symbol)` when neither gives a call (also when no argument, or more than one, equals `FailedValue`), when the call or its arguments are unknown, or when the result equals the
  original call. `FindImplementations` is not a tool: its misses come from `FindReferences` or `Search`.
- `NotFoundException WithFacts(IEnumerable<IEngineHint> extra)` (new, on `NotFoundException`): a copy with the facts appended and everything else kept. Two re-throws
  in `UsageTargetResolver` and one in `SymbolNavigationService` use it.
- At most three `RetryTargetHint` per miss (`SymbolNotFoundDetail.CandidatesWithCall`, 3 today).
- `RetryInputsHint` may name only inputs of the service method that reports it (Q2), spelled as the caller writes them (readiness round 2). `SameCall` drops the hint when the calling tool has no such parameter.

NEW-DTO: `NotFoundText` - a message with its facts and candidate rows, returned by three builders; it replaces the tuple of
`BuildContainerMissDetailAsync`. `FileNotFoundText` and `DeclarationNotFoundText` are tied to their builders and carry no rows.

## Execution rules

Run mode: Batched - about 27 slices over ten projects.

- **Gate:** `plan_pwm_p2_followup_ledger_and_symbol_resolver` is closed (IMPLEMENTED 2026-12-18, closed by the PWM follow-up run): it moves `ResolveFromWireAsync`, which Step 5c changes, and adds
  `SymbolResolverTests`. `plan_tool_migration`, the other gate, closed 2026-12-18 (823542a10).
- **Baseline:** 0 test failures at the start commit, recorded in the tracker (the nightly at f48bdb1b had one, `Test_Literals_AreDeclared`). Re-read every
  anchor before editing: line numbers are from 2026-12-18 and the gate plans move them.
- **No next step is lost mid-run:** each step changes a text and attaches its facts in the same commit.
- **Expected red:** tests that pin old sentences, from a code step to its test step; wire goldens, from Step 4 to Step 14. Nothing else.
- Implementers never run tests; the dispatcher does, one project at a time.
- **Common defaults:** ties go to the lower-risk option; a message keeps every diagnosis fact and loses only tool names and advice; behaviour a step does
  not describe is a RESCOPE.
- **Text check per code step:** `Search(mode: text)` over the step's files for
  `ToolCallHint|GetMethodSource|GetFileOutline|FindReferences|FindImplementations|QuerySymbolRelationships|PreviewRenameImpact|GetTypeInfo|ListSolutionItems|ProjectDoc`
  finds only comments, crefs and member names. `OtherDataItem` source labels stay.
- **Size:** `SymbolNavigationEngine` (3,091 lines) and `WorkspaceReadNavigationService` (1,708) only shrink. New `Common` code has its reporters in `Common`.
- **Hot path:** facts are built only on a miss or a truncated result; `RenderContext` holds a reference to arguments that already exist.

Sizing (depth tier 1: 3 files, 10 edits; sweep tier 3: 25 files, 100 sites, 3 projects; anything over a limit is `implementer-senior`; the dispatcher re-reads `.claude/implementer-tiers.json`):

| Step | Files | Edits or sites | Projects | Lane | Effort |
| --- | --- | --- | --- | --- | --- |
| 1a, 1b | 2; 4 | 5; 6 | 1; 2 | implementer; implementer-senior | S; S |
| 2a to 2e | 2 to 3 each | 3 to 6 each | 1 to 2 | implementer | M |
| 3 | 5 | 7 | 2 | implementer-senior | S |
| 4 | 2 | 6 | 1 | implementer-senior | M |
| 5a, 5b, 5c | 1; 6; 7 | 4; 12; 8 | 1; 2; 5 | implementer; implementer-senior; implementer-senior | M |
| 6a, 6b | 2; 4 | 8; 8 | 1; 3 | implementer; implementer-senior | M |
| 7 | 3 | 17 | 2 | implementer-senior | M |
| 8 | 3 | 10 | 3 | implementer-senior | M |
| 9 | 2 | 6 | 2 | implementer | S |
| 10 | 1 | 14 | 1 | implementer-senior | M |
| 11 | 1 | 6 | 1 | implementer | S |
| 12 | 2 | 8 | 1 | implementer-senior | M |
| 13a, 13b, 13c | 7; 3; 6 | 12; 6; 10 | 5; 2; 3 | implementer-senior | S; S; S |
| 14 | goldens, 3 docs, 1 test | - | 2 | test-writer, then dispatcher | M |

Test steps (4t to 12t) go to `test-writer`, one test project per slice.

Overlap (2026-12-18): the PWM follow-up plan above. `plan_class_split_pilot_small_engines` (draft, another session) touches no navigation file.

## Steps

### Step 1a - Shared retry arguments
- Files: `RoslynSentinel.Common/Resolution/CandidateSelection.cs`, `RoslynSentinel.Common/Resolution/CandidateCallRenderer.cs`
- Depends on: none. Pairs with: Step 1b
- Effect: text-neutral
- Change: `CandidateSelection` gains `string? LineBefore { get; init; }`. `SelectingCall` is split: public `SelectingArguments(IReadOnlyList<CandidateSelection>
  selections, string toolName, IReadOnlyDictionary<string, JsonElement>? originalArguments)` returns the argument dictionary or null; `SelectingCall` renders
  it. `LineBefore` is set like `ContextSnippet` and checked in `CanExpress`. `HasParameter` becomes public. `TargetNameParameters` gains `LocateSymbol` = `symbolName`.
- Done when: `Build` 0 errors; dispatcher runs `CandidateCallRendererTests`, `SelectionNoteTests`.
- Defaults: no existing builder sets `LineBefore`, so rows render as today.

### Step 1b - Call arguments in the render context
- Files: `RoslynSentinel.Rendering/RenderContext.cs`, `CallBuilder.cs`, `RenderingResultMarshaller.cs`; `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs`
- Depends on: Step 1a (`HasParameter`)
- Effect: text-neutral
- Change: as in "Contract". `RenderingResultMarshaller.MarshalAsync` and `CallToolFailureHandler.RenderFacts` pass `ToolCallContext.Current?.Arguments`.
  `SharedFactSurfaceCheck` is unchanged.
- Done when: `Build` 0 errors; dispatcher runs `CallBuilderTests` with T1.
- Defaults: argument text as in `CandidateCallRenderer.ArgumentText`; null values are dropped. A parameter a rewrite has renamed is not corrected (existing behaviour).

### Steps 2a to 2e - Facts with their renderers
- Files: 2a `Tools.Basic/ReadFileCallArgs.cs`, `ListAllCallArgs.cs`, `SearchCallArgs.cs` (add `MemberName`, `ContainerName`, `StartLine`, `EndLine`; `ProjectName`;
  `ProjectName`); 2b `RetryTargetHint` and renderer; 2c `SymbolListHint` and renderer; 2d `ReadTargetHint` and renderer; 2e `RetryInputsHint` and renderer.
  `NotFoundText` lands with 2b. Facts go to the homes in "Contract", renderers to `RoslynSentinel.Rendering`.
- Depends on: 2a none; 2b and 2e on Step 1b; 2c and 2d on 2a. Pairs: 2b with 2a, 2c with 2d
- Effect: text-neutral (nobody reports the facts yet)
- Change: one `FactRenderer<T>` per fact, each sentence a `public const string`, `SampleFacts` filled; registration is by reflection. `RetryInputsHint` has no
  call to repeat in the full-surface test, so without a tool name or arguments it calls `NextSteps.Pending` with a reason constant;
  `docs/generated/hint_gaps.md` is regenerated in 2e.
- Done when: `Build` 0 errors; dispatcher runs `FactRendererCoverageTests`, `FullSurfaceHintTests`, `SharedFactSurfaceTests`, `CallArgsCatalogTests`, T2 to T5.
- Defaults: `docs/known-hint-surface-gaps.txt` gains only `subagent|` rows for `RetryTargetHint`, `SymbolListHint` and `ReadTargetHint`, each in the slice that adds the fact. A row for another toolset is a RESCOPE.

### Step 3 - Results that can carry facts
- Files: `RoslynSentinel.Engines.Basic/SymbolSearchResult.cs`; `RoslynSentinel.Services.Basic/Data/SymbolListResult.cs`, `Data/TextSearchResult.cs`,
  `Navigation/SearchRelationshipResults.cs`, `Navigation/SymbolRelationshipsResult.cs`
- Depends on: none
- Effect: text-neutral
- Change: each record implements `IHasFacts` with `[JsonIgnore] public IReadOnlyList<IEngineHint> Facts { get; init; } = [];`.
- Done when: `Build` 0 errors; dispatcher runs T6.
- Defaults: `MethodSourceResult` gets no facts (nothing reports them on success). Later steps set `Facts` in the object initializer or with `with`.

### Step 4 - Symbol not-found text
- Files: `RoslynSentinel.Common/NotFound/SymbolNotFoundDetail.cs`, `RoslynSentinel.Services.Basic/Navigation/SymbolNavigationService.cs` (zero-match branch of `LocateSymbol`)
- Depends on: Steps 2b, 2c, 3
- Effect: behaviour-changing: candidate and orientation calls move from the text to `hints`; "Your tool call was well-formed, but symbol X does not exist"
  becomes "Symbol X does not exist"; the `LocateSymbol` text moves from a `Caveat` hint to `otherData`
- Change: new `DescribeAsync` beside `BuildAsync`, without `isCallable`, `nextCall` and `retryCall`, with `string? failedId` (it becomes `FailedValue`); returns `NotFoundText`. Candidates
  give `RetryTargetHint` (first three); with `failedId` set each line states its docCommentId. No candidates: `DeclarationNotFoundHint` when a file is known, else
  `SymbolListHint`; a whole-solution miss on a current workspace reports neither, as today (on a thrown miss the boundary still adds its own `TargetNotFoundHint`, also as today). `BuildAsync` becomes `[Obsolete("Use DescribeAsync")]`.
  `LocateSymbol` uses it, reports the substring retry as `RetryInputsHint(Set: exactMatch=false)`, and loses `ResponseHints` and `RelativizeHintText`.
- Done when: `Build` 0 errors; text check.
- Defaults: the "exactMatch=false would match N" count stays in the text.
- **4t:** `SymbolNotFoundDetailTests` (most of its calls), `SpeculativeAdviceTests`, `NotFoundInventoryTests`, `SurfaceAwareHintsSymbolResolverTests`,
  `LocateSymbolNotFoundCandidateTests`: assert facts; callable tests are deleted (T2, T3 cover the choice). T7.

### Steps 5a to 5c - Symbol ids
- Files: 5a `RoslynSentinel.Common/Lookup/SymbolWireResolver.cs`; 5b `NamedArgumentsEngine.cs`, `ConstructionReplacer.cs`, `InvocationReplacer.cs`,
  `NullForgivingRemover.cs`, `SemanticReplaceEngine.cs` (all `Engines.Basic`); 5c `ISymbolResolver.cs`, the production `SymbolResolver.cs`, the fake,
  `DiscoveryEngine.cs`, `WorkspaceProjectManagementService.cs`, `RefactoringSignatureService.cs`, and `PreviewRenameImpact` in `SymbolRelationshipService.cs`
- Depends on: 5a on Step 4; 5b and 5c on 5a
- Effect: behaviour-changing: the retry for a mistyped id moves to `hints` and repeats the caller's own call
- Change: 5a: the misses throw `NotFoundException` with `Facts`; a text that is not an id reports `TargetNotFoundHint` when it looks like a name; new
  `Task<NotFoundText> DescribeUnresolvedAsync(Solution solution, string docCommentId, CancellationToken cancellationToken)` beside `DescribeUnresolvedIdAsync`, which becomes `[Obsolete]`. 5b: the five callers set `Facts` on their `ResultError` and drop the retry closure of the id miss; the `projectFilter` closures and `RetryCall` helpers they use stay. A `retryCall` parameter that then has no use goes, with its argument in the caller (`SemanticFindReplaceService.cs` included). 5c: `retryCall` leaves
  `ResolveFromWireAsync` (`ChangeSignature`) and the three closures are deleted.
- Done when: `Build` 0 errors; text check on the resolver files; `Search` for `retryCall` in the 5a and 5c files finds nothing; `Search` for `DescribeUnresolvedIdAsync` in production finds only the obsolete member.
- Defaults: no forced preview (Decision, readiness round 1). `ToolCallHint` uses in the 5b files that are not about ids stay for the member and semantic edit area.
  `SymbolResolver.ResolveFromWireAsync`, the fake's version without a body of its own, and `SymbolResolverTests` exist only after the PWM follow-up plan (its Steps 2,
  3 and 7). `PersistentWorkspaceManagerApiSnapshotTests` then no longer pins the method.
- **5t:** `DocCommentIdNotFoundCandidateTests`, `ErrorPolicySymbolWireResolverRouteTests`, `SymbolResolverTests`; `RefactoringTests` and `EditImpactAnalyzerTests` call
  the method without `retryCall` and must stay green. T8.

### Steps 6a and 6b - Member and container misses
- Files: 6a `RoslynSentinel.Engines.Core/NotFound/MemberNotFoundDetail.cs`, `SyntaxTargetMessages.cs`; 6b `SymbolNavigationEngine.cs` (`GetMemberSourceAsync`),
  `WorkspaceReadNavigationService.cs` (container miss in `GetMethodSource`), `MemberEditEngine.cs`, `BasicRefactoringEngine.cs` (`ResolveSummaryTargetAsync`)
- Depends on: 6a on Steps 2b, 2d; 6b on 6a
- Effect: behaviour-changing: `ReadFile` and `GetFileOutline` calls move to `hints`; the duplicate "Retry ..." sentences go (the candidate rows keep the calls)
- Change: 6a: new members beside the old ones return `NotFoundText`, without `retryCallTemplate`: `ReadTargetHint` for up to three closest members, one for the
  other file, one for the exact lines, and one for the whole file only when no member is close; `DeclarationNotFoundHint` for the outline. "Retry with
  containerName: 'X'" leaves the text: each similar type (up to three) reports `RetryTargetHint` with the requested name as `FailedValue` and the similar name as
  `CorrectedValue`. Old members become `[Obsolete]`. 6b: every caller passes `Facts` and
  `Candidates` to its exception. Builders: `MemberNotFoundDetail.BuildAsync`, `BuildContainerNotFoundMessage` and its async form, `BuildContainerMissDetailAsync`. Callers, by
  method: `SymbolNavigationEngine.GetMemberSourceAsync` (4); `MemberEditEngine` `InsertMemberAfterAsync`, `InsertMemberBeforeAsync`, `AddMembersAsync`,
  `RequireContainerMatchCoreAsync`, `ResolveReplaceTargetAsync`, `RemoveMemberAsync`; `BasicRefactoringEngine.ResolveSummaryTargetAsync`;
  `WorkspaceReadNavigationService.GetMethodSource`.
- Done when: `Build` 0 errors; text check on the 6a files; `Search` for `BuildContainerMissDetailAsync` in production finds only the obsolete member.
- Defaults: "Did you mean 'X'?", "pass that file's path as filePath" and "Pass one of those as containerName" name the method's own inputs and stay.
- **6t:** `MemberNotFoundDetailTests`, `GenericContainerNameTests` (the template expansion test is deleted), `OverloadAmbiguityHintTests`,
  `PathCaseCallerSuppliedTests`, `MemberReadScenarioTests`. T9.

### Step 7 - Usage, call graph and type lookups
- Files: `RoslynSentinel.Engines.Core/Navigation/UsageTargetResolver.cs`, `SymbolNavigationEngine.cs`, `RoslynSentinel.Common/ErrorVocabulary/SentinelException.cs` (`WithFacts`)
- Depends on: Steps 4, 6b (shared file)
- Effect: behaviour-changing: next calls move to `hints` and repeat the caller's own tool
- Change: `BuildFindReferencesNextCallForFile` and `BuildFindReferencesNextCall` become builders of `RetryTargetHint` (name, file, declaration line, line before);
  all snippet misses set `Facts`: the two re-throws (through `WithFacts`), two for callers and two for implementations. "Re-check the snippet against GetMethodSource/GetFileOutline output" becomes "Re-check the snippet against the current
  source" with `DeclarationNotFoundHint` when a file is known. The call-graph misses report `DeclarationNotFoundHint`; the ineligible target and the container
  miss report `TargetNotFoundHint`; `GetTypeHierarchyAsync` uses `DescribeAsync`. `FindReferencesCall`, `FormatFindReferencesNextCall` and
  `DescribeSymbolMissInSolutionAsync`'s `isCallable` go. Messages lose the "FindImplementations: " prefix.
- Done when: `Build` 0 errors; text check.
- Defaults: the hint for a type carries the file only, as today. Constructor parameters stay until Step 13.
- **7t:** `SymbolNavigationSurfaceHintTests` (deleted, replaced by T2), `SymbolNavigationMissTests`, `SymbolNavigationMissAdvancedTests`, `BugFixTests`. T10.

### Step 8 - InspectSymbol throws typed exceptions
- Files: `RoslynSentinel.Services.Basic/Navigation/SymbolNavigationService.cs`, `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs`,
  `RoslynSentinel.Engines.Basic/ImpactAnalyzer.cs`
- Depends on: Step 7 (shared file)
- Effect: behaviour-changing: the outline advice moves to `hints`; same error codes
- Change: `GetSymbolInfoAsync` throws `NotFoundException` (kind `symbol`) at its three error returns, and returns a non-null result; `ErrorHoverInfo` goes.
  `AnalyzeImpactAsync`: a missing file uses `DocumentLookup.RequireDocument`; no symbol and a metadata symbol throw `NotFoundException` (kind `symbol`); no syntax root throws
  `InvalidOperationException`, as its sibling methods do; its general catch goes. `InspectSymbol` loses the five `ResultErrorException` throws, the two
  `RecordMissingTarget` calls (the boundary records the kind of a `NotFoundException`) and the general catch. One catch stays: a `NotFoundException` whose kind is not in
  `MissingTargetKinds.FileKinds` (a missing file has kind `document`) is thrown on `WithFacts` a `DeclarationNotFoundHint` for the file, so snippet misses from the shared locator carry the outline call too.
- Done when: `Build` 0 errors; `Search` for `ResultErrorException` in the service finds nothing.
- Defaults: a snippet miss keeps kind `snippet`. The error members of both records stay, each with a `// TODO:`.
- **8t:** `ErrorPolicyInspectSymbolRouteTests`, `InspectSymbolRowsTests`, `SnippetPickTests`, `SymbolNavigationEngineGapTests`, `ComprehensiveToolTests`,
  `ImpactMissAdvancedTests` (the two error-report tests expect a throw; the leaked-path test calls `InspectSymbol` through `TestCall.Run`, so the boundary is under test). T11.

### Step 9 - An unknown project is an error
- Files: `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs` (`LocateSymbolAsync`), `RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs` (`ListAll`)
- Depends on: Step 8 (shared file)
- Effect: behaviour-changing: `Search(mode: symbol or a declaration kind, projectName: <unknown>)` fails with `NotFound` instead of returning no rows
- Change: the exception of `FindExtensionMethodsAsync` (`ProjectNotFoundDetail.Build`, kind `project`) moves to one shared helper beside `ProjectNotFoundDetail`; all three methods call it. A null or blank project name means every project in all three (`LocateSymbolAsync` and `FindExtensionMethodsAsync` test only for null today).
- Done when: `Build` 0 errors.
- Defaults: the project names come from the committed solution, test projects included.
- **9t:** `ProjectNameMissTests`. T12.

### Step 10 - Text search, lists and method reads
- Files: `RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs`
- Depends on: Steps 2e, 3, 6b, 9 (shared file)
- Effect: behaviour-changing: advice moves to `hints`, at most two on a text search with no match (Q3)
- Change: `TruncationRecoveryAdvice` is deleted; its message keeps "narrow the query". `NoMatchBrowseAdvice` is deleted: a no-match search reports
  `TargetNotFoundHint` when the pattern is an identifier, plus `SymbolListHint("all")`. An unmatched `fileGlob` reports `RetryInputsHint(Remove: fileGlob)`; hidden
  test hits report `RetryInputsHint(Set: includeTests=true)`. Method reads: a same-named property, field or event reports `ReadTargetHint`; no method of that name in the solution reports
  `TargetNotFoundHint`; the retries by signature report `RetryTargetHint`; a local function reports `RetryTargetHint` for the containing method and `ReadTargetHint` for its
  lines; the ambiguous-method throw becomes `AmbiguousTargetException` with its rows.
- Done when: `Build` 0 errors; text check; `Search` for `ResultErrorException` in the file finds nothing.
- Defaults: hints in this order, first two kept: retry inputs, symbol search, list.
- **10t:** `SurfaceAwareHintsNavigationEngineTests` (advice tests deleted), `SearchSolutionTextRecoveryHintTests`, `ZeroHitSearchHintToolTests`,
  `ListAllIncludeTestsTests`. T13.

### Step 11 - Symbol relationships
- Files: `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs`
- Depends on: Steps 2e, 3, 5c (shared file)
- Effect: behaviour-changing: advice moves to `hints`
- Change: the hidden-family note keeps count and members and reports `RetryInputsHint(Remove: <the input that narrowed it, as `HiddenFamilyNote` names it today>)`, so the service no longer reads the tool name
  from `ToolCallContext`; the other three texts (the object-creations refusal, the rename-impact refusal, the zero-result scope note) state the fact, and report `TargetNotFoundHint` only when the named symbol was not found.
- Done when: `Build` 0 errors; text check.
- Defaults: advice without a ready call is dropped (Q3).
- **11t:** `UsageSearchNoteTests`. T14.

### Step 12 - Search dispatch and verified retries
- Files: `RoslynSentinel.Services.Basic/Navigation/SearchService.cs`, `SearchRetryProbe.cs`
- Depends on: Steps 2e, 3
- Effect: behaviour-changing: example and verified calls move to `hints`
- Change: `VerifiedRetry(string Call, string FirstHit)` becomes `VerifiedRetry(SearchProbeRequest Request, string FirstHit)` and maps to `RetryInputsHint` (`Set`: every value the
  request carries; `Remove`: every other `Search` input except `reason`, `maxResults` included). The misplaced-input refusal keeps "Search mode X ignores: ..." and reports the verified retries, or
  `RetryInputsHint(Remove: the misplaced inputs)` when there are none. "query is required" keeps its text without the example call.
- Done when: `Build` 0 errors; text check.
- Defaults: at most three verified retries, in probe order.
- **12t:** `SearchRetryProbeTests`, `SearchServiceTests`. T15.

### Steps 13a to 13c - Remove what nothing uses
- Files: 13a: the constructors of `SymbolNavigationEngine` and `UsageTargetResolver` and their call sites (`AdvancedRefactoringEngine.cs` 3, `DiscoveryEngine.cs`,
  `EngineServiceCollectionExtensionsBasic.cs`, `TestEngines.cs` 2). 13b: the constructors of `WorkspaceReadNavigationService` and `SymbolNavigationService` and any call site that
  passes an `ActiveToolSurface` (`WorkspaceTools.cs` is the only one today; the container injects the rest, and about 13 test constructions omit the optional parameter). 13c: the obsolete members of Steps 4, 5a and 6a; `callingTool`
- Depends on: Steps 4 to 12 with their test steps; 13a, 13b and 13c run in order
- Effect: text-neutral
- Change: first delete the fields and their last uses, then drop the parameter and its call sites in one `ReplaceSnippet` `batchEdits` call (the engine parameter is required,
  so definition and callers change together; at most 20 edits per call). 13c: `Member(operation: remove)`, and `ChangeSignature` for `callingTool` (probed).
- Done when: `Build` 0 errors; `Search` for `isCallable|_activeToolSurface|callingTool` in the navigation folders finds nothing.
- Defaults: an obsolete member with a caller left outside this plan stays, with a `// TODO:` and an INBOX line. A test that only checks a callable choice is deleted.
### Step 14 - Ratchet, goldens and docs
- Files: `RoslynSentinel.Tests.Ratchets/ServiceToolNameRatchetTests.cs` (new), `docs/known-service-tool-names.txt` (new, generated);
  `docs/known-services-namespace-users.txt`, `docs/known-result-error-exceptions.txt`; the wire goldens;
  `docs/current/findings/finding_per_area_data_carrier_variants.md`, `docs/current/references/reference_tool_response_pipeline.md`, `docs/current/INBOX.md` (line 28), the roadmap
- Depends on: Step 13c
- Effect: text-neutral (tests and docs)
- Change: the ratchet counts `ToolCallHint` and `ActiveToolSurface` uses per file in `Services.*` with `SourceCountBaseline` (pattern: `ResultErrorExceptionRatchetTests`). Stale
  baseline rows go. Goldens are regenerated with `ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS` and the dispatcher reads every changed one: a lost fact or next step not
  listed in this plan is a stop.
- Done when: `Build` 0 errors; `Search` for `NotImplementedException` in the touched files finds nothing; the dispatcher runs, one at a time, the test
  projects `Tests`, `Tests.Common`, `Tests.Ratchets`, `Tests.Server`, `Tests.Engines.Core`, `Tests.Engines.Basic`, `Tests.Engines.Advanced`, `Tests.Services.Basic`, `Tests.Tools.Basic`,
  `Tests.Tools.Advanced`: 0 failures.
- Defaults: the baseline is written by the test, never by hand.

## Tests

| ID | Class and method | Layer | Asserts | Fixture |
| --- | --- | --- | --- | --- |
| T1 | `CallBuilderTests.SameCall_ReplacesAndRemoves_OriginalArguments`, `SameCall_UnknownParameterOrCall_ReturnsNull` | server | tool, argument dictionary, null | none |
| T2 | `RetryTargetHintRendererTests.CallersOwnTool_IsRepeatedWithTheTarget`, `FailedValue_ReplacesTheEqualArgument`, `FailedValueInTwoArguments_FallsBackToSearch`, `UnknownOrUnchangedCall_FallsBackToSearch` | server | `Tool`, `Arguments` | none |
| T3 | `SymbolListHintRendererTests.ListAllNotCallable_UsesSearch` | server | `Tool`, `Arguments` | none |
| T4 | `ReadTargetHintRendererTests.Member_And_Lines_AreReadFileArguments` | server | `Arguments` | none |
| T5 | `RetryInputsHintRendererTests.SetAndRemove_ChangeTheCallersCall`, `NoCall_IsPending` | server | `Arguments`, pending reason constant | none |
| T6 | `PlainResultFactsTests.PlainResultWithFacts_RendersHints` | server | a plain DTO with facts, returned through the tool factory, has `hints` | in-process server pattern of `SentinelToolFactoryParityTests` |
| T7 | `SymbolNotFoundDetailTests.Describe_SimilarNames_ReportsRetryTargets`, `Describe_NoSimilarName_ReportsFileOrList`, `Describe_CurrentWorkspaceWholeSolution_ReportsNoNextStep` | engine | fact types and values | in-memory solution |
| T8 | `SymbolResolverTests.UnknownId_ReportsRetryTargetWithFailedId` | engine | `FailedValue`, `CorrectedValue`, `MissingTargetKind` | in-memory solution |
| T9 | `MemberNotFoundDetailTests.ClosestMembers_ReportReadTargets`, `GenericContainerNameTests.ContainerMiss_ReportsLinesAndRows`, `MisspeltContainer_ReportsRetryTarget` | engine | facts, candidate rows | in-memory solution |
| T10 | `SymbolNavigationMissTests.SnippetMiss_ReportsRetryTargetWithDeclarationLine` | tool | `Selection.FilePath`, `ContextSnippet`, `LineBefore` | `FakeWorkspaceManager` |
| T11 | `ErrorPolicyInspectSymbolRouteTests.InfoMiss_And_BlastRadiusMiss_ThrowNotFound` | service | error code, kind, outline fact (also on a snippet miss) | `FakeWorkspaceManager` |
| T12 | `ProjectNameMissTests.LocateSymbol_UnknownProject_ThrowsNotFound`, `ListAll_UnknownProject_ThrowsNotFound` | tool | error code, missing name | `FakeWorkspaceManager` |
| T13 | `SearchSolutionTextRecoveryHintTests.NoMatch_IdentifierPattern_ReportsTwoNextSteps`, `NoMatch_OtherText_ReportsOne`, `UnmatchedGlob_ReportsRemoval` | service | fact types, count | `FakeWorkspaceManager` |
| T14 | `UsageSearchNoteTests.HiddenFamily_ReportsTheNarrowingInput` | service | `Remove` | `FakeWorkspaceManager` |
| T15 | `SearchServiceTests.MisplacedInput_ReportsVerifiedRetriesOrRemoval`, `MissingQuery_ReportsNoFact` | service | `Set`, `Remove`, `FirstHit`; error code and empty facts | `FakeWorkspaceManager` |

T2 also covers the semantic-replace retry: the repeated call keeps every other argument. T10 and T15 stay in `Tests.Tools.Basic`, where their classes are.
No test asserts wording, starts a process or needs a model. The wire goldens cover the text. No tool schema or description changes. No eval run: wire
changes toward the target state are accepted.

## Design review (2026-12-18, checklist)

| Item | Result |
| --- | --- |
| 1, 2 named types, one definition | pass: the `(Message, Candidates)` tuple goes; hint sentences are constants in the renderers |
| 3 reuse | pass: `CandidateSelection`, `SelectingArguments`, `DeclarationNotFoundHint`, `TargetNotFoundHint`, `SourceCountBaseline` |
| 4 layering and size | pass: facts in `Common` have reporters in `Common`; both classes over 1,500 lines shrink |
| 5 blast radius | pass: the next wording change is one renderer constant |
| 6 structured | pass: `VerifiedRetry.Call` and the retry template stop being strings |
| 7 simplicity | four facts; the simplest alternative and why it fails are in "Decision" |
| 13 wire keys | pass: no new key; `hints` and `otherData` exist |
| 14 direction | pass: toward the target state. Interim: `CandidateCallRenderer` stays in `Common` until area plan 1; `ToolCallContext` reads stay until Phase 6. Project-ambiguity retries stay text until areas 3 to 7 |
| 15 generated | pass: the new baseline is written by its test |

## Out of scope

See "Original intent", non-goals.

## Risks and open decisions

No open questions. Traced in source but not run: a plain DTO's facts become hints (`PlainReturn.Wrap`, `SentinelCallToolResult.Facts`, `RenderingResultMarshaller`). T6 is the first test to run after Step 3; if it fails, stop and fix the route first.

Designer decisions (listed, not asked):
- **Q7.** In scope beyond the navigation folders: `SymbolNotFoundDetail`, `SymbolWireResolver`, `SearchService`. `MemberRefactoringNotFound` goes to the
  member-edit area, its main user.
- **Q8.** Next calls per candidate leave the message and become one hint per candidate, at most three as today (precedent: `FileNotFoundHint.Candidate`).
  The message keeps name, kind, container, file and docCommentId.
- **Q9.** `GetSymbolInfoAsync` throws instead of returning an error DTO (Target state: a named target that does not exist throws). `LocateSymbol` and
  `Search` with no match stay a success with an empty result.
- **Q10.** Falls away: the next call repeats the caller's own tool (see "Contract").
- **Q11.** The verified `Search` retry becomes a typed fact holding the call's values and its first hit, not a rendered string.
- **Q12.** A ratchet with a generated, shrink-only baseline covers `ToolCallHint` and callable checks in `Services.*`.
- **Q13.** The run starts after the PWM follow-up plan closes (see "Execution rules", Gate).
- **Q14.** Library text stops saying "Your tool call was well-formed"; the same fact is stated without naming a tool call.

# Plan: Member, declaration and semantic edits report typed facts and typed exceptions

**Status:** IMPLEMENTED 2026-12-19. 23400e775 to a9e51572d, run in a worktree and landed on master at d00d8760d.

**Part of:** [roadmap: layering and project splits](../plan_roadmap_layering_and_project_splits.md), Phase 5, area plan 3 (Member, declaration and semantic edits).

## Problem

The roadmap's area plan 3 row says "56 hint lines, 33 `ResultErrorException`" and names no files; no file set reproduces those
counts. Grounding on 2026-12-19 (HEAD 36b5f2e6f) found, in the scope below:

- the engines name tools (`ToolCallHint`) and take a callable check (`isToolActive`); the services pass on or build
  `ResultErrorException` (`RefactoringStructuralService` 24, `NamedArgumentsService` 5, `RefactoringExtractionDocsService` 5,
  `SemanticFindReplaceService` 2), and `SemanticReplaceEngine`, `ConstructionReplacer`, `InvocationReplacer`,
  `NullForgivingRemover` and `NamedArgumentsEngine` return `ResultError` values for whole-call failures;
- about 25 suggested calls show a placeholder or silently drop an argument whose value is in scope (for example `Member(view)`
  without the required `filePath`);
- `Member(remove)` counts usages of implementing classes' members as usages of the interface member.

## Original intent

Confirmed by the owner 2026-12-19. Only the owner changes this section.

- **Goal:** the member, declaration and semantic-edit engines and services report typed facts and typed exceptions. They never
  name a tool or check which tools are callable. `RoslynSentinel.Rendering` writes the next steps. This includes
  `MemberRefactoringNotFound`, and lookups that return `[]` or null for a named target that does not exist.
- **Non-goals:** area plan 4 (move, signature, extraction, rename), area plan 5 (type files, project structure, project admin)
  and area plan 7 (Advanced engines and services); the shared lookup and throw helpers (area plan 6); splitting large classes.
- **Hard requirements:** the same information reaches the caller (error code, facts, next steps; wording is free); no extra
  round trip for a strong caller; every refusal keeps a verified one-call retry or a concrete block reason; each step builds.
- **Aim:** shrink the three existing ratchet baselines.
- **Why:** Phase 6 (the rest of `Common`) waits for Phase 5.
- **Done means:** the in-scope files have no `ToolCallHint`, no callable check and no `ResultErrorException`.
- **Parent target state:** [roadmap "Target state"](../plan_roadmap_layering_and_project_splits.md): engines and services are a
  library that knows nothing about tools; only `Rendering` turns facts into tool calls and advice.

## Decision

Owner:

- 2026-12-19, Q1 (option A): area plan 3 is the member, declaration, semantic-replace and named-argument engines,
  `MemberRefactoringNotFound`, their services, and the whole of `RefactoringExtractionDocsService`. `RefactoringSignatureService`,
  `SignatureEditEngine` and `MemberSelection` go to area plan 4. Why: it finishes the `UsingDirective` and `SummaryComment` tools
  without pulling `RenameSymbol` and `ChangeSignature` out of area 4.
- 2026-12-19, Q2 (option A): the TODO.md item "`Member(remove)` counts implementing classes' usages" joins this plan; "Missing
  write guards" stays out. Why: the first is small and in a method this plan already edits; the second needs its own design.

- 2026-12-19: the owner confirmed the designer defaults below ("the defaults are fine"), including that a successful
  `Member(remove)` loses its two `GetFileOutline` notes (no carrier on that response), an accepted difference from "the same
  information reaches the caller".

- 2026-12-19, during the run: the step 8 `projectFilter` retry stays `mode: apply` although it rewrites only the chosen
  project; the construction, invocation and null-forgiving refusals say "The rewrite is then limited to that project."
  (c29b29944).

- 2026-12-19, run start (owner away for the run, batched): steps 1-12 run in the worktree before area plan 2 is done; this
  overrides the prerequisite in "Execution rules" for those steps. The branch lands once, after area plan 2 is done; then steps
  13-16 run. Accepted: builds and test runs may overlap the area plan 2 session's.

Designer defaults (2026-12-19):

- "Names a tool" covers own-tool message prefixes and `toolName`/`operation` strings passed into engines (target state).
- A message may name the producing method's own parameters. A retry carries values, not wire names (navigation plan contract).
- A ready call with a placeholder counts, as in area plan 2. Name-only advice with no ready call is dropped and the block
  reason stays (area plan 2, Q5).
- Every whole-call failure an engine returns as `ResultError` becomes a thrown family exception with the same `ErrorCode`. Site
  records returned beside a refusal go into the exception's details. A step keeps the exception type that yields the same code
  and adds no `TargetNotFoundHint` that was not there before.
- `SharedMethodRemovalOffer.ReplaceCall`/`RemoveCall` are removed from the wire; the two calls move to `hints`.
- `RetryInputsHint` moves to `RoslynSentinel.Common.EngineHints`, so engines can set it. The project retry keeps the caller's
  `mode`.
- The `Member(remove)` refusal for a type declaration keeps its `DeleteUnusedSymbol` route as a fact (it is a ready call) and
  drops the `ReplaceSnippet` and `ApplyDiff` mentions.
- The over-count filter applies only when the removed symbol's containing type is an interface, in `Member(remove)` and in the
  safe-delete path of `StructuralRefinementEngine`. Removing an override that is called through its base stays refused.
- The service precheck (`FindCallersOfDeclarationAsync`) is unchanged: it refuses on implementations anyway. It gets a `// TODO:`.
- The `ModifyEnum` route on a failed member edit is kept (`throw WriteRefusal.ToException(error with { Facts = ... })`).
- The shared `NameTargetLookup` sentence "rename one of them" is dropped from the no-retry case (area plan 4 callers change with it).
- Files outside the scope go to the area of their main tool: `RefactoringToolHelpers`, `DeclarationNotFound` and the shared
  lookups to area plan 6; `BasicRefactoringEngine` (except the two retry calls here), `SemanticRefactoringEngine`,
  `StaticConversionEngine` and `ThreadSafetyEngine` hint lines to area plans 4, 5 or 7.
- `ModifyEnum` and `DeleteUnusedSymbol` are not active on claude-lean or eval-lean. Their renderers return nothing there; the
  engine message states the block reason in tool-free words ("this route does not remove enum members"). Today's unconditional
  `ModifyEnum` text names a gated tool, so no information a caller can act on is lost.
- `operation` parameters passed into engines are removed where their only use is naming a tool call or prefix; where they select
  behaviour they stay.
- `MultiVariableFieldGuard` (names `ReplaceSnippet`) is a shared guard and goes to area plan 6.
- Own-parameter advice with a ready retry becomes a fact (`skipPrecheck: true` in the remove precheck). The narrowing sentence in
  `NameTargetLookup` is shared lookup wording and goes to area plan 6.
- A result record that loses its `Error` member keeps `IOperationResult` with `Status => ResultStatus.Success` (dto-conventions).
- `SpeculativeAdvice.Resolve` (reads `ToolCallContext`) is unchanged: roadmap interim table, Phase 6.
- The member-view container retry in `DeclarationNotFound` (about 50 shared lookups) stays for area plan 6.
- Investigation, 2026-12-19: no silent-empty result for a missing named target exists in scope; nothing to convert there.
- Tool probe, 2026-12-19: `MoveFile(dryRun: true, namespaceHandling: update)` moving `RetryInputsHint.cs` from
  `Services.Basic/Navigation` to `Common/EngineHints` validates: 24 files, 49 references, no new compiler error.
- Tool fact from area plan 2 (Q8 probe): `ChangeSignature` refuses to remove a parameter the body still uses, so each step
  converts the body first and removes the parameter second.
- 2026-12-19, final direction check: no drift from "Original intent" or the parent's target state. Growth is related (complete
  ready calls, the over-count fix) and the two dropped success notes are accepted above. No owner-approved checklist exception.
- 2026-12-19, Readiness (plan-design): independent review clean at ff9bf3dd4 (round 1: 7 blocking, 10 minor, all fixed; round
  2: 17 fixed, 1 blocking and 2 minor new, settled by the designer and checked by search).

## Current design

Built: typed facts and family exceptions for the scope files; renderers in `Rendering`; incomplete ready calls completed; the
`Member(remove)` over-count fixed. Left out: area plans 4 to 7, write guards, class splits. Exceptions: none.

New facts: `ReferencesSearchHint`, `EnumEditHint`, `UnusedSymbolDeleteHint`, `TypeReplaceHint` (in `Engines.Basic`),
`SharedMethodRemovalHint` (in `Services.Basic`). Reused: `RetryInputsHint`, `ReadTargetHint`, `WorkspaceReloadHint`,
`DeclarationNotFoundHint`, `TargetNotFoundHint`, `WriteRefusal.ToException`, `DeclarationNotFoundText`/`NotFoundText`.

Wire changes (listed, not asked): refusal messages lose tool names and calls, the ready calls arrive in `hints`; the
`errorData.structuredDetail` of a shared-method removal refusal loses `replaceCall` and `removeCall`, and the offer appears
there even when `SemanticFindReplace` is not callable (only its hint is gated); own-tool message prefixes go; an ambiguous or
missing insert anchor points to `GetFileOutline` instead of `Member(view)`; `SyncTypeAndFilename` unexpected errors lose the
context label.

## Design review (checklist items 1-7, 13-15, 2026-12-19)

1. Named types: five new fact records; the private type-replace refusal helper returns its exception, not a tuple. Pass.
2. One definition: each tool route lives in one renderer; error codes stay on the exception types. Pass.
3. Reuse: listed in "Current design"; a new record only where no existing fact carries the values. Pass.
4. Layering and size: `MemberEditEngine`, `SemanticReplaceEngine` and `RefactoringStructuralService` are over 1500 lines and only
   lose text; `Common` gains one moved record. Pass.
5. Blast radius: the largest changes are the semantic-replace outcome records and `.Error` asserts (about 50 test methods) and
   `RemoveMemberAsync` (25 references, 24 of them tests). The next change to a route's wording or tool touches one renderer. Pass.
6. Structured: every next step is a fact; no message text is matched. Pass.
7. Simplest version: facts only where a ready call exists, no new exception type, no new envelope member. The one enabling step
   is the `RetryInputsHint` move. Simplest alternative: swap only the exception types and leave the tool text in the engines;
   rejected, it does not meet the goal. Pass.
13. No new envelope key. Pass.
14. Direction: moves toward the parent's target state; wire changes listed above. Pass.
15. Generated: ratchet baselines and `hint_gaps.md` are written by their tests. Pass.

## Tests and measurement

No eval, host work or baseline run: nothing is judged against a number. No tool description, parameter or schema changes, so the
schema budget is unaffected. Ratchet baselines only shrink.

| Test | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `MemberRemoveTests.Remove_InterfaceMember_UsedOnlyThroughImplementer_Succeeds` (new; step 2) | tool | over-count fixed | existing fixture of the class | success, member gone, compiles | passes |
| `MemberRemoveTests.RemoveSet_InterfaceMember_UsedOnlyThroughImplementer_Succeeds` (new; step 2) | tool | same for `memberNames` | same | success | passes |
| `MemberRemoveTests.Remove_InterfaceMember_UsedThroughInterface_Refused` (new; step 2) | tool | a real usage still refuses | same | error code | passes |
| `MemberRemoveTests.Remove_Override_CalledThroughBase_Refused` (new; step 2) | tool | filter stays off for overrides | same | error code | passes |
| `SafeDeleteTargetTests.InterfaceMember_UsedOnlyThroughImplementer_IsDeleted` (new; step 2) | engine | safe-delete over-count fixed | existing fixture | deleted, no error | passes |
| `MemberEditFactRendererTests` (new; step 3) | rendering | each new fact renders its call when callable, nothing when not | `RenderContext` lambda | tool and arguments | one row per fact and state |
| `MemberInsertAnchorTests`, `MemberRefactoringTests`, `AddMembersAsyncTests`, `MemberOutcomeFollowsCauseTests` (updated; steps 4 to 6) | engine, tool | refusals carry facts with `filePath` and values | existing | fact type and fields, exception type | passes |
| `StructuralRefinementMissAdvancedTests` (updated; step 7) | tool | refinement refusals | existing | facts, hints | passes |
| `DocCommentIdResolverTests` (updated; step 8) | engine | ambiguity across projects carries one `RetryInputsHint` per project | existing | `Facts` `Set["projectFilter"]` | passes |
| `NullForgivingRemoverTests`, `InvocationReplacerExtensionTests`, `ReplacerDuplicateIdTests` (updated; steps 9, 11) | engine | refusals are thrown | existing | exception type, `ErrorCode`, details | passes |
| `SemanticReplaceEngineTests` (updated; steps 10, 11), `SemanticReplaceUnresolvedIdTests` | engine, tool | same, including retarget site records | existing | exception type, `ErrorCode`, details | passes |
| `ResultStatusTests` (updated; steps 11, 12) | engine | the outcome records report `Success` | existing | `Status` | passes |
| `NamedArgumentsDuplicateIdTests`, `NamedArgumentsMissTests` (updated; step 12) | engine, tool | refusals are thrown | existing | exception type, `ErrorCode` | passes |
| `SemanticFindReplaceToolTests` (updated; step 11) | tool | the tool surfaces the same error codes | existing | `ErrorCode` | passes |
| `MemberReplaceTypeToolTests` (updated; step 5) | tool | the type-replace retry is a hint | existing | hint tool and arguments, not message text | passes |
| `RetryInputsHintRendererTests` (unchanged; step 1) | rendering | moved fact still renders | existing | hint | passes |
| `MemberOutcomeFollowsCauseTests`, `MemberRemoveSetTests` (steps 6, 14, 15) | tool | error codes and the offer's `Symbol`/`Factory` unchanged by the throw and hint conversion | existing | codes, fields | passes |
| `MemberEditHintRenderingTests` (new, beside `FileToolHintRenderingTests`; step 15) | server | a thrown member refusal and a shared-method refusal reach `hints[]` with calls that include `filePath`; the shared-method call has `mode: apply` | existing render-route harness | `hints` tool and arguments | passes |

Existing gates for each new fact: `FactRendererCoverageTests`, `FactRendererSampleTests`, `FullSurfaceHintTests` (regenerate
`docs/generated/hint_gaps.md`), `SharedFactSurfaceTests`, `CallArgsCatalogTests`.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `MemberEditEngine` | exists |
| type | `MemberSnippetParser` | exists |
| type | `StructuralRefinementEngine` | exists |
| type | `SemanticReplaceEngine` | exists |
| type | `ConstructionReplacer` | exists |
| type | `InvocationReplacer` | exists |
| type | `NullForgivingRemover` | exists |
| type | `NamedArgumentsEngine` | exists |
| type | `SharedMethodRemovalFinder` | exists |
| type | `MemberRefactoringNotFound` | exists |
| type | `SyntaxTargetResolver` | exists |
| type | `NameTargetLookup` | exists |
| type | `DocCommentIdResolver` | exists |
| type | `RefactoringStructuralService` | exists |
| type | `RefactoringExtractionDocsService` | exists |
| type | `SemanticFindReplaceService` | exists |
| type | `NamedArgumentsService` | exists |
| type | `RetryInputsHint` | exists |
| type | `ReadTargetHint` | exists |
| type | `WorkspaceReloadHint` | exists |
| type | `DeclarationNotFoundHint` | exists |
| type | `TargetNotFoundHint` | exists |
| type | `CandidateCallRenderer` | exists |
| path | `RoslynSentinel.Common/EngineHints/RetryInputsHint.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Services.Basic/Navigation/RetryInputsHint.cs` | exists |
| path | `RoslynSentinel.Tests.Server/MemberEditFactRendererTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Server/MemberEditHintRenderingTests.cs` | absent (new); not git-ignored |
| tool | `MoveFile.namespaceHandling` | parameter exists; on toolset claude-lean |
| tool | `ChangeSignature.oldSignature` | parameter exists; on toolset claude-lean |
| probe | `MoveFile` dry run of `RetryInputsHint.cs` | probe record: Decision 2026-12-19 |
| number | `(Select-String -Path RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs -Pattern 'new ResultErrorException').Count` | 24 |
| number | `(Select-String -Path RoslynSentinel.Services.Basic/Refactoring/NamedArgumentsService.cs -Pattern 'new ResultErrorException').Count` | 5 |
| number | `(Select-String -Path RoslynSentinel.Services.Basic/Refactoring/RefactoringExtractionDocsService.cs -Pattern 'new ResultErrorException').Count` | 5 |
| number | `(Select-String -Path RoslynSentinel.Services.Basic/Refactoring/SemanticFindReplaceService.cs -Pattern 'new ResultErrorException').Count` | 2 |

## Execution rules

Run mode: Batched (orchestrator per batch); 16 steps in 3 batches (1-7 foundations and member edits, 8-13 replacers and the
small services, 14-16 structural service and close-out).

- **Prerequisite:** [area plan 2](plan_edit_validation_and_file_edits_typed_facts.md) is implemented. Do not start step 1 while it
  is APPROVED or IN PROGRESS. It adds `EditRefusedException.Detail`/`OtherData`, `WriteRefusal.ToException` for those,
  `ReplaceSnippetCallArgs`, and removes the surface arguments of the edit gate and `CompilerErrorLookupHelper.DescribeAsync`.
- `Build` 0 errors after every step. A code step updates the tests that stop compiling or assert the old text (same dispatch);
  new test classes are part of the step that creates the behaviour. The dispatcher runs tests, implementers do not. Test
  baseline: 0 failures. One `Build`/`RunTest` at a time; no solution-wide test run.
- Every converting step removes its own lines from `docs/known-service-tool-names.txt`, `docs/known-result-error-exceptions.txt`,
  `docs/known-services-namespace-users.txt` (a stale line fails `LayeringRatchetTests`), `docs/known-handwritten-tool-hints.txt`,
  `docs/known-exception-code-uses.txt` and `docs/known-engine-tool-names.txt` (added by area plan 2), and refreshes `docs/known-long-message-pins.txt`
  (`ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`).
- A new `IEngineHint` and its `FactRenderer<T>` (with `SampleFacts`) land in the same step. A fact's `Facts` property is
  `[JsonIgnore]`; call-args parameters are strings or enums. A `docs/known-hint-surface-gaps.txt` row is added only for a toolset
  on which the fact's tool is not callable.
- Engine and service text is tool-free. A call the code cannot build renders with placeholders where `ToolCallHint.Format`
  already does; otherwise plain wording.
- Plan-wide default: behaviour a step does not specify is a RESCOPE, not an extra.
- Run `ListAgents` before step 1. No peer session held these files on 2026-12-19.

| Step | Lane | Files (approx.) | Edits (approx.) | Effort | Pairs with |
| --- | --- | --- | --- | --- | --- |
| 1 move `RetryInputsHint` | implementer-sweep | 24 | 1 operation | S | - |
| 2 over-count fix | implementer-senior | 6 | 10 | S | 3 |
| 3 new facts and renderers | implementer-senior | 14 | 20 | M | 2 |
| 4 anchor and constructor retries | implementer-senior | 7 | 15 | M | 7 |
| 5 type and add-member refusals | implementer-senior | 5 | 18 | M | - |
| 6 remove path and callable check | implementer-senior | 4 | 14 | M | - |
| 7 refinement engine | implementer-senior | 5 | 14 | M | 4 |
| 8 project-ambiguity retry | implementer-senior | 7 | 12 | M | - |
| 9 `NullForgivingRemover`, `InvocationReplacer` throw | implementer-senior | 7 | 25 | M | 12 |
| 10 `ConstructionReplacer` throws | implementer-senior | 3 | 18 | M | 13 |
| 11 `SemanticReplaceEngine` throws | implementer-senior | 10 | 50 | L | - |
| 12 named arguments | implementer-senior | 5 | 18 | M | 9 |
| 13 extraction and docs service | implementer-senior | 2 | 16 | S | 10 |
| 14 structural service: rethrows | implementer-senior | 1 | 22 | M | - |
| 15 structural service: hints, offer, surface | implementer-senior | 8 | 45 | M | - |
| 16 close-out | implementer-senior, dispatcher | 6 | 8 | S | - |

## Steps

### Step 1 - Move `RetryInputsHint` to `Common.EngineHints`
- Files: `RoslynSentinel.Services.Basic/Navigation/RetryInputsHint.cs` (moves to `RoslynSentinel.Common/EngineHints/`) and its users.
- Depends on: area plan 2.
- Effect: text-neutral.
- Change: one `MoveFile(moves: [that pair], namespaceHandling: update)`; dry run first (probe: 24 files, 49 references).
- Done when: `Build` 0 errors; `RetryInputsHintRendererTests`, `LayeringRatchetTests`, `SharedFactSurfaceTests` pass.
- Defaults: lower-risk option on a tie; unspecified behaviour is a RESCOPE.
- Effort: S
- Done: 23400e775

### Step 2 - `Member(remove)` counts only the removed symbol's usages
- Files: `MemberEditEngine.cs`, `StructuralRefinementEngine.cs`, `RefactoringStructuralService.cs` (the `// TODO:` only),
  `RoslynSentinel.Tests.Tools.Basic/MemberRemoveTests.cs`, `RoslynSentinel.Tests.Engines.Basic/SafeDeleteTargetTests.cs`, `docs/current/TODO.md`.
- Depends on: 1.
- Effect: behaviour-changing: removing an interface member used only through implementing types now succeeds with `skipPrecheck`.
- Change: in `MemberEditEngine.RemoveMemberAsync`, `RemoveMemberSetAsync` and `StructuralRefinementEngine`'s external-reference
  collection, when the removed symbol's `ContainingType` is an interface, keep only references whose
  `ReferencedSymbol.Definition` equals the symbol (`SymbolEqualityComparer.Default`) before counting locations (the external-reference
  collection serves both safe-delete refusal paths). Add the five tests of the table. Add a `// TODO:` at the `FindCallersOfDeclarationAsync` precheck in `RefactoringStructuralService`.
- Done when: `Build` 0 errors; `MemberRemoveTests`, `SafeDeleteTargetTests`, `SafeDeletePartialTests` pass; the `TODO.md` line for this item is removed.
- Defaults: overrides and class members keep today's counting.
- Effort: S
- Done: b6f8e1e22 (also keeps linked-file usages and nested types' `new` usages; both untested)

### Step 3 - New facts, renderers and call args
- Files: new fact files in `RoslynSentinel.Engines.Basic` and `RoslynSentinel.Services.Basic/Refactoring`, one renderer file per
  fact in `RoslynSentinel.Rendering`, call-args files in `RoslynSentinel.Tools.Basic`, `CandidateCallRenderer.cs`,
  `RoslynSentinel.Tests.Server/MemberEditFactRendererTests.cs` (new), `docs/generated/hint_gaps.md`.
- Depends on: 1.
- Effect: text-neutral (no producer yet, except candidate rows).
- Change:
  - `ReferencesSearchHint(string Name, string? ContainerName = null)` renders `Search(mode: references, query)`.
  - `EnumEditHint(string FilePath, string EnumName)` renders `ModifyEnum(filePath, enumName, values: placeholder)`; new
    `ModifyEnumCallArgs`.
  - `UnusedSymbolDeleteHint(string FilePath, string SymbolName)` renders `DeleteUnusedSymbol(filePath, symbolName)`; new
    `DeleteUnusedSymbolCallArgs`.
  - `TypeReplaceHint(TypeReplaceHintKey Key, string FilePath, int MatchLine, string? OldContent, string? FirstLineText, string? LastLineText)`
    with keys `SingleLine` (`ReplaceSnippet` with `matchLine`) and `Range` (`ReplaceRange`), `newContent` a placeholder; new
    `ReplaceRangeCallArgs`, extend area plan 2's `ReplaceSnippetCallArgs`.
  - `SharedMethodRemovalHint(string Symbol, string Factory)` (in `Services.Basic`) renders
    `SemanticFindReplace(mode: apply, operation: replaceInvocation, symbol, factory)` (a preview writes nothing, so the follow-up remove would still refuse) then the caller's same call
    (`CallBuilder.SameCall` with empty `set`); new `SemanticFindReplaceCallArgs`.
  - `CandidateCallRenderer` maps `DeleteUnusedSymbol` to `symbolName`, so candidate rows carry a call.
  - Read each tool's parameter list before writing its call args. Each new record's edit `reason` carries a `NEW-DTO:` block
    (role `Item`; evaluated: `ReadTargetHint` and `RetryInputsHint`, which cannot carry these values).
- Done when: `Build` 0 errors; `MemberEditFactRendererTests`, `FactRendererCoverageTests`, `FactRendererSampleTests`,
  `FullSurfaceHintTests`, `SharedFactSurfaceTests`, `CallArgsCatalogTests` pass.
- Defaults: a renderer returns nothing when its tool is not callable.
- Effort: M
- Done: cf700b249 (the reference search also passes `includeTests: true`, since usage refusals count tests)

### Step 4 - Insert-anchor, constructor and class retries
- Files: `MemberRefactoringNotFound.cs`, `MemberEditEngine.cs`, `EnumMemberEditEngine.cs`, `SyntaxTargetResolver.cs`,
  `BasicRefactoringEngine.cs`, `MemberInsertAnchorTests.cs`, `MemberRefactoringTests.cs`.
- Depends on: 1.
- Effect: behaviour-changing: the retries gain `filePath` and move to `hints`; insert-anchor refusals point to `GetFileOutline`.
- Change: `MemberRefactoringNotFound.BuildInsertAnchorNotFoundMessage` takes `filePath`, returns `NotFoundText` with
  `DeclarationNotFoundHint(NoSimilarName, filePath)` and names no tool; its 3 callers pass the fact into their exception.
  The ambiguous-anchor refusal in `MemberEditEngine.ResolveInsertAnchorIndex` ("matches N members") drops its `Member(view)`
  text and sets the same fact.
  `SyntaxTargetResolver.RequireTypeForExplicitClass` and `MemberEditEngine.RequireDeclaredConstructor` set
  `RetryInputsHint(set: preferredTarget=class)`; then `ChangeSignature` drops their `toolName`, `operation`, `nameParameter`
  (2 and 4 callers).
- Done when: `Build` 0 errors; `Search(mode: text, query: "ToolCallHint")` finds nothing in `MemberRefactoringNotFound.cs` and
  `RequireTypeForExplicitClass`; the two test classes pass.
- Defaults: retry purposes are one sentence, tool-free.
- Effort: M
- Done: 427f0720f (deviation: the `preferredTarget: class` refusal retries without `preferredTarget`; setting `class` again would repeat the failing call)

### Step 5 - Type-declaration, add-member and read refusals
- Files: `MemberEditEngine.cs`, `MemberSnippetParser.cs`, `MemberRefactoringTests.cs`, `AddMembersAsyncTests.cs`,
  `RoslynSentinel.Tests.Tools.Basic/MemberReplaceTypeToolTests.cs` (it parses `oldContent:` and `matchLine` out of the message).
- Depends on: 3, 4.
- Effect: behaviour-changing.
- Change, in `MemberEditEngine` outside the two remove methods:
  - `InsertMemberAfterAsync`, `InsertMemberBeforeAsync`, `ResolveReplaceTargetAsync` ("Could not read ... syntax tree"):
    `ReadTargetHint`, plus `WorkspaceReloadHint` with the workspace's solution path where the text names `LoadSolution`.
  - `ConvertMethodToPropertyAsync`: `ReadTargetHint`.
  - `ReplaceMemberAsync` ("declares a type, but ... is a member"): drop the tool names, keep the reason.
  - `ReplaceMemberWithAdditionsAsync` ("is not a member of a class ..."): `RetryInputsHint(set: operation=addMember)`.
  - `TypeReplaceRefusalMessage` returns the refusal exception carrying `TypeReplaceHint`.
  - Any other site that names `ModifyEnum` sets `EnumEditHint`.
  - `operation` parameters follow the Decision rule.
  `MemberSnippetParser` says "one declaration per call" and names no tool.
- Done when: `Build` 0 errors; `ToolCallHint` lines remain in `MemberEditEngine` only in `RemoveMemberAsync` and
  `RemoveMemberSetAsync`; the three test classes pass.
- Defaults: if the engine has no way to read the solution path, the reload fact is left off and the block reason stays (report it).
- Effort: M
- Done: d92ba4652 (deviation: no `addMember` retry on "not a member of a class"; it could never succeed. Three field/property tests are weaker: they lost the "one member per call" sentence)

### Step 6 - Remove path and the callable check
- Files: `MemberEditEngine.cs`, `RefactoringStructuralService.cs` (the `RemoveMemberAsync` call only), `MemberRefactoringTests.cs`,
  `MemberOutcomeFollowsCauseTests.cs`.
- Depends on: 2, 3, 5.
- Effect: behaviour-changing.
- Change, in `RemoveMemberAsync` and `RemoveMemberSetAsync`: the "Could not read ... syntax tree" sites set `ReadTargetHint` (and
  `WorkspaceReloadHint` as in step 5); the "type-level declaration ... could not delete" refusal keeps its block reason and sets
  `UnusedSymbolDeleteHint` (type declaration) or `EnumEditHint` (enum member; the enum name is the found node's parent
  `EnumDeclarationSyntax` identifier); usage refusals set `ReferencesSearchHint`. Drop the `ReplaceSnippet`/`ApplyDiff` mentions,
  the `"Member: "` prefix and the "Member(remove)" prose. Then `ChangeSignature` removes `isToolActive` from `RemoveMemberAsync`
  (25 references).
- Done when: `Build` 0 errors; `ToolCallHint` and `isToolActive` find nothing in `MemberEditEngine.cs`; the test classes pass.
- Defaults: the two tests that passed `isToolActive` assert the fact instead.
- Effort: M
- Done: d92ba4652

### Step 7 - Refinement engine
- Files: `StructuralRefinementEngine.cs`, `NameTargetLookup.cs`, `StructuralRefinementMissAdvancedTests.cs`,
  `StructuralRefinementEngineTests.cs`, `SafeDeleteTargetTests.cs`.
- Depends on: 2, 3.
- Effect: behaviour-changing.
- Change, one fact per site:
  - `SyncTypeAndFilenameAsync`: several top-level types `RetryInputsHint(set: targetTypeName)`; no type found `ReadTargetHint`.
  - `SafeDeleteSymbolAsync`: "declared in X, not in Y" `UnusedSymbolDeleteHint(declaringPath, symbol.Name)`; "has N usages" (both
    paths) `ReferencesSearchHint`; the `retryCall` lambda passed to `RequireSingleWithParts` becomes null (candidate rows carry the
    call); "has N declaration(s)" not found `ReadTargetHint`; "No declaration of symbol" `TargetNotFoundHint.From(Symbol, name)`.
  - `SelectPart` (ambiguous parts): the rows carry the call, no extra fact.
  - `RequireDeletableDeclaration`: `TargetNotFoundHint.From(Symbol, name)`.
  - In `NameTargetLookup` the no-retry case drops "rename one of them" and keeps the narrowing sentence.
- Done when: `Build` 0 errors; `ToolCallHint` finds nothing in the engine; the named test classes, `SafeDeletePartialTests` and
  `PreferenceTests` pass.
- Defaults: a site not listed here follows the plan-wide advice rule.
- Effort: M
- Done: 53f62322a

### Step 8 - Project-ambiguity retry
- Files: `DocCommentIdResolver.cs`, `ConstructionReplacer.cs`, `InvocationReplacer.cs`, `NullForgivingRemover.cs`,
  `SemanticReplaceEngine.cs`, `DocCommentIdResolverTests.cs`, `ReplacerDuplicateIdTests.cs`.
- Depends on: 1.
- Effect: behaviour-changing: the per-project retries arrive as `hints`.
- Change: `DocCommentIdResolveResult.RequireSingle` sets one `RetryInputsHint(set: projectFilter)` per project; the four
  `retryCall` builders are deleted; then `ChangeSignature` drops `retryCall` from `RequireSingle` and
  `ConstructionReplacer.ResolveDeclarationAsync` (6 callers).
- Done when: `Build` 0 errors; `DocCommentIdResolverTests`, `ReplacerDuplicateIdTests` pass.
- Defaults: the retry keeps every other argument of the caller.
- Effort: M
- Done: d457fe190 (one retry per selectable declaration; the construction retry also limits which projects are rewritten)

### Step 9 - `NullForgivingRemover` and `InvocationReplacer` throw
- Files: `NullForgivingRemover.cs`, `InvocationReplacer.cs`, `SharedMethodRemovalFinder.cs`, `SemanticReplaceEngine.cs`,
  `SemanticFindReplaceService.cs`, `NullForgivingRemoverTests.cs`, `InvocationReplacerExtensionTests.cs`,
  `SemanticReplaceUnresolvedIdTests.cs`.
- Depends on: 8.
- Effect: behaviour-changing: tool names leave the messages.
- Change: both `Fail` paths and the call-group refusal throw the family exception for their code; call-group rows stay as
  `StructuredDetail`. `SharedMethodRemovalFinder` catches `SentinelException` around `PlanAsync` and treats it as "no offer"
  (today it tests `plan.Error`). Then `ChangeSignature` drops `methodHint` from `InvocationReplacer.PlanAsync` and its facade.
  `Search(mode: symbol)` pointers state the required id form instead.
- Done when: `Build` 0 errors; the listed test classes and `MemberRemoveSetTests` pass.
- Defaults: same `ErrorCode` as today.
- Effort: M
- Done: 2788f220e

### Step 10 - `ConstructionReplacer` throws
- Files: `ConstructionReplacer.cs`, `SemanticReplaceEngine.cs` (its callers only), `SemanticReplaceUnresolvedIdTests.cs`,
  `SemanticFindReplaceConstructionTests.cs`.
- Depends on: 9.
- Effect: behaviour-changing.
- Change: `ConstructionReplacer.Fail` and its 13 call sites throw the family exception for their code. `Search(mode: symbol)`
  pointers state the required id form instead.
- Done when: `Build` 0 errors; `SemanticFindReplaceConstructionTests`, `ReplacerDuplicateIdTests` and
  `SemanticReplaceUnresolvedIdTests` pass.
- Defaults: same `ErrorCode`; own-tool prefixes are removed.
- Effort: M
- Done: fdc15eb13

### Step 11 - `SemanticReplaceEngine` throws
- Files: `SemanticReplaceEngine.cs`, `SemanticReplaceTypes.cs`, `SemanticFindReplaceService.cs`, `SemanticReplaceEngineTests.cs`,
  `SemanticReplaceUnresolvedIdTests.cs`, `SemanticFindReplaceToolTests.cs`, `ResultStatusTests.cs`, `NullForgivingRemoverTests.cs`,
  `InvocationReplacerExtensionTests.cs`, `ReplacerDuplicateIdTests.cs` (the last three read `.Error`).
- Depends on: 10.
- Effect: behaviour-changing.
- Change, new signatures (body first, every returned `ResultError` becomes a throw):
  - both `ResolveBoolMemberAsync` overloads return `Task<ISymbol>`;
  - `public static void ValidateNewName(ISymbol symbol, string newName)`;
  - `CollectSitesAsync` returns a new record `SemanticReplaceSites(List<SemanticReplaceSite> Sites, List<ReferenceEdit> Edits)`
    (the edit `reason` carries `NEW-DTO:`; role `Result`; evaluated `SemanticReplaceOutcome`, which holds a change set, not edits);
  - `PlanInvertBooleanAsync` returns `SemanticReplaceOutcome`;
  - `SemanticReplaceOutcome` loses `Error` and reports `Status => ResultStatus.Success`.
  Retarget, unsupported-site and overlap site records go into the exception details; the name-or-mode retry sets
  `RetryInputsHint`. In `SemanticFindReplaceService` the `outcome.Error` pass-on goes, the `apply.Error` rethrow becomes
  `WriteRefusal.ToException`, and the local not-found becomes a typed exception.
- Done when: `Build` 0 errors; no `ResultError?` member and no `ResultErrorException` remain in the SemanticReplace folder and
  `SemanticFindReplaceService.cs`; the listed test classes pass.
- Defaults: same `ErrorCode`; own-tool prefixes are removed.
- Effort: L
- Done: e6922dac9 (no retarget retry while other sites are unsupported, as it would be refused; the "local not-found" was the `InvalidArgument` helper; refusal tests no longer assert empty changes and sites)

### Step 12 - Named arguments
- Files: `NamedArgumentsEngine.cs`, `NamedArgumentsService.cs`, `NamedArgumentsDuplicateIdTests.cs`, `NamedArgumentsMissTests.cs`,
  `ResultStatusTests.cs`.
- Depends on: 1.
- Effect: behaviour-changing.
- Change: `SelectDocuments` returns the documents and `ResolveTargetAsync` returns the doc comment id, both throwing instead of
  returning `ResultError` (including the ambiguous one); `NamedArgumentsOutcome` loses `Error` and reports
  `Status => ResultStatus.Success`; the service throws typed exceptions for its argument checks and
  `WriteRefusal.ToException(apply.Error)`.
  The `NamedArguments:` message prefix is removed.
- Done when: `Build` 0 errors; `ResultErrorException` and `NamedArguments:` find nothing in the service; the test classes pass.
- Defaults: same `ErrorCode`, and no `TargetNotFoundHint` that was not there before; message text otherwise unchanged apart from the prefix.
- Effort: M
- Done: 23ca54756 (deviation: two file misses can now also hint a workspace listing)

### Step 13 - Extraction and docs service
- Files: `RefactoringExtractionDocsService.cs` and the tests that assert its message prefixes.
- Depends on: area plan 2.
- Effect: behaviour-changing: message prefixes go.
- Change: the 4 `apply.Error` rethrows become `WriteRefusal.ToException`; in `ExtractMethod` the argument branch throws
  `InvalidArgumentException` and the engine-failure branch (dynamic `result.ErrorCode`) throws
  `WriteRefusal.ToException(new ResultError(...))` with the same code and facts; the `UsingDirective:`, `SummaryComment:` and
  `ExtractMethod:` prefixes are removed; the unused `ActiveToolSurface` field and constructor parameter are removed (DI uses
  `TryAddSingleton`, tests use `ActivatorUtilities`).
- Done when: `Build` 0 errors; `ResultErrorException`, `ActiveToolSurface` and the three prefixes find nothing in the file.
- Defaults: if a remaining use of the surface field exists, leave the field and report it.
- Effort: S
- Done: 962e75c97

### Step 14 - Structural service: rethrows, aggregates, catches
- Files: `RefactoringStructuralService.cs` and the tests that stop compiling or assert the old text.
- Depends on: 6.
- Effect: behaviour-changing for `SyncTypeAndFilename` unexpected errors only.
- Change: the `apply.Error` rethrows become `WriteRefusal.ToException`; the 3 batch aggregates throw `EditRefusedException` with
  the batch code and engine facts; the 3 catches that append `ModifyEnum` text throw
  `WriteRefusal.ToException(mappedError with { Facts = [.. existing, new EnumEditHint(filePath, enumName)] })`; the
  `SyncTypeAndFilename` catch-all is deleted.
- Done when: `Build` 0 errors; `ResultErrorException` finds nothing in the file; `MemberOutcomeFollowsCauseTests`,
  `MemberRemoveTests`, `MemberRemoveSetTests`, `MemberReplaceTypeToolTests`, `MemberInsertAnchorTests` pass.
- Defaults: if the `ToException` route loses a field a test asserts (`Trace`, a hint), RESCOPE.
- Effort: M
- Done: 962e75c97 (failed enum member edits no longer carry `Trace`)

### Step 15 - Structural service: hints, removal offer, surface field
- Files: `RefactoringStructuralService.cs`, `DeclarationService.cs`, `SharedMethodRemovalFinder.cs`, `MemberRemoveSetTests.cs`,
  `RoslynSentinel.Tests.Server/MemberEditHintRenderingTests.cs` (new), tests that assert the old prefixes or notes.
- Depends on: 3, 9, 14.
- Effect: behaviour-changing: `replaceCall` and `removeCall` leave `structuredDetail`; the calls are in `hints`.
- Change: remaining `ToolCallHint` sites set facts (`EnumEditHint`, `RetryInputsHint(set: operation=addMember)`,
  `SharedMethodRemovalHint`); the precheck's `skipPrecheck: true` advice becomes `RetryInputsHint(set: skipPrecheck=true)`; the
  two `GetFileOutline` notes on a successful remove and other advice with no carrier are dropped; the `Member:`, `TypedMember:`,
  `ModifyModifier:`, `ModifyAttribute:`, `ModifyBaseType:`, `SyncTypeAndFilename:` message prefixes are removed, and the
  `Declaration:` prefix in `DeclarationService.InvalidArgument` (with its "part of the wire text" comment); `SharedMethodRemovalOffer` loses `ReplaceCall`/`RemoveCall`; the `ActiveToolSurface` field goes
  once no use remains.
- Done when: `Build` 0 errors; `ToolCallHint`, `ActiveToolSurface` and those prefixes find nothing in the two services;
  `MemberRemoveSetTests`, `MemberEditHintRenderingTests`, `DeclarationServiceTests`, `DeclarationToolTests` pass.
- Defaults: a success-path note with no fact carrier is dropped and listed in the report.
- Effort: M
- Done: 962e75c97 (the `skipPrecheck` and `addMember` retries are offered only after an in-memory trial succeeds; `TypedMember` on an enum gives the route in words; two "call GetFileOutline" success notes dropped)

### Step 16 - Close-out
- Files: the ratchet baselines, `plan_roadmap_layering_and_project_splits.md`, this plan.
- Depends on: 2 to 15.
- Effect: text-neutral.
- Change: check by search that no scope file holds `ToolCallHint`, `isToolActive`, `ActiveToolSurface`, `ResultErrorException`,
  `new ResultError(` outside a `WriteRefusal.ToException` argument, or a `"Member:"`, `"TypedMember:"`, `"UsingDirective:"`,
  `"SummaryComment:"`, `"ExtractMethod:"` (log messages excepted), `"ModifyModifier:"`, `"ModifyAttribute:"`,
  `"ModifyBaseType:"`, `"SyncTypeAndFilename:"`, `"NamedArguments:"`, `"Declaration:"` or `"SemanticFindReplace` message prefix, and that the `// TODO:` markers this plan
  settles are gone (`MemberEditEngine`, `MemberRefactoringNotFound`); regenerate the ratchet baselines and `hint_gaps.md`; update
  the roadmap area table (row 3 done; the Q1 and default file assignments on rows 4 to 7).
- Done when: `Build` 0 errors; the ratchet classes and the gates listed under "Tests and measurement" pass.
- Defaults: a leftover site is fixed if it is in a scope file, else listed for its area.
- Effort: S
- Done: a9e51572d (the `DeleteUnusedSymbol` hint on the type-declaration remove refusal is dropped, as that delete would fail too; from reading the code)

## Out of scope

Area plans 4 to 7; "Missing write guards" (TODO.md); class splits; `SpeculativeAdvice` and `ToolCallContext` (Phase 6); the
`fileFilter`-matches-nothing success of `removeNullForgiving` (a filter, not a named lookup).

## Risks and open decisions

- Anchors and step details were taken at 36b5f2e6f, before area plan 2 (being implemented by another session, 2026-12-19). Re-run
  `scripts/Verify-PlanAnchors.ps1` after it lands; a step whose sites area plan 2 changed is adjusted, not re-designed.
- Unverified (nothing was built): edit counts, and that multi-targeted projects yield equal symbols in the over-count filter.

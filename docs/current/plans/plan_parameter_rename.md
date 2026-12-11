# Plan: rename a parameter or local in one semantic call (RenameSymbol snippet route and counterpart cascade)

**Status:** IMPLEMENTED 2026-12-10. Step 1 54f02c55, 2 37161c9d, 3 c9fe4ff7 + 15fb5455, 4 f9755746, snippet fix 72c7ab6d, 5-6 642a44bc + 9d90732d, 7 e7cc7de8, 8 c77d03f1, 9 65c501f5, 10 the closing commit. `ChangeSignature` rename work and type change are phase 2.

## Progress

| Item | State | Effort |
| --- | --- | --- |
| Parameter rename phase 1: `RenameSymbol` snippet route and counterpart cascade | done | L |
| Parameter rename phase 2: `ChangeSignature` rename and hierarchy edits ([plan](plan_parameter_rename_phase2.md)) | **next**, approved | L |
| Parameter type change | deferred | U |

## Problem

Source doc: [blocking_error_no_tool_renames_a_parameter.md](../blockers/blocking_error_no_tool_renames_a_parameter.md)
(roslynsentinel-1d, 2026-12-10; its "Suggested direction" is the starting design).

No tool renames an existing parameter of a method, constructor or local function:
- `ChangeSignature`'s description says "Cannot change an existing parameter's type or name".
- `RenameSymbol` targets by `docCommentId` only; parameters have no doc-comment id and `Search(mode: symbol)`
  does not return them.
- `ParameterEdit` has no rename (probed by roslynsentinel-1d, 2026-12-10, dry calls only).

Evidence: `plan_resolver_reads_and_ratchet.md` Q39 (session roslynsentinel-1d, tab "Plan-design resolver reads and
ratchet") is blocked on renaming the `containingType` parameter on 5 tools (`Search`, `LocateSymbol`, `FindReferences`,
`GetFileOutline`, `QualifyCrefs`) plus the `WorkspaceTools` facade: 43 named-argument uses in 17 test files, 24 quoted
uses in 11 C# files, golden catalogs in `Tests.Harness` and `Tests.ModelEval`. Its probe (2026-12-10, `96af5ee4`):
`InspectSymbol(contextSnippet: ..., aspect: info)` resolves a parameter (kind `Parameter`, no doc-comment id) and
`aspect: blastRadius` lists its named-argument uses, so snippet resolution of a parameter already works.

Caller requirements (roslynsentinel-1d message, 2026-12-10; evidence in
`docs/current/blockers/blocking_error_no_tool_renames_a_parameter.md`):
1. Target by `filePath` + `contextSnippet`, resolving from a use in the method body as `InspectSymbol` does.
2. Named arguments update in every project, test projects included (43 uses in 17 test files).
3. No interface or override cascade needed: the tool methods are not interface members; the `WorkspaceTools` facade
   (`WorkspaceTools.cs:360`) forwards to `SearchSolutionTool` and is renamed separately.
4. String-literal wire names show in `residualMentions` for hand fixes (`AgentIdentityCapture.cs` `ReadString`,
   `SymbolNotFoundDetail`/`NotFoundMemberInventory` hint text, `Tests.Harness` `FaultScenarios.cs:133` JSON, both
   `ToolSurfaceGolden` `_catalog.json` files).
5. Locals work through the same route.
6. Scope of the caller's rename (blocker committed `1a64bd25`): 5 tools, the `WorkspaceTools` facade and
   `SummaryComment`'s `containingTypeName`. Plan 4's rename step waits for this plan to be implemented; message
   roslynsentinel-1d then.

Owner intake (2026-12-10): blocker, no fallback in use yet. Changing a parameter's type and extra parameter kinds
(lambda, primary constructor, record positional) are in v1 if S-M, v2 if L.

## Grounding (2026-12-10, HEAD `1a64bd25`)

- `RenameSymbolTool` `Tools.Basic/RefactoringSignatureTools.cs:19` (115 lines) -> `RefactoringSignatureService.RenameSymbol`
  `Services.Basic/Refactoring/RefactoringSignatureService.cs:80` (614) -> id-only `ResolveFromWireAsync` (`:116`) ->
  `BasicRefactoringEngine.RenameSymbolAsync` `Engines.Basic/BasicRefactoringEngine.cs:579-627` (file 2030 lines), which calls
  `Renamer.RenameSymbolAsync(..., SymbolRenameOptions{RenameInComments=false, RenameInStrings=false})` (`:602`) on the symbol it
  is handed. No symbol-kind refusal exists. `updatedHandle` needs a doc-comment id (`TryResolveUpdatedHandleAsync` `:646`).
- `ResidualMentionScanner` (`Engines.Basic`, 382) is a case-sensitive whole-word text scan over `.cs` plus
  `.json .md .ps1 .csproj ...` under the solution root; it does not exclude unrelated same-named identifiers.
- Snippet resolver: `SnippetSymbolLocator.FindSymbolAtSnippetAsync` (`Engines.Basic/SnippetSymbolLocator.cs:35`, 324 lines),
  plus an `expectedName` overload (`:72`). `RefactoringSignatureService` already holds `SymbolNavigationEngine`; Services.Basic ->
  Engines.Basic is a legal edge. `PreviewRenameImpact` has its own inline snippet resolver (second, unshared).
- `ChangeSignature`: hand-built rewrite in `SignatureEditEngine.ChangeSignatureAsync` (`Engines.Basic`, file 2410 lines,
  `:1200-1820`); `ExistingParameterSpec(int OriginalIndex)` has no name/type; refusal `RefuseUnchangeableParameterList`
  (`CoreRefactoringService.cs:242-264`); wire DTO `ChangeSignatureParameterInput` already has `Name`/`Type`. Body uses and
  `<param>` docs are never rewritten.
- Prior attempt: `plans/closed/plan_rename_symbol_snippet_locator.md` (closed 2026-11-08) designed an opaque `SSL1:` token in
  `docCommentId`, rejecting extra parameters; never built in C# (manifest claim "built" is stale).
- Schema budget: `ClaudeLeanSchemaBudgetTests.CoreSurface_TotalSchemaSize_IsWithinBudget` (`Tests.Server`), budget 51000,
  measured 50870 on 2026-12-10 (headroom 130). `RenameSymbol` 1505 chars, `ChangeSignature` 2195.
- Overlaps: no open plan splits the touched files; four plans touch them (`plan_error_codes_follow_cause`,
  `plan_unknown_parameter_rejection_reduction`, `plan_resolver_reads_and_ratchet`, `plan_shared_tool_execution_pipeline`),
  listed with what each owns under "Execution rules". No dirty C# files.

### Probes (2026-12-10)

- **Renamer spike** (Roslyn 5.12.0, `AdhocWorkspace`, Lib + Tests projects, public `Renamer.RenameSymbolAsync`; script and
  output `<scratch>\plan_design_parameter_rename\spike\`):
  - Parameter: declaration, body uses, `nameof`, `<param name>`, `<paramref name>` and a named argument in the other project
    all renamed. `RenameInStrings=true` also renamed the C# literal `"containingType"`.
  - Collision (new name = existing local, or another parameter): not refused; the result has CS0136/CS0841 or
    CS0100/CS0229/CS1740.
  - Override, abstract, interface, implementation: no cascade. Only the chosen declaration and named arguments bound to it
    change (`b.V(value: 1)` through the base stays).
  - Local, lambda parameter, local-function parameter, class primary-constructor parameter (incl. named arg `seed:`), record
    positional parameter (renames the parameter, the named arg and `r.Amount`): all work.
- **Snippet locator** (live `InspectSymbol(aspect: info)` on `Tools.Basic/SymbolRelationshipTools.cs`, `FindReferencesTool`):
  - `contextSnippet: "string? containingType = null,"` (the parameter's declaration) resolved to `System.String`.
  - `contextSnippet: "containingType: containingType, includeTests: includeTests"` resolved to the callee's parameter
    (`SymbolRelationshipService.cs:352`), not the tool method's own.
  - The `expectedName` overload (`:72`) only matches member-level declarations, the start symbol or an enclosing header
    declaration, so it would return null for a parameter declaration snippet (read, not run).

## Decision

- **D4 (2026-12-10, probe): all parameter kinds in v1.** Method, constructor, local-function, lambda, class
  primary-constructor and record positional parameters need no extra code: the Renamer spike renamed each correctly.
- **D7 (2026-12-10, probe): locals in v1** through the same route (spike).
- **D11 (2026-12-10, investigation): the existing compile gate refuses a colliding rename, dryRun included.**
  `ValidateAndApplyService.ValidateAndApplyAsync` (`Common/ValidateAndApplyService.cs:23`) refuses when validation
  `IsError` (introduced-error delta) before its dryRun branch. No new collision check; a test pins it.
- **D12 (2026-12-10, investigation -> implementer default): no-id symbols.** `updatedHandle` stays null (already tolerated,
  `RenameSymbolView.cs:16`). `RecordRenameEffect` (`RefactoringSignatureService.cs:226-233`) is skipped for a symbol with no
  doc-comment id: the effect is keyed by simple name and `ZeroHitEvidence.For` (`Services.Basic/Navigation/ZeroHitEvidence.cs:15`)
  would show "renamed containingType to ..." on a later unrelated zero-hit `Search(mode: symbol)`; parameters and locals are
  never `Search(mode: symbol)` targets.
- **D1 (2026-12-10, owner, group A row R1 amended): both entry points, one rename engine.** `RenameSymbol` gains the snippet
  route; `ChangeSignature` accepts a kept entry with a new name (`{originalIndex, name}`) and performs it through the same
  Renamer path instead of refusing ("ChangeSignature should just call RenameSymbol rather than forcing a second call").
  Feasibility of one validated write is Q16.
- **D8 (2026-12-10, owner, R1): `symbolName` required on the snippet route.** A new `SnippetSymbolLocator` method resolves
  every `symbolName` token in the snippet: one distinct symbol is renamed; several are refused `Ambiguous` with a verified
  ready `RenameSymbol` call per candidate (its declaration line); none is not-found listing what the snippet resolves. Why:
  start-of-snippet resolution picks `System.String` or the callee's parameter (locator probe); the old name is free for
  strong callers.
- **D9 (2026-12-10, owner, R1): extra parameters, not the `SSL1:` token.** `filePath`, `contextSnippet`, `lineBefore`,
  `lineAfter`, `symbolName` on `RenameSymbol`; exactly one of `docCommentId` and `filePath` + `contextSnippet` + `symbolName`;
  `projectName` optional on the snippet route. Reopens the closed `plan_rename_symbol_snippet_locator.md` decision (no
  second parameter). Schema budget raised to measured + 200 in the step.
- **D10 (2026-12-10, owner): ChangeSignature renames kept entries** (replaces the R1 refusal-with-retry); see D1.
- **D2 (2026-12-10, owner): counterpart cascade behind a toggle.** A parameter rename can also rename the same-position
  parameter on overrides, the overridden/base declaration, interface members and implementations, so names do not drift
  and no follow-up calls are needed. The public Renamer does not cascade (spike; also dotnet/roslyn discussion #46129,
  unanswered), so the tool enumerates counterparts (transitive closure, mapped by ordinal) and renames each in sequence on
  the evolving solution, one write. Default and parameter name: Q18.
- **D17 (2026-12-10, owner): ChangeSignature changes an interface/implementer pair together (option C).** Scope: D19.
- **D16 (2026-12-10, owner): ChangeSignature rename mixed with reorder/add/remove = one write in memory, deferred to
  phase 2** ("not needed for the other session"): reorder first through the unchanged engine, apply its changes to an
  in-memory solution, rename there (method re-found by file + name + new parameter types), one write and changeId.
  What ChangeSignature does with a rename entry in this plan: Q20.
- **D18 (2026-12-10, owner): `renameCounterparts`, default `true`.** Metadata counterparts are skipped and listed in the
  result as a typed list.
- **D19 (2026-12-10, owner): across an interface/implementer pair, ChangeSignature renames only** (via the D2 cascade);
  reorder/add/remove across the pair stays refused and stays with TODO.md:93. Applies with D16 (phase 2).
- **D20 (2026-12-10, owner): ChangeSignature keeps refusing a rename entry in this plan**; the refusal carries a ready
  `RenameSymbol` call per renamed entry (snippet = the parameter's declaration line), and the description's "Cannot change
  an existing parameter's type or name" points at `RenameSymbol` instead. Phase 2 replaces it.
- **D3 (2026-12-10, owner): parameter type change moves to phase 2** with D16 (same ChangeSignature engine work and
  in-memory route); not needed by the caller.
- **D5 (2026-12-10, owner): scoped residual scan.** A `ResidualMentionScanner` overload taking one document and a text span
  (reusing `ClassifyCSharp`); locals, lambda and local-function parameters scan only their containing member; method,
  constructor and primary-constructor parameters keep the full scan. SemanticFindReplace was ruled out (no member scope,
  no reusable classifier).
- **D13 (2026-12-10, owner): PreviewRenameImpact moves onto the D8 locator method** as the last, independent step (can be
  cut without affecting the caller).
- **Readiness (plan-design, 2026-12-10): independent review clean at `73cb3376`** (four rounds, sonnet reviewer; rounds
  1-3 findings fixed in the plan, round 4 clean). Step list and slice map approved by the owner 2026-12-10.
- **D6 (2026-12-10, owner): string literals are reported only**, in `residualMentions` (String bucket); no
  `renameInStrings` parameter.

## Current design

Built (this plan):
- `RenameSymbol` gains `filePath`, `contextSnippet`, `lineBefore`, `lineAfter`, `symbolName` (D9) and `renameCounterparts`
  (default `true`, D18). Exactly one of `docCommentId` and the snippet route; `projectName` optional on the snippet route.
- New `SnippetSymbolLocator.FindNamedSymbolInSnippetAsync` resolves the `symbolName` tokens in the snippet; several
  distinct symbols are refused `Ambiguous` with a verified ready call per candidate (D8).
- New `ParameterRenameCascade` (Engines.Basic) enumerates counterparts transitively, maps them by ordinal and renames them
  in sequence on the evolving solution; one write; metadata counterparts skipped and listed (D2, D18).
- Every parameter kind and locals (D4, D7). Collisions refused by the existing compile gate (D11). No-id symbols:
  `updatedHandle` null, no Renamed edit effect (D12). String literals reported only (D6). Scoped residual scan for locals,
  lambda and local-function parameters (D5).
- `ChangeSignature` rename entries stay refused, with a ready `RenameSymbol` call (D20).
- `PreviewRenameImpact` resolves through the same locator method (D13).

Left out: phase 2 (D16 mixed ChangeSignature renames, D19, D3 type change); reorder/add/remove across a pair (TODO.md:93).

Exceptions: schema budget raise (D9; formula measured + 200).

## Design review (2026-12-10, checklist items 1-7 and 13)

1. **Named types: pass.** New wire item `ParameterCounterpart` (NEW-DTO below); engine-internal `SymbolDeclarationSnippet`
   (Step 1) and `ParameterCascadeRenameResult` (Step 3), each with a NEW-DTO block; Ambiguous rows reuse `AmbiguousCandidate`
   (`Common/AmbiguousCandidate.cs:4`) through `ToolAmbiguousMatchException` (`Common/ToolException.cs:210`); counterpart
   enumeration returns `IReadOnlyList<IParameterSymbol>`, no tuple.
2. **One definition: pass with Step 5.** Selector refusal texts go in a new `RenameSymbolMessages` static class; the ready
   calls are built with `ToolCallHint.Call` (`Common/ToolCallHint.cs:72`); tests assert `ToolErrorCode` values, not text.
3. **Reuse: pass.** `SnippetSymbolLocator` (extended, not duplicated), `ResidualMentionScanner.ClassifyCSharp` (reused by
   the scoped overload), `ItemOutcome` (`Common/OperationOutcome.cs:19`) for the counterpart status, `ToolParams` constants,
   `ToolCallHint.Call`. Rejected: `SymbolNavigationEngine.FindImplementationsForMemberAsync` (one level down only, instance
   member of a large engine; the cascade needs both directions transitively, a few `SymbolFinder` calls);
   `SkippedCallSite` (call-site role); a reusable SemanticFindReplace scan (none exists, D5).
4. **Layering and size: pass with placement notes.** New logic goes in new Engines.Basic files (`ParameterRenameCascade.cs`,
   `ParameterCounterpart.cs`) and in `SnippetSymbolLocator.cs` (324 lines). `BasicRefactoringEngine.cs` (2030 lines) gets
   only a flag, a result property and the residual-scope switch (about 20 lines; the logic lives in the new file).
   Nothing in `Common`. `RefactoringSignatureService` (614) holds selection and validation; the tool stays thin.
5. **Blast radius: pass.** `RenameSymbolTool`: 18 test call sites in 7 files, all named arguments (new optional
   parameters are safe). `RefactoringSignatureService.RenameSymbol`: 11 positional calls in `EditEffectEmitterTests` (6),
   `ResponseHintsWireShapeTests` (4) and `EditEffectSliceFourTests` (1), so new service parameters are appended last and
   optional. `BasicRefactoringEngine.RenameSymbolAsync`:
   2 callers. Next change to the refusal or hint wording touches `RenameSymbolMessages` only.
6. **Structured: pass.** Counterparts are a typed list (member, file, line, `ItemOutcome`); ambiguity is
   `ToolErrorCode.Ambiguous` with `AmbiguousCandidate` rows; selector errors are `ToolErrorCode.InvalidArgument`.
7. **Simplicity: pass.** Simplest version: the snippet route on `RenameSymbol` with no guard and no cascade (about two
   slices). The guard is required by the locator probe (wrong symbol otherwise); the cascade is an owner decision (D2) and
   reuses the Renamer per counterpart rather than a new rewrite. No enabling refactor is needed: the Renamer already takes a
   `Solution`, so chaining needs no split of `RenameSymbolAsync`.
13. **Envelope: pass.** `counterparts` is a payload field on `RenameSymbolView`; no new top-level key.

NEW-DTO: ParameterCounterpart (Item, Engines.Basic)
Evaluated: SkippedCallSite - call-site role with a free-text reason, no status; AmbiguousCandidate - candidate row for a
refusal, no outcome; ResidualMention - text hit, not a symbol.
Wire impact: new tool output field (`counterparts` on `RenameSymbol`).

## Tests and measurement

No eval or live measurement: the behaviour is deterministic and covered by in-process tests. Fixtures are
`InMemoryWorkspace` with `FakeWorkspaceManager` (tool tests, `Tests.Tools.Basic`, as `RenameSymbolTests`) and
`FakeWorkspaceManager.ReadWrite()` or an `AdhocWorkspace` solution (engine tests, `Tests.Engines.Basic`, as
`SnippetDeclaredNameResolutionTests`). No out-of-process work.

| # | Test (class.method) | Behaviour (decision) | Asserts | Pass |
| --- | --- | --- | --- | --- |
| T1 | `SnippetNamedSymbolResolutionTests.DeclarationSnippet_ResolvesTheParameter` | D8 | returned symbol is `IParameterSymbol`, name, containing method | not `System.String` |
| T2 | `SnippetNamedSymbolResolutionTests.NamedArgumentLabelAndValue_IsAmbiguous` | D8 | `ToolAmbiguousMatchException`, 2 candidates (callee parameter, own parameter) | both rows present |
| T3 | `SnippetNamedSymbolResolutionTests.AmbiguousCandidates_RetryResolvesEachCandidate` | D8 verified retry | each candidate's `FilePath` + `ContextSnippet` + `LineBefore` resolves to exactly that symbol | all resolve |
| T4 | `SnippetNamedSymbolResolutionTests.NameNotInSnippet_ReturnsNull` | D8 | null | null |
| T4b | `SnippetNamedSymbolResolutionTests.NamedArgumentToMetadataCallee_ResolvesOwnParameter` | D8 metadata drop | `Foo(value: value)` with a framework callee resolves the caller's parameter | resolves |
| T5 | `SnippetNamedSymbolResolutionTests.Local_UseAndDeclaration_ResolveTheLocal` | D7 | `ILocalSymbol` | resolves |
| T6 | `ResidualMentionScannerScopedTests.ScopedScan_IgnoresMentionsOutsideTheSpan` | D5 | mention count and buckets inside vs outside span | outside excluded |
| T7 | `ResidualMentionScannerScopedTests.ScopedScan_ClassifiesCommentAndString` | D5 | `ResidualBucket` per hit | Comment, String |
| T8 | `ParameterRenameCascadeTests.InterfaceParameter_FindsImplementations` | D2 | counterpart set (members) | all implementations |
| T9 | `ParameterRenameCascadeTests.OverrideParameter_FindsBaseAndSiblingOverrides` | D2 transitive | counterpart set | base + other overrides |
| T10 | `ParameterRenameCascadeTests.MetadataBase_IsSkipped` | D18 | outcome `ItemOutcome.Skipped` for `object.Equals(object)` | skipped, override renamed |
| T11 | `ParameterRenameCascadeTests.Cascade_RenamesNamedArgumentsThroughBaseType` | D2 | no old-name named argument left (semantic: argument binds to renamed parameter) | 0 left |
| T12 | `RenameSymbolEngineParameterTests.CounterpartsOff_RenamesOnlyTheChosenSide` | D18 | other side keeps old name | unchanged |
| T13 | `RenameSymbolEngineParameterTests.LocalRename_ResidualScanStaysInMember` | D5 | residual mentions only inside containing member | none outside |
| T14 | `RenameSymbolEngineParameterTests.ParameterKinds_Rename` (TestCase: method, ctor, local function, lambda, primary ctor, record positional) | D4 | new name bound, compilation has no new errors | 6 pass |
| T15 | `RenameSymbolSnippetRouteTests.Parameter_RenamesAcrossProjects` | D1, D9, caller req. 2 | named argument in second project bound to new name; `<paramref>` updated; `changeId` set | pass |
| T16 | `RenameSymbolSnippetRouteTests.BothSelectors_IsInvalidArgument` / `.NoSelector_IsInvalidArgument` / `.SnippetWithoutSymbolName_IsInvalidArgument` | D9 | `ToolErrorCode.InvalidArgument` | pass |
| T17 | `RenameSymbolSnippetRouteTests.Collision_IsRefused_DryRunToo` | D11 | error result, no file changed, for `dryRun` false and true | pass |
| T18 | `RenameSymbolSnippetRouteTests.Parameter_NoRenamedEffect_UpdatedHandleNull` | D12 | no `EditEffectKind.Renamed` recorded; `updatedHandle` null | pass |
| T18b | `RenameSymbolEngineParameterTests.CtorParameterRenamedToNeighbourPropertyName_UpdatedHandleNull` | D12 | ctor parameter `name` -> `Name` beside property `Name`: `UpdatedHandle` null | not the property's handle |
| T19 | `RenameSymbolSnippetRouteTests.StringLiteral_ReportedInStringBucket` | D6 | residual summary has a String-bucket hit; literal unchanged | pass |
| T20 | `RenameSymbolSnippetRouteTests.Counterparts_ListedInResult` | D2, D18 | `counterparts` rows with `ItemOutcome` | pass |
| T21 | `RenameSymbolSnippetRouteTests.ProjectNameOptional_OnSnippetRoute` | D9 | success without `projectName` | pass |
| T22 | `ChangeSignatureDescriptionAndRefusalTests.ChangeSignature_OriginalIndexWithNewName_IsRefusedAndShapeSnippetResolvesTheParameter` | D20 | `ToolErrorCode.InvalidArgument`, nothing written; `GetChangeSignatureTargetShapeAsync(..., includeParameterSnippets: true).ParameterSnippets[index]` fed to `FindNamedSymbolInSnippetAsync` with the old name resolves that parameter (the refusal text is built from the same snippet, so no text parsing) | pass |
| T23 | `DiscoveryEngineTests.PreviewRenameImpact_DeclarationSnippet_ResolvesParameter` | D13 | preview target is the parameter | pass |
| T26 | `RenameSymbolSnippetRouteTests.SnippetWithoutTheName_IsNotFound` | D8, tool authoring rules | `ToolErrorCode.NotFound`, nothing written | pass |
| T27 | `RenameSymbolSnippetRouteTests.NamedArgumentLabelAndValue_IsAmbiguousWithResolvableRows` | D8 end to end | `ToolErrorCode.Ambiguous`; 2 `AmbiguousCandidate` rows; for each row, a fresh `InMemoryWorkspace` call with that row's `FilePath` + `ContextSnippet` + `LineBefore` and the same `symbolName` succeeds and the renamed declaration is that row's symbol (checked by binding, as T15) | pass |
| T29 | `RenameSymbolSnippetRouteTests.RecordPositionalParameter_RenamesParameterAndProperty` | D4 record case through the snippet route (`MapRecordParameterToProperty`) | parameter, property and member-access uses bound to the new name | pass |
| T28 | `EditEffectNoteWiringTests` new `[TestCase("RenameSymbol", "symbolName", ...)]` beside `:63` | Step 6 identity fallback | term read from `symbolName` when `docCommentId` is absent | pass |
| T24 | Existing `RenameSymbolTests`, `RenameNamespaceTests`, `RenameSymbolRenamesFileTests`, `DocCommentIdNotFoundCandidateTests`, `SnippetDeclaredNameResolutionTests`, `ChangeSignatureDescriptionAndRefusalTests`, `DiscoveryEngineTests` | regression | unchanged | green |
| T25 | `ClaudeLeanSchemaBudgetTests.CoreSurface_TotalSchemaSize_IsWithinBudget`, tool-surface golden tests, `ArchitectureDocFreshnessTests` | surface | budget, goldens, generated doc | green after regeneration |

Schema and description size (unit: characters, claude-lean total): budget 51000 (`ClaudeLeanSchemaBudgetTests.cs:49`
`AdvancedTotalBudget`, `:57` `BasicTotalBudget`), measured 50870 on 2026-12-10 (`.roslynsentinel/schema-sizes/claude-lean-*.txt`),
headroom 130. Estimated delta +450 to +650 (`RenameSymbol` parameters, unmeasured) and about +21 (`ChangeSignature`
description). Answer: raise both totals to measured + 200 (owner, D9), with a header comment naming this plan and the
exception to the file's "measured rounded up to the next 500" convention (`ClaudeLeanSchemaBudgetTests.cs:5`). Per-tool cap
5000 (`:58-59`): `RenameSymbol` at 1505 stays far below. Regeneration: `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1` for both
`ToolSurfaceGolden/_catalog.json` files (`Tests.Harness`, `Tests.ModelEval`); `ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1` for
`docs/generated/architecture_tools.md` via `ArchitectureDocFreshnessTests`.

## Execution rules

Run mode: Batched - 10 steps with several senior engine slices and two regeneration points; an orchestrator keeps the
order and the single-build rule.

- `Build` 0 errors before each commit; the test baseline is 0 failures; run one `Build`/`RunTest` at a time.
- **Steps 5 and 6 are committed together**: Step 5 alone changes the `RenameSymbol` schema and leaves the schema budget,
  tool-surface golden and `ArchitectureDocFreshnessTests` red until Step 6 regenerates them.
- Running tests, measuring the schema total and regenerating goldens and generated docs are dispatcher actions, never
  implementer actions (implementers do not run tests).
- Overlap (checked 2026-12-10; re-check `Git(status)` on each step's files before dispatch; a dirty file another session
  holds is a `HOLD` request through `peer-coordination`, not an edit):
  - `plan_error_codes_follow_cause` (IN PROGRESS) owns the throw sites in `RefactoringSignatureService` (`:173`, `:350`) and
    `BasicRefactoringEngine`; leave them.
  - `plan_unknown_parameter_rejection_reduction` (IN PROGRESS) owns the unknown-parameter hint table in
    `ToolArgumentValidator`; Step 6 only deletes the `RenameSymbol` entries made false by Step 5.
  - `plan_resolver_reads_and_ratchet` (DRAFT, session roslynsentinel-1d) will edit `SnippetSymbolLocator.cs` and
    `AgentIdentityCapture.cs`; it waits for this plan, so this plan lands first and that session re-grounds after.
  - `plan_shared_tool_execution_pipeline` (DRAFT) Step 14a may later remove the try/catch in the touched services.
  - No baseline-dependent step: every check is a deterministic test at the step's own commit.
- Caller: after Step 7 is committed, message roslynsentinel-1d ("plan_parameter_rename Steps 1-7 committed at <hash>;
  RenameSymbol renames parameters by filePath + contextSnippet + symbolName; restart your server first").
- New `.cs` test files go in existing test projects (`Tests.Engines.Basic`, `Tests.Tools.Basic`, `Tests.Engines.Advanced`);
  no new project.

| Step | Files | Edits | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 3 | ~5 | Engines.Basic, Tests.Engines.Basic | D1: 3 files, 10 edits | implementer-senior (Roslyn token resolution) |
| 2 | 2 | ~3 | Engines.Basic, Tests.Engines.Basic | D1 | implementer |
| 3 | 3 | ~3 (new files) | Engines.Basic, Tests.Engines.Basic | D1 | implementer-senior (Roslyn hierarchy APIs) |
| 4 | 2 | ~6 | Engines.Basic, Tests.Engines.Basic | D1 | implementer-senior |
| 5 | 4 | ~12 | Tools.Basic, Services.Basic | over D1 files | implementer-senior |
| 6 | 4 hand-edited + regenerated (see step) | ~6 | Server.Advanced, Tests.Server | over D1 files | implementer-senior |
| 7 | 1 | new file | Tests.Tools.Basic | - | test-writer |
| 8 | 5 hand-edited + regenerated | ~8 | Engines.Basic, Services.Basic, Tools.Basic, Tests.Tools.Basic | over D1 files | implementer-senior |
| 9 | 2 | ~3 | Engines.Basic, Tests.Engines.Advanced | D1 | implementer-senior |
| 10 | 4 docs | ~4 | docs | - | main session |

Pairs: Steps 1, 2 and 3 touch disjoint files and none references another's new members (no skeleton needed); run two at a
time, the dispatcher builds. Step 7 (tests only) pairs with Step 8 or Step 9. Step 9 depends only on Step 1 and can pair
with any later step except Step 8's regeneration.

## Steps

### Step 1 - Named-symbol snippet resolution
- Files: `RoslynSentinel.Engines.Basic/SnippetSymbolLocator.cs`; `RoslynSentinel.Engines.Basic/SymbolDeclarationSnippet.cs` (new);
  `RoslynSentinel.Tests.Engines.Basic/SnippetNamedSymbolResolutionTests.cs` (new)
- Depends on: none
- Effect: text-neutral (new members, no production caller)
- Change:
  - `public sealed record SymbolDeclarationSnippet(string FilePath, int Line, string ContextSnippet, string? LineBefore)`
    (NEW-DTO: SymbolDeclarationSnippet (Item, Engines.Basic); Evaluated: AmbiguousCandidate - a refusal row with 8 fields
    incl. kind/signature/counted, wrong role for "where a symbol is declared"; SnippetFailureDetail - describes a failed match;
    Wire impact: none). One definition of "a snippet that resolves this symbol's declaration", used by Step 1's candidate
    rows and Step 8's ready call.
  - `public static Task<SymbolDeclarationSnippet?> GetDeclarationSnippetAsync(Solution solution, ISymbol symbol,
    CancellationToken cancellationToken)` in `SnippetSymbolLocator`: first source location; `ContextSnippet` = that line's
    text trimmed; `LineBefore` = the previous non-blank line when the trimmed text alone does not match exactly one place
    by the test the locator itself uses (`SnippetLookup.TryResolve`, as `SeveralDeclarations` does at `:241`); null for a
    symbol with no source location. `FilePath` is the document's file path (the form `AmbiguousCandidate.FilePath`
    already uses at `SeveralDeclarations`, `:226`).
  - `public static async Task<ISymbol?> FindNamedSymbolInSnippetAsync(Document document, string contextSnippet,
    string symbolName, string? lineBefore, string? lineAfter, CancellationToken cancellationToken)`: match the snippet with
    `SnippetLookup.ResolveOrThrow` (as the existing overloads do); collect every identifier token in the match span whose
    `ValueText == symbolName`; resolve each with `model.GetDeclaredSymbol(token.Parent)` (parameter, local declarator,
    single-variable designation, foreach/catch variable, member) else `model.GetSymbolInfo(token.Parent).Symbol`; apply
    `MapRecordParameterToProperty` as the other overloads do; drop symbols with no source location (never rename targets);
    distinct by `OriginalDefinition` with `SymbolEqualityComparer.Default` (a named argument to a constructed generic callee
    binds to the constructed parameter). One symbol: return it. Several: throw `ToolAmbiguousMatchException(message,
    candidates)` (`Common/ToolException.cs:210`) with one `AmbiguousCandidate` per symbol, all 8 positional fields set
    (`FilePath, Line, Kind, Signature, ContainingType, ContextSnippet, LineBefore, Counted`; `Common/AmbiguousCandidate.cs:4`),
    the location fields from `GetDeclarationSnippetAsync`. None: return null.
  - Tests T1-T5, T4b.
- Done when: `Build` 0 errors; T1-T5, T4b and `SnippetDeclaredNameResolutionTests` pass.
- Defaults: a token whose symbol is null (unbound) is ignored; `Counted` is `true` (as `SeveralDeclarations` passes);
  `Kind` is the lower-case symbol kind (`parameter`, `local`, `property`, `method`, ...), not `KindOf` (`:251`, which maps
  `ParameterSyntax` to "property"); `Signature` is `symbol.ToDisplayString()`; the message names the snippet and
  `symbolName` (the tool layer adds the ready calls, Step 5); unspecified behaviour is a RESCOPE.
- Effort: M

### Step 2 - Scoped residual scan
- Files: `RoslynSentinel.Engines.Basic/ResidualMentionScanner.cs`; `RoslynSentinel.Tests.Engines.Basic/ResidualMentionScannerScopedTests.cs` (new)
- Depends on: none
- Effect: text-neutral
- Change: add `public static async Task<List<ResidualMention>> ScanAsync(Document document, TextSpan scope,
  string? solutionRoot, string name, CancellationToken cancellationToken)` beside the existing `ScanAsync(Solution updated,
  string? solutionRoot, string name, bool isNamespace, ...)` (`:74`), reusing the private static `ClassifyCSharp(SyntaxNode?,
  int)` (`:314`) and `AddMentions` (`:348`, which builds `new FilePathWrapper(path, solutionRoot)`) for hits inside `scope`
  only; change `AddMentions`'s `MatchCollection` parameter to `IEnumerable<Match>` so the filtered matches can be passed.
  Tests T6, T7.
- Done when: `Build` 0 errors; T6, T7 pass.
- Defaults: same whole-word, case-sensitive matching as the existing scan; unspecified behaviour is a RESCOPE.
- Effort: S

### Step 3 - Counterpart enumeration and cascade
- Files: `RoslynSentinel.Engines.Basic/ParameterCounterpart.cs` (new); `RoslynSentinel.Engines.Basic/ParameterRenameCascade.cs` (new);
  `RoslynSentinel.Tests.Engines.Basic/ParameterRenameCascadeTests.cs` (new)
- Depends on: none
- Effect: text-neutral
- Change:
  - `public sealed record ParameterCounterpart(string Member, string? FilePath, int? Line, ItemOutcome Outcome)` (NEW-DTO
    block in "Design review"; `Member` is the containing method's display string, `Outcome` `Succeeded` or `Skipped`).
  - `internal static class ParameterRenameCascade` with
    `FindCounterpartsAsync(Solution solution, IParameterSymbol parameter, CancellationToken ct)` returning
    `Task<IReadOnlyList<IParameterSymbol>>`: transitive closure over `IMethodSymbol.OverriddenMethod` (on
    `OriginalDefinition`, so a constructed generic base resolves to its definition), `SymbolFinder.FindOverridesAsync`,
    `SymbolFinder.FindImplementedInterfaceMembersAsync` and `SymbolFinder.FindImplementationsAsync` (all public in Roslyn
    5.12.0; the second is new to this repo), the parameter at the same ordinal of each member's `OriginalDefinition`,
    excluding the input. Applies only to a parameter whose `ContainingSymbol` is an `IMethodSymbol` with `MethodKind`
    `Ordinary` or `ExplicitInterfaceImplementation`, or an indexer `IPropertySymbol`; every other kind (constructor, local
    function, lambda, delegate `Invoke`, accessor `value`, operator) has no counterparts. Partial definition and
    implementation parts are one symbol to the Renamer and are not counterparts.
  - `RenameWithCounterpartsAsync(Solution solution, IParameterSymbol parameter, string newName, SymbolRenameOptions options,
    CancellationToken ct)` returning `Task<ParameterCascadeRenameResult>` (record below): renames the input, then each source
    counterpart in turn on the evolving solution. Each counterpart is re-resolved before its rename: the project that holds
    its declaration (`solution.GetDocumentId(location.SourceTree).ProjectId`), that project's compilation,
    `DocumentationCommentId.GetFirstSymbolForDeclarationId` on the containing member's doc-comment id (parameter names are not
    part of it), then the parameter at the same ordinal. Metadata counterparts become `Skipped` rows.
  - `internal sealed record ParameterCascadeRenameResult(Solution Solution, IReadOnlyList<ParameterCounterpart> Counterparts)`
    in `ParameterRenameCascade.cs` (NEW-DTO: ParameterCascadeRenameResult (Result, Engines.Basic); Evaluated:
    RenameSymbolResult - holds a DocumentChangeSet, not the evolving Solution the engine diffs once; Wire impact: none).
  - Tests T8-T11.
- Done when: `Build` 0 errors; T8-T11 pass.
- Defaults: a counterpart that already has `newName` is still listed `Succeeded` (no-op rename); unspecified behaviour is a
  RESCOPE.
- Effort: M

### Step 4 - Engine wiring
- Files: `RoslynSentinel.Engines.Basic/BasicRefactoringEngine.cs`; `RoslynSentinel.Tests.Engines.Basic/RenameSymbolEngineParameterTests.cs` (new)
- Depends on: Steps 2, 3
- Effect: text-neutral (no production caller passes the flag; no caller can target a local yet)
- Change:
  - `RenameSymbolResult` (`:66`) gains `public IReadOnlyList<ParameterCounterpart> Counterparts { get; init; } = [];`.
  - `RenameSymbolAsync(SymbolHandle handle, ISymbol symbol, string newName, CancellationToken ...)` (`:579`) gains a trailing
    optional `bool renameCounterparts = false`; for an `IParameterSymbol` with the flag set it calls
    `ParameterRenameCascade.RenameWithCounterpartsAsync` instead of the single `Renamer.RenameSymbolAsync` (`:602`) and sets
    `Counterparts`.
  - Skip `TryResolveUpdatedHandleAsync` (`:646-704`) when the renamed symbol has no doc-comment id and return a null
    handle: that method scans nearby tokens equal to `newName` and would return a same-named neighbour (constructor
    parameter `name` renamed to `Name` beside a property `Name` yields the property's handle).
  - `FindResidualMentionsAsync` (`:641`): for an `ILocalSymbol`, or a parameter whose containing method is
    `MethodKind.AnonymousFunction` or `MethodKind.LocalFunction`, scan only the enclosing member declaration of the
    renamed symbol in the updated document with the Step 2 overload; otherwise unchanged.
  - Comment the placement: logic lives in `ParameterRenameCascade`; this 2030-line class only dispatches.
  - Tests T12-T14, T18b.
- Done when: `Build` 0 errors; T12-T14, T18b and `RenameSymbolTests` pass.
- Defaults: the enclosing member span is taken in the updated document from the declaration's start position (unchanged
  by a rename inside the member); unspecified behaviour is a RESCOPE.
- Effort: S-M

### Step 5 - RenameSymbol snippet route
- Files: `RoslynSentinel.Tools.Basic/RefactoringSignatureTools.cs`; `RoslynSentinel.Services.Basic/Refactoring/RefactoringSignatureService.cs`;
  `RoslynSentinel.Services.Basic/Refactoring/RenameSymbolView.cs`; `RoslynSentinel.Services.Basic/Refactoring/RenameSymbolMessages.cs` (new)
- Depends on: Steps 1, 4
- Effect: behaviour-changing (new parameters, `docCommentId` optional, new `counterparts` output field, description)
- Change:
  - Tool `RenameSymbolTool` (`:19`, today `reason, projectName, docCommentId, newName, dryRun, returnDiff, requestParams,
    cancellationToken`): new order `reason, newName, projectName = null, docCommentId = null, filePath = null,
    contextSnippet = null, lineBefore = null, lineAfter = null, symbolName = null, renameCounterparts = true, dryRun,
    returnDiff, requestParams, cancellationToken` (C# needs optional parameters after the required `newName`; MCP
    `required` follows the defaults; the 18 test calls use named arguments). `docCommentId` keeps its `[Consumes]` with
    `required: false`. Descriptions: `contextSnippet`, `lineBefore`, `lineAfter`, `projectName`, `docCommentId` from
    `ToolParams`; `filePath` none (as on other tools); `symbolName` and `renameCounterparts` inline (one user each).
    Tool description gains one sentence for the snippet route ("Or target any symbol, including a parameter or local, by
    filePath + contextSnippet + symbolName.").
  - Service `RenameSymbol` (`:80`): keep the existing positional order with `string? projectName, string? docCommentId`
    (no defaults; 11 positional test calls in `EditEffectEmitterTests` (6), `ResponseHintsWireShapeTests` (4),
    `EditEffectSliceFourTests.cs:474` (1) still compile) and append the new parameters last, optional. Exactly one route:
    `docCommentId` (with `projectName`) or `filePath` + `contextSnippet` + `symbolName`; otherwise
    `ToolErrorCode.InvalidArgument` with text from `RenameSymbolMessages` (new static class of `const string`s).
  - Snippet route: resolve the path as `ChangeSignatureTool` does (`WriteTargetResolver.ResolveAsync`,
    `CoreRefactoringService.cs:~281`) and take the committed document for it; `projectName`, when given, picks the
    document of a file linked into several projects (no refusal when it differs from a single-project file's project:
    use the file's document). Call `SnippetSymbolLocator.FindNamedSymbolInSnippetAsync`.
    Null: `ToolErrorCode.NotFound` naming the file, the snippet, `symbolName` and the identifiers the snippet does contain.
    `ToolAmbiguousMatchException`: return `ToolErrorCode.Ambiguous` with the exception's `AmbiguousCandidate` rows (the
    structured deliverable): build a new `ToolAmbiguousMatchException` with the same `Candidates` and an augmented message,
    then convert it with `ToolErrorDetail.ToResultError(ex, context)` (`Common/ToolErrorDetail.cs:26`, which takes the code
    and message from the exception and carries the rows in `StructuredDetail`). The augmented message holds one ready call
    per row built by `ToolCallHint.Call("RenameSymbol", ...)`
    from the row's `FilePath`, `ContextSnippet`, `LineBefore` plus this call's `symbolName`, `newName` and any non-default
    `renameCounterparts`/`dryRun`. Build the engine handle as `new SymbolHandle { ProjectName = document.Project.Name,
    DocCommentId = symbol.GetDocumentationCommentId() ?? string.Empty }` (`Common/SymbolHandle.cs:3`).
  - Pass `renameCounterparts` to the engine. Skip `RecordRenameEffect` (`:226-233`) when the symbol has no doc-comment id (D12).
  - `RenameSymbolView` gains `counterparts` (list of `ParameterCounterpart`) as a positional field before `OtherData`; the
    service maps an empty list to null, as it does for `callSites` (`RefactoringSignatureService.cs:~296`).
  - Tests T26, T27, T29 (tool-level, written in Step 7's file by the test-writer; listed here so the senior lane knows them).
- Tool authoring rules (apply to every new error, hint and not-found text in this step): never leak raw exceptions,
  stack traces or internal paths into `ResultError`; a not-found rules out scope, name-shape, container and kind mistakes
  before claiming absence, states what was searched and names the next call; error and hint text carries facts and options
  only, never policy.
- Done when: `Build` 0 errors; `RenameSymbolTests`, `RenameSymbolRenamesFileTests`, `EditEffectEmitterTests`,
  `ResponseHintsWireShapeTests`, `EditEffectSliceFourTests` pass. Not committed alone: commit with Step 6 (Execution rules).
- Defaults: when both routes are given, refuse (no precedence); `symbolName` compared exactly (case-sensitive);
  unspecified behaviour is a RESCOPE.
- Effort: M

### Step 6 - Surface fallout and regeneration
- Files: `RoslynSentinel.Server.Advanced/ToolArgumentValidator.cs`; `RoslynSentinel.Server.Advanced/AgentIdentityCapture.cs`;
  `RoslynSentinel.Tests.Server/ClaudeLeanSchemaBudgetTests.cs`; `RoslynSentinel.Tests.Server/EditEffectNoteWiringTests.cs`.
  Regenerated (dispatcher): `RoslynSentinel.Tests.Harness/ToolSurfaceGolden/_catalog.json` and the 13 per-mode hash files
  there that list `RenameSymbol` or `ChangeSignature` (e.g. `mode-claude-lean.txt`), the same in
  `RoslynSentinel.Tests.ModelEval/ToolSurfaceGolden/` (12 files), and `docs/generated/architecture_tools.md`.
- Depends on: Step 5
- Effect: behaviour-changing (unknown-parameter hints, schema totals)
- Change:
  - `ToolArgumentValidator.BuildUnknownParameterHints`: delete the `renameByDocCommentId` hint lambda (`:319-320`, text
    "RenameSymbol targets a symbol by docCommentId", false after Step 5) and the `RenameSymbol` entries for `symbolName`,
    `filePath` and `contextSnippet` that use it (`:339-341`); there are no other `RenameSymbol` entries.
  - `AgentIdentityCapture.SymbolTermArgument` (`:52`, `["RenameSymbol"] = "docCommentId"`): where the map is read, for
    `RenameSymbol` with no `docCommentId` argument, read `symbolName` as the term. Add a `[TestCase]` beside
    `EditEffectNoteWiringTests.cs:63` (`"RenameSymbol","docCommentId"`) for the `symbolName` fallback (T28).
  - `ClaudeLeanSchemaBudgetTests`, in this order: (1) after the Step 5 build and the two edits above, the dispatcher runs the
    test and reads the measured total from its output; (2) then the dispatcher (a two-constant edit, no lane needed) sets
    `AdvancedTotalBudget` (`:49`) and `BasicTotalBudget` (`:57`) to measured + 200 with a header
    comment: "Raised by plan_parameter_rename (owner decision D9: measured + 200, an exception to the round-up-to-500
    convention at :5)".
  - Dispatcher: regenerate goldens and the generated doc with the env vars in "Tests and measurement".
- Done when: `Build` 0 errors; T25 and T28 green. Committed together with Step 5.
- Defaults: budget raised to measured + 200, never more; unspecified behaviour is a RESCOPE.
- Effort: S

### Step 7 - RenameSymbol tool tests
- Files: `RoslynSentinel.Tests.Tools.Basic/RenameSymbolSnippetRouteTests.cs` (new)
- Depends on: Steps 5, 6
- Effect: text-neutral (tests only)
- Change: T15-T21, T26, T27, T29 with `InMemoryWorkspace` (`InMemoryWorkspace.CreateTwoProject` for T15) and
  `Support.Basic.TestTools.RefactoringSignatureTools(workspace.Manager)` (`TestTools.cs:127`).
- Done when: T15-T21, T26, T27, T29 pass. Then send the caller message (Execution rules).
- Defaults: structured asserts only (error code, DTO fields, semantic binding); unspecified behaviour is a RESCOPE.
- Effort: M

### Step 8 - ChangeSignature rename refusal carries the RenameSymbol call
- Files: `RoslynSentinel.Engines.Basic/ChangeSignatureTargetShape.cs`; `RoslynSentinel.Engines.Basic/SignatureEditEngine.cs`;
  `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs`; `RoslynSentinel.Tools.Basic/CoreRefactoringTools.cs`;
  `RoslynSentinel.Tests.Tools.Basic/ChangeSignatureDescriptionAndRefusalTests.cs`. Regenerated (dispatcher): the golden files
  listed in Step 6 and `docs/generated/architecture_tools.md`.
- Depends on: Steps 1, 6 (goldens regenerated after Step 6's)
- Effect: behaviour-changing (refusal hint and description text)
- Change:
  - `ChangeSignatureTargetShape` (`ChangeSignatureTargetShape.cs:4`, `(bool IsConstructor, IReadOnlyList<MethodParameterInfo>
    Parameters)`) gains `public IReadOnlyList<SymbolDeclarationSnippet?> ParameterSnippets { get; init; } = [];`, one per
    parameter. `GetChangeSignatureTargetShapeAsync` (`SignatureEditEngine.cs:1185`) works on syntax (`solution` and
    `document` locals at `:1189-1190`, `target.ParameterList`), so add an optional `bool includeParameterSnippets = false`;
    when set, for each `target.ParameterList.Parameters` entry take `(await document.GetSemanticModelAsync(ct))
    .GetDeclaredSymbol(parameterSyntax)` and `SnippetSymbolLocator.GetDeclarationSnippetAsync(solution, symbol, ct)`
    (Step 1). The service passes `true` when any entry has `OriginalIndex` set and a non-empty `Name` (a superset it can
    see before the shape is read; the shape is read on every ChangeSignature call at `CoreRefactoringService.cs:315`, and
    the refusal still compares exact names). A few lines in the 2410-line file; the logic is in Step 1's
    helper.
  - `RefuseUnchangeableParameterList` (`CoreRefactoringService.cs:242`, private static, one caller at `:317`) gains a
    parameter for the snippets; for a kept entry whose `name` differs and whose `type` does not, the refusal text lists one
    ready call per such entry, `ToolCallHint.Call("RenameSymbol", ...)` with the snippet's `FilePath`, `ContextSnippet`,
    `LineBefore`, `symbolName` = old name, `newName` = the entry's name; it replaces today's ReplaceSnippet option for that
    case.
  - Description (`CoreRefactoringTools.cs:26`): replace "Cannot change an existing parameter's type or name." with "Cannot
    change an existing parameter's type; rename one with RenameSymbol." (about +21 characters).
  - Test T22. Tool authoring rules as in Step 5.
- Done when: `Build` 0 errors; T22 and `ChangeSignatureDescriptionAndRefusalTests` pass; T25 green (the dispatcher measures;
  if the total exceeds the Step 6 budget, raise to measured + 200 again).
- Defaults: the type-differs branch is unchanged (D3 phase 2); a parameter with a null snippet keeps today's text;
  unspecified behaviour is a RESCOPE.
- Effort: S-M

### Step 9 - PreviewRenameImpact resolves through the locator
- Files: `RoslynSentinel.Engines.Basic/DiscoveryEngine.cs`; `RoslynSentinel.Tests.Engines.Advanced/DiscoveryEngineTests.cs`
- Depends on: Step 1
- Effect: behaviour-changing (which symbol a snippet resolves to)
- Change: in `PreviewRenameImpactAsync` (`:531`), when both `symbolName` and `contextSnippet` are given, resolve with
  `SnippetSymbolLocator.FindNamedSymbolInSnippetAsync` instead of the inline `SnippetLookup` + `GetSymbolInfo`/`GetDeclaredSymbol`
  code; a null result takes the same not-found path the inline code uses today; `ToolAmbiguousMatchException` propagates
  as the other Ambiguous refusals do. Keep the docCommentId route. Test T23. Can be cut without affecting Steps 1-8 (D13).
- Done when: `Build` 0 errors; T23, `DiscoveryEngineTests`, `DiscoveryMissTests`, `DocCommentIdNotFoundCandidateTests` pass.
- Defaults: `symbolName` given without `contextSnippet` keeps today's fallback (the name used as the snippet, about `:566`);
  unspecified behaviour is a RESCOPE.
- Effort: S-M

### Step 10 - Docs and close-out
- Files: `docs/current/blockers/blocking_error_no_tool_renames_a_parameter.md`;
  `docs/current/plans/closed/plan_docs_folder_reorganization.md`; `docs/current/TODO.md`; `docs/current/INBOX.md`
- Depends on: Steps 7, 8 (9 if not cut)
- Effect: text-neutral (docs)
- Change: blocker Status RESOLVED with the commit hashes; in the closed reorganization manifest correct rows 258-259 (the
  `plan_rename_symbol_snippet_locator` step files are marked "built"; the `SSL1:` token was never built in C#) - a factual
  correction to a closed doc so later greps are not misled; TODO.md one line for phase 2 (D16 mixed ChangeSignature renames
  in one write, D19, D3 type change; link this plan's "Phase 2 evidence"); close this plan.
- Done when: files updated and committed.
- Defaults: none.
- Effort: S

## Out of scope

- Renaming the MCP wire name of a tool parameter beyond what a C# rename does (string literals, golden catalogs):
  the caller's plan owns that (D6: reported in `residualMentions`).
- Phase 2 (owner, D16, D19, D3): `ChangeSignature` rename entries mixed with reorder/add/remove in one in-memory write;
  renames across an interface/implementer pair through `ChangeSignature`; parameter type change. Reorder/add/remove across a
  pair: TODO.md:93.

## Risks and open decisions

- **Phase 2 evidence for D16 (not open; kept for the phase 2 plan).** Investigation 2026-12-10: rename-first needs a
  Solution input through `SignatureEditEngine.ChangeSignatureAsync` (none exists; reads `ReadSource.Committed` at `:1198+`) - L.
  `BasicRefactoringEngine.RenameSymbolAsync` also reads the committed solution (`:~590`) and returns `pendingChanges`
  (`DocumentChangeSet`), writing nothing. Two refusals block a rename-only list today: `RefuseUnchangeableParameterList`
  (name differs) and its `isIdentity` check (`CoreRefactoringService.cs:242-268`). The interface/implementer refusal
  (`SignatureEditEngine.cs:~1290-1325`) ignores the parameter list. Candidate M route: reorder first (engine unchanged), apply
  its changes to an in-memory solution, rename there, one write. Premises verified 2026-12-10: no shared apply helper
  (`Solution.WithDocumentText` per change suffices); diff helper `ExtractionSolutionOps.DiffAsync`
  (`Engines.Basic/ExtractionSolutionOps.cs:52`, internal static); `ChangeSignatureResult` (`:51-65`) carries no declaration
  location, so the method is re-found by file + name + new parameter types; the `[Obsolete]` wrapper forwards positionally
  (`ChangeSignatureWrapper.cs:132-156`), so renames do not touch it and it keeps the old names.
- **Hypothesis (pinned by T3):** each Ambiguous candidate's declaration line is unique enough in its file to resolve with
  `lineBefore`; if not, the candidate carries `LineBefore` as `AmbiguousCandidate` already allows.
- **Hypothesis (pinned by T9/T11):** re-resolving a counterpart by its containing method's doc-comment id and ordinal works
  after earlier renames in the same cascade (parameter names are not part of the id).
- **Estimate:** the schema delta (+450 to +650) is unmeasured; Step 6 measures it.
- **Hypothesis (pinned by T29, record case):** the snippet route maps a record positional parameter to its property
  (`MapRecordParameterToProperty`); the spike renamed the parameter symbol, not the property. T29 (tool level, through the
  locator) asserts the parameter, the property and `r.Amount`-style uses are all renamed; a failure is a RESCOPE of Step 5
  (rename the parameter symbol instead).
- **Q14 (D) Stale text:** `ChangeSignaturePrimaryConstructor.cs:52` becomes true once built (leave); the `SSL1` "built"
  claim is fixed in Step 10.
- **Q15 (D) Overlap check:** see Execution rules.

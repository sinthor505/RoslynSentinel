# Plan: type files and project structure report typed facts

**Status:** IMPLEMENTED 2026-12-20. 130c59ca2, 5a887404c, b58da9e0e, 866d5bc5f, 43bed322b, 819c58e9b; landed a4d74d7de.

**Worktree:** ..\RoslynSentinel-wt-type-files

**Part of:** [roadmap for the layering fix and the project splits](../plan_roadmap_layering_and_project_splits.md), Phase 5,
area plan 5 (type files, project structure, project admin).

## Problem

Engines and services of this area name MCP tools in the text they write, which puts tool-surface knowledge below
`Tools.*`. Measured 2026-12-19 for the scope of Q1: about 20 `ToolCallHint` lines, 4 bare tool names and 3
`ResultErrorException` sites (the roadmap's "36 and 2" matches no file set). Some lookups also answer wrongly for a
target that does not exist: `MoveType` says the type is already in its own file, and structure scans return an empty
result for an unknown project name or file path.

## Original intent

Owner, 2026-12-19.

- **Goal:** the engines and services of type files, project structure and project admin report typed facts, and
  `Rendering` writes the next step as a ready call. A named target that does not exist throws, rather than returning
  `[]` or null.
- **Non-goals:** moving types between projects (only after their text is converted), the two `ProjectAdmin` services
  converted by area plan 1, new features.
- **It worked when:** this area's files have no `ToolCallHint` use, no callable check and no `ResultErrorException`,
  the shrink-only baselines are lowered, `Build` reports 0 errors, the tests pass, and callers get the same
  information (wording free).
- **Parent target state:** engines and services are a library; only `Rendering` names tools
  ([Target state](../plan_roadmap_layering_and_project_splits.md#target-state)).

## Decision

- 2026-12-19, Q1 (owner): this plan takes `BasicRefactoringEngine` whole. With it, split by whole file: this plan also
  takes `SolutionStructureEngine`, `ChangeNamespaceEngine`, `AdvancedRefactoringService.MoveTypeTool` and
  `IntelligenceService.PreviewMoveFileToNamespaceFolderTool`; area plan 4 takes `CoreRefactoringService` whole. Why: no
  file is converted by both plans, and every hint line has an owner.
- 2026-12-19, follows Q1: area plan 3 left the hint lines of four engines to "whichever area has the main tool".
  `BasicRefactoringEngine` is this plan's; the six lines of `SemanticRefactoringEngine`, `StaticConversionEngine` and
  `ThreadSafetyEngine` (inline variable, wrap in using, make static, thread safety) serve no tool of this area and are
  not touched here.
- 2026-12-19, follows Q1: in the two `Services.Advanced` files, "this area's files" in "It worked when" means the two
  named members; the rest of those files is area plan 7's.
- 2026-12-19, Q2 (owner): drop the next steps listed in Steps 2 and 4 (`SummaryComment`, `Build`/`CreateProject`,
  `ListAll`, the `SplitProjectByFolder` manual route, and `Build`/`GetFileOutline` in control and data flow analysis).
  Why: none is a ready one-call retry; each refusal still states its cause. The manual route is kept as a code comment
  in the stub (Step 4), for a later implementation. This is the one accepted difference from "callers get the same
  information".
- 2026-12-19, implementer defaults:
  - The four `WrapInTryCatch` refusals keep their outline call through the existing `DeclarationNotFoundHint`, so
    nothing is lost.
  - No file is split first, although both engine files are over 1500 lines: no logic is added to them.
  - Simplest version, and the one chosen: no new fact type, DTO or `CallArgs` class. No signature changes, so the
    blast radius is the message text, the facts and the tests named in Step 5.
- 2026-12-19, Readiness (plan-design): independent review clean at 6a8bf276d (two rounds; round 2's three findings
  fixed).

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Engines.Basic/ProjectStructure/SolutionStructureEngine.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/TypeFiles/BasicRefactoringEngine.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/Refactoring/AdvancedRefactoringService.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/Analysis/IntelligenceService.cs` | exists |
| path | `RoslynSentinel.Tests.Engines.Basic/MoveTypeToFileTests.cs` | exists |
| path | `RoslynSentinel.Tests.Engines.Basic/SolutionManagementEngineTests.cs` | exists |
| path | `RoslynSentinel.Tests.Engines.Basic/SolutionStructureEngineTests.cs` | exists |
| path | `RoslynSentinel.Tests.Engines.Basic/WrapInTryCatchFactsTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Tools.Advanced/MoveTypeAndExtractTests.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Advanced/WrapRangeTryCatchMissAdvancedTests.cs` | exists |
| path | `docs/known-services-namespace-users.txt` | exists |
| path | `docs/known-exception-code-uses.txt` | exists |
| path | `docs/known-long-message-pins.txt` | exists |
| type | `RoslynSentinel.Common.NotFound.ReadTargetHint` | exists |
| type | `RoslynSentinel.Common.NotFound.SolutionNotLoadedHint` | exists |
| type | `RoslynSentinel.Common.Lookup.ProjectLookup` | exists |
| type | `RoslynSentinel.Common.EditApplication.WriteRefusal` | exists |
| type | `DeclarationNotFoundHint` | exists |
| snippet | `RoslynSentinel.Engines.Basic/TypeFiles/BasicRefactoringEngine.cs`: `public string ToToolResponse()` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/ProjectStructure/SolutionStructureEngine.cs`: `projects = projects.Where(p => p.Name == projectName);` | 1 match |
| snippet | `RoslynSentinel.Services.Advanced/Refactoring/AdvancedRefactoringService.cs`: `outerResult.Message?.Contains("widened") == true` | 1 match |
| slice | Step 1: 2 files, 7 edits | within tier D1 |
| slice | Step 2: 2 files, 15 edits | within tier D1 |
| slice | Step 3: 2 files, 8 edits | within tier D1 |
| slice | Step 4: 1 file, 12 edits | within tier D1 |

## Execution rules

Run mode: Batched - six steps.

- Start condition, met at 6a8bf276d: `EngineToolNameRatchetTests` (area plan 2) is on master, and area plan 3, which
  edited `BasicRefactoringEngine` and `MemberRefactoringNotFound`, is closed.
- Overlap: area plan 4 (`plan_move_signature_rename_typed_facts.md`) moves the record `ChangeSignatureResult` out of
  `BasicRefactoringEngine.cs` and removes its `Error` property; that record is not touched here. No other file is
  shared, so either plan can run first. Area plan 4 also owns the sites that pass on the errors of
  `RenameSymbolAsync` and `ChangeNamespaceEngine.PlanAsync`; neither result shape changes here.
- C# edits through the RoslynSentinel tools only.
- Keep the first sentence of every converted message (tests pin several heads), except where a step gives new text.
- When a step removes a file's last `ToolCallHint`, it also removes the then unused
  `using RoslynSentinel.Services.Core.Hints;`.

| Step | Files | Edits | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 2 | 7 | 1 | D1 | implementer |
| 2 | 2 | 15 | 1 | D1 | implementer |
| 3 | 2 | 8 | 1 | D1 | implementer |
| 4 | 1 | 12 | 1 | D1 | implementer |
| 5 | 6 tests | - | 2 | - | test-writer |
| 6 | 8 docs | - | 0 | - | dispatcher |

## Steps

### Step 1 - MoveType and move preview in Services.Advanced
- Files: `AdvancedRefactoringService.cs`, `IntelligenceService.cs`
- Depends on: none
- Effect: behaviour-changing: typed refusal codes on a failed apply; an already-outer-scope type writes nothing and is
  not reported as moved; the `UndoChange` sentence appears once, not twice.
- Change:
  - In `MoveTypeTool`, replace both `throw new ResultErrorException(x)` sites with
    `throw WriteRefusal.ToException(x)`.
  - Drop the `ToolCallHint` `UndoChange` sentence from `ownFileDescription` (`AppliedChangeSummary.Note` already adds
    it).
  - `outerScope` branch: when `outerResult.Outcome == EditOutcome.AlreadyInTargetState`, return before the edit effect
    and the apply:
    `writeTarget.WithFinding(AppliedChangeSummary.From(null, null, [], $"'{typeName}' is already at namespace scope; nothing moved."))`.
    Pass no `changedContent`: a non-null one, even empty, adds the "Nothing was written (autoStage=false)" note. Leave
    the `"widened"` match as it is.
  - In `PreviewMoveFileToNamespaceFolderTool`, delete the dead branch that throws `ResultErrorException`.
- Done when: `Build` 0 errors; no `ToolCallHint` or `ResultErrorException` in the two members.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: S
- Done: 130c59ca2

### Step 2 - BasicRefactoringEngine reports facts
- Files: `BasicRefactoringEngine.cs`, `docs/current/references/reference_removed_code.md`
- Depends on: none
- Effect: behaviour-changing: not-found for a missing type; next steps become rendered hints or are dropped (Q2); a
  missing syntax root in the summary view reports NotFound instead of InvalidArgument.
- Pairs with: Step 3
- Change:
  - `MoveTypeToFileAsync`: when `RequireSingle` returns null, throw through `DeclarationNotFound.NotFound` (kind
    `MissingTargetKinds.Type`, parameter `typeName`, with the declared type names), as
    `MoveTypeToOuterScopeAsync` does. The empty change set for a type already in its own file stays.
  - Delete `RenameSymbolResult.ToToolResponse` after `Search(mode: references)` shows none; log it.
  - Remove the bare tool names: "MoveType" in the own-file refusal, "GetFileOutline" in the two no-body refusals.
  - `AnalyzeControlFlowAsync` / `AnalyzeDataFlowAsync` "semantic model unavailable": drop the `Build` advice.
  - `GetSummaryCommentAsync`: syntax root unavailable throws `MemberRefactoringNotFound.Unavailable("syntax root",
    filePath)`; the "no summary comment" message drops the `SummaryComment` advice.
  - `WrapInTryCatchAsync`, four refusals: drop the tool-call sentence and add
    `Facts = [new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoneDeclared, filePath)]` (renders the same
    outline call).
- Done when: `Build` 0 errors; no `ToolCallHint` and no tool name in a string literal of the file.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: S
- Done: 5a887404c (took Step 5's `WrapRangeTryCatchMissAdvancedTests` assert change and one more in
  `WrapRangeAndGenerationTests`, and removed this file's line from `known-services-namespace-users.txt`, both broken
  by this step; the other stale counts stay for Step 6)

### Step 3 - SolutionStructureEngine lookups throw for a missing target
- Files: `SolutionStructureEngine.cs`, `docs/current/INBOX.md`
- Depends on: none
- Effect: behaviour-changing: an unknown project name or file path refuses instead of returning an empty scan; scan
  project names match whole names, not substrings.
- Pairs with: Step 2
- Change:
  - The project filters of `FindStructuralSmellsAsync`, `FindCircularDependenciesAsync`, `GetTargetDocumentsAsync` and
    `FindNamespacePathMismatchesAsync` use `ProjectLookup.RequireProjects(solution, projectName)` when a name is given;
    the no-name branches (including the test-project skip) stay. Add one
    `// TODO: the refusal says "projectName"; the scan tools call it scopeName` and its `docs/current/INBOX.md` line.
  - `GetPublicApiSurfaceAsync` and `DetectLayerViolationsAsync`, `filePath` branch: first call
    `DocumentLookup.RequireDocument(solution, filePath)`, then keep the existing enumeration (multi-target loads) but
    enumerate with the resolved document's `FilePath`, as `FindStructuralSmellsAsync` does.
- Done when: `Build` 0 errors.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: S
- Done: b58da9e0e (the `INBOX.md` line is held for the landing, as a worktree run does not edit it)

### Step 4 - SolutionStructureEngine reports facts
- Files: `SolutionStructureEngine.cs`
- Depends on: 3 (same file)
- Effect: behaviour-changing: next steps become rendered hints or are dropped (Q2).
- Change:
  - "no namespace declaration": `Facts = [new ReadTargetHint(filePath)]`.
  - `CreateProjectAsync`, no solution path (two throws):
    `Facts = [new SolutionNotLoadedHint(SolutionNotLoadedHintKey.NotLoaded)]`, and drop the `LoadSolution` sentence.
  - `CreateProjectAsync`, dotnet failed or timed out (four throws): keep the "check projectName and projectType" text,
    drop the `Build` / `CreateProject` calls.
  - "outside the project directory" and "project directory not found": drop the `ListAll` advice.
  - `SplitProjectByFolderAsync`: the message becomes "Splitting a project by folder is not implemented: ..." with
    "Nothing was created or moved" and the file count kept, without the `CreateProject` and `MoveFile` advice.
  - Keep the route for a later implementation: extend the comment above that throw ("Option for later") with the
    order - create the target project (`CreateProject`, or its .csproj by hand), move the folder with one `MoveFile`
    folder pair in `moves`, then `ChangeNamespace` - and that `MoveFile` has refused a just-created project
    (`OutsideLoadedProject`) until a forced reload (INBOX).
- Done when: `Build` 0 errors; no `ToolCallHint` in the file.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: S
- Done: 866d5bc5f (also removed this file's line from `known-services-namespace-users.txt`, reported stale by this
  step)

### Step 5 - Tests
- Files: `MoveTypeToFileTests.cs`, `SolutionManagementEngineTests.cs`, `SolutionStructureEngineTests.cs`,
  `WrapInTryCatchFactsTests.cs` (new), `MoveTypeAndExtractTests.cs`, `WrapRangeTryCatchMissAdvancedTests.cs`
- Depends on: 1, 2, 4
- Effect: tests only.
- Change (new asserts on structured fields only):

| Test | Layer | Asserts |
| --- | --- | --- |
| `MoveTypeToFileTests.MoveTypeToFile_UnknownTypeName_ThrowsNotFound` | engine | `NotFoundException`, missing-target kind type |
| `SolutionStructureEngineTests.ScanProjectFilter_UnknownProject_ThrowsNotFound` (cases: `FindStructuralSmells`, `FindCircularDependencies`, `FindCircularTypeReferences`, `FindNamespacePathMismatches`) | engine | `NotFoundException`, kind project |
| `SolutionStructureEngineTests.ScanFileFilter_UnknownFile_ThrowsNotFound` (public API surface, layer violations) | engine | `NotFoundException` |
| `SolutionManagementEngineTests` (existing no-solution-path test, extended) | engine | `Facts` holds `SolutionNotLoadedHint` |
| `WrapInTryCatchFactsTests.WrapInTryCatch_NoBlockBody_CarriesOutlineFact` | engine | `Facts` holds `DeclarationNotFoundHint` for the file |
| `MoveTypeAndExtractTests.MoveType_OuterScope_AlreadyAtNamespaceScope_ChangesNothing` | tool | `AffectedFiles` empty, file content unchanged |

  `WrapRangeTryCatchMissAdvancedTests` asserts "GetFileOutline(" in the message of all four refusals: assert the
  `DeclarationNotFoundHint` fact instead and keep the head asserts.
- Done when: the new tests and these fixtures pass: the six files above, `ProjectStructureMissTests`,
  `ProjectStructureMissAdvancedTests`, `UsingDocsTypedMemberTests`, `BatteryTwentyTests`, `BatteryTwentyTwoTests`,
  `NamespacePathMismatchTests`, `CircularTypeReferenceTests`, `GranularFilteringTests`, `CreateProjectOwnWritesTests`.
- Defaults: a pinned assert broken by new wording is updated; a behaviour not in the table is a RESCOPE.
- Effort: S
- Done: 43bed322b (the `WrapRangeTryCatchMissAdvancedTests` change had landed with Step 2)

### Step 6 - Baselines and close
- Files: `docs/known-service-tool-names.txt`, `docs/known-result-error-exceptions.txt`,
  `docs/known-engine-tool-names.txt`, `docs/known-services-namespace-users.txt` (the two engine files' lines),
  `docs/known-exception-code-uses.txt` (`IntelligenceService`), `docs/known-long-message-pins.txt` (only if a ratchet
  asks), the roadmap's area table row,
  `docs/current/findings/finding_per_area_data_carrier_variants.md` (if a carrier changed)
- Depends on: 5
- Effect: text-neutral.
- Change: lower or remove the entries the ratchets report as stale; run the `RoslynSentinel.Tests.Ratchets` project
  and the `FactRenderer`, shared-fact and full-surface hint tests.
- Done when: those tests pass with the lowered baselines.
- Defaults: a ratchet that asks for a higher count is a RESCOPE.
- Effort: S
- Done: 819c58e9b (no carrier changed, so the data-carrier finding is unchanged)

## Out of scope

- INBOX: `CreateProject` reports "added to solution", then `MoveFile` refuses `OutsideLoadedProject`.
- TODO.md: `MoveType` drops `//` comments; `ChangeNamespace` leaves a redundant using.
- `ChangeNamespaceEngine` needs no change: it has no hint, tool name or `ResultErrorException`.

## Risks and open decisions

- `plan_central_engine_throw_and_lookup_helpers` (area plan 6) lists some of the same engine sites; its redesign
  re-surveys them.

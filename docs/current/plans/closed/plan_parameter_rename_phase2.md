# Plan: ChangeSignature renames parameters and rewrites the whole member hierarchy in one call

**Status:** IMPLEMENTED 2026-12-11. All 13 steps (`8985bb3f` .. `108959fd`, step hashes below); full test run green at `80b809a3`.

**Part of:** [plan_parameter_rename.md](../plan_parameter_rename.md), phase 2 (its decisions D16, D19).

## Problem

Phase 1 made `RenameSymbol` rename parameters and locals. `ChangeSignature` still refuses a kept entry with a new name
(D20 added a ready `RenameSymbol` call to the refusal), refuses across an interface/implementer pair, and silently
changes behaviour when it reorders a virtual method's same-type parameters (override left unchanged; probe below).

## Decision

- **E1 (Q1): rename in `ChangeSignature`, alone or mixed with reorder/add/remove, one write and one changeId.**
  Parameter type change (parent D3) is not built: no caller asked.
- **E2 (Q2): two phase 1 follow-ups join:** the metadata cascade and residual-mention noise (E6, E7).
- **E3 (Q3): rename first.** Renames run on the committed solution, then `ChangeSignatureAsync` plans reorder/add/remove
  on the renamed solution. Replaces parent D16's reorder-first route: positions still equal `originalIndex` when
  renaming, and the engine's checks run on the renamed code.
- **E4 (Q4, superseded by E5): refuse parameter list changes on virtual members.**
- **E5 (Q4 reopened): reorder, add and remove update the whole hierarchy** - overrides, bases, interface members,
  implementations. Replaces parent D19 and covers TODO.md "Make ChangeSignature change both together". Refused when the
  hierarchy has a metadata member or when a method-group reference cannot be migrated.
- **E6 (Q5): the rename cascade does not expand downward from a metadata member.** The chosen declaration's overrides
  are renamed; the metadata member is one `Skipped` row; unrelated siblings are untouched.
- **E7 (Q6): a parameter rename drops code-bucket residual mentions that bind to a symbol.** Unbound code, string,
  comment, path-like and non-source hits stay. Applies to `RenameSymbol` too.
- **E8 (Q7): no `renameCounterparts` switch on `ChangeSignature`.**
- **E9 (Q8): `counterparts` and `residualMentions` are typed fields on `ChangeSignature`'s own result,** omitted when
  empty. `residualMentions` holds one entry per renamed old name (the scanner and summarizer work on one name).
- **E10 (Q9): the `[Obsolete]` wrapper keeps the old parameter names.**
- **E11 (Q19): hierarchies whose declarations differ in parameter names or defaults are supported;** each call site uses
  those of the declaration it binds to.
- **E12 (Q20): the linked-file write fix is the first step.**
- **Readiness (plan-design): independent review clean at `92382fdb`** (three passes, one sonnet reviewer; step list
  approved by the owner 2026-12-10).
- Owner question (2026-12-10), no design change: "overload plus `[Obsolete]`" is already the `oldSignature` wrapper route
  for lists whose types differ; it cannot cover a rename or a same-type reorder.

## Grounding (2026-12-10, HEAD `97a4d132`; HEAD was `92382fdb` at the last review, past the test move `596313fe`)

- Path: `CoreRefactoringTools.cs:24-30` -> `CoreRefactoringService.ChangeSignatureTool` (`:306`) -> engine (`:341`) ->
  `GetChangeSignatureTargetShapeAsync` (`:352`) -> `RefuseUnchangeableParameterList` (`:243`, `:354`) ->
  private `ValidateAndApplyAsync` (`:52`, the only write; returns `ApplyOutcome`).
- `SignatureEditEngine.ChangeSignatureAsync` (`:1220`, 2430-line file) reads the committed solution once (`:1230`).
  `FindChangeSignatureTargetAsync` (`:1042`, internal static) returns method or constructor syntax only; the primary
  constructor is a separate fallback (`:1241-1260`).
- Its reference loop (`:1428-1445`) already visits every `ReferencedSymbol`; everything planned from the references
  assumes one declaration: body-use check (`:1352`), slot/default classification (`:1401`, `:1417`), wrapper (`:1383`,
  `:1672`), cref (`:1481`), declaration rewrite (`:1775-1786`), argument names and defaults (`:1909`, `:1922`, `:1950`),
  interface refusals (`:1286-1324`), the call-binding check (`:2292`, one old/new id pair).
- `ParameterRenameCascade` (`Engines.Basic`, internal): `FindCounterpartsAsync` (`:18`), `RenameWithCounterpartsAsync`
  (`:57`, Solution-in, Solution-out), private `FindRelatedMembersAsync` (`:100`).
- Linked files: `ValidationEngine.cs:173`, `:186`, and in `PersistentWorkspaceManager` `ApplyInMemoryDocumentUpdatesAsync`
  (`:~3020`, `:~3049`) and `RemoveDocumentByPathAsync` (`:~1774`) change only the first document of a path;
  `ExtractionSolutionOps.DiffAsync` (`:53`) keeps the last text it sees.
- `AppliedChangeSummary` (`Common/AppliedChangeSummary.cs:19`) is a non-sealed record. `SentinelCallToolResult<T>`
  serializes `SuccessData` by its declared type, so a derived record needs `<T>` to be the derived type.
- `ResidualMentionSummarizer.Summarize` and `Note` take one `oldName` and return `ResidualMentionsView`.
- Ratchet: `Tests.Engines.Basic/FirstMatchRatchetTests.cs` baselines first-match picks per method, including
  `ApplyInMemoryDocumentUpdatesAsync` and `ChangeSignatureAsync`. `docs/known-envelope-references.txt:8` caps
  `SentinelCallToolResult` tokens in `CoreRefactoringService.cs` at 42.
- Roslyn's own change signature (local clone `<repos>\Microsoft\roslyn`, feature unchanged since the 5.12.0 commit
  `1324e1d34a04`): internal, 3113 lines, no rename or type change; it rewrites every definition the public-equivalent
  find-references returns. Decision: keep our engine, no code copied.
- Overlaps at 2026-12-10: roslynsentinel-96 (tab "Resolver reads and ratchet plan") is busy with
  `plan_resolver_reads_and_ratchet` (APPROVED; edits `SignatureEditEngine`, `BasicRefactoringEngine`, schema cap); a
  session is moving tests between test projects. Also touching these files: `plan_error_codes_follow_cause`,
  `plan_unknown_parameter_rejection_reduction`, `plan_shared_tool_execution_pipeline`. No open plan splits them.

### Probes (2026-12-10, `<scratch>\plan_design_parameter_rename_phase2\Probe`)

- Virtual reorder: `Base.Sub(int a, int b)` with `[1,0]` rewrote the base and `x.Sub(3, 5)`, left the override,
  `validated: true`.
- Metadata cascade: renaming `obj` on `K1.Equals` also renamed unrelated `K2.Equals` and listed about 160 `Skipped` rows.
- Placeholder swap (`first` -> `__swap0`, `second` -> `first`, `__swap0` -> `second`) kept behaviour and `<param>` tags.
- Residual noise: `containingType` on `FindReferencesTool`: 418 (code 211, comment 27, string 48, pathLike 9,
  nonSource 123).
- `child.Sub(x: 5)` compiles against an override that renames `a` to `x`; the call binds to the override.
- `Search(mode: references)` on `IRun.Run`, with `class RunDerived : RunBase, IRun`, returned all three call sites and
  `RunBase.Run`.

## Design

Wire:
- `ChangeSignature` accepts `{originalIndex, name}` as a rename. A list that only renames skips the reorder planner. Any
  entry with a different `type` stays refused, before any rename runs.
- Result: `ChangeSignatureView : AppliedChangeSummary` with `counterparts` and `residualMentions`.
- Description (shorter than today): "Reorders, adds, removes or renames method parameters and updates all call sites and
  every override and interface declaration. Cannot change an existing parameter's type." The `parameters` text gains
  "add name to a kept entry to rename it". The interface sentence leaves in Step 7, "or renames" arrives in Step 11.

Engines (`Engines.Basic` unless noted):
- `LinkedDocuments` (new, `Common` project): the one definition of "set or remove a path's text in every document".
- `MemberHierarchy` (new): the one definition of "related declarations", extracted from the cascade; used by renames
  (stopping at metadata, E6) and by signature edits (any metadata member refuses).
- `ChangeSignatureHierarchy` (new): one `HierarchyDeclaration` per declaration, which `ChangeSignatureAsync` loops over.
- `ChangeSignatureRenameStage` (new): renames (placeholders for swaps, chains and reused removed names), then composes
  the engine's text with the renamed solution, diffs against committed and scans residual mentions.
- `SignatureEditEngine`: new public `ResolveChangeSignatureTargetAsync` for the service;
  `ChangeSignatureAsync` gains `RenamedSignatureRequest? renamedBase = null`.

### Design review (checklist items 1-7, 13)

1. Named types: pass; every new boundary type is declared in Step 4 with a `NEW-DTO` block.
2. One definition: pass; `MemberHierarchy`, `LinkedDocuments`, `ChangeSignatureMessages`.
3. Reuse: pass; `ParameterRenameCascade`, `ParameterCounterpart`, `MethodParameterInfo`, `ResidualMentionScanner`,
   `ResidualMentionSummarizer`, `ResidualMentionDetailStore`, `ResidualMentionsView`, `ExtractionSolutionOps.DiffAsync`,
   `DocumentLookup`, `ClassifySlots`, `ChangeSignatureCallBindingCheck`.
4. Layering and size: pass with placement: new logic goes in new files; `SignatureEditEngine` (2430) gets loops, one
   lookup member and calls; `BasicRefactoringEngine` (2069) one argument; `PersistentWorkspaceManager` (3577) calls to
   the shared helper. `LinkedDocuments` is public in the `Common` project, namespace `RoslynSentinel.Engines.Core`:
   `Common` and `Engines.Basic` both use it.
5. Blast radius: pass; counts are in the steps.
6. Structured: pass; counterparts and mentions are typed.
7. Simplicity: simplest version is rename-only delegating to `RenameSymbolAsync`; hierarchy rewriting and mixed calls are
   owner decisions (E3, E5). Enabling refactors: `LinkedDocuments`, `MemberHierarchy`.
13. Envelope: pass; payload fields only.

## Tests and measurement

No eval or live measurement: deterministic, in-process. Baseline: 0 failing tests at the run's start commit. Engine tests
use `FakeWorkspaceManager.ReadWrite()`, `InMemoryWorkspace` or `TestSolutionBuilder`; tool tests use `InMemoryWorkspace`
in `Tests.Tools.Basic`. T2b alone needs `PersistentWorkspaceManager` over a temporary solution on disk (the committed
update is not reachable through a fake). Hierarchy tests prove behaviour by semantic binding, never by text.

| # | Test (class.method) | Layer | Behaviour | Pass |
| --- | --- | --- | --- | --- |
| T1 | `LinkedDocumentsTests.WithText_UpdatesEveryDocumentOfThePath` | engine | E12 | both documents carry the new text |
| T2 | `LinkedDocumentsTests.ValidationCandidate_LinkedFile_BothProjectsSeeTheEdit` | engine | E12 | an edit that breaks only project B is reported |
| T2b | `PersistentWorkspaceManagerLinkedFileTests.WriteAndRemove_LinkedFile_AllDocumentsFollow` | engine, heavy | E12 | committed solution: both documents updated, both removed |
| T3 | `MemberHierarchyTests.MetadataMember_StopsDownwardExpansion` | engine | E6 | unrelated sibling absent, metadata member present |
| T4 | `MemberHierarchyTests.ClassAndInterface_ReturnsAllDeclarations` | engine | E5 | base, override, interface, implementation |
| T4b | `ChangeSignatureHierarchyDiscoveryTests.AgreesWithFindReferencesDefinitions` | engine | E5 | same declaration set |
| T5 | `ResidualMentionScannerBoundHitTests.BoundCodeHit_IsDropped_StringCommentUnboundKept` | engine | E7 | counts per bucket |
| T6 | `ResidualMentionScannerBoundHitTests.BoundAndStringOnOneLine_KeepsTheString` | engine | E7 | one String mention |
| T6b | `RenameSymbolEngineParameterTests.ParameterRename_OmitsOtherSymbolCodeHits` | engine | E7 wiring | no code mention for another method's same-named parameter |
| T7 | `ChangeSignatureHierarchyTests.SameTypeReorder_Virtual_RewritesOverridesAndBindsAsBefore` | engine | E5 | each argument binds to the same logical parameter |
| T8 | `ChangeSignatureHierarchyTests.InterfaceAndImplementations_AllRewritten` (add, remove, reorder) | engine | E5 | every declaration has the new list, no new errors |
| T9 | `ChangeSignatureHierarchyTests.MetadataMemberInHierarchy_IsRefused` | engine | E5 | error, no changes |
| T10 | `ChangeSignatureHierarchyTests.MethodGroupReference_HierarchyIsRefused` | engine | E5 | error, no wrapper |
| T10b | `ChangeSignatureHierarchyTests.ImplicitImplementation_KeepWrapper_IsRefused` | engine | E5 | error for a non-virtual implicit implementation |
| T11 | `ChangeSignatureHierarchyTests.BaseCallPassingRemovedParameter_IsNotABodyUse` | engine | E5 | change succeeds |
| T12 | `ChangeSignatureHierarchyTests.DeclaringFileWithoutCallSites_IsWritten` | engine | E5 | file is in the change set |
| T13 | `ChangeSignatureHierarchyTests.DifferingNamesAndDefaults_UseBoundDeclaration` | engine | E11 | named args and materialized defaults match the bound declaration |
| T14 | `ChangeSignatureHierarchyTests.ExplicitImplementation_GetsNoDefault` | engine | E5 | no default on the explicit member, no CS1066 |
| T15 | `ChangeSignatureCallBindingCheckHierarchyTests.TypeReorder_OverrideCalls_AreNotDiscrepancies` | engine | E5 | check passes |
| T16 | `ChangeSignatureRenameStageTests.Swap_KeepsBehaviour` (swap, chain, removed-name reuse) | engine | E3 | binding unchanged, no placeholder in any file or message |
| T17 | `ChangeSignatureRenameStageTests.MixedRenameReorder_OneChangeSet` | engine | E1, E3 | renamer-only and engine-edited files both present |
| T17b | `ChangeSignatureRenameStageTests.RemovedNameStillUsedInBody_RefusalNamesOriginal` | engine | E3 | refused, message built from the original name |
| T18 | `ChangeSignatureRenameStageTests.Wrapper_KeepsOldNames` (incl. a skipped site with a named argument) | engine | E10 | wrapper has old names, skipped site compiles |
| T19 | `ChangeSignatureRenameToolTests.RenameOnly_InterfacePair_OneCall` | tool | E1, E5, E9 | success, `changeId`, `counterparts` rows |
| T20 | `ChangeSignatureRenameToolTests.RenameAndRemove_ResidualMentions_ListStringHit` | tool | E7, E9 | entry for the old name has the String bucket hit |
| T20b | `ChangeSignatureRenameToolTests.ReorderOnly_OmitsCounterpartsAndMentions` | tool | E9 | both fields absent |
| T21 | `ChangeSignatureRenameToolTests.TypeChange_And_InvalidName_AreRefused` | tool | E1 | `ToolErrorCode.InvalidArgument`, nothing written |
| T21b | `ChangeSignatureRenameToolTests.RenameOnly_KeepWrapper_IsRefused` | tool | E10 | error, nothing written |
| T22 | `ChangeSignatureRenameToolTests.PrimaryConstructorAndRecord_Rename` | tool | E1 | parameter, property (record) and named args renamed |
| T22b | `ChangeSignatureRenameToolTests.OverloadSelectedBySignature_Rename` (`Run(string)`) | tool | E1 | only that overload renamed, not `Ambiguous` |
| T23 | Existing `ChangeSignature*Tests`, `ParameterRenameCascadeTests`, `RenameSymbol*Tests`, `ValidationEngine*Tests`, `EditEffectSliceFourTests`, `FirstMatchRatchetTests` | all | regression | green |
| T24 | `ClaudeLeanSchemaBudgetTests`, tool-surface goldens, `ArchitectureDocFreshnessTests` | server | surface | green after regeneration |

Schema: claude-lean cap 51885, measured 51707 (2026-12-10), headroom 178. The new texts are shorter than today's (hand
count about -28 characters). If the total exceeds the cap, trim wording; never raise it.

## Execution rules

Run mode: Batched - 11 code steps, `SignatureEditEngine.cs` edited by six of them in order (4, 6, 7, 8, 10, 11), two
regeneration points (7, 11).

- **Before Step 1:** agree with roslynsentinel-96 and any test-moving session which of these files are free
  (`peer-coordination`, `HOLD`). Re-check every line anchor and test file path above against the start commit; the
  paths are as of `97a4d132`.
- `Build` 0 errors before each commit; one `Build`/`RunTest` at a time. Implementers never run tests.
- Before each step, `Git(status)` on its files. Leave `plan_error_codes_follow_cause` throw sites alone.
- Every refusal or hint text follows the tool authoring rules: no raw exceptions or internal paths; facts and options
  only, no policy. Engine texts live in `ChangeSignatureMessages` (internal, `Engines.Basic`); service texts live in
  `ChangeSignatureToolMessages` (`Services.Basic`, as `RenameSymbolMessages`).
- Engine refusals return an `Error` string coded `TargetIneligible`, as today. Argument errors (type change, invalid
  name) are returned by the service as `InvalidArgument`.
- A `FirstMatchRatchetTests` baseline entry made stale by a step is removed in that step.
- Specified behaviour only; anything unspecified is a RESCOPE.

Tier limits (`.claude/implementer-tiers.json`, current depth tier 1: 3 files, 15 edits).

| Step | Files | Edits | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 7 | ~10 | Common, Tests.Engines.Basic, Tests | over files | implementer-senior |
| 2 | 3 | ~5 | Engines.Basic, Tests.Engines.Basic | within | implementer-senior |
| 3 | 4 | ~5 | Engines.Basic, Tests.Engines.Basic | over files | implementer-senior |
| 4 | 5 | ~8 | Engines.Basic | over files | implementer-senior |
| 5 | 3 | ~5 | Engines.Basic, Tests.Engines.Basic | within | implementer-senior |
| 6 | 4 | ~8 | Engines.Basic, Tests.Engines.Basic | over files | implementer-senior |
| 7 | 8 + regenerated | ~20 | Engines.Basic, Tools.Basic, Tests | over both | implementer-senior |
| 8 | 3 | ~8 | Engines.Basic, Tests.Engines.Basic | within | implementer-senior |
| 9 | 2 | ~7 | Engines.Basic, Tests.Engines.Basic | within | implementer-senior |
| 10 | 3 | ~8 | Engines.Basic, Tests.Engines.Basic | within | implementer-senior |
| 11 | 7 + regenerated | ~17 | Engines.Basic, Services.Basic, Tools.Basic, Tests.Tools.Basic | over both | implementer-senior |
| 12 | 1 | new file | Tests.Tools.Basic | - | test-writer |
| 13 | 5 docs | ~7 | docs | - | main session |

Pairs (disjoint files, no new-member references between them): 1+2, then 3+4; 5+6; 8+9. Steps 7, 10 and 11 run alone;
12 follows 11. Steps 3 and 4 both build on Step 2.

## Steps

### Step 1 - Linked documents are all updated
- Done: `8985bb3f`, `23285580` (T2b uses an in-memory solution over a real file, not an MSBuild load)
- Files: `RoslynSentinel.Common/LinkedDocuments.cs` (new); `Common/ValidationEngine.cs`;
  `Common/PersistentWorkspaceManager.cs`; `Tests.Engines.Basic/LinkedDocumentsTests.cs` (new);
  `Tests.Engines.Basic/FirstMatchRatchetTests.cs`; `Tests.Engines.Basic/RealWorkspaceManagerRatchetTests.cs`
  (an `AllowedGroups` entry for the new real-manager test file);
  `RoslynSentinel.Tests/PersistentWorkspaceManagerLinkedFileTests.cs` (new)
- Depends on: none
- Effect: behaviour-changing (validation and the committed solution see every copy of a linked file)
- Change: `public static class LinkedDocuments` (namespace `RoslynSentinel.Engines.Core`) with
  `LinkedDocumentUpdate WithText(Solution, string filePath, SourceText)` and
  `LinkedDocumentUpdate Remove(Solution, string filePath)`;
  `public sealed record LinkedDocumentUpdate(Solution Solution, IReadOnlyList<ProjectId> ProjectIds)` (NEW-DTO:
  LinkedDocumentUpdate (Result, Common); Evaluated: ValidationCandidateResult - validation outcome with diagnostics;
  Wire impact: none). Use at `ValidationEngine.cs:173` and `:186` (every returned project is validated), at both sites in
  `ApplyInMemoryDocumentUpdatesAsync` and in `RemoveDocumentByPathAsync`. Other first-document picks are reads. Remove
  the stale ratchet entry. Tests T1, T2, T2b.
- Done when: `Build` 0 errors; T1, T2, T2b, `ValidationEngine*Tests`, `FirstMatchRatchetTests`,
  `RealWorkspaceManagerRatchetTests` pass.
- Blast radius: no existing signature changes; no caller edits.
- Defaults: a path with no document keeps today's add branch.
- Effort: S-M

### Step 2 - One member-hierarchy walk, stopping at metadata
- Done: `1f6718fb`
- Files: `Engines.Basic/MemberHierarchy.cs` (new); `Engines.Basic/ParameterRenameCascade.cs`;
  `Tests.Engines.Basic/MemberHierarchyTests.cs` (new)
- Depends on: none
- Effect: behaviour-changing (E6)
- Change: move `FindRelatedMembersAsync`, `Normalize`, `HasCounterparts`, `MemberKey` and the closure loop into
  `internal static class MemberHierarchy` with `Task<IReadOnlyList<ISymbol>> FindAsync(Solution, ISymbol member,
  CancellationToken)`, returning the related members without the input. A member with no source location is returned but
  never used to find overrides or implementations. `FindCounterpartsAsync` calls it. Remove the `TODO` at
  `ParameterRenameCascade.cs:16`. Tests T3, T4.
- Done when: `Build` 0 errors; T3, T4, `ParameterRenameCascadeTests` pass.
- Defaults: upward discovery (bases, implemented interface members) is unchanged.
- Effort: S

### Step 3 - Residual scan drops bound code hits for parameter renames
- Done: `89934777`
- Files: `Engines.Basic/ResidualMentionScanner.cs`; `Engines.Basic/BasicRefactoringEngine.cs`;
  `Tests.Engines.Basic/ResidualMentionScannerBoundHitTests.cs` (new);
  `Tests.Engines.Basic/RenameSymbolEngineParameterTests.cs`
- Depends on: 2 (shared test run only; disjoint files with Step 4)
- Effect: behaviour-changing (fewer rows in a parameter rename's `residualMentions`)
- Change: add an overload `ScanAsync(Solution updated, string? solutionRoot, string name, bool isNamespace,
  bool dropBoundCodeHits, CancellationToken)`; the existing one (`:74`) forwards `false`. When set, a code-bucket hit in a
  `.cs` document whose token resolves to a symbol (referenced or declared) is dropped before the one-mention-per-line
  dedupe. In `FindResidualMentionsAsync` (`:662`) only the solution-wide call (`:~682`) passes
  `symbol is IParameterSymbol`; the member-scoped `Document` call (`:~678`, lambda and local-function parameters) stays
  as it is. Remove the matching `TODO`. Tests T5, T6, T6b.
- Done when: `Build` 0 errors; T5, T6, T6b, `ResidualMentionScanner*Tests` pass.
- Defaults: a token that does not bind is kept.
- Effort: S

### Step 4 - Contract skeleton
- Done: `9e4a9ca1`
- Files: `Engines.Basic/ChangeSignatureRenameStage.cs` (new); `ChangeSignatureHierarchy.cs` (new);
  `ChangeSignatureContracts.cs` (new); `ChangeSignatureMessages.cs` (new); `SignatureEditEngine.cs`
- Depends on: 2
- Effect: text-neutral
- Change (bodies `throw new NotImplementedException(); // TODO: implement (Step n)`).
  - In `ChangeSignatureContracts.cs`, all `public sealed record`:
    - `ParameterRename(int OriginalIndex, string NewName)`
    - `ChangeSignatureTarget(Solution Solution, IMethodSymbol Symbol, string DocCommentId, bool IsConstructor, IReadOnlyList<MethodParameterInfo> Parameters)`
    - `RenamedSignatureRequest(Solution Solution, string TargetDocCommentId, IReadOnlyDictionary<int, string> OldNames)`
      (`OldNames` covers renamed parameters and removed ones the stage moved to a placeholder)
    - `ParameterRenameStageResult(RenamedSignatureRequest? Request, IReadOnlyList<ParameterCounterpart> Counterparts, string? Error)`
    - `RenameMentions(string OldName, IReadOnlyList<ResidualMention> Mentions)`
    - `ComposedSignatureChange(DocumentChangeSet Changes, IReadOnlyList<RenameMentions> Mentions)`
    - `ChangedDeclaration(IMethodSymbol Symbol, ParameterListSyntax NewParameterList, string DeclarationPath)`
  - `public static class ChangeSignatureRenameStage` (Step 9):
    `Task<ParameterRenameStageResult> ApplyAsync(ChangeSignatureTarget target, IReadOnlyList<ParameterRename> renames, IReadOnlySet<int> removedIndexes, CancellationToken)`;
    `Task<ComposedSignatureChange> ComposeAsync(Solution committed, RenamedSignatureRequest request, DocumentChangeSet? engineChanges, IReadOnlyCollection<string> newNames, string? solutionRoot, CancellationToken)`.
  - `internal static class ChangeSignatureHierarchy` (Step 5):
    `Task<HierarchyDeclarations> FindAsync(Solution, IMethodSymbol, CancellationToken)` with
    `internal sealed record HierarchyDeclaration(IMethodSymbol Symbol, Document Document, ParameterListSyntax ParameterList)`
    and `internal sealed record HierarchyDeclarations(IReadOnlyList<HierarchyDeclaration> Declarations, string? Refusal)`
    (the target's own declaration is included).
  - `internal static class ChangeSignatureMessages`: `MetadataMember(string member)`,
    `MethodGroupInHierarchy(string site)`, `WrapperAcrossDeclarations(string member)`, and a temporary
    `NamesOrDefaultsDiffer(string member)`. Step 5 writes `MetadataMember`; Step 7 writes the other three.
  - `SignatureEditEngine`: `public Task<ChangeSignatureTarget?> ResolveChangeSignatureTargetAsync(FilePathWrapper filePath,
    string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, string? containerName,
    string? signatureEntry, CancellationToken)` (Step 10); `ChangeSignatureAsync` gains trailing
    `RenamedSignatureRequest? renamedBase = null` (Step 10).
  - NEW-DTO blocks in the `reason`: the seven records above (Item/Request/Result, Engines.Basic) and
    HierarchyDeclaration/HierarchyDeclarations. Evaluated: ExistingParameterSpec - position only, planner input;
    ParameterCascadeRenameResult - one parameter, no old names; ChangeSignatureResult - planner output;
    ChangeSignatureTargetShape - no symbol and null for primary constructors. Wire impact: none.
- Done when: `Build` 0 errors; `ChangeSignature*Tests` pass.
- Defaults: these signatures are the contract for Steps 5-11.
- Effort: S

### Step 5 - Hierarchy discovery and refusals
- Done: `d87ae49b` (compiler-synthesized members are refused too)
- Files: `Engines.Basic/ChangeSignatureHierarchy.cs`; `ChangeSignatureMessages.cs`;
  `Tests.Engines.Basic/ChangeSignatureHierarchyDiscoveryTests.cs` (new)
- Depends on: 4
- Effect: text-neutral (no caller yet)
- Change: use `MemberHierarchy`; one `HierarchyDeclaration` per source declaration (partial methods: both parts). A
  metadata or source-generated member sets `Refusal`. Tests: discovery, refusal, T4b.
- Done when: `Build` 0 errors; the new tests pass.
- Defaults: constructors, extensions and non-virtual members with no interface return one declaration. If T4b disagrees,
  RESCOPE.
- Effort: S-M

### Step 6 - Call-binding check accepts several changed members
- Done: `ae916ed7`
- Files: `Engines.Basic/ChangeSignatureCallBindingCheck.cs`; `SignatureEditEngine.cs` (caller `:2292`);
  `Tests.Engines.Basic/ChangeSignatureCallBindingTests.cs` (direct caller `:398`);
  `Tests.Engines.Basic/ChangeSignatureCallBindingCheckHierarchyTests.cs` (new)
- Depends on: 4
- Effect: text-neutral
- Change: `CheckAsync` (2 callers) replaces `changedMethod`, `newParameterList` and `declarationPath` with
  `IReadOnlyList<ChangedDeclaration> changed`. For each: old id from `Symbol.OriginalDefinition`, new id from
  `FindNewIdAsync` in its own file and containing type; `MemberIdMap` holds every pair. `ExpectedTargets` takes the map
  and applies today's rule for the pair whose old id the site targets; `keepsWrapper` is only true with one declaration.
  T15.
- Done when: `Build` 0 errors; T15 and `ChangeSignatureCallBindingTests` pass.
- Defaults: any declaration without a new id fails the check, as today.
- Effort: S-M

### Step 7 - The planner rewrites every declaration
- Done: `bf3651bd` (a new parameter also gets no default on a partial method's implementation part)
- Files: `Engines.Basic/SignatureEditEngine.cs`; `Engines.Basic/ChangeSignatureHierarchy.cs`;
  `Engines.Basic/ChangeSignatureMessages.cs`; `Tests.Engines.Basic/ChangeSignatureHierarchyTests.cs` (new);
  `Tools.Basic/CoreRefactoringTools.cs`; `Tests.Tools.Basic/ChangeSignatureDescriptionAndRefusalTests.cs`
  (3 interface-pair tests); `Tests.Engines.Basic/ChangeSignatureWrapperTests.cs` (`:~479-530`);
  `Tests.Engines.Basic/FirstMatchRatchetTests.cs` (only if an entry goes stale). Regenerated (dispatcher): see Step 11.
- Depends on: 5, 6
- Effect: behaviour-changing (E5, description)
- Change: `ChangeSignatureAsync` (1 production caller; about 58 references in 17 files, mostly tests; signature
  unchanged here) loops over the declarations: remove the two interface refusals (`:1286-1324`); body-use check per
  declaration, ignoring uses inside arguments this change drops; declaration rewrite keyed by original parameter-list
  node, with declaring files seeded into the write set; no default on explicit implementations; cref match against any
  changed definition; references de-duplicated by (path, span) with one semantic model per path.
  Wrapper: `ChangeSignatureWrapper.Prepare` runs first as today (its refusals unchanged); when it accepts and more than
  one declaration changes, `keepAsDeprecatedWrapper` refuses with `WrapperAcrossDeclarations` and `auto` with skipped
  sites refuses with `MethodGroupInHierarchy`.
  **Temporary guard:** refuse when declarations differ in parameter names or default values (Step 8 removes it).
  Description: drop "Refuses across an interface/implementer boundary - edit each side directly." and add "and every
  override and interface declaration". T7-T12, T10b, T14.
- Done when: `Build` 0 errors; T7-T12, T10b, T14, `ChangeSignature*Tests`, `FirstMatchRatchetTests`, T24 pass.
- Defaults: any declaration that cannot be rewritten refuses the whole change; new logic over a few lines goes in
  `ChangeSignatureHierarchy.cs`.
- Effort: M

### Step 8 - Names and defaults per bound declaration
- Done: `29bf730e`, `996bf712` (`params` detection uses the bound symbol; no test covers that case)
- Files: `Engines.Basic/SignatureEditEngine.cs`; `Tests.Engines.Basic/ChangeSignatureHierarchyTests.cs`;
  `ChangeSignatureMessages.cs` (and `FirstMatchRatchetTests.cs` only if an entry goes stale)
- Depends on: 7
- Effect: behaviour-changing (E11)
- Change: `PlanCallSiteArguments` (`:~1909`) and slot/default classification (`:~1401`, `:~1417`, `:~1922`, `:~1950`) use
  the parameters of the declaration each call site binds to (looked up by the bound method's `OriginalDefinition`; also
  for `params`). Remove the temporary guard and `NamesOrDefaultsDiffer`. T13.
- Done when: `Build` 0 errors; T13, `ChangeSignature*Tests`, `FirstMatchRatchetTests` pass.
- Defaults: a bound symbol not in the declaration list uses the target's, as today.
- Effort: M

### Step 9 - Rename stage
- Done: `24cbe204`, `cb638bf7` (also rejects an out-of-range `originalIndex`)
- Files: `Engines.Basic/ChangeSignatureRenameStage.cs`; `Tests.Engines.Basic/ChangeSignatureRenameStageTests.cs` (new)
- Depends on: 1, 3, 4
- Effect: text-neutral (no caller yet)
- Change:
  - `ApplyAsync`: rename to unused placeholder names every parameter being renamed and every removed one whose name is
    reused, then to the final names, through `ParameterRenameCascade.RenameWithCounterpartsAsync`; one counterpart row per
    declaration. For a removed parameter left under a placeholder, delete its `<param>` element and replace each
    `<paramref>` to it with `<c>oldName</c>`. `OldNames` records every original name.
  - `ComposeAsync`: apply the engine's texts (keys resolved with `DocumentLookup`, `Common/DocumentLookup.cs:216`) with
    `LinkedDocuments.WithText`, diff with `ExtractionSolutionOps.DiffAsync(committed, composed, ...)`, and for every old
    name that is not also a new name call the Step 3 overload with `dropBoundCodeHits: true`.
  - Tests T16 (swap and chain cases only; the removed-name case needs the planner, Step 10). The tests call the stage
    directly.
- Done when: `Build` 0 errors; T16's swap and chain cases pass.
- Defaults: a rename to the same name is ignored; an engine key that resolves to no document is an error, never skipped.
- Effort: M

### Step 10 - Planner reads the renamed solution; wrapper keeps old names
- Done: `cb638bf7`, `6360dd21` (new `ChangeSignatureRenamedBase.cs`; refuses when a removed parameter's placeholder name
  would survive in a changed file)
- Files: `Engines.Basic/SignatureEditEngine.cs`; `ChangeSignatureWrapper.cs`;
  `Tests.Engines.Basic/ChangeSignatureRenameStageTests.cs`
- Depends on: 8, 9
- Effect: text-neutral (no production caller passes `renamedBase`)
- Change:
  - `ResolveChangeSignatureTargetAsync`: the same lookup `ChangeSignatureAsync` uses (including the primary-constructor
    fallback `:1241-1260`), on the committed solution; null when nothing matches.
  - With `renamedBase`, read that solution and locate the target by `TargetDocCommentId`; when the symbol's declaring
    syntax is a type declaration, take the primary-constructor path.
  - Refusals that name a parameter use `OldNames` when present.
  - `BuildWrapperText` (`:140`, 1 caller) takes the old names and uses them for the wrapper's parameter list and
    forwarding arguments. In wrapper mode, named arguments at sites left on the wrapper are written with the old names.
  - T16's removed-name-reuse case, T17, T17b, T18.
- Done when: `Build` 0 errors; T16 (all cases), T17, T17b, T18, `ChangeSignature*Tests` pass.
- Defaults: `renamedBase` null behaves exactly as before.
- Effort: M

### Step 11 - Wire up the tool
- Done: `d7be5b54`, `108959fd`
- Files: `Services.Basic/Refactoring/CoreRefactoringService.cs`; `Services.Basic/Refactoring/ChangeSignatureView.cs` (new);
  `Services.Basic/Refactoring/ChangeSignatureToolMessages.cs` (new: invalid name, rename-only wrapper refusal);
  `Tools.Basic/CoreRefactoringTools.cs`; `Engines.Basic/ChangeSignatureTargetShape.cs`; `SignatureEditEngine.cs`;
  `Tests.Tools.Basic/ChangeSignatureDescriptionAndRefusalTests.cs`. Regenerated (dispatcher): `_catalog.json` and the 12
  per-mode files in both `Tests.Harness/ToolSurfaceGolden` and `Tests.ModelEval/ToolSurfaceGolden`
  (`ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1`), and `docs/generated/architecture_tools.md`
  (`ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1`).
- Depends on: 10
- Effect: behaviour-changing
- Change, in the service, in this order:
  1. When no kept entry has a `name`, today's path is unchanged except the return type.
  2. Otherwise `ResolveChangeSignatureTargetAsync` with the same `methodName` and `signatureEntry` the service already
     splits for the engine; null falls through to today's path, which reports not-found.
  3. A differing `type`: the existing type refusal. A name that is not a valid C# identifier
     (`SyntaxFacts.IsValidIdentifier`, `@` allowed): `InvalidArgument`. Both before any rename.
  4. Entries whose name differs become `ParameterRename`s; none means today's path.
  5. `ApplyAsync`. When index order, additions or removals differ, call the engine with `renamedBase`; otherwise pass no
     engine changes, and refuse `oldSignature: keepAsDeprecatedWrapper` (identical types).
  6. `ComposeAsync`; for each `RenameMentions`, `ResidualMentionDetailStore.StoreAsync` then
     `ResidualMentionSummarizer.Summarize` and `Note`, as `RefactoringSignatureService:314-319`.
  7. `ValidateAndApplyAsync` once.
  - `public sealed record ChangeSignatureView : AppliedChangeSummary` with a constructor
    `(AppliedChangeSummary original) : base(original)`, `IReadOnlyList<ParameterCounterpart>? Counterparts` and
    `IReadOnlyList<RenamedParameterMentions>? ResidualMentions`, both null when empty;
    `public sealed record RenamedParameterMentions(string OldName, string Note, ResidualMentionsView Mentions)`. Build
    the base with `AppliedChangeSummary.From`. NEW-DTO: ChangeSignatureView (View, Services.Basic), RenamedParameterMentions
    (Item, Services.Basic); Evaluated: RenameSymbolView - one symbol rename with call-site rows; AppliedChangeSummary -
    shared by all write tools, base type here; Wire impact: new tool output fields.
  - The tool and service return type becomes `SentinelCallToolResult<ChangeSignatureView>`; no net new
    `SentinelCallToolResult` tokens in the service file (cap 42).
  - The change description gains a "Renames" verb.
  - Remove the D20 ready-call branch, `includeParameterSnippets` and `ParameterSnippets`; keep the type refusal. Delete
    the INBOX 20:00 `TODO`. Description: "Reorders, adds, removes or renames ..." per "Design", plus the `parameters`
    sentence.
- Done when: `Build` 0 errors; `ChangeSignatureDescriptionAndRefusalTests`, `EditEffectSliceFourTests`
  (`Tests.Services.Basic`) and T24 green.
- Blast radius: the service `ChangeSignatureTool` has 1 production caller and 41 test calls in 5 files; the return type
  becomes a derived record, so only tests that name the generic type need editing (a build error finds them).
- Defaults: schema total over 51885 is fixed by trimming wording.
- Effort: M

### Step 12 - Tool tests
- Done: `e22caafb`
- Files: `Tests.Tools.Basic/ChangeSignatureRenameToolTests.cs` (new)
- Depends on: 11
- Effect: text-neutral
- Change: T19-T22 including T20b, T21b and T22b, structured asserts only.
- Done when: they pass; a full `RunTest` shows 0 failures; `Search(mode: text, query: "NotImplementedException")` finds
  none in the files of Steps 4-11.
- Defaults: a failing test that shows a production defect is a RESCOPE, not a test change.
- Effort: M

### Step 13 - Close-out
- Done: the closing commit
- Files: `docs/current/TODO.md`; `docs/current/INBOX.md`; `docs/current/CLOSED.md`;
  `plans/plan_parameter_rename.md` (its Progress table); this plan
- Depends on: 12
- Effect: text-neutral
- Change: close the TODO lines "Parameter rename phase 2" and "Make ChangeSignature change both together"; add a TODO
  line for parameter type change; move to CLOSED.md the 2026-12-10 INBOX lines stamped 18:15, 20:00, 21:00, 22:00, 22:05
  and 23:30; close this plan.
- Done when: files updated and committed.
- Defaults: a line the run did not fix stays in INBOX.md.
- Effort: S

## Out of scope

- Parameter type change (E1).
- Replacing one constructor parameter with several (TODO.md).
- `[Obsolete]` wrappers for virtual or interface members (TODO.md, PARKED).
- Delegate-typed method-group cascading as Roslyn's internal finder does it; `<param>` reordering on reorder.
- The audit of engines against Roslyn's internal features (INBOX.md).

## Risks and open decisions

No open owner questions. Implementer defaults, stated in their steps: placeholder names and doc-element handling (Step 9),
rename-only skips the planner (Step 11), no `callSites`/`DoNotRepeat` hint on `ChangeSignature`, local functions,
indexers and operators stay out of `ChangeSignature`.

- E5 named `FindReferences` definitions as the declaration source; this plan uses the shared `MemberHierarchy` walk (one
  definition with the rename cascade), pinned by T4b.
- Step 7 is the largest risk: about eight coupled changes in one 620-line method.
- Hypothesis: `Solution.WithDocumentText` leaves a linked sibling unchanged (T1 pins it).

Left open by the run (2026-12-11, each with a recommendation):

- A primary constructor silently drops a retyped kept entry that has no name (older than this plan; read from code).
  Recommended: a small follow-up that gives primary constructors the same type refusal (INBOX 2026-12-11 12:00).
- Removing a parameter whose argument is passed in a linked copy from another project is refused although safe.
  Recommended: match by file and span, as `996bf712` does (INBOX 2026-12-11 10:30).
- Two rename-stage cosmetics, read from code: a placeholder name can show in compile errors for a reused record
  parameter name, and reported line numbers shift when a `<param>` line is deleted (INBOX 2026-12-11 15:00, 16:00).

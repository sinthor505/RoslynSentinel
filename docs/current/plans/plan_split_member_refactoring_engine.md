# Plan: Split MemberRefactoringEngine into six focused engines (migration-first)

**Status:** DRAFT 2026-11-28. Split the 6,120-line `MemberRefactoringEngine` into `MemberMoveEngine`, `MemberEditEngine`, `MemberSnippetParser`, `SignatureEditEngine`, `DeclarationModifierEngine` and `StaticConversionEngine`, keeping the old class as `[Obsolete]` forwarders until every caller has moved.

## Problem

`RoslynSentinel.Engines.Basic/MemberRefactoringEngine.cs` is 6,120 lines and holds at least six unrelated
responsibilities behind one constructor and one DI singleton:

| Cluster | Approx. lines | Examples (verified in source) |
| --- | --- | --- |
| Constructor / method parameters, accessibility | 165-603, 1259-1506, 1689-1740 | `AddConstructorParameterAsync`, `RemoveMethodParameterAsync` (1370) |
| Enum, modifiers, attributes, base types | 607-855, 1019-1686, 1742-2040, 5877-6118 | `ModifyEnumAsync` (621), `AddAttributeAsync` (1843), `AddBaseTypeAsync` (5877) |
| Member add/insert/replace/remove | 2048-3270 | `InsertMemberAfterAsync` (2048), `ReplaceMemberAsync` (2584), `RemoveMemberAsync` (2999) |
| Move (instance, static, base-type, call-site preview) | 3279-5875 | `MoveMemberAsync` (3470, the only `virtual` method), `MoveInstanceMembersAsync` (4546, 422 lines), `PreviewInstanceMoveCallSitesAsync` (5434, 355 lines) |
| Static conversion | 1150-1252, 5040-5083 | `ConvertMembersToStaticAsync` (1150), `MakeMethodStaticAsync` (5040) |
| Parse guards for snippets | 863-1005, 2254-2390 | `DetectMultipleMemberDeclarations` (2254), `TrySplitMemberDeclarations` (2297), `ParseNewMemberDeclarations` (2334) |

Evidence of cost:

- 101 type references in 49 files across the solution; 38 production call sites in 4 files; 221
  `_memberRefactoringEngine.` call lines in 11 test files plus 54 `TestEngines.MemberRefactoringEngine(` factory
  sites. Every consumer takes the whole engine to use one cluster.
- The field use map shows the clusters do not share state: `_validationEngine` is used only by the move cluster
  (5363, 5436, 5494); `_symbolNavigationEngine` only by the enum paths (776, 821, 844); `_config` only at 2491,
  3062-3064 and 5087. No cross-cluster internal calls exist (verified by call search), so the seams are clean.
- The same logic is duplicated or sited wrongly: the parse probe string `"class __SentinelMemberCountProbe__\n{\n"`
  appears in `DetectMultipleMemberDeclarations`, `TrySplitMemberDeclarations`, `ParseNewMemberDeclarations` and
  `RejectedContentClassifier`; `MemberRefactoringNotFound.AttributeNames` (:61, TODO at :59) re-implements
  `GetAttributeName` (:1987); `BasicRefactoringEngine.ChangeSignatureAsync` (:223) overlaps
  `RemoveMethodParameterAsync` (doc comment 1358-1366); `AdvancedRefactoringTools.cs:21` holds an unread engine
  field (TODO at :20).
- 12 real `// TODO` markers live in the file (lines 580, 1283, 2037, 2253, 2286, 2597, 2858, 2969, 3481, 3506,
  3634, 5960); they must survive the move.
- Some methods look dead in production (see Step 1); a split without a decision would carry them forward.

Related: [plan_roadmap_layering_and_project_splits.md](plan_roadmap_layering_and_project_splits.md) (this plan
is independent of it, see Execution rules), `proposal_extract_class_with_forwarding_members_tool.md` (the tool
this plan uses), `finding_tool_surface_usage_review.md` (dead-code evidence, line ~275).

## Decision

Six targets, all in `RoslynSentinel.Engines.Basic` (flat folder, no new project). Owner decisions are settled and
listed here; open sub-questions are in "Risks and open decisions".

| Target | Kind | Content |
| --- | --- | --- |
| `MemberMoveEngine` | engine (DI singleton) | Move cluster 3279-5875 minus `ConvertMethodToPropertyAsync`, `MakeMethodStaticAsync`, `ExtractMethodAsync` and `DisplayTypeForExtractedSignature`. Consumer: `CoreRefactoringImpl.cs:620`. `MoveMemberAsync` stays the only `virtual` method. |
| `MemberEditEngine` | engine | Member add/insert/replace/remove, 2048-3270. Takes `StructuralRefinementEngine` by DI (today `new`ed at ~3062-3064). |
| `MemberSnippetParser` | `internal static` class | Parse guards (`DetectMultipleMemberDeclarations`, `TrySplitMemberDeclarations`, `ParseNewMemberDeclarations`, `SplitMemberDeclarations`, `DescribeAddedMembers`, `DetectUnbalancedClosingBrace`, `DetectTrailingUnparsedDeclaration`). |
| `SignatureEditEngine` | engine | Constructor parameters, method parameters, `ChangeAccessibilityAsync`, plus `BasicRefactoringEngine.ChangeSignatureAsync` (pull-in a). |
| `DeclarationModifierEngine` | engine | Modifiers, attributes, base types, enum. |
| `StaticConversionEngine` | engine | `ConvertMembersToStaticAsync` and `MakeMethodStaticAsync`, kept as two public methods, grouped with `StaticConversionEdits.cs`. |

Shared helpers (each moved once, before the engines that use them):

- `CallSiteFixupMap` (private sealed nested, 58-159) becomes a top-level `internal` class in its own file.
- `MaterializeDocumentEditsAsync` (4475) and `MaterializeDocumentEditsWithAppliedEditsAsync` (4483) become a named
  static helper class `DocumentEditMaterializer` (new; verified no existing type of that name). They stay
  `public static` because `MoveMemberPreservesUntouchedTextTests.cs:833` is in `Tests.Battery.Basic`, which has no
  `InternalsVisibleTo` (Engines.Basic csproj lines 25-26 list only `RoslynSentinel.Tests.Tools.Basic` and
  `RoslynSentinel.Tests.Basic`).
- `PreferTypeOverOwnConstructors` (6097-6118; callers 1874, 2020, 3160, 3216) moves to
  `SyntaxTargetResolver` (public static, SyntaxTargetResolver.cs:12, next to `PreferNonInterfaceMember`).
- `BuildInsertAnchorNotFoundMessage` (2147-2173; callers 791, 801, 2196) moves to `MemberRefactoringNotFound`
  (public static, MemberRefactoringNotFound.cs:19).
- The five top-of-file records (lines 11-33: `PreviewCallSite`, `SkippedCallSite`, `MoveMemberResult`,
  `RewrittenCallSite`, `AppliedCallSiteFixup`) go to their own files. Same namespace, so no call-site edits.
- `ConstructorParameterInfo` (:547) and `MethodParameterInfo` (:605) are nested records referenced only by the
  engine and `ViewResults.cs:44,51` (qualified); they become top-level records in their own files.

Pull-ins (each one removes a duplicate or a mis-sited member):

- a. `BasicRefactoringEngine.ChangeSignatureAsync` (+ its 849-1178 helper region) moves into `SignatureEditEngine`,
  migration-first (`[Obsolete("Use SignatureEditEngine.ChangeSignatureAsync")]` on the old member). Deduplicating it
  against `RemoveMethodParameterAsync` is a follow-up TODO, not part of this plan.
- b. `RejectedContentClassifier` (55 lines) calls `MemberSnippetParser` instead of its own probe.
- c. One attribute-name helper: `AttributeTextEditBuilder.GetAttributeName(AttributeSyntax)` (new member on the
  existing public static class, AttributeTextEditBuilder.cs:24). Home chosen because that class has no dependency
  on `MemberRefactoringNotFound` or any engine (no cycle) and both consumers are static or can call a static.
  Rejected: `DeclarationModifierEngine` (an instance engine is a poor home for a helper that the static
  `MemberRefactoringNotFound` also needs). `MemberRefactoringNotFound.AttributeNames` and the engine callers
  (1627, 1972) delegate to it.
- d. Static conversion unit (`StaticConversionEngine`, above).
- e. The reference loop of the `InstanceMoveCrefEdits.cs:23` TODO is shared with
  `CollectStaticMoveReferenceEditsAsync` (4155-4198).
- Not merged: `MemberExtractionEngine`/`ExtractionSolutionOps` and `StructuralRefinementEngine` stay separate.

Method: migration-first throughout.

- Instance clusters move with `ExtractClassWithForwarders` (the old class keeps forwarders). Static clusters move
  with `MoveMember` (static moves rewrite call sites solution-wide).
- Each engine gets a DI registration next to `EngineServiceCollectionExtensionsBasic.cs:58` and a `TestEngines`
  factory beside `TestEngines.MemberRefactoringEngine(...)` (TestEngines.cs:106-110).
- Forwarders are marked `[Obsolete("Use X.Method")]`, so CS0618 warnings are the worklist for moving production and
  test callers in slices. The old class and forwarders are removed last.

## Execution rules

- **Independence.** This plan does not depend on `plan_roadmap_layering_and_project_splits.md` and edits
  nothing in it. It should land before roadmap Phase 5.2 (roadmap ~222-223: "No file is broken up first"; Phase 5
  converts about 20 hint-call and bare-tool-name lines in this file). Whichever lands second locates those lines
  by symbol (`Search(mode: text)` for the hint calls), never by line number. Line numbers in this plan are from
  the file as of 2026-11-28 and shift after Step 2; each step re-finds members by name.
- **Build gate.** `Build` 0 errors after every slice. After Step 19: `scripts/build.ps1 -Flavor Solution`. The test
  baseline is 0 failures; report every failing test as new. Compare build warnings with
  `docs/known-build-warnings.*.txt`; new CS0618 warnings are expected during migration and only those.
- **Tests are run by the dispatcher, not by implementers.** Each step names the test classes to run after it.
- **Gated tools, stated positively.** `ExtractClassWithForwarders`, `MoveType`, `MoveAllTypesToFiles` and
  `ApplyDiff` are in toolset `moveExtract` (ToolsetCatalog.cs:45); `Declaration` and `ModifyEnum` are in toolset
  `declarations`. Every step that uses one begins with `McpToolsetControl(toolSet: moveExtract, enabled: true)` (or
  `declarations`); if the tool is still absent from the tool list, ask the user for a `/mcp` reconnect.
  `MoveMember`, `Member`, `ChangeSignature`, `ReplaceSnippet`, `RenameSymbol`, `SemanticFindReplace` and
  `InspectSymbol` are core tools and need no enabling (`MoveMember` is in `ClaudeLeanToolNames`,
  ToolClassRegistry.cs:61).
- **Dry run first.** Every `ExtractClassWithForwarders` and `MoveMember` call runs with `dryRun: true` and the
  report is read before the real call.
- **`ExtractClassWithForwarders` mechanics the steps rely on** (verified in `MemberExtractionEngine.cs` and
  `ExtractionSolutionOps.cs`):
  - Signature: `(reason, filePath, className, methodNames[], targetClassName, errorPolicy = rejectAll | keepValid,
    stripAttributes, dryRun, returnDiff)`.
  - It refuses a static, primary-constructor, multi-constructor, partial, nested, generic or base-listed source
    class (`RefuseUnsupportedClassShape`, :214-251). `MemberRefactoringEngine` qualifies (one explicit
    constructor, :42).
  - The target class must not exist; the new class lands in a new file `<Target>.cs` next to the source
    (`AddImplDocumentAsync`, ExtractionSolutionOps.cs:99,111). It is a copy trimmed to the members reachable from
    the named roots (`TrimToReachable` :326, `TrimConstructorTails` :307).
  - Forwarders call `_targetField.Method`. The source constructor gains `field = new Target(<same ctor args>)`
    (`AppendImplAssignment` :528-531), so the new engine's constructor starts as a pass-through of all four
    source parameters. Each extraction step ends with a tidy sub-slice that narrows the target constructor to the
    dependencies it uses (see the proposed constructors per step) and fixes the one assignment in the source.
  - It does NOT mark forwarders `[Obsolete]`; only duplicated companions get it (`AddObsolete` :584-600). Step 13
    adds `[Obsolete]` to the forwarders.
  - `RefuseSharedMutableState` (:379-417) allows a field declared in both classes and referenced by both only if
    const, or readonly and assigned only from a constructor parameter. See Risks (R1) for `_config`.
  - A nested private type used by both clusters would break the extraction, hence Step 2 lifts `CallSiteFixupMap`
    first.
- **Commit and concurrency.** Concurrent sessions may edit the repo and the roadmap file set; check `Git status`
  before each step. One `Build`/`RunTest` at a time; at most two implementer agents at once, on disjoint files.
  Exclude `*/Worktree/` folders from searches.
- **Deferred issues.** A fix postponed during a step gets `// TODO <statement>` at the spot and one line in
  `docs/current/INBOX.md`.
- **Slice map.** Tiers from `.claude/implementer-tiers.json`: depth tier 1 = 3 files, 15 edits, 1 acceptance, 35
  tool calls; sweep tier 0 = 1 operation, 8 files, 25 call sites, 2 projects, 30 tool calls. Steps that exceed
  these name `implementer-senior` or are split.

## Steps

### Step 1 - Dead-code review: decide ExtractMethodAsync, ConvertMethodToPropertyAsync, AddRemoveParamsAsync, ReplaceMemberAsync, AddMemberAsync
- Files: read-only; output is a decision table appended to this plan (Risks R2) and `docs/current/INBOX.md` lines.
- Depends on: none
- Effect: text-neutral (no source change)
- Change: for each candidate decide (i) build or extend a tool, (ii) keep in a named engine, or (iii) delete.
  Verified facts the review starts from (re-verify with `Search(mode: callers)`):
  - `ExtractMethodAsync` (5085-5304): 6 callers, all tests (`MemberRefactoringEngineTests` x3,
    `ExtractMethodNormalizeCharacterizationTests`, `MemberRefactoringTests:1004`,
    `RefactoringEngineFormatCharacterizationTests:534`). The live path is `MsToolAugmentEngine.ExtractMethodSafeAsync`
    (MsToolAugmentEngine.cs:1442-1849), reached from `RefactoringExtractionDocsImpl.cs:290` (tool `ExtractMethod`)
    and `AsyncifyTools.cs:2570, 3855`. Deleting needs another `IOperationResult` for `ResultStatusTests.cs:218-226`,
    because `ExtractMethodResult` (BasicRefactoringEngine.cs:18-28) is used there. `DisplayTypeForExtractedSignature`
    (4979) is used only by it, so it follows its fate.
  - `ConvertMethodToPropertyAsync` (4988-5035): 4 callers, all tests. It replaces the declaration only and does not
    rewrite `M()` invocations, so a tool wrapping it would hit the compile gate whenever callers exist. Existing
    converters are different: `AdvancedStructuralEngine.ConvertMethodToIndexerAsync`
    (Engines.Advanced/AdvancedStructuralEngine.cs:554), `CodeStyleEngine.ConvertPropertyToMethodsAsync`
    (CodeStyleEngine.cs:85), `SemanticRefactoringEngine.ConvertPropertyToMethodsAsync` (Engines.Basic:173).
  - `AddRemoveParamsAsync` (2489-2523): 6 callers, all tests (`MemberRefactoringEngineTests` x2,
    `MemberRefactoringMissMethodTypeTests` x2, `ErrorCodeFollowsCauseEngineTests` x2). It toggles `params` with no
    call-site rewrite; feature flag `AddRemoveParams`, default true.
  - `ReplaceMemberAsync` (2584) is NOT tests-only: the live `ReplaceMemberWithAdditionsAsync` calls it at :2719
    (production path from `RefactoringStructuralImpl:710`), plus 19 calls in `MemberRefactoringTests`, 3 in
    `MemberReplaceMultiDeclarationTests`, 1 in `MemberNotFoundEvidenceTests`.
  - `AddMemberAsync` (2859) is NOT tests-only: it is reached in production via `AddFieldAsync` (:2405, 2429) and
    `AddPropertyAsync` (:2486) (tool `TypedMember`, `RefactoringStructuralImpl:1075, 1080`); 30 callers total.
  - `MakeMethodStaticAsync` (5040): production caller `CodeTransformTools.cs:648` (Tools.Experimental) plus
    `AmbiguousNameTargetStep9Tests:124` and `MemberRefactoringEngineTests:80`. It only adds `static` when the member
    has no instance access and does not rewrite callers (unlike `ConvertMembersToStaticAsync`).
  Until this step is decided, `ExtractMethodAsync`, `DisplayTypeForExtractedSignature` and
  `ConvertMethodToPropertyAsync` stay in `MemberRefactoringEngine` (the "residual class", with `_workspaceManager`
  and `_config`); `AddRemoveParamsAsync` goes to `SignatureEditEngine`; `ReplaceMemberAsync` and `AddMemberAsync`
  go to `MemberEditEngine`. Record the decision and, for any (i), a TODO.md line.
- Done when: a decision table with one row per candidate (decision, evidence, owner) exists in Risks R2 and the
  owner has confirmed it; no source file changed.
- Lane: `explore-tier2` for the evidence pass, then a design session with the owner for the decision.
- Effort: DS

### Step 2 - Lift the records, CallSiteFixupMap and the parameter-info records to their own files; prep `_config`
- Files: `RoslynSentinel.Engines.Basic/MemberRefactoringEngine.cs`; new files `PreviewCallSite.cs`,
  `SkippedCallSite.cs`, `MoveMemberResult.cs`, `RewrittenCallSite.cs`, `AppliedCallSiteFixup.cs`,
  `CallSiteFixupMap.cs`, `ConstructorParameterInfo.cs`, `MethodParameterInfo.cs` (all new, same folder)
- Depends on: none (Step 1 is not a prerequisite)
- Effect: text-neutral
- Change:
  - Slice 2a (implementer, 3 files per call): enable `moveExtract`, then `MoveType(dryRun: true)` and `MoveType`
    for each of the five top-of-file records (lines 11-33). Same namespace, so no call-site edits (98 text
    matches stay valid).
  - Slice 2b (implementer): lift `CallSiteFixupMap` (private sealed nested, 58-159; used at 309, 313, 352 in the
    constructor cascade and at 4592, 4738, 5818 in the move cluster) to a top-level `internal sealed class` in
    `CallSiteFixupMap.cs`. If `MoveType` refuses a nested type (open, R6), use `Member(operation: add)` to create
    the file content and `Member(operation: remove)` on the nested one, then `ReplaceSnippet` the six uses only if
    the qualifier changed. `NewKeyword` stays with it; `CallerFixupAnnotationKind` (:5790) is move-only and stays.
  - Slice 2c (implementer): promote `ConstructorParameterInfo` (:547) and `MethodParameterInfo` (:605) to
    top-level records; update the qualified references at `ViewResults.cs:44,51`.
  - Slice 2d (implementer, `_config` prep, conditional on R1): change `_config = config ?? new
    SentinelConfiguration();` (:47) to `_config = config;`. All readers are null-tolerant and
    `StructuralRefinementEngine`'s one-argument constructor defaults config identically. Do this only if the Step 7
    or Step 9 dry run reports a `RefuseSharedMutableState` refusal.
- Done when: `Build` 0 errors; `Search(mode: text, query: "record (PreviewCallSite|SkippedCallSite|MoveMemberResult|RewrittenCallSite|AppliedCallSiteFixup)")` finds each in its own file and none in `MemberRefactoringEngine.cs`; `Search(mode: text, query: "class CallSiteFixupMap")` shows a top-level declaration. Dispatcher runs `PreviewInstanceMoveCallSitesTests` and `ConstructorParameterCallSiteFixupTests`.
- Lane: `implementer` (slices 2a-2d one dispatch each; 2a and 2b touch the same source file, so run them in sequence)
- Effort: M

### Step 3 - Shared static helpers: DocumentEditMaterializer, PreferTypeOverOwnConstructors, BuildInsertAnchorNotFoundMessage, attribute-name helper
- Files: `MemberRefactoringEngine.cs`, `SyntaxTargetResolver.cs`, `MemberRefactoringNotFound.cs`, `AttributeTextEditBuilder.cs`; new `DocumentEditMaterializer.cs`
- Depends on: Step 2 (same source file, line numbers shift)
- Effect: text-neutral
- Change (each sub-slice is one operation; `MoveMember` static form, which rewrites call sites):
  - 3a: `MoveMember` `MaterializeDocumentEditsAsync` and `MaterializeDocumentEditsWithAppliedEditsAsync` to new
    static class `DocumentEditMaterializer` (new). Call sites to rewrite: 1250, 4943, 5493 plus
    `MoveMemberPreservesUntouchedTextTests.cs:833`. Keep both `public static`.
  - 3b: `MoveMember` `PreferTypeOverOwnConstructors` to `SyntaxTargetResolver`; callers 1874, 2020, 3160, 3216.
    Raise accessibility to match the callers' project visibility (it moves between engines later; `public` is
    consistent with its static-class siblings). Dry run first; the member returns a `SyntaxNodeCandidate`-based
    shape (record at SyntaxTargetResolver.cs:985), so confirm that type's accessibility in the dry run.
  - 3c: `MoveMember` `BuildInsertAnchorNotFoundMessage` to `MemberRefactoringNotFound`. Quoted signature:
    `private static string BuildInsertAnchorNotFoundMessage(string anchorParam, string anchorName, string
    containerKind, string containerName, IReadOnlyList<string> anchorNames, int unnamedMemberCount,
    IReadOnlyCollection<string>? newMemberNames = null)`. Callers 791, 801, 2196. Make it `internal`/`public`
    first with `ModifyModifier` so the move is permitted.
  - 3d: add `public static string GetAttributeName(AttributeSyntax)` to `AttributeTextEditBuilder` (new member,
    body copied from `GetAttributeName` at 1987); make `MemberRefactoringNotFound.AttributeNames` (:61) and the two
    engine callers (1627, 1972) call it; remove the engine's private `GetAttributeName`; delete the TODO at
    `MemberRefactoringNotFound.cs:59`.
- Done when: `Build` 0 errors; `Search(mode: callers)` of each moved member shows zero callers qualified by
  `MemberRefactoringEngine`; `Search(mode: text, query: "GetAttributeName")` shows one definition. Dispatcher runs
  `MoveMemberPreservesUntouchedTextTests`, `MemberRefactoringMissMoveTests`, `MemberNotFoundEvidenceTests` and
  `MemberNameEventIndexerAnchorTests`.
- Lane: `implementer` (3a-3d one slice each; 4 call sites or fewer per operation)
- Effort: M

### Step 4 - MemberSnippetParser and the RejectedContentClassifier dedup
- Files: `MemberRefactoringEngine.cs`, new `MemberSnippetParser.cs`, `RejectedContentClassifier.cs`, `MemberEditEffectFacts.cs`
- Depends on: Step 3 (shares `MemberRefactoringNotFound` and `PreferTypeOverOwnConstructors` placement)
- Effect: text-neutral
- Change:
  - 4a: `Search(mode: callers)` for each of `DetectUnbalancedClosingBrace` (863), `DetectTrailingUnparsedDeclaration`
    (975), `DetectMultipleMemberDeclarations` (2254, internal), `TrySplitMemberDeclarations` (2297, internal),
    `ParseNewMemberDeclarations` (2334, internal), `SplitMemberDeclarations` (2804, internal),
    `DescribeAddedMembers` (2383, internal), `RequireSingleDeclaration` (2288, private; callers 2404, 2428, 2485)
    and `DescribeParsedMember` (2219, private; callers 2642, 2651, 2793, 2980). Members used only by the edit
    cluster (`RequireSingleDeclaration`, `DescribeParsedMember`) stay for Step 9; the others are the parser's.
  - 4b: `MoveMember` (static form) each parser member to a new `internal static class MemberSnippetParser`.
    Use `ModifyModifier` first so every moved member is at least `internal`. `internal` is visible to
    `RoslynSentinel.Tests.Tools.Basic` and `RoslynSentinel.Tests.Basic` (csproj lines 25-26), which cover
    `MemberSplitDeclarationsTests`, `MemberReplaceMultiDeclarationTests` and `MemberAddManyGuardTests`.
    Production call sites to rewrite include `MemberEditEffectFacts.cs:117`
    (`MemberRefactoringEngine.TrySplitMemberDeclarations(source)`). Batch the moves in groups of at most 25 call
    sites per operation.
  - 4c: add to `MemberSnippetParser` (new) `internal static int? CountCompleteMembers(string source)` (null when
    the probe parses to something other than one class or contains `IncompleteMemberSyntax`) and one shared probe
    parse so the probe string appears once. Re-implement `DetectMultipleMemberDeclarations`, `TrySplit...` and
    `ParseNew...` on that primitive without changing their return values.
  - 4d: `RejectedContentClassifier.Classify(string? content)` (55 lines) maps `null`/0 to `Unspecified`, 1 to
    `SingleMember`, >= 2 to `MultipleMembers`, keeping its `FileLevel` check; delete its probe copy and the comment
    "Intentionally mirrors MemberRefactoringEngine.DetectMultipleMemberDeclarations". Production callers
    `WorkspaceFileEditImpl.cs:1836, 2376` are unchanged.
- Done when: `Build` 0 errors; `Search(mode: text, query: "__SentinelMemberCountProbe__")` returns exactly one
  match (in `MemberSnippetParser.cs`). Dispatcher runs `RejectedContentClassifierTests` (7 tests),
  `MemberSplitDeclarationsTests`, `MemberReplaceMultiDeclarationTests`, `MemberAddManyGuardTests`,
  `MemberRefactoringTests` and `AddMembersAsyncTests`.
- Lane: `implementer-senior` for 4b (about 75 rewritten sites across the solution by one tool-driven operation,
  over the sweep tier-0 cap of 25; see R5), `implementer` for 4a, 4c, 4d.
- Effort: M

### Step 5 - StaticConversionEngine
- Files: `MemberRefactoringEngine.cs`, `StaticConversionEdits.cs`; new `StaticConversionEngine.cs`; `EngineServiceCollectionExtensionsBasic.cs`; `TestEngines.cs` (Tests.Support.Basic)
- Depends on: Step 3 (needs `DocumentEditMaterializer`), Step 2
- Effect: text-neutral
- Change:
  - 5a: enable `moveExtract`. `ExtractClassWithForwarders(dryRun: true)` on `MemberRefactoringEngine` with
    `methodNames: ["ConvertMembersToStaticAsync", "MakeMethodStaticAsync"]`, `targetClassName:
    "StaticConversionEngine"`; read the report (companions, refusals); then the real call. Quoted signature of the
    first root: `public async Task<StaticConversionResult> ConvertMembersToStaticAsync(IReadOnlyList<StaticConversionRequest> requests, CancellationToken cancellationToken = default)`.
    Both stay public.
  - 5b (tidy): narrow `StaticConversionEngine`'s constructor to `(IWorkspaceManager)` and fix the one
    `field = new StaticConversionEngine(...)` assignment in the source class constructor.
  - 5c: DI: add `services.AddSingleton<StaticConversionEngine>();` next to `EngineServiceCollectionExtensionsBasic.cs:58`.
    Test factory: add `TestEngines.StaticConversionEngine(IWorkspaceManager)` beside `TestEngines.MemberRefactoringEngine`
    (TestEngines.cs:106-110) in the same style (`ActivatorUtilities.CreateInstance`).
  - 5d: record in a `// TODO` in `StaticConversionEngine.MakeMethodStaticAsync` plus one INBOX line that it does
    not delegate to the conversion path (no caller rewrite, test text pins "Method is already static.",
    `CodeTransformMissMethodTypeTests` in Tests.Server). It stays a separate method by decision.
  - `StaticConversionReferenceCollector` (StaticConversionEdits.cs:289) is also used by
    `CollectConversionMoveEditsAsync` (:4217, move cluster); it stays where it is (public sealed class in its own
    file), so no cross-engine call appears.
- Done when: `Build` 0 errors; `Search(mode: class, query: "StaticConversionEngine")` finds one class;
  `ConvertMembersToStaticAsync` in the old class is a forwarder (one-line body). Dispatcher runs
  `MakeStaticRewritesCallersTests`, `AmbiguousNameTargetStep9Tests`, `MemberRefactoringEngineTests` and
  `CodeTransformMissMethodTypeTests`.
- Lane: `implementer` (5a-5b one dispatch, 5c-5d second; `moveExtract` call by the dispatcher)
- Effort: S

### Step 6 - DeclarationModifierEngine (modifiers, attributes, base types, enum)
- Files: `MemberRefactoringEngine.cs`; new `DeclarationModifierEngine.cs`; `EngineServiceCollectionExtensionsBasic.cs`; `TestEngines.cs`
- Depends on: Step 3 (`GetAttributeName` and `PreferTypeOverOwnConstructors` and `BuildInsertAnchorNotFoundMessage` already out of the class)
- Effect: text-neutral
- Change:
  - 6a: enable `moveExtract`. `ExtractClassWithForwarders(dryRun: true)` with roots: `AddModifierAsync`,
    `RemoveModifierAsync`, `AddAttributeAsync`, `ReplaceAttributeAsync`, `RemoveAttributeAsync`, `AddBaseTypeAsync`,
    `RemoveBaseTypeAsync`, `ModifyEnumAsync`, `AddEnumMemberAsync`, `RemoveEnumMemberAsync`,
    `ReplaceEnumMemberAsync` (about 11 roots; the shared batch helpers `ApplyModifierBatchAsync` (1019),
    `ApplyAttributeBatchAsync` (1514) and `ApplyBaseTypeBatchAsync` (5978) are companions that move with them);
    target `DeclarationModifierEngine`. Read the report, then run it.
  - 6b (tidy): the constructor becomes `(IWorkspaceManager workspaceManager, SymbolNavigationEngine
    symbolNavigationEngine)`; `SymbolNavigationEngine` is needed only by the enum paths (776, 821, 844). Fix the
    source constructor assignment.
  - 6c: DI registration and `TestEngines.DeclarationModifierEngine(wm, SymbolNavigationEngine)`.
  - Enum is placed here by default (R3 records the alternative).
  - `ChangeAccessibilityAsync` (1689-1740) is NOT a root here: it goes to `SignatureEditEngine` (Step 7).
- Done when: `Build` 0 errors; `Search(mode: callers)` for the 11 roots shows the old-class forwarders as the only
  production callers apart from `RefactoringStructuralImpl`. Dispatcher runs `MemberRefactoringTests`,
  `ModifyEnum*` test classes (find by `Search(mode: text, query: "ModifyEnumAsync")`), `AddMembersAsyncTests`.
- Lane: `implementer` (6a-6b one dispatch; 6c second)
- Effort: M

### Step 7 - SignatureEditEngine (constructor parameters, method parameters, ChangeAccessibility)
- Files: `MemberRefactoringEngine.cs`; new `SignatureEditEngine.cs`; DI file; `TestEngines.cs`
- Depends on: Step 2 (`CallSiteFixupMap` is used by the constructor cascade at 309, 313, 352; `ConstructorParameterInfo`/`MethodParameterInfo` top-level), Step 1 (for `AddRemoveParamsAsync`)
- Effect: text-neutral
- Change:
  - 7a: enable `moveExtract`. `ExtractClassWithForwarders(dryRun: true)` with roots:
    `AddConstructorParameterAsync`, `AddConstructorParameterWithCallSitesAsync`, `RemoveConstructorParameterAsync`,
    `GetConstructorParametersAsync`, `GetMethodParametersAsync`, `AddMethodParameterAsync`,
    `RemoveMethodParameterAsync`, `ChangeAccessibilityAsync`, and `AddRemoveParamsAsync` unless Step 1 decided to
    delete it (about 9 roots; `ResolveAddConstructorTargetClass` and `AddConstructorParameterToDocumentAsync` are
    companions). Target `SignatureEditEngine`.
  - 7b (tidy): constructor `(IWorkspaceManager workspaceManager, SentinelConfiguration? config = null)`. `_config`
    is read by `AddRemoveParamsAsync` (:2491). If the dry run reports a `RefuseSharedMutableState` refusal, do
    Step 2d first (R1). Fix the source constructor assignment.
  - 7c: DI registration and `TestEngines.SignatureEditEngine(wm[, config])` mirroring the existing
    `StructuralRefinementEngine` factory shape (`TestEngines.cs` ~85-89), passing config through.
- Done when: `Build` 0 errors; the 8 roots are forwarders in the old class. Dispatcher runs
  `ConstructorParameterCallSiteFixupTests`, `MassiveRefactoringTests`, `MemberRefactoringEngineTests`,
  `MemberRefactoringMissMethodTypeTests`, `ErrorCodeFollowsCauseEngineTests`.
- Lane: `implementer` (7a-7b one dispatch; 7c second)
- Effort: M

### Step 8 - Pull-in a: BasicRefactoringEngine.ChangeSignatureAsync into SignatureEditEngine
- Files: `BasicRefactoringEngine.cs`, `SignatureEditEngine.cs`, DI file, `TestEngines.cs`
- Depends on: Step 7 (the target class must exist; `ExtractClassWithForwarders` requires a missing target, so this step
  uses `MoveMember` into the existing class)
- Effect: text-neutral
- Change:
  - 8a: enable nothing new (`MoveMember` is a core tool). `MoveMember(dryRun: true)` of `ChangeSignatureAsync` with its
    closure (`FindChangeSignatureTargetAsync` 175, `GetChangeSignatureTargetShapeAsync` 209, the 849-1178 helpers:
    `IsCommentTrivia`, `HasLineBreakBetweenItems`, `ListKeepsLayout`, `WithoutComments`, `AddCommentsWithIndent`,
    `RebuildListKeepingLayout`, two `RefuseWhenRemovedParameterIsStillUsed`, `RequireSignatureChangeKeepsCallBindingsAsync`,
    `IsNameofInvocation`, `FindNearestCall`, `IsCalleeToken`, `FindTargetTypedConstructorCallsAsync`) into
    `SignatureEditEngine` with `oldMember: keepAsDeprecatedWrapper`, `fieldMap: {"_workspaceManager":
    "_workspaceManager"}` and `forwarderReceiver` naming a `SignatureEditEngine` field. Quoted signature:
    `public async Task<ChangeSignatureResult> ChangeSignatureAsync(FilePathWrapper filePath, string methodName,
    IReadOnlyList<SignatureParameterSpec> parameters, string? contextSnippet = null, string? lineBefore = null,
    string? lineAfter = null, CancellationToken cancellationToken = default, ChangeSignatureOldSignature
    oldSignature = ChangeSignatureOldSignature.auto)`. All helpers are used only inside this region
    (`ExtractInterfaceAsync` has its own local `IsCommentTrivia`; `MsToolAugmentEngine` has its own); the region
    uses only `_workspaceManager` (212, 233, 801). Records `SignatureParameterSpec`, `ExistingParameterSpec`,
    `NewParameterSpec` (3032-3042) and `ChangeSignatureResult` (57-71) stay as namespace-level types.
  - 8b: `BasicRefactoringEngine` has constructors `(workspaceManager)` (:121) and `(workspaceManager, logger,
    config)` (:128). The forwarder uses a `SignatureEditEngine` field built inside those constructors from
    `workspaceManager`, so no constructor signature cascades. The old member gets
    `[Obsolete("Use SignatureEditEngine.ChangeSignatureAsync")]`.
  - 8c: add a `// TODO fold ChangeSignatureAsync and RemoveMethodParameterAsync overlap (see RemoveMethodParameterAsync doc comment)` in `SignatureEditEngine` and one INBOX line (follow-up, out of scope).
  - If a keep-mode `MoveMember` of a closure this large is refused (R4), the fallback is a `TOOL-GAP:` report and the
    manual route is a `Member(operation: add)` batch of the closure into `SignatureEditEngine` (about 16 members, 2
    slices) followed by forwarder bodies.
- Done when: `Build` 0 errors; `Search(mode: callers, query: "ChangeSignatureAsync")` production caller `CoreRefactoringImpl`
  shows a CS0618 warning, nothing else regresses. Dispatcher runs `ChangeSignatureRemovedParameterUseTests`,
  `BugFixTests`, `ChangeSignatureNonConstantDefaultTests`, `ChangeSignatureWrapperTests`.
- Lane: `implementer-senior` (closure of about 16 members, keep-mode move, one operation)
- Effort: M

### Step 9 - MemberEditEngine (member add/insert/replace/remove)
- Files: `MemberRefactoringEngine.cs`; new `MemberEditEngine.cs`; DI file; `TestEngines.cs`
- Depends on: Step 4 (parse guards out), Step 3 (anchor message and `PreferTypeOverOwnConstructors` out), Step 1 (for `ReplaceMemberAsync`/`AddMemberAsync`/`AddRemoveParamsAsync`)
- Effect: text-neutral
- Change:
  - 9a: enable `moveExtract`. `ExtractClassWithForwarders(dryRun: true)` with roots: `InsertMemberAfterAsync`,
    `InsertMemberBeforeAsync`, `AddFieldAsync`, `SortMembersAsync`, `AddPropertyAsync`, `ReplaceLocalFunctionAsync`,
    `ReplaceMemberAsync`, `ReplaceMemberWithAdditionsAsync`, `AddMemberAsync`, `AddMembersAsync`,
    `AddTopLevelTypeAsync`, `RemoveMemberAsync` (about 12 roots). Companions: `ResolveInsertAnchorIndex` (2181),
    `DescribeParsedMember` (2219), `RequireSingleDeclaration` (2288), `ResolveReplaceTargetAsync` (2662),
    `MergeLeadingTriviaForReplace` (2825), `IsTypeRemovalTargetAsync` (3142), `IsLocalFunctionRemovalTargetAsync`
    (3176), `BuildRemovalCandidates` (3209), `IsDeclarationStillPresentAsync` (3233). Target `MemberEditEngine`.
    `RemoveMemberAsync` (2999-3134) carries `Func<string,bool>? isToolActive` in its signature; it moves as is
    (roadmap Phase 5.2 converts it later; see Execution rules).
  - 9b (tidy): constructor `(IWorkspaceManager workspaceManager, StructuralRefinementEngine
    structuralRefinementEngine)` (injection details in Step 10); `_config` is read at 3062-3064 only to build that
    engine, so it drops out. Fix the source constructor assignment.
  - 9c: DI registration and `TestEngines.MemberEditEngine(wm[, config])`.
  - Carry the TODOs at 2037, 2253, 2286, 2597, 2858 and 2969 (verify they are inside the moved range by `Search(mode:
    text, query: "TODO")` on `MemberEditEngine.cs`).
- Done when: `Build` 0 errors; `Search(mode: text, query: "new StructuralRefinementEngine")` in `MemberEditEngine.cs`
  is the only remaining construction (replaced in Step 10). Dispatcher runs `MemberRefactoringTests`,
  `AddMembersAsyncTests`, `AddMemberCallBindingTests`, `AddMemberManyCallBindingTests`,
  `MemberReplaceMultiDeclarationTests`, `MemberNotFoundEvidenceTests`, `SortMembersNoOpTests`,
  `MemberNameEventIndexerAnchorTests`.
- Lane: `implementer` (9a-9b one dispatch; 9c second)
- Effort: M

### Step 10 - Inject StructuralRefinementEngine into MemberEditEngine by DI
- Files: `MemberEditEngine.cs`; `TestEngines.cs` (Tests.Support.Basic)
- Depends on: Step 9
- Effect: behaviour-changing (internal only): per-call `new StructuralRefinementEngine(...)` becomes one
  injected singleton. Outputs must be identical.
- Change: add the `StructuralRefinementEngine` constructor parameter (DI already registers it,
  `EngineServiceCollectionExtensionsBasic.cs:60`; its constructors are `(wm)` and `(wm, SentinelConfiguration)`,
  StructuralRefinementEngine.cs:18-28; it has no dependency on `MemberRefactoringEngine`, so no cycle). Replace the
  `new` at the former 3062-3064 with the field. `TestEngines.MemberEditEngine` passes
  `TestEngines.StructuralRefinementEngine(wm, config)` (TestEngines.cs ~85-89) so tests keep the same
  configuration as before.
- Done when: `Build` 0 errors; `Search(mode: text, query: "new StructuralRefinementEngine")` finds none in
  `MemberEditEngine.cs`. Dispatcher runs the Step 9 test list.
- Lane: `implementer`
- Effort: S

### Step 11 - MemberMoveEngine (move cluster)
- Files: `MemberRefactoringEngine.cs`; new `MemberMoveEngine.cs`; DI file; `TestEngines.cs`
- Depends on: Steps 2, 3, 5 (the move cluster calls `StaticConversionReferenceCollector` only, which stays; Step 5 is not strictly required but removes `MakeMethodStaticAsync` from the cluster boundary), 6 (base-type edits leave), 9
- Effect: text-neutral (forwarders in the old class keep `virtual MoveMemberAsync` calling the new engine; until Step 14 the old-class subclasses still intercept)
- Change:
  - 11a: enable `moveExtract`. `ExtractClassWithForwarders(dryRun: true)` with the single root `MoveMemberAsync` and the
    public `PreviewInstanceMoveCallSitesAsync`, target `MemberMoveEngine`. Quoted: `public virtual async
    Task<MoveMemberResult> MoveMemberAsync(FilePathWrapper filePath, string className, string[] memberNames,
    string targetClassName, FilePathWrapper? targetFilePath = null, CancellationToken cancellationToken = default,
    bool autoResolveCallSites = true, Dictionary<string,string>? callSiteFixups = null,
    IReadOnlyDictionary<string,string>? fieldMap = null, MoveMemberOldMember oldMember =
    MoveMemberOldMember.remove, string? forwarderReceiver = null)`. The reachable closure is the move cluster
    (3279-5875): `RequireKeepModeEligible` (3279), `IsStaticMember` (3426), `MoveMembersToBaseTypeAsync` (4087),
    `CollectStaticMoveReferenceEditsAsync` (4155), `CollectConversionMoveEditsAsync` (4207),
    `MoveMembersToExistingClassAsync` (4242), `MoveMembersToNewClassAsync` (4336), `AddInstanceMoveStructuralEditsAsync`
    (4407), `MoveInstanceMembersAsync` (4546), `RequireMoveKeepsCallBindingsAsync` (5312),
    `RequireBaseTypePullUpKeepsCallBindingsAsync` (5361), `SilentFallbackTarget` (5403), `CallerFixupSiteKey`
    (5791), `BuildIntroduceFieldSuggestion` (5798), `EnsureNewFixupsAreConstructibleAsync` (5816), `GetSymbolType`
    (5847), `FormatConstructorSignature` (5856). `MoveMembersToBaseTypeAsync`, `...ExistingClassAsync`,
    `...NewClassAsync` and `MoveInstanceMembersAsync` are private and called only from `MoveMemberAsync`
    (3568, 3619, 3638, 3644, 3648).
  - Must not move (check the dry-run report lists none of these in the target): `ConvertMethodToPropertyAsync` (4988),
    `MakeMethodStaticAsync` (moved in Step 5), `ExtractMethodAsync` (5085) and `DisplayTypeForExtractedSignature`
    (4979, used only by `ExtractMethodAsync` at 5177-5194). If the closure pulls one in, the step stops at the
    dry run and reports; the residual stays in the old class per Step 1.
  - 11b (tidy): constructor `(IWorkspaceManager workspaceManager, ValidationEngine validationEngine)`
    (`_validationEngine` is used only at 5363, 5436, 5494). `_symbolNavigationEngine` and `_config` are not used by the cluster
    (verified field-use map). Fix the source constructor assignment.
  - 11c: DI registration; `TestEngines.MemberMoveEngine(wm, ValidationEngine)` beside
    `TestEngines.MemberRefactoringEngine`.
  - Carry TODOs at 3481, 3506, 3634 (move range); 580, 1283 and 5960 belong to the signature, static and
    base-type clusters (verify each lands with its code).
  - Expected size: about 2,240 lines, the largest engine (R7).
- Done when: `Build` 0 errors; `MoveMemberAsync` in the old class is a forwarder; `Search(mode: text, query:
  "class MemberMoveEngine")` finds one class. Dispatcher runs `MoveMemberCallBindingTests`,
  `MoveMemberCarriesUsingsTests`, `PreviewInstanceMoveCallSitesTests`, `PreviewInstanceMoveOverloadRefusalTests`,
  `MoveMemberOverloadCallSiteIsolationTests`, `MoveMemberOverloadFallbackTests`, `MoveMemberInstanceCrefTests`,
  `MoveMemberPreservesUntouchedTextTests`, `MoveMemberCollateralTripwireGuardFiresTests`,
  `MoveMemberCollateralTripwireRouteTests`.
- Lane: `implementer-senior` (large closure, one operation); the dispatcher runs 11a first alone and reviews the dry-run report.
- Effort: L

### Step 12 - Share the cref/static reference loop (pull-in e)
- Files: `InstanceMoveCrefEdits.cs`, `MemberMoveEngine.cs`
- Depends on: Step 11
- Effect: text-neutral intended; behaviour-sensitive (the two loops differ)
- Change: `InstanceMoveCrefEdits.cs:23` TODO says "share the reference loop with
  `MemberRefactoringEngine.CollectStaticMoveReferenceEditsAsync`". The loops differ: the static one skips
  `IsCandidateLocation` and dedupes by span; the cref one counts candidate crefs. Add one `FindReferences`
  enumerator helper (per-document root cache) that both call, keeping each caller's filtering. Signature of the
  cref side, quoted: `CollectRetargetEditsAsync(Solution, DocumentId, IReadOnlyList<MemberDeclarationSyntax>,
  IReadOnlyList<ISymbol>, string, CancellationToken)`. Delete the TODO. Update the stale comment names in
  `PreviewInstanceMoveCallSitesTests.cs:1562` and `MemberRefactoringMissMoveTests.cs:14`.
- Done when: `Build` 0 errors; the TODO at `InstanceMoveCrefEdits.cs:23` is gone. Dispatcher runs
  `InstanceMoveCrefEditsTests`, `PreviewInstanceMoveCallSitesTests`, `MoveMemberPreservesUntouchedTextTests`,
  `MoveMemberInstanceCrefTests`.
- Lane: `implementer`
- Effort: S

### Step 13 - Mark the forwarders [Obsolete]
- Files: `MemberRefactoringEngine.cs`, `BasicRefactoringEngine.cs` (already marked in Step 8)
- Depends on: Steps 5-11
- Effect: text-neutral (adds CS0618 warnings, the migration worklist)
- Change: for each forwarder left in `MemberRefactoringEngine` add `[Obsolete("Use <Engine>.<Method>")]`. Enable
  `declarations`; use `Declaration` (attribute add, batches of at most 20 edits) or a `ReplaceSnippet` batch. The
  forwarder count is whatever Steps 5-11 produced (about 45; derive it with `Search(mode: text, query: "_(staticConversionEngine|declarationModifierEngine|signatureEditEngine|memberEditEngine|memberMoveEngine)\\.")` over the file and split into batches of 20). `ExtractMethodAsync`,
  `ConvertMethodToPropertyAsync` and any method kept by Step 1 are not forwarders and stay unmarked.
- Done when: `Build` 0 errors; `Search(mode: text, query: "Obsolete\\(\"Use ")` in the file equals the forwarder count.
- Lane: `implementer` (3 batches of 15 edits, one file per dispatch)
- Effort: S

### Step 14 - Move production consumers (38 sites in 4 files, plus constructors)
- Files: `RefactoringStructuralImpl.cs` (27 sites), `RefactoringSignatureImpl.cs` (8), `CodeTransformTools.cs` (2), `CoreRefactoringImpl.cs` (1), `CoreRefactoringTools.cs`, `AdvancedRefactoringTools.cs`, `TestTools.cs`
- Depends on: Step 13 (CS0618 worklist), Steps 5-11
- Effect: text-neutral
- Change (4 slices; each slice also fixes the constructors it touches by `ChangeSignature` so call sites are
  updated by the tool):
  - 14a `RefactoringStructuralImpl`: its constructor today is `(BasicRefactoringEngine, MemberRefactoringEngine,
    StructuralRefinementEngine, SymbolNavigationEngine, IWorkspaceManager, ValidationEngine, ILogger,
    ActiveToolSurface? = null)`. Replace `MemberRefactoringEngine` by `MemberEditEngine`,
    `DeclarationModifierEngine` and `StaticConversionEngine` (new parameters). Retarget the 27 sites: enum 693, 793,
    912, 1110; modifiers 288, 1345, 1349; attributes 419, 1225, 1229, 1233; base types 547, 1444, 1448; static
    conversion 124, 239; member CRUD 710, 761, 764, 811, 825, 863, 971, 977, 983, 1075, 1080. Constructor callers:
    full-form `TestTools.RefactoringStructuralImpl(7 args)` has about 9 sites (`CreateFileDeleteFileTests` x3,
    `MassiveRefactoringTests`, `MemberLocalFunctionViewTests`, `MemberViewAmbiguityToolTests`,
    `TestFactoryResolveTests.cs:348`, `UndoChangeTests`); `TestFactoryResolveTests.cs:348` is named
    `RefactoringStructuralImpl_AllSevenArgumentsExplicit`, so that test and its name change with the parameter
    list.
  - 14b `RefactoringSignatureImpl` (ctor `(BasicRefactoringEngine, MemberRefactoringEngine, IWorkspaceManager,
    ValidationEngine, SymbolNavigationEngine, ILogger, ActiveToolSurface? = null)`): replace the engine by
    `SignatureEditEngine`; retarget the 8 sites (346, 374, 379, 427, 492, 525, 542, 555). Constructor callers in
    tests: `MassiveRefactoringTests.cs:60`, `ConstructorParameterCallSiteFixupTests.cs:73`.
  - 14c `CodeTransformTools` (:18, :45; `MakeMethodStatic` at 648 to `StaticConversionEngine`; `SortMembers` at 1017 to
    `MemberEditEngine`).
  - 14d `CoreRefactoringImpl` (ctor `(BasicRefactoringEngine, MemberRefactoringEngine, SymbolNavigationEngine,
    IWorkspaceManager, ValidationEngine, ILogger<CoreRefactoringTools>, ActiveToolSurface? = null,
    MemberExtractionEngine? = null)`; fields :15, :24; call at :620 to `MemberMoveEngine`; and
    `ChangeSignatureAsync` caller to `SignatureEditEngine`), `CoreRefactoringTools.cs:29` (its public constructor takes
    the engine and builds `new CoreRefactoringImpl(...)` at :31), `TestTools.cs:62`, and the two test constructor
    sites `MoveMemberToolCollateralRefusalTests.cs:102`, `MoveMemberToolMultiAgentRefusalTests.cs:72`.
    **The three test subclasses retarget in this same slice**, otherwise the collateral and multi-agent seam
    tests silently stop exercising the seam: `NormalizingMemberRefactoringEngine`
    (MoveMemberToolCollateralRefusalTests.cs:377, override at 386), `PendingLedgerRefactoringEngine`
    (MoveMemberToolCollateralRefusalTests.cs:419, override at 426) and `PendingLedgerRefactoringEngine`
    (MoveMemberToolMultiAgentRefusalTests.cs:138, override at 145). Each subclass constructor changes from
    `(IWorkspaceManager, SymbolNavigationEngine, ValidationEngine)` plus `base(...)` to `(IWorkspaceManager,
    ValidationEngine)` deriving from `MemberMoveEngine`, and `MoveMemberCollateralTripwireGuardFiresTests.cs:176` and
    `MoveMemberCollateralTripwireRouteTests.cs:187` (which return the engine from `CreateEngine`) change with them.
- Done when: `Build` 0 errors; `Search(mode: text, query: "MemberRefactoringEngine")` in each of the four production
  files returns nothing. Dispatcher runs `MoveMemberToolCollateralRefusalTests`, `MoveMemberToolMultiAgentRefusalTests`,
  `MoveMemberCollateralTripwireGuardFiresTests`, `MoveMemberCollateralTripwireRouteTests`, `MassiveRefactoringTests`,
  `TestFactoryResolveTests`, `CreateFileDeleteFileTests`, `UndoChangeTests`, `CodeTransformMissMethodTypeTests`,
  `ConstructorParameterCallSiteFixupTests`.
- Lane: `implementer-senior` (constructor cascade plus 38 sites; 14a is the largest) or `implementer` per slice 14b/14c, `implementer-senior` for 14a and 14d
- Effort: L

### Step 15 - Test migration inventory and prep slices
- Files: read-only inventory, then per-fixture factory prep in the 11 call-site test files
- Depends on: Step 14 (every `Setup`/factory already has the new engine factories from Steps 5-11)
- Effect: text-neutral
- Change:
  - 15a (inventory, `explore-tier1`): build a file x engine matrix from CS0618 warnings in the test projects. Known
    totals to check it against: 221 `_memberRefactoringEngine.` call lines in 11 test files
    (`MemberRefactoringTests.cs` 161, `AddMembersAsyncTests` 16, `AddMemberCallBindingTests` 15,
    `MemberRefactoringEngineTests` 9, `AddMemberManyCallBindingTests` 8, `MemberNameEventIndexerAnchorTests` 3,
    `SortMembersNoOpTests` 3, `AmbiguousNameTargetStep9Tests` 2, `MemberNotFoundEvidenceTests` 2,
    `PathCaseCallerSuppliedTests` 1, `ConstructorParameterCallSiteFixupTests` 1); 54
    `TestEngines.MemberRefactoringEngine(` factory sites across 38 files (48 Search hits grouped by caller; includes
    `CreateFileDeleteFileTests` x3, `MoveMemberToolCollateralRefusalTests` x6, `MemberAddExpressionBodyIndentTests` x2);
    63 `.MoveMemberAsync(` text matches. Slice map at 25 call sites per slice.
  - 15b (prep, one slice per large file): in `MemberRefactoringTests.cs` (161 sites) add one field and one
    `Setup` assignment per engine used (via `TestEngines.<Engine>`) so each site becomes a mechanical receiver
    swap. Other files get the same prep inline in their own sweep slice.
- Done when: the matrix exists as a comment in the dispatcher's plan notes with a slice list; `Build` 0 errors after 15b.
- Lane: `explore-tier1` (15a), `implementer` (15b)
- Effort: M

### Step 16 - Test sweep slices (receiver retarget)
- Files: the 11 test files above plus the 54 factory-site files, 25 call sites or fewer per slice
- Depends on: Step 15
- Effect: text-neutral
- Change: for each slice (derived from the 15a matrix; expected 12-15 slices) swap the receiver from
  `_memberRefactoringEngine` to the new engine field and fix the one `Setup` factory call. No refactoring tool
  retargets a receiver (`SemanticFindReplace` has only `invertBoolean`, `replaceConstruction` and `removeNullForgiving`;
  `ReplaceSnippet` has no replace-all), so each slice is a repeated `ReplaceSnippet` batch with the exact
  `old -> new` receiver text, or `RenameSymbol` on the fixture field for a single-engine fixture (that renames
  and retargets the type in one call when the file uses one engine). Record this as a `TOOL-GAP:` candidate for a
  receiver-retarget tool (R5). `MemberRefactoringTests.cs` (161 lines) is 4 slices or one `implementer-senior` job.
  Move the 63 `MoveMemberAsync` callers and the 54 factory sites in the same pass as their files.
- Done when: `Build` shows no CS0618 for `MemberRefactoringEngine` members in the slice's files; per-slice test
  classes named by the dispatcher (the file's own class). Overall: `Build` 0 CS0618 warnings from this plan's
  forwarders in the test projects.
- Lane: `implementer-sweep` (tier 0: 25 sites, 8 files, 1 operation) for single-engine files; `implementer-senior` for `MemberRefactoringTests.cs`
- Effort: L

### Step 17 - Drop the unread MemberRefactoringEngine from AdvancedRefactoringTools
- Files: `RoslynSentinel.Tools.Advanced/AdvancedRefactoringTools.cs`
- Depends on: none (independent; can pair with any step touching other files)
- Effect: text-neutral
- Change: remove the unread field (`:21`, TODO at `:20`), its assignment (`:38`), and the DI-constructor parameter and
  assignment (`:49`). Tests construct this class only through `TestToolsAdvanced.AdvancedRefactoringTools(wm)`, so
  the change is confined to this file. Remove the TODO.
- Done when: `Build` 0 errors; `Search(mode: text, query: "MemberRefactoringEngine")` in `AdvancedRefactoringTools.cs`
  returns nothing. Dispatcher runs `BatteryTwentyFourTests` and a startup smoke check by `Build`.
- Lane: `implementer`
- Effort: S

### Step 18 - Remove forwarders and the old class (conditional on Step 1)
- Files: `MemberRefactoringEngine.cs`, DI file, `TestEngines.cs`, `RoslynSentinel.Engines.Basic` consumers
- Depends on: Steps 14, 16, 17 and the Step 1 decision
- Effect: text-neutral
- Change: delete each forwarder with `Member(operation: remove)` (zero CS0618 callers remain). Then, per Step 1:
  - if `ExtractMethodAsync`, `ConvertMethodToPropertyAsync` (and `DisplayTypeForExtractedSignature`) are deleted, delete
    the class `MemberRefactoringEngine`, its DI line (`EngineServiceCollectionExtensionsBasic.cs:58`) and its
    `TestEngines` factory (TestEngines.cs:106-110), and supply the replacement result type for
    `ResultStatusTests.cs:218-226`;
  - if any is kept (decision ii), rename the residual class to the engine named in Step 1 with `RenameSymbol`, and
    keep its DI line and factory.
  Remove `[Obsolete]` `BasicRefactoringEngine.ChangeSignatureAsync` and its forwarder field once its 56 callers (1
  production + 54 tests in 14 files + 1 in the same file) are on `SignatureEditEngine`; those callers move in
  Step 14d and the Step 16 sweep.
- Done when: `Build` 0 errors with no CS0618 warning from this plan; `Search(mode: callers)` of every removed forwarder
  returns zero before deletion.
- Lane: `implementer` (sequential slices of up to 15 removals)
- Effort: M

### Step 19 - Leftover search, solution build and full test run
- Files: none (verification)
- Depends on: Step 18
- Effect: text-neutral
- Change: `Search(mode: text, query: "NotImplementedException")` over the new engine files (none expected: this plan
  moves code, so no skeletons were introduced); `Search(mode: text, query: "Obsolete\\(\"Use ")` over
  `RoslynSentinel.Engines.Basic` (no forwarder left); `Search(mode: text, query: "TODO")` on each new engine file and
  confirm the 12 carried TODOs (580, 1283, 2037, 2253, 2286, 2597, 2858, 2969, 3481, 3506, 3634, 5960 in the old
  numbering) are all present; `Search(mode: text, query: "MemberRefactoringEngine")` shows only intended
  mentions in comments (rename stale ones); `scripts/build.ps1 -Flavor Solution`; full `RunTest`.
- Done when: all searches clean; `scripts/build.ps1 -Flavor Solution` 0 errors with warnings matching
  `docs/known-build-warnings.*.txt` (new CS0618 count zero); full test run 0 failures.
- Lane: dispatcher plain calls (`Build`, `RunTest`); not a model-under-test run
- Effort: S

## Out of scope

- Merging `MemberExtractionEngine`/`ExtractionSolutionOps` or `StructuralRefinementEngine` into these engines.
- Deduplicating `ChangeSignatureAsync` and `RemoveMethodParameterAsync` (TODO + INBOX line only, Step 8c).
- Splitting `PreviewInstanceMoveCallSitesAsync` (355 lines) or `MoveInstanceMembersAsync` (422 lines) internally.
- Unconditional deletion of any Step 1 candidate; a delete happens only after the owner confirms it.
- The roadmap's hint-call and bare-tool-name conversion (Phase 5); this plan only avoids line-number coupling.
- New tools wrapping `ExtractMethodAsync` or `ConvertMethodToPropertyAsync` (only if Step 1 chooses decision i, as its own plan).
- A receiver-retarget refactoring tool (recorded as a `TOOL-GAP:` candidate).

## Risks and open decisions

- **R1 - `_config` shared-state refusal (hypothesis, untested).** `_config = config ?? new SentinelConfiguration()`
  (:47) is a readonly field assigned from a constructor expression, not directly from a parameter, so
  `RefuseSharedMutableState` (ExtractionSolutionOps/MemberExtractionEngine :379-417) may refuse an extraction where
  the field is declared in both classes and referenced by both. `_config` is read at 2491, 3062-3064 and 5087.
  Recommendation: run the Step 7 dry run first; if refused, do Step 2d (`_config = config;`), which is safe because
  all readers are null-tolerant and `StructuralRefinementEngine` defaults config the same way.
- **R2 - Step 1 decisions (open, owner).** Recommendations: delete `ExtractMethodAsync` (with
  `DisplayTypeForExtractedSignature`) and `ConvertMethodToPropertyAsync` unless the owner wants new tools, since they
  are tests-only and have live replacements or no safe tool shape; keep `AddRemoveParamsAsync` in
  `SignatureEditEngine` pending a tool decision; keep `ReplaceMemberAsync` and `AddMemberAsync` in `MemberEditEngine`
  (both are on live paths; fold the thin wrappers later per TODOs 2597 and 2858); keep `MakeMethodStaticAsync`
  as its own method with a TODO. Deletion also costs `ResultStatusTests.cs:218-226` a replacement
  `IOperationResult` and about 6+4 tests.
- **R3 - Enum placement (open, owner).** Enum in `DeclarationModifierEngine` or `MemberEditEngine`? Recommendation:
  `DeclarationModifierEngine`: the enum paths use no parse guards, call `BuildInsertAnchorNotFoundMessage` only via
  the shared helper, and are driven by the `ModifyEnum` tool in the `declarations` toolset beside the modifier tools.
  The only cost is `SymbolNavigationEngine` as a constructor dependency (enum 776, 821, 844).
- **R4 - Keep-mode `MoveMember` of a large closure is unverified.** Step 8 moves about 16 members into an existing
  class with `oldMember: keepAsDeprecatedWrapper`; the keep modes are refused for partial/virtual members. Recommendation:
  dry run first; if refused or wrong, report `TOOL-GAP:` and fall back to the `Member(operation: add)` batch route
  in the step.
- **R5 - Sweep tier 0 caps at 25 call sites; Step 4b and Step 16 exceed it.** Step 4b (about 75 rewritten sites in one
  tool-driven operation) and the `MemberRefactoringTests.cs` slice (161 sites) are marked `implementer-senior`.
  Recommendation: owner confirms the tier semantics for tool-driven rewrites (the tool, not the agent, edits each
  site) so 4b could run as `implementer-sweep` at tier 1 instead. The absence of a receiver-retarget tool forces
  12-15 manual test slices; propose building one (`TOOL-GAP:`) only if this migration pattern recurs.
- **R6 - Does `MoveType` move a nested private type to top level?** Unverified for `CallSiteFixupMap`; fallback in
  Step 2b is `Member` add + remove. Answer from the Step 2b dry run.
- **R7 - `MemberMoveEngine` remains the largest class (about 2,240 lines).** Acceptable for this plan; a follow-up
  could split `PreviewInstanceMoveCallSitesAsync` into its own engine. Sizing for the others: `SignatureEditEngine`
  about 1,780 lines including the 1,000-line ChangeSignature region, `DeclarationModifierEngine` about 1,050,
  `MemberEditEngine` about 1,000, `MemberSnippetParser` about 320, `StaticConversionEngine` about 160.
- **R8 - Test-subclass retarget must share a slice with the `CoreRefactoringImpl` switch (Step 14d).** Otherwise the
  collateral and multi-agent seam tests keep compiling but stop exercising the seam, and an all-green run hides it.
  Planner gap if missed; the Step 14d acceptance names the four seam test classes.
- **R9 - Singleton `StructuralRefinementEngine` (Step 10).** Moves from per-call `new` to one injected instance. If it
  holds mutable per-call state the change is observable. Recommendation: check its fields in Step 10 before editing.
- **R10 - Concurrent edits and roadmap overlap.** The file is edited by other sessions and Phase 5.2 touches about 20
  lines in it. Recommendation: run Steps 2-11 in one stretch, `Git status` between slices, and have the roadmap work
  search by symbol.
- **R11 - Forwarder shape from `ExtractClassWithForwarders`.** The old-class `MoveMemberAsync` stays `virtual`, so old-class
  subclasses keep intercepting until Step 14d. Confirm in the Step 11a dry run that the forwarder preserves `virtual`;
  if not, Step 14d must land earlier or the three subclasses stop intercepting at Step 11.
- **R12 - Solution path.** The solution is `RoslynSentinel.slnx` (there is no `.sln`); a stale workspace is
  recovered with `LoadSolution(solutionPath: "RoslynSentinel.slnx", forceReload: true)`.

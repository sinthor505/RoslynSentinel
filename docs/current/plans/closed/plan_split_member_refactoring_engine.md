# Plan: Split MemberRefactoringEngine into six focused engines (migration-first)

**Status:** IMPLEMENTED 2026-11-29. Steps 1-19 done (1: 7c76b618..760fd1ec; 2-4: 68fb0b62..a4bb5ad0; 5-7: f5fce138..2d76010c; 8: 612f4cd2, 8ce315bb, db6af286; 9-13: 03cd9d33..a6d07ed1; 14: aecaf1f7..db6af286; 15a report; 16: 7eb6f69e, 62dcc659, 44edd161..14f25c3a; 17: fb114ede; 18: 5d169af8, ba86890a, c2a4a377; 19: verification only). The 6,120-line `MemberRefactoringEngine` is split into `MemberMoveEngine`, `MemberEditEngine`, `MemberSnippetParser`, `SignatureEditEngine`, `DeclarationModifierEngine` and `StaticConversionEngine`; the old class and all forwarders are deleted. Steps 16 and 18 ran on the `RetargetForwarderCallers` tool (Q10) plus `implementer` slices for local- and helper-held `engine` receivers (Step 15b prep was not needed).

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
- Some methods look dead in production (see Step 1 and Q1-Q3); the owner settled each on 2026-11-29: the engine's
  `ExtractMethodAsync` is ported to the live path and deleted, `ConvertMethodToPropertyAsync` and
  `AddRemoveParamsAsync` are kept (unused) in a named engine with a TODO.

Related: [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md) (this plan
is independent of it, see Execution rules), `proposal_extract_class_with_forwarding_members_tool.md` (the tool
this plan uses), `finding_tool_surface_usage_review.md` (dead-code evidence, line ~275).

## Decision

Six targets, all in `RoslynSentinel.Engines.Basic` (flat folder, no new project). Owner decisions are settled and
listed here (the dated entries Q1-Q13 follow the target table); the Risks section keeps the entries each decision
settled, marked "Settled 2026-11-29", plus the facts behind them.

| Target | Kind | Content |
| --- | --- | --- |
| `MemberMoveEngine` | engine (DI singleton) | Move cluster 3279-5875 minus `ConvertMethodToPropertyAsync` (to `MemberEditEngine`, Q2), `MakeMethodStaticAsync` (to `StaticConversionEngine`) and `ExtractMethodAsync` with `DisplayTypeForExtractedSignature` (deleted in Step 1b, Q1). Consumer: `CoreRefactoringImpl.cs:620`. `MoveMemberAsync` stays the only `virtual` method. |
| `MemberEditEngine` | engine | Member add/insert/replace/remove, 2048-3270, plus the unused `ConvertMethodToPropertyAsync` (Q2). Takes `StructuralRefinementEngine` by DI (today `new`ed at ~3062-3064). |
| `MemberSnippetParser` | `internal static` class | Parse guards (`DetectMultipleMemberDeclarations`, `TrySplitMemberDeclarations`, `ParseNewMemberDeclarations`, `SplitMemberDeclarations`, `DescribeAddedMembers`, `DescribeParsedMember`, `DetectUnbalancedClosingBrace`, `DetectTrailingUnparsedDeclaration`). |
| `SignatureEditEngine` | engine | Constructor parameters, method parameters, `ChangeAccessibilityAsync`, `AddRemoveParamsAsync` (kept, Q3), plus `BasicRefactoringEngine.ChangeSignatureAsync` (pull-in a, Q5, Q6). |
| `DeclarationModifierEngine` | engine | Modifiers, attributes, base types, enum. |
| `StaticConversionEngine` | engine | `ConvertMembersToStaticAsync` and `MakeMethodStaticAsync`, kept as two public methods, grouped with `StaticConversionEdits.cs`. |

Shared helpers (each moved once, before the engines that use them):

- `CallSiteFixupMap` (private sealed nested, 58-159) becomes a top-level `internal` class in its own file.
- `MaterializeDocumentEditsAsync` (4475) and `MaterializeDocumentEditsWithAppliedEditsAsync` (4483) move into the
  existing `public static class MoveMemberTextEdits` (MoveMemberTextEdits.cs:15), beside `ApplyChanges` (:214), which
  the second helper already calls (Q9). They stay `public static` because
  `MoveMemberPreservesUntouchedTextTests.cs:833` is in `Tests.Battery.Basic`, which has no `InternalsVisibleTo`
  (Engines.Basic csproj lines 25-26 list only `RoslynSentinel.Tests.Tools.Basic` and `RoslynSentinel.Tests.Basic`).
  No type named `Materialize*` exists in `MoveMemberTextEdits` today (searched), so there is no name collision.
- `PreferTypeOverOwnConstructors` (6097-6118; callers 1874, 2020, 3160, 3216) moves to
  `SyntaxTargetResolver` (public static, SyntaxTargetResolver.cs:12, next to `PreferNonInterfaceMember`).
- `BuildInsertAnchorNotFoundMessage` (2147-2173; callers 791, 801, 2196) moves to `MemberRefactoringNotFound`
  (public static, MemberRefactoringNotFound.cs:19).
- The five top-of-file records (lines 11-33: `PreviewCallSite`, `SkippedCallSite`, `MoveMemberResult`,
  `RewrittenCallSite`, `AppliedCallSiteFixup`) go to their own files. Same namespace, so no call-site edits.
- `ConstructorParameterInfo` (:547) and `MethodParameterInfo` (:605) are nested records referenced only by the
  engine and `ViewResults.cs:44,51` (qualified); they become top-level records in their own files.

Pull-ins (each one removes a duplicate or a mis-sited member):

- a. `BasicRefactoringEngine.ChangeSignatureAsync` (+ its 849-1178 helper region) moves into `SignatureEditEngine`
  (Q5, Q6), migration-first (`[Obsolete("Use SignatureEditEngine.ChangeSignatureAsync")]` on the old member).
  Deduplicating it against `RemoveMethodParameterAsync` is a follow-up TODO, not part of this plan.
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

### Owner decisions, 2026-11-29 (Q1-Q13)
Each entry settles the Risks entry named in brackets, which is marked "Settled 2026-11-29, see Decision Qn".

- **Q1 (2026-11-29) - Port, then delete `MemberRefactoringEngine.ExtractMethodAsync` [R2].** Step 1 is no longer a design
  session. 1a ports the async handling of the engine's method (~5171-5280: await detection at ~5171, `Task`/`Task<T>`
  return wrapping, the `async` modifier, the `await` at the call site) into the live
  `MsToolAugmentEngine.ExtractMethodSafeAsync` (MsToolAugmentEngine.cs:1442-1849), and fixes an over-detection on the way:
  the engine's check is `selectedStatements.Any(s => s.DescendantTokens().Any(t => t.IsKind(SyntaxKind.AwaitKeyword)))`,
  which counts an `await` inside a nested lambda, anonymous method or local function and would make the extracted method
  async for no reason. The port must not descend into `AnonymousFunctionExpressionSyntax` or `LocalFunctionStatementSyntax`.
  1b then deletes `ExtractMethodAsync`, its private copy of `DisplayTypeForExtractedSignature` (the live engine has its own
  at MsToolAugmentEngine.cs:727), `ExtractMethodResult` (BasicRefactoringEngine.cs:18; its only other users are tests) and
  the tests that cover only the deleted method. The extracted-text DTO fields (`BeforeSnippet`, `CallSiteReplacement`,
  `ExtractedMethodText`) are not ported.
- **Q2 (2026-11-29) - Keep `ConvertMethodToPropertyAsync`, unused, in `MemberEditEngine` with a TODO [R2].** It has 4 test
  callers and no production caller; it replaces the declaration only and does not rewrite `M()` invocations, so a tool
  around it would need a call-site rewrite first. It moves in Step 9 as a root, with
  `// TODO no production caller; does not rewrite M() invocations, so a tool needs a call-site rewrite first` and one INBOX line.
- **Q3 (2026-11-29) - Keep `AddRemoveParamsAsync` in `SignatureEditEngine` with a TODO [R2].** The TODO names a possible
  `MethodSignature` option as the tool it could become. It moves in Step 7 as a root.
- **Q4 (2026-11-29) - Enum stays in `DeclarationModifierEngine` [R3].**
- **Q5 (2026-11-29) - Step 8 route (a) [R4].** `ModifyModifier` the private closure helpers to `internal`, keep-mode
  `MoveMember` into the existing `SignatureEditEngine`, then delete the resulting `[Obsolete]` forwarders (Step 18). The
  dispatcher files a `TOOL-GAP:` for keep mode refusing private members (RequireKeepModeEligible, ~3331-3335). Lane:
  `implementer-senior`.
- **Q6 (2026-11-29) - `ChangeSignatureAsync` goes into `SignatureEditEngine`, with no separate `ChangeSignatureEngine` [R16].**
  `SignatureEditEngine` is about 1,780 lines; that is accepted as an exception to design-checklist item 4 (an engine
  over 1,500 lines). Reason: it co-locates the two parameter-removal paths (`ChangeSignatureAsync` and
  `RemoveMethodParameterAsync`) so the later dedup is a change inside one class.
- **Q7 (2026-11-29) - `MemberMoveEngine` at about 2,240 lines is accepted as an item 4 exception [R7, R16].** Follow-up,
  out of scope here (see Out of scope): split `PreviewInstanceMoveCallSitesAsync` and its guards into their own class.
  The receiver-candidate lookup inside it (~5622-5770) is the reusable piece the Q10 tool wants.
- **Q8 (2026-11-29) - Carried tuple signatures are allowed [R15].** Design-checklist item 1 is excepted because the
  signatures are moved, not new. Each moved public member with a tuple parameter or result gets a
  `// TODO replace the tuple with a named record (signature carried over from MemberRefactoringEngine)`: the three
  `Apply*BatchAsync` methods, `GetConstructorParametersAsync`, `GetMethodParametersAsync` and
  `MaterializeDocumentEditsWithAppliedEditsAsync`. The tidy slice of the step that moves each adds the TODO and one INBOX line.
- **Q9 (2026-11-29) - The `MaterializeDocumentEdits*` helpers go into `MoveMemberTextEdits` [R14].** No new
  `DocumentEditMaterializer` class.
- **Q10 (2026-11-29) - Steps 16 and 18 wait for a new tool, `RetargetForwarderCallers` [R5].** It is designed separately
  (`docs/current/proposals/closed/proposal_retarget_forwarder_callers_tool.md`, being written; then a plan-design session) and
  replaces the hand-made `ReplaceSnippet` receiver batches. Steps 1-15 and 17 proceed. The tool is easier to build after
  Step 11, because its reusable lookup (the receiver-candidate lookup in `PreviewInstanceMoveCallSitesAsync`) lives in
  the move cluster.
- **Q11 (2026-11-29, 2026-11-28 choice recorded) - Simplest alternative [R17].** `partial class MemberRefactoringEngine`
  files, one per cluster, were considered and rejected: on 2026-11-28 the owner chose separate engines (option 1b).
- **Q12 (2026-11-29) - Sweep tier default [R5].** Each sweep runs at the tier in `.claude/implementer-tiers.json` that fits
  its site count, else `implementer-senior`. Step 4b re-measures its site count before dispatch (the review said about
  38-40; a text search of the eight names found 66 matches, which includes definitions and comments).
- **Q13 (2026-11-29) - The owner is present during the run.** A decision that comes up mid-run is asked, not deferred.

## Execution rules

- **Independence.** This plan does not depend on `plan_roadmap_layering_and_project_splits.md` and edits
  nothing in it. Two roadmap phases touch the same code, for different reasons:
  - Roadmap Phase 5 (roadmap :218-228) converts about 20 hint-call and bare-tool-name lines in this file and says
    "No file is broken up first". Whichever of this plan and Phase 5 lands second locates those lines by symbol
    (`Search(mode: text)` for the hint calls), never by line number.
  - Roadmap Phase 5.2 (roadmap :259-264) moves the Basic `*Impl` classes to `RoslynSentinel.Impl.Basic` and
    depends on Phase 4.1 (the docs-engine pilot, not started) and Phase 5.1 (done). Step 14 of this plan edits
    four of those Impl/tool classes, so it should land before Phase 5.2 (the Impls then move with their final engine
    types); nothing blocks starting this plan now.
  Line numbers in this plan are from the file as of 2026-11-28 and shift after Step 2; each step re-finds members
  by name.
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
  - Only the members reachable from the NAMED roots are copied (`TrimToReachable`, ExtractionSolutionOps.cs:326).
    A public member that no other member of the class calls is therefore a root, never a "companion"; leaving it
    off the list leaves it in the old class. Each step's root list was re-checked against `GetFileOutline` and
    `Search(mode: text)` for in-class callers (Steps 6 and 9 had members that were wrongly listed as companions).
    Each dry-run report is read for members it did not pick up.
  - Forwarders keep every modifier except `async` (`ForwardMethod`, ExtractionSolutionOps.cs:479-525), so a
    `virtual` method stays `virtual` in the old class.
  - `RefuseSharedMutableState` (:379-417) allows a field declared in both classes and referenced by both only if
    const, or readonly and assigned only from a constructor parameter. `IsConstructorParameter`
    (MemberExtractionEngine.cs:466) unwraps parentheses and `??`, so `_config = config ?? new SentinelConfiguration()`
    (:47) passes; no prep edit is needed (R1, resolved).
  - A type that `MoveMember` creates is emitted as `public class <Name>` (MoveMemberTextEdits.cs:402,
    `BuildNewClassFileText`). Each step that moves static members into a new class ends with a follow-up that sets
    the intended modifiers (`internal static` or `public static`) with `ModifyModifier`.
  - A nested private type used by both clusters would break the extraction, hence Step 2 lifts `CallSiteFixupMap`
    first.
- **Commit and concurrency.** Concurrent sessions may edit the repo and the roadmap file set; check `Git status`
  before each step. One `Build`/`RunTest` at a time; at most two implementer agents at once, on disjoint files.
  Exclude `*/Worktree/` folders from searches.
- **Deferred issues.** A fix postponed during a step gets `// TODO <statement>` at the spot and one line in
  `docs/current/INBOX.md`.
- **Sizing.** Tiers from `.claude/implementer-tiers.json`: depth tier 1 = 3 files, 15 edits, 1 acceptance, 35
  tool calls; sweep tier 0 = 1 operation, 8 files, 25 call sites, 2 projects, 30 tool calls. Steps that exceed
  these name `implementer-senior` or are split. Default (Q12): a sweep runs at the tier whose site limit fits its
  measured site count, else `implementer-senior`. The pairing plan is the "Slice map" at the start of Steps.
- **Owner present (Q13).** A question that comes up during a step is asked at once, not recorded as deferred.

## Steps

### Slice map (lanes, pairing and ordering)
Two implementing agents at most; they share `bin/obj`, so a pair touches disjoint files.
- **Lane A - serial on `MemberRefactoringEngine.cs`** (one agent at a time, in this order): 2a-2c, 3a-3d, 4a-4b,
  5a-5b, 6a-6b, 7a-7b, 8, 9a-9b, 1b, 11a-11b, 13, then 18 (blocked on Q10, see below).
- **Lane B - disjoint slices that pair with Lane A:**
  - Step 1a (`MsToolAugmentEngine.cs` and a test file; touches nothing Lane A edits) at any time, ahead of 1b.
  - Step 17 (`AdvancedRefactoringTools.cs` only) at any time.
  - The DI and `TestEngines` slices 5c-5d, 6c, 7c, 9c, 11c run one step behind their Lane A slice (they touch
    `EngineServiceCollectionExtensionsBasic.cs`, `TestEngines.cs` and the new engine file, none of which Lane A
    edits at that moment).
  - 4d (classifier) after 4c, on `RejectedContentClassifier.cs` only.
  - 15a is read-only and can run beside anything.
  - Step 12 (`InstanceMoveCrefEdits.cs` plus `MemberMoveEngine.cs`) beside Step 13.
  - Step 14: 14b and 14c beside 14a, then 14d (they touch different production files; `TestTools.cs` belongs to
    14a only).
  - Step 16: two agents on disjoint test files (after the Q10 tool exists).
- **Blocked on the Q10 tool (`RetargetForwarderCallers`):** Steps 16, 18 and 19 (19 depends on 18). Steps 1-15 and 17
  do not wait; the dispatcher stops after Step 15 and Step 17 until the tool is designed and built. The tool is
  easier to build after Step 11 (Q10).
- **Behaviour-sensitive slices go last within their dependencies:** 1a, 4c, 4d, 10, 12. Everything else is
  text-neutral and runs first, so a hold on a behaviour-sensitive slice does not idle the run. 1b deletes tests and
  code but depends on 1a, so it waits for 1a's result.

### Step 1 - Port the async handling of the engine's ExtractMethodAsync to the live path, then delete it (Q1)
- Done: 1a 7c76b618 (tests), a2db0d38 (port); 1b 533e3a0e, 9daa4b4b, 760fd1ec. The ResultStatusTests ExtractMethodResult case was deleted, not retargeted (MsAugmentResult status is already covered).
Settled 2026-11-29 (Q1): port, then delete. Q2 and Q3 keep two other candidates; `ReplaceMemberAsync` and `AddMemberAsync`
are live (below) and move unchanged. Facts the two slices rest on (re-verify with `Search(mode: callers)` at slice start):
- The engine's `ExtractMethodAsync` (MemberRefactoringEngine.cs:5085-5304) has no production caller; the live tool path is
  `MsToolAugmentEngine.ExtractMethodSafeAsync` (MsToolAugmentEngine.cs:1442-1849), reached from
  `RefactoringExtractionDocsImpl.cs:290` (tool `ExtractMethod`) and `AsyncifyTools.cs:2570, 3855`.
- The live method has no async handling today: its only `async`/`await` tokens in 1442-1849 are its own plumbing (1453-1458,
  1847-1848). It builds the extracted method as text (a `StringBuilder` header at ~1749-1754, with `returnTypeStr` set at
  1646, 1656 and 1724 and `isStatic` at 1733). Whether its output for an `await` selection compiles is a hypothesis to be
  confirmed by the new compile-checked test below.
- The engine's async handling is at ~5171-5280: `isAsync` detection (5171), `Task`/`Task<T>` return type (5175-5180), the
  `async` modifier, and `await` at the call site (both for the `var x = await M()`/`x = await M()` form and the bare
  `await M();` form). The detection over-counts: `DescendantTokens()` finds an `await` that sits only inside a nested
  lambda, anonymous method or local function.
- The one existing live async test, `RealProjectPatternTests.ExtractMethod_AsyncCacheLogic_ExtractedWithCorrectReturnType`
  (Tests.Tools.Basic/RealProjectPatternTests.cs:581-603), asserts only `result.IsError` is false and `result.Error` is null,
  so it cannot show that the extracted method compiles.
- `ConvertMethodToPropertyAsync` and `AddRemoveParamsAsync` are kept (Q2, Q3). `ReplaceMemberAsync` (2584) is NOT tests-only:
  `ReplaceMemberWithAdditionsAsync` calls it at :2719 (production path from `RefactoringStructuralImpl:710`), plus 19 calls in
  `MemberRefactoringTests`, 3 in `MemberReplaceMultiDeclarationTests`, 1 in `MemberNotFoundEvidenceTests`. `AddMemberAsync`
  (2859) is reached in production via `AddFieldAsync` (:2405, 2429) and `AddPropertyAsync` (:2486) (tool `TypedMember`,
  `RefactoringStructuralImpl:1075, 1080`); 30 callers total. Both move to `MemberEditEngine` in Step 9.

#### Step 1a - Port async handling into ExtractMethodSafeAsync (behaviour-changing)
- Files: `RoslynSentinel.Engines.Basic/MsToolAugmentEngine.cs` (implementation); new
  `RoslynSentinel.Tests.Tools.Basic/ExtractMethodAsyncHandlingTests.cs` and an edit to
  `RoslynSentinel.Tests.Tools.Basic/RealProjectPatternTests.cs` (tests, a separate dispatch)
- Depends on: none
- Effect: behaviour-changing. A selection that contains an `await` now yields an `async` extracted method returning `Task` or
  `Task<T>` and an `await` at the call site; a selection with an `await` only inside a nested lambda, anonymous method or
  local function does not make the extracted method async. Callers of `ExtractMethodSafeAsync` (the `ExtractMethod` tool and
  `AsyncifyTools.cs:2570, 3855`) see the new output, so their tests are re-run (R18).
- Change:
  - Implementation: in `ExtractMethodSafeAsync` compute `isAsync` from the selected statements without descending into
    `AnonymousFunctionExpressionSyntax` or `LocalFunctionStatementSyntax` (an `await` is counted only when its nearest
    enclosing function-like node is the method that contains the selection); wrap `returnTypeStr` as `Task` (when `void`) or
    `Task<T>`; add `async` to the header built at ~1749-1754; and emit `await ` at the call site. Keep a name-keyed
    `FirstOrDefault`/`SingleOrDefault` out of the new code, because `FirstMatchRatchetTests` baselines
    `MsToolAugmentEngine.cs::ExtractMethodSafeAsync` (1).
  - Tests (new file, test-writer lane): (1) `ExtractMethod_AwaitInSelection_ExtractedMethodIsAsyncTaskAndCompiles`: an async
    extraction whose result compiles. Compile-checked means the returned source is compiled (a `CSharpCompilation` over the
    fixture source with the references the other compile-checking tests in Tests.Tools.Basic use; find one with
    `Search(mode: text, query: "GetDiagnostics")`) and has no error diagnostics, not only `IsError == false`.
    (2) `ExtractMethod_AwaitOnlyInsideNestedLambda_StaysNonAsync`, and one case each for an anonymous method and a local
    function, each asserting the extracted method has no `async` modifier and returns `void` or the plain type and that the
    result compiles. (3) A `Task<T>` case (an `await` whose value flows out). Strengthen
    `ExtractMethod_AsyncCacheLogic_ExtractedWithCorrectReturnType` with the same compile check.
- Done when: `Build` 0 errors. The dispatcher runs `ExtractMethodAsyncHandlingTests` (all green after the change; expected
  red before it for case (1), which confirms the gap, otherwise the hypothesis above is false and 1a is reduced to the
  nested-function fix), `RealProjectPatternTests`, `FirstMatchRatchetTests`, and the tests that call
  `ExtractMethodSafeAsync` (find with `Search(mode: callers)` including tests, plus the `Tests.Asyncify` project).
  Outcome classes reported: ideal = case (1) red before and green after, nested-function cases green both times;
  limit = case (1) already green before (no async gap, port not needed; report and stop, do not delete in 1b until the owner
  decides); regression = any existing `ExtractMethodSafeAsync` test red after.
- Lane: `implementer` (the engine edit, 1 file) paired with `test-writer` (the test files, disjoint project)
- Effort: M

#### Step 1b - Delete the engine's ExtractMethodAsync and its tests
- Files: `MemberRefactoringEngine.cs`, `BasicRefactoringEngine.cs`; tests
  `ExtractMethodNormalizeCharacterizationTests.cs`, `RefactoringEngineFormatCharacterizationTests.cs`,
  `MemberRefactoringEngineTests.cs`, `MemberRefactoringTests.cs`, `ResultStatusTests.cs` (all in
  Tests.Basic or Tests.Advanced as found by `Search`)
- Depends on: Step 1a (green). It must land before Step 11 so the move cluster no longer contains the method.
- Effect: text-neutral for production (no production caller); removes tests.
- Change (three dispatches, at most 3 files each):
  - Delete `ExtractMethodAsync` (5085-5304), its private `DisplayTypeForExtractedSignature` (4979-4983; the live engine's
    own copy at MsToolAugmentEngine.cs:727 is untouched) from `MemberRefactoringEngine.cs`, and `ExtractMethodResult`
    (BasicRefactoringEngine.cs:18). Use `Member(operation: remove)`, `dryRun` first.
  - Delete the tests that cover only the deleted method: all 6 of `ExtractMethodNormalizeCharacterizationTests` (the whole
    file), the three `ExtractMethod_*` tests in `RefactoringEngineFormatCharacterizationTests` (539, 551, 561, with the
    `ExtractInput`/`ExtractAsync` helpers at 512-537), `MemberRefactoringTests.ExtractMethod_IndentedStatementWithLeadingComment_CallSiteReplacementHasNoCommentOrIndentation`
    (:1004), and the three in `MemberRefactoringEngineTests` (`ExtractMethodAsync_ValidRange_ReturnsResult` :87,
    `ExtractMethodAsync_UnknownFile_ThrowsNotFound` :108, `ExtractMethod_ValidLineRange_ReturnsResult` ~:153). That is 13 tests
    by the locations listed (the owner brief said 11; recount with `Search(mode: callers)` of `ExtractMethodAsync` before
    deleting, and report any difference). Retarget the async-return-type and return-type ones among them to the live path where
    they add coverage that Step 1a's tests lack; otherwise delete.
  - Give `ResultStatusTests.ExtractMethodResult_StatusAgreesWithIsError_AndSerializationHasNoStatusFields`
    (ResultStatusTests.cs:216-226) another `IOperationResult` fixture (a type with an `IsError` flag that the test already
    exercises for its siblings; find one with `Search(mode: implementations, query: "IOperationResult")`) and rename the test.
- Done when: `Build` 0 errors; `Search(mode: text, query: "ExtractMethodResult|ExtractMethodAsync\\(|DisplayTypeForExtractedSignature")`
  finds no hit in `MemberRefactoringEngine.cs` or `BasicRefactoringEngine.cs` and no hit in the Tests.Basic and Tests.Advanced projects (the live
  engine's own `DisplayTypeForExtractedSignature` at MsToolAugmentEngine.cs:727 and the `ExtractMethodSafeAsync` names remain).
  Dispatcher runs `ResultStatusTests`, `MemberRefactoringEngineTests`, `MemberRefactoringTests`.
- Lane: `implementer` (3 dispatches; the first on Lane A, serial on the engine file)
- Effort: S

### Step 2 - Lift the records, CallSiteFixupMap and the parameter-info records to their own files
- Done: 68fb0b62, d15487bf, e5269ee5, 6cd3e2e3, e2c07b62. 2c used CreateFile plus one ReplaceSnippet batch (MoveType could not update the qualified ViewResults.cs references).
- Files: `RoslynSentinel.Engines.Basic/MemberRefactoringEngine.cs`; new files `PreviewCallSite.cs`,
  `SkippedCallSite.cs`, `MoveMemberResult.cs`, `RewrittenCallSite.cs`, `AppliedCallSiteFixup.cs`,
  `CallSiteFixupMap.cs`, `ConstructorParameterInfo.cs`, `MethodParameterInfo.cs` (all new, same folder)
- Depends on: none (Step 1 is not a prerequisite)
- Effect: text-neutral
- Change:
  - Slice 2a (implementer, 3 files per call): enable `moveExtract`, then `MoveType(dryRun: true)` and `MoveType`
    with `destination: ownFile` for each of the five top-of-file records (lines 11-33; already top-level types).
    Same namespace, so no call-site edits (98 text matches stay valid).
  - Slice 2b (implementer): lift `CallSiteFixupMap` (`private sealed class` nested, 58-159; used at 309, 313, 352 in
    the constructor cascade and at 4592, 4738, 5818 in the move cluster) in two `MoveType` calls: first
    `destination: outerScope, allowWidenToInternal: true` (the type is private, so it is widened to `internal`;
    `MoveTypeToOuterScopeAsync`, AdvancedStructuralEngine.cs:843-884 refuses a private nested type without the
    flag), then `destination: ownFile` into `CallSiteFixupMap.cs`. R6 is answered by this route. `NewKeyword` stays
    with it; `CallerFixupAnnotationKind` (:5790) is move-only and stays.
  - Slice 2c (implementer): promote `ConstructorParameterInfo` (:547) and `MethodParameterInfo` (:605) to
    top-level records, each with `MoveType(destination: outerScope)` then `MoveType(destination: ownFile)`. Both are
    `public record` nested types, so `allowWidenToInternal` is not needed. Update the qualified references at
    `ViewResults.cs:44,51`. If a brief for this slice falls back to `Member(operation: add)` to create a moved
    type, it carries the line `DTO-EXEMPT: moved existing type` (dto-conventions).
  - Check after every `MoveType` call here (INBOX.md:73, 2026-11-27): `MoveType` has left an empty `namespace ... { }`
    block behind and expanded one-line auto-properties to several lines. The slice's `ReturnDiff` is read for both
    and any leftover block or whitespace-only expansion is reverted or removed in the same slice.
  - `_config` prep (former slice 2d) is not needed: `RefuseSharedMutableState` passes for `_config` (R1, resolved).
- Done when: `Build` 0 errors; `Search(mode: text, query: "record (PreviewCallSite|SkippedCallSite|MoveMemberResult|RewrittenCallSite|AppliedCallSiteFixup)")` finds each in its own file and none in `MemberRefactoringEngine.cs`; `Search(mode: text, query: "class CallSiteFixupMap")` shows one top-level `internal` declaration in its own file; no empty namespace block remains in a touched file. Dispatcher runs `PreviewInstanceMoveCallSitesTests` and `ConstructorParameterCallSiteFixupTests`.
- Lane: `implementer` (slices 2a-2c one dispatch each; all touch `MemberRefactoringEngine.cs`, so run them in sequence)
- Effort: M

### Step 3 - Shared static helpers: Materialize helpers (to MoveMemberTextEdits), PreferTypeOverOwnConstructors, BuildInsertAnchorNotFoundMessage, attribute-name helper
- Done: c8296172, accca8db, 3025932e. PreferTypeOverOwnConstructors went to SyntaxTargetResolver. ModifyModifier is not in the claude-lean mode, so accessibility changes used a ReplaceSnippet on the declaration prefix (applies to later ModifyModifier steps too).
- Files: `MemberRefactoringEngine.cs`, `MoveMemberTextEdits.cs`, `SyntaxTargetResolver.cs`, `MemberRefactoringNotFound.cs`, `AttributeTextEditBuilder.cs`
- Depends on: Step 2 (same source file, line numbers shift)
- Effect: text-neutral
- Change (each sub-slice is one operation; `MoveMember` static form, which rewrites call sites):
  - 3a (Q9): `MoveMember` `MaterializeDocumentEditsAsync` and `MaterializeDocumentEditsWithAppliedEditsAsync` (static
    form, `dryRun` first) into the EXISTING `public static class MoveMemberTextEdits` (MoveMemberTextEdits.cs:15), beside
    `ApplyChanges(SourceText, IEnumerable<TextChange>)` (:214), which the second helper already calls. No new class is
    created, so the `public class` emission of `MoveMember` into a new class (MoveMemberTextEdits.cs:402) does not
    apply here. Call sites to rewrite: 1250, 4943, 5493 plus `MoveMemberPreservesUntouchedTextTests.cs:833`. Keep both
    `public static` (the test is in `Tests.Battery.Basic`). Add the Q8 TODO on
    `MaterializeDocumentEditsWithAppliedEditsAsync` (tuple result).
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
- Done: 8d48fa29 (4a+4b, 43 sites in one MoveMember, senior), 9c7d7b2a, 723944ca, a4bb5ad0. New test file MemberSnippetParserCountTests.cs.
- Files: `MemberRefactoringEngine.cs`, new `MemberSnippetParser.cs`, `RejectedContentClassifier.cs`, `MemberEditEffectFacts.cs`
- Depends on: Step 2 (line numbers only). It does not depend on Step 3: the parser members call none of the Step 3
  helpers (`BuildInsertAnchorNotFoundMessage`, `PreferTypeOverOwnConstructors`, `GetAttributeName`).
- Effect: 4a-4b text-neutral; 4c and 4d behaviour-sensitive (see 4c)
- Change:
  - 4a: `Search(mode: callers)` for each of `DetectUnbalancedClosingBrace` (863), `DetectTrailingUnparsedDeclaration`
    (975), `DetectMultipleMemberDeclarations` (2254, internal), `TrySplitMemberDeclarations` (2297, internal),
    `ParseNewMemberDeclarations` (2334, internal), `SplitMemberDeclarations` (2804, internal),
    `DescribeAddedMembers` (2383, internal) and `DescribeParsedMember` (2219, private static).
    `DescribeParsedMember` is used by the parser (2273 as a method group inside `DetectMultipleMemberDeclarations`,
    2361 in `ParseNewMemberDeclarations`, 2387 and 2390 in `DescribeAddedMembers`) and by the edit members (2642,
    2651 in `ReplaceMemberAsync`, 2793 in `ReplaceMemberWithAdditionsAsync`, 2980 and 2994 in
    `AddTopLevelTypeAsync`). It therefore moves WITH the parser in 4b; if it stayed, `MoveMember` would refuse the
    parser move (`RequireNoUnmovedDependencies`, 3755), and the edit members call it on `MemberSnippetParser` afterward.
    `RequireSingleDeclaration` (2288; private; callers 2404, 2428, 2485) calls `DetectMultipleMemberDeclarations`
    and is used only by the edit cluster, so it stays for Step 9 and its call goes to the parser.
  - 4b: first re-measure the site count (Q12; the review said about 38-40 and a text search found 66 matches including
    definitions and comments), then pick the lane by it. ONE `MoveMember` call (static form, `dryRun: true` first) moves all eight members of 4a (they call each
    other, so a partial move is refused) to a new class `MemberSnippetParser`. Before the call,
    `ModifyModifier` makes `DescribeParsedMember` at least `internal`. The call emits `public class
    MemberSnippetParser` (MoveMemberTextEdits.cs:402); a follow-up `ModifyModifier` makes it `internal static`
    (`internal` is visible to `RoslynSentinel.Tests.Tools.Basic` and `RoslynSentinel.Tests.Basic`, csproj lines 25-26,
    which cover `MemberSplitDeclarationsTests`, `MemberReplaceMultiDeclarationTests` and `MemberAddManyGuardTests`;
    use `public static` instead only if a dry run shows a test project without `InternalsVisibleTo` among the
    callers). Call sites measured: 66 text matches of the eight names across the solution (definitions, comments and
    calls); the review counts about 38-40 call sites, namely 1 production (`MemberEditEffectFacts.cs:117`,
    `MemberRefactoringEngine.TrySplitMemberDeclarations(source)`), about 23 in tests and about 14 inside the engine.
  - 4c (behaviour-sensitive): add to `MemberSnippetParser` `internal static int? CountCompleteMembers(string source)`
    (null when the probe parses to something other than one class or contains `IncompleteMemberSyntax`) and one shared
    probe parse, so the probe string appears once. The three probes are NOT identical: `TrySplitMemberDeclarations`
    returns null when `probe.ContainsDiagnostics` (the check at ~2304), `DetectMultipleMemberDeclarations` has no
    such check (the guard at ~2261 tests only `Members.Count` and `IncompleteMemberSyntax`), and
    `ParseNewMemberDeclarations` re-parses the probe on its own after `TrySplit` returned null. A shared primitive
    must keep that difference as a parameter or a separate predicate, otherwise a malformed multi-member snippet is
    accepted by the guard or reported with the wrong message. Tests that pin it: `MemberAddManyGuardTests`,
    `MemberReplaceMultiDeclarationTests`, `MemberSplitDeclarationsTests`.
  - 4d (behaviour-sensitive, after 4c): `RejectedContentClassifier.Classify(string? content)` (55 lines) maps `null`/0
    to `Unspecified`, 1 to `SingleMember`, >= 2 to `MultipleMembers`, keeping its `FileLevel` check; delete its probe
    copy and the comment "Intentionally mirrors MemberRefactoringEngine.DetectMultipleMemberDeclarations". Production
    callers `WorkspaceFileEditImpl.cs:1836, 2376` are unchanged. The classifier mirrors `DetectMultiple...` (no
    `ContainsDiagnostics` check), so it uses the same predicate as that method.
- Done when: `Build` 0 errors; `Search(mode: text, query: "__SentinelMemberCountProbe__")` returns exactly one
  match (in `MemberSnippetParser.cs`) after 4c-4d; `Search(mode: text, query: "class MemberSnippetParser")` shows
  `internal static`. Dispatcher runs `RejectedContentClassifierTests` (7 tests), `MemberSplitDeclarationsTests`,
  `MemberReplaceMultiDeclarationTests`, `MemberAddManyGuardTests`, `MemberRefactoringTests` and `AddMembersAsyncTests`.
- Lane: 4b is one tool-driven operation that cannot be split (the members interdepend). Per Q12 it runs at the
  `implementer-sweep` tier whose site limit fits the re-measured count (tier 1 allows 50 sites, tier 2 allows 100), else
  `implementer-senior`; at the review's 38-40 sites that is `implementer-senior` today because `tier` in
  `.claude/implementer-tiers.json` is 0 (25 sites). `implementer` for 4a, 4c, 4d.
- Effort: M

### Step 5 - StaticConversionEngine
- Done: f5fce138, 7c97bd74
- Files: `MemberRefactoringEngine.cs`, `StaticConversionEdits.cs`; new `StaticConversionEngine.cs`; `EngineServiceCollectionExtensionsBasic.cs`; `TestEngines.cs` (Tests.Support.Basic)
- Depends on: Step 3 (needs the Materialize helpers on `MoveMemberTextEdits`), Step 2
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
    in the same style (`ActivatorUtilities.CreateInstance`). The existing factory has two overloads (TestEngines.cs:106-107
    takes `(wm, SymbolNavigationEngine, ValidationEngine)`, :109-110 adds `SentinelConfiguration config`);
    `StaticConversionEngine` takes no config, so it needs one overload, while the engines that take a config
    (`SignatureEditEngine` in Step 7, `MemberEditEngine` in Step 9) get both shapes, mirroring `StructuralRefinementEngine`
    at ~85-89.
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
- Lane: `implementer` (5a-5b one dispatch on Lane A; 5c-5d second dispatch on Lane B, see the Slice map; `moveExtract` call by the dispatcher)
- Effort: S

### Step 6 - DeclarationModifierEngine (modifiers, attributes, base types, enum)
- Done: b4c2ac25, 2f03e0c2
- Files: `MemberRefactoringEngine.cs`; new `DeclarationModifierEngine.cs`; `EngineServiceCollectionExtensionsBasic.cs`; `TestEngines.cs`
- Depends on: Step 3 (`GetAttributeName` and `PreferTypeOverOwnConstructors` and `BuildInsertAnchorNotFoundMessage` already out of the class)
- Effect: text-neutral
- Change:
  - 6a: enable `moveExtract`. `ExtractClassWithForwarders(dryRun: true)` with roots: `AddModifierAsync`,
    `RemoveModifierAsync`, `AddAttributeAsync`, `ReplaceAttributeAsync`, `RemoveAttributeAsync`, `AddBaseTypeAsync`,
    `RemoveBaseTypeAsync`, `ModifyEnumAsync`, `AddEnumMemberAsync`, `RemoveEnumMemberAsync`,
    `ReplaceEnumMemberAsync`, plus the three batch methods `ApplyModifierBatchAsync` (1019),
    `ApplyAttributeBatchAsync` (1514) and `ApplyBaseTypeBatchAsync` (5978): about 14 roots in all. The batch methods
    are roots, not companions: no member of the class calls them (verified: the only in-file mentions are `cref`
    comments; their callers are `RefactoringStructuralImpl.cs:288, 419, 547`), so `TrimToReachable` would leave them
    behind. Their signatures carry tuple parameters (`IReadOnlyList<(int Index, string ...)>`), which become public
    API of the new engine; allowed by Q8, so the tidy slice 6b adds a
    `// TODO replace the tuple with a named record (signature carried over from MemberRefactoringEngine)` on each.
    Target `DeclarationModifierEngine`. Read the report, then run it.
  - 6b (tidy): the constructor becomes `(IWorkspaceManager workspaceManager, SymbolNavigationEngine
    symbolNavigationEngine)`; `SymbolNavigationEngine` is needed only by the enum paths (776, 821, 844). Fix the
    source constructor assignment.
  - 6c: DI registration and `TestEngines.DeclarationModifierEngine(wm, SymbolNavigationEngine)`.
  - Enum is placed here (Q4, settled).
  - `ChangeAccessibilityAsync` (1689-1740) is NOT a root here: it goes to `SignatureEditEngine` (Step 7).
- Done when: `Build` 0 errors; each of the 14 roots in `MemberRefactoringEngine.cs` has a one-line forwarder body
  (`Search(mode: text, query: "_declarationModifierEngine\\.")` finds 14 calls there). Dispatcher runs `MemberRefactoringTests`,
  `ModifyEnum*` test classes (find by `Search(mode: text, query: "ModifyEnumAsync")`), `AddMembersAsyncTests`.
- Lane: `implementer` (6a-6b one dispatch on Lane A; 6c second dispatch on Lane B)
- Effort: M

### Step 7 - SignatureEditEngine (constructor parameters, method parameters, ChangeAccessibility)
- Done: c3058b5b, 2d76010c
- Files: `MemberRefactoringEngine.cs`; new `SignatureEditEngine.cs`; DI file; `TestEngines.cs`
- Depends on: Step 2 (`CallSiteFixupMap` is used by the constructor cascade at 309, 313, 352; `ConstructorParameterInfo`/`MethodParameterInfo` top-level)
- Effect: text-neutral
- Change:
  - 7a: enable `moveExtract`. `ExtractClassWithForwarders(dryRun: true)` with roots:
    `AddConstructorParameterAsync`, `AddConstructorParameterWithCallSitesAsync`, `RemoveConstructorParameterAsync`,
    `GetConstructorParametersAsync`, `GetMethodParametersAsync`, `AddMethodParameterAsync`,
    `RemoveMethodParameterAsync`, `ChangeAccessibilityAsync` and `AddRemoveParamsAsync` (kept, Q3): 9 roots;
    `ResolveAddConstructorTargetClass` and `AddConstructorParameterToDocumentAsync` are companions. Target
    `SignatureEditEngine`. The tidy slice 7b adds `// TODO a MethodSignature option could replace this (params toggle,
    no call-site rewrite)` on `AddRemoveParamsAsync` and the Q8 tuple TODO on `GetConstructorParametersAsync` and
    `GetMethodParametersAsync`, plus one INBOX line for each.
  - 7b (tidy): constructor `(IWorkspaceManager workspaceManager, SentinelConfiguration? config = null)`. `_config`
    is read by `AddRemoveParamsAsync` (:2491). `RefuseSharedMutableState` is not expected to refuse it (R1, resolved);
    if the dry run refuses anyway, stop and report. Fix the source constructor assignment.
  - 7c: DI registration and `TestEngines.SignatureEditEngine(wm)` plus `TestEngines.SignatureEditEngine(wm, config)`
    (both shapes, as for the old factory at TestEngines.cs:106-110 and `StructuralRefinementEngine` at ~85-89),
    passing config through.
  - 7d (baseline update, same step as the move): `RoslynSentinel.Tests.Basic/FirstMatchRatchetTests.cs`
    (`NameKeyedPicks_AreOnlyInTheBaseline`) keys its baseline on `<file>::<member>`, with these entries at :171-173:
    `MemberRefactoringEngine.cs::GetConstructorParametersAsync` (1) and `::RemoveConstructorParameterAsync` (3), and
    `::MoveMembersToBaseTypeAsync` (1) for Step 11. The test reports stale and unexpected entries (:228-229, :252)
    and fails otherwise. After the extraction, replace the two keys by
    `SignatureEditEngine.cs::GetConstructorParametersAsync` (1) and `SignatureEditEngine.cs::RemoveConstructorParameterAsync` (3)
    with the same counts (the picks move with the bodies; the forwarders have none), keeping the baseline sorted.
- Done when: `Build` 0 errors; the 9 roots (including `AddRemoveParamsAsync`) are forwarders in the old class.
  Dispatcher runs `FirstMatchRatchetTests` (this one fails until 7d is applied), `ConstructorParameterCallSiteFixupTests`,
  `MassiveRefactoringTests`, `MemberRefactoringEngineTests`, `MemberRefactoringMissMethodTypeTests`,
  `ErrorCodeFollowsCauseEngineTests`.
- Lane: `implementer` (7a-7b and 7d one dispatch on Lane A (3 files: engine, new engine, ratchet test); 7c second dispatch on Lane B)
- Effort: M

### Step 8 - Pull-in a: BasicRefactoringEngine.ChangeSignatureAsync into SignatureEditEngine
- Done: 612f4cd2 (8-pre: 14 closure members widened to internal static, `_signatureEditEngine` field), 8ce315bb (owner route B 2026-11-29: keep-mode MoveMember now forwards static members to the type-qualified target instead of `this._field`, the CS0026 blocker), db6af286 (8a-8d: 16 members moved with keepAsDeprecatedWrapper; plain `[Obsolete("Use SignatureEditEngine.X")]` on the two public forwarders, the 14 helper forwarders keep RSDEPRECATED; ratchet key moved).
- Files: `BasicRefactoringEngine.cs`, `SignatureEditEngine.cs`, DI file, `TestEngines.cs`
- Depends on: Step 7 (the target class must exist; `ExtractClassWithForwarders` requires a missing target, so this step
  uses `MoveMember` into the existing class)
- Effect: text-neutral
- Change:
  - 8-pre (Q5, route a): `RequireKeepModeEligible` (MemberRefactoringEngine.cs:3279-3342) refuses keep mode for a member
    that stays private, protected or private-protected (CS0122 at the forwarder), and most of the closure is
    `private static` (R4). First read each closure member's accessibility with `Search(mode: text)` or `GetFileOutline`,
    then `ModifyModifier` every private/protected one to `internal` (about 14 edits in one `BasicRefactoringEngine.cs`
    dispatch; `ChangeAccessibility` is the alternative tool). The dispatcher records a `TOOL-GAP:` for "keep-mode
    `MoveMember` refuses private members; it could widen them to `internal` itself" when this step runs.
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
  - 8d (baseline update): `FirstMatchRatchetTests` baseline entry `BasicRefactoringEngine.cs::ChangeSignatureAsync` (1,
    FirstMatchRatchetTests.cs:164) becomes `SignatureEditEngine.cs::ChangeSignatureAsync` (1); the entry moves with the
    body, and `NameKeyedPicks_AreOnlyInTheBaseline` fails until it is changed.
  - Consumers: `ChangeSignatureAsync` has 56 callers (1 production, `CoreRefactoringImpl`); `GetChangeSignatureTargetShapeAsync`
    (public, :209) has one caller, `CoreRefactoringImpl.cs:297`, and no test caller. Both CoreRefactoringImpl sites move
    in Step 14d. R4 records the facts behind the route chosen in Q5.
  - The keep-mode move leaves one `[Obsolete]` forwarder per moved member in `BasicRefactoringEngine`; Step 18 deletes
    them (Q5). If the dry run still refuses for another reason (virtual, interface member, partial), stop and report
    `TOOL-GAP:`; do not switch route without asking (Q13).
  - Add the Q8 tuple TODO on `GetChangeSignatureTargetShapeAsync` (its result is a tuple with a nested tuple list).
- Done when: `Build` 0 errors; the `CoreRefactoringImpl` calls of `ChangeSignatureAsync` and
  `GetChangeSignatureTargetShapeAsync` show a CS0618 warning, nothing else regresses. Dispatcher runs
  `FirstMatchRatchetTests`, `ChangeSignatureRemovedParameterUseTests`, `BugFixTests`,
  `ChangeSignatureNonConstantDefaultTests`, `ChangeSignatureWrapperTests`.
- Lane: `implementer-senior` (Q5: closure of about 16 members, about 14 accessibility edits and a keep-mode move)
- Effort: M

### Step 9 - MemberEditEngine (member add/insert/replace/remove)
- Done: 03cd9d33, dbceed75
- Files: `MemberRefactoringEngine.cs`; new `MemberEditEngine.cs`; DI file; `TestEngines.cs`
- Depends on: Step 4 (parse guards out), Step 3 (anchor message and `PreferTypeOverOwnConstructors` out)
- Effect: text-neutral
- Change:
  - 9a: enable `moveExtract`. `ExtractClassWithForwarders(dryRun: true)` with roots: `InsertMemberAfterAsync`,
    `InsertMemberBeforeAsync`, `AddFieldAsync`, `SortMembersAsync`, `AddPropertyAsync`, `ReplaceLocalFunctionAsync`,
    `ReplaceMemberAsync`, `ReplaceMemberWithAdditionsAsync`, `AddMemberAsync`, `AddMembersAsync`,
    `AddTopLevelTypeAsync`, `RemoveMemberAsync`, and the three removal predicates `IsTypeRemovalTargetAsync` (3142),
    `IsLocalFunctionRemovalTargetAsync` (3176) and `IsDeclarationStillPresentAsync` (3233): about 15 roots. The three
    predicates are roots, not companions: nothing in the class calls them (their callers are
    `RefactoringStructuralImpl.cs:761, 764, 825`). `ConvertMethodToPropertyAsync` (4988-5035) is a further root (Q2): it
    lies in the old move range but belongs here; it has no in-class caller and 4 test callers, and it gets the Q2 TODO. Companions (reached from the roots): `ResolveInsertAnchorIndex`
    (2181), `RequireSingleDeclaration` (2288), `ResolveReplaceTargetAsync` (2662), `MergeLeadingTriviaForReplace`
    (2825), `DescribeLocalFunctionOwner` (2567), `ReplaceWarnings` (2576) and `BuildRemovalCandidates` (3209, called
    from `RemoveMemberAsync` and `IsLocalFunctionRemovalTargetAsync`). `DescribeParsedMember` (2219) is NOT a
    companion: it moved to `MemberSnippetParser` in Step 4b, and the edit members call it there. Target `MemberEditEngine`.
    `RemoveMemberAsync` (2999-3134) carries `Func<string,bool>? isToolActive` in its signature; it moves as is
    (roadmap Phase 5.2 converts it later; see Execution rules).
  - 9b (tidy): constructor `(IWorkspaceManager workspaceManager, SentinelConfiguration? config = null)` for now:
    `_config` is read at 3062-3064 only to build the `StructuralRefinementEngine`, and Step 10 replaces that with an
    injected instance. Fix the source constructor assignment.
  - 9c: DI registration and `TestEngines.MemberEditEngine(wm)` plus `TestEngines.MemberEditEngine(wm, config)` (both
    shapes, as for the old factory at TestEngines.cs:106-110, passing config through).
  - Carry the TODOs that lie in this range: 2286 (`RequireSingleDeclaration`), 2597 (`ReplaceMemberAsync`), 2858
    (`AddMemberAsync`) and 2969 (`AddTopLevelTypeAsync`). The TODO at 2037 sits in `RemoveAttributeAsync` (Step 6) and
    the one at 2253 on `DetectMultipleMemberDeclarations` (Step 4b). Verify each by `Search(mode: text, query: "TODO")`
    on the new file.
- Done when: `Build` 0 errors; `Search(mode: text, query: "new StructuralRefinementEngine")` in `MemberEditEngine.cs`
  is the only remaining construction (replaced in Step 10). Dispatcher runs `MemberRefactoringTests`,
  `AddMembersAsyncTests`, `AddMemberCallBindingTests`, `AddMemberManyCallBindingTests`,
  `MemberReplaceMultiDeclarationTests`, `MemberNotFoundEvidenceTests`, `SortMembersNoOpTests`,
  `MemberNameEventIndexerAnchorTests`, and the 4 test callers of `ConvertMethodToPropertyAsync` (find them with
  `Search(mode: callers)`; the old-class forwarder keeps them compiling).
- Lane: `implementer` (9a-9b one dispatch on Lane A; 9c second dispatch on Lane B)
- Effort: M

### Step 10 - Inject StructuralRefinementEngine into MemberEditEngine by DI
- Done: ec4a6db4
- Files: `MemberEditEngine.cs`; `TestEngines.cs` (Tests.Support.Basic)
- Depends on: Step 9
- Effect: behaviour-changing (internal only): per-call `new StructuralRefinementEngine(...)` becomes one
  injected singleton. Outputs must be identical.
- Change: add the `StructuralRefinementEngine` constructor parameter (DI already registers it,
  `EngineServiceCollectionExtensionsBasic.cs:60`; its constructors are `(wm)` and `(wm, SentinelConfiguration)`,
  StructuralRefinementEngine.cs:18-28; it has no dependency on `MemberRefactoringEngine`, so no cycle). Replace the
  `new` at the former 3062-3064 with the field. `TestEngines.MemberEditEngine` passes
  `TestEngines.StructuralRefinementEngine(wm, config)` (TestEngines.cs ~85-89) so tests keep the same
  configuration as before. Both `TestEngines.MemberEditEngine` overloads (with and without config) are kept.
- Done when: `Build` 0 errors; `Search(mode: text, query: "new StructuralRefinementEngine")` finds none in
  `MemberEditEngine.cs`. Dispatcher runs `StructuralRefinementEngineTests` (the injected engine's own tests) and the
  `RemoveMemberAsync` type-removal paths in `MemberRefactoringTests` (the code that builds the engine, at
  MemberRefactoringEngine.cs:3063-3064, before the move; find the tests with `Search(mode: text, query:
  "RemoveMemberAsync")` in that class), then the Step 9 list. Class-level state of `StructuralRefinementEngine` is
  checked first (R9).
- Lane: `implementer`
- Effort: S

### Step 11 - MemberMoveEngine (move cluster)
- Done: 12a89ef9, d391960a (AddInstanceMoveStructuralEditsAsync added as a third root). TestFactoryResolveTests follow-up: f027a555.
- Files: `MemberRefactoringEngine.cs`; new `MemberMoveEngine.cs`; DI file; `TestEngines.cs`
- Depends on: Steps 2, 3, 5 (the move cluster calls `StaticConversionReferenceCollector` only, which stays; Step 5 is not strictly required but removes `MakeMethodStaticAsync` from the cluster boundary), 6 (base-type edits leave), 9 (`ConvertMethodToPropertyAsync` leaves, Q2), 1b (`ExtractMethodAsync` and its `DisplayTypeForExtractedSignature` copy are deleted, Q1)
- Effect: text-neutral (the old-class forwarder keeps `virtual` because `ForwardMethod` keeps every modifier except `async`, ExtractionSolutionOps.cs:479-525, so until Step 14d the old-class test subclasses still intercept; R11, resolved)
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
  - By the time this step runs, the range 3279-5875 no longer holds `ConvertMethodToPropertyAsync` (moved in Step 9, Q2),
    `MakeMethodStaticAsync` (moved in Step 5) or `ExtractMethodAsync` with `DisplayTypeForExtractedSignature` (deleted in Step 1b,
    Q1). If the dry-run report shows any of them in the target, an earlier step did not land: stop and report.
  - 11b (tidy): constructor `(IWorkspaceManager workspaceManager, ValidationEngine validationEngine)`
    (`_validationEngine` is used only at 5363, 5436, 5494). `_symbolNavigationEngine` and `_config` are not used by the cluster
    (verified field-use map). Fix the source constructor assignment.
  - 11c: DI registration; `TestEngines.MemberMoveEngine(wm, ValidationEngine)` beside
    `TestEngines.MemberRefactoringEngine` (no config overload: the cluster does not use `_config`).
  - 11d (baseline update, with 11a-11b): `FirstMatchRatchetTests` baseline entry
    `MemberRefactoringEngine.cs::MoveMembersToBaseTypeAsync` (1, FirstMatchRatchetTests.cs:172) moves to
    `MemberMoveEngine.cs::MoveMembersToBaseTypeAsync` (1). `MoveMembersToBaseTypeAsync` is a private companion, not a
    root, so if the dry run leaves a duplicate in the old class (an `[Obsolete]` companion), both keys exist until Step 18
    deletes the old copy; the failing `NameKeyedPicks_AreOnlyInTheBaseline` message lists exactly which keys are stale
    or unexpected.
  - Carry the TODOs in this range: 3481, 3506, 3634. The others belong elsewhere: 580 and 1283 (Step 7, constructor and
    method parameter reads) and 5960 (Step 6, `RemoveBaseTypeAsync`).
  - The closure list above is the expected shape; the dry-run report is authoritative. The cluster also holds
    `RequireNoContainingTypeParameters` (3348), `RequireNoReducedExtensionCallsAsync` (3376), `ImplementsInterfaceMember`
    (3438), `MovedSymbolsOf` (3656), `RequireInstanceMembersConvertibleToStatic` (3707), `RequireNoUnmovedDependencies`
    (3755), `SymbolsReferencedBy` (3857), `CollectTransitiveCompanions` (3881), `CompanionDisplayName` (3937),
    `ValidateFieldMap` (3955), `DeclaredLocalOrParameterName` (4035), `RequireCtorAssignedFieldsNotMoved` (4052),
    `CollectFieldMapRewriteEdits` (4510) and `IsFieldMapRewritableReference` (4537); any member of 3279-5875 that the
    report did not pick up and that is not in the "must not move" list is added as a root and the dry run repeated.
  - Expected size: about 2,240 lines, the largest engine; accepted as a design-checklist item 4 exception (Q7). The
    receiver-candidate lookup inside `PreviewInstanceMoveCallSitesAsync` (~5622-5770) is the piece the Q10 tool will reuse,
    so leave it in place and do not restructure it in this step.
- Done when: `Build` 0 errors; `MoveMemberAsync` in the old class is a forwarder that is still `virtual`; `Search(mode:
  text, query: "class MemberMoveEngine")` finds one class. Dispatcher runs `FirstMatchRatchetTests` (fails until 11d),
  `MoveMemberCallBindingTests`, `MoveMemberCarriesUsingsTests`, `PreviewInstanceMoveCallSitesTests`,
  `PreviewInstanceMoveOverloadRefusalTests`, `MoveMemberOverloadCallSiteIsolationTests`,
  `MoveMemberOverloadFallbackTests`, `MoveMemberInstanceCrefTests`, `MoveMemberPreservesUntouchedTextTests`,
  `MoveMemberCollateralTripwireGuardFiresTests`, `MoveMemberCollateralTripwireRouteTests`.
- Lane: `implementer` (depth tier 1, 3 files per dispatch): 11a-11b and 11d together on Lane A (the engine file, the
  new `MemberMoveEngine.cs` and the ratchet test), 11c as a second dispatch on Lane B (DI file and `TestEngines.cs`).
  The dispatcher runs the 11a dry run alone first and reads its report before the real call.
- Effort: M

### Step 12 - Share the cref/static reference loop (pull-in e)
- Done: 12fa3a5b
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
- Done: 26676518, b3203481, a6d07ed1. MemberRefactoringEngine.cs is now 384 lines (43 [Obsolete] forwarders).
- Files: `MemberRefactoringEngine.cs`, `BasicRefactoringEngine.cs` (already marked in Step 8)
- Depends on: Steps 5-11 and Step 1b (so the class holds only forwarders)
- Effect: text-neutral (adds CS0618 warnings, the migration worklist)
- Change: for each forwarder left in `MemberRefactoringEngine` add `[Obsolete("Use <Engine>.<Method>")]`. Enable
  `declarations`; use `Declaration` (attribute add, batches of at most 20 edits) or a `ReplaceSnippet` batch. The
  forwarder count is whatever Steps 5-11 produced (about 45; derive it with `Search(mode: text, query: "_(staticConversionEngine|declarationModifierEngine|signatureEditEngine|memberEditEngine|memberMoveEngine)\\.")` over the file and split into batches of 20). After Step 1b and Step 9 no
  member is left in the class that is not a forwarder, so every public method is marked.
- Done when: `Build` 0 errors; `Search(mode: text, query: "Obsolete\\(\"Use ")` in the file equals the forwarder count.
- Lane: `implementer` (3 batches of 15 edits, one file per dispatch)
- Effort: S

### Step 14 - Move production consumers (38 sites in 4 files, plus constructors)
- Done: aecaf1f7 (14b), 7054eada (14a), b8a09298 (14c), da5110f6 (14d; the three MoveMemberAsync test subclasses now derive from MemberMoveEngine), f4999fea (Q8 TODO, blank line), db6af286 (the two Step 8 sites in CoreRefactoringImpl call SignatureEditEngine, taken as an optional trailing constructor parameter of CoreRefactoringImpl and CoreRefactoringTools). Production CS0618 count is back to 0 (warnings 53 -> 15).
- Files: `RefactoringStructuralImpl.cs` (27 sites), `RefactoringSignatureImpl.cs` (8), `CodeTransformTools.cs` (2), `CoreRefactoringImpl.cs` (1 `MemberRefactoringEngine` site plus 2 `BasicRefactoringEngine` sites: `GetChangeSignatureTargetShapeAsync` at :297 and the `ChangeSignatureAsync` call), `CoreRefactoringTools.cs`, `TestTools.cs`
- Depends on: Step 13 (CS0618 worklist), Steps 5-11
- Effect: text-neutral
- Change (4 slices). Constructor changes are manual edits: `ChangeSignature` takes `ExistingParameterSpec(int
  OriginalIndex)` and `NewParameterSpec(Name, Type, DefaultValueExpression)` only (BasicRefactoringEngine.cs:3032-3042),
  so it cannot change an existing parameter's type, and the test factories build these classes reflectively
  (`ActivatorUtilities.CreateInstance<T>(provider, args...)`, TestTools.cs:62-67), so no tool sees those arguments as
  call sites. Record a `TOOL-GAP:` for "swap one constructor parameter for several, with reflective factory
  callers" (R5).
  - 14a `RefactoringStructuralImpl` plus its test factory: its constructor today is `(BasicRefactoringEngine,
    MemberRefactoringEngine, StructuralRefinementEngine, SymbolNavigationEngine, IWorkspaceManager, ValidationEngine,
    ILogger, ActiveToolSurface? = null)`. Replace `MemberRefactoringEngine` by `MemberEditEngine`,
    `DeclarationModifierEngine` and `StaticConversionEngine` (new parameters). Retarget the 27 sites: enum 693, 793,
    912, 1110; modifiers 288, 1345, 1349; attributes 419, 1225, 1229, 1233; base types 547, 1444, 1448; static
    conversion 124, 239; member CRUD 710, 761, 764, 811, 825, 863, 971, 977, 983, 1075, 1080. Also in 14a: the
    `TestTools.RefactoringStructuralImpl(...)` factory (TestTools.cs:62-67, whose signature takes a
    `MemberRefactoringEngine memberRefactoringEngine` and whose doc comment says "All seven constructor arguments
    explicit"), and the doc comment at `RefactoringStructuralImpl.cs:115` ("see
    MemberRefactoringEngine.ConvertMembersToStaticAsync"), which is updated to name `StaticConversionEngine` so the
    Done-when search stays clean. Constructor callers: full-form `TestTools.RefactoringStructuralImpl(7 args)` has about
    9 sites (`CreateFileDeleteFileTests` x3, `MassiveRefactoringTests`, `MemberLocalFunctionViewTests`,
    `MemberViewAmbiguityToolTests`, `TestFactoryResolveTests.cs:348`, `UndoChangeTests`) that are edited by hand;
    `TestFactoryResolveTests.cs:348` is named `RefactoringStructuralImpl_AllSevenArgumentsExplicit`, so that test and
    its name change with the parameter list.
  - 14b `RefactoringSignatureImpl` (ctor `(BasicRefactoringEngine, MemberRefactoringEngine, IWorkspaceManager,
    ValidationEngine, SymbolNavigationEngine, ILogger, ActiveToolSurface? = null)`): replace the engine by
    `SignatureEditEngine`; retarget the 8 sites (346, 374, 379, 427, 492, 525, 542, 555). Constructor callers in
    tests: `MassiveRefactoringTests.cs:60`, `ConstructorParameterCallSiteFixupTests.cs:73`.
  - 14c `CodeTransformTools` (:18, :45; `MakeMethodStatic` at 648 to `StaticConversionEngine`; `SortMembers` at 1017 to
    `MemberEditEngine`).
  - 14d `CoreRefactoringImpl` (ctor `(BasicRefactoringEngine, MemberRefactoringEngine, SymbolNavigationEngine,
    IWorkspaceManager, ValidationEngine, ILogger<CoreRefactoringTools>, ActiveToolSurface? = null,
    MemberExtractionEngine? = null)`; fields :15, :24; call at :620 to `MemberMoveEngine`; and the two
    `BasicRefactoringEngine` calls to `SignatureEditEngine`: `GetChangeSignatureTargetShapeAsync` at :297 and the
    `ChangeSignatureAsync` call, found with `Search(mode: callers)`; this adds a `SignatureEditEngine` constructor
    parameter), `CoreRefactoringTools.cs:29` (its public constructor takes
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
  files and in `TestTools.cs` returns nothing (14a fixes the comment at `RefactoringStructuralImpl.cs:115` and the
  factory); `Search(mode: callers)` of `GetChangeSignatureTargetShapeAsync` shows no `BasicRefactoringEngine` caller. Dispatcher runs `MoveMemberToolCollateralRefusalTests`, `MoveMemberToolMultiAgentRefusalTests`,
  `MoveMemberCollateralTripwireGuardFiresTests`, `MoveMemberCollateralTripwireRouteTests`, `MassiveRefactoringTests`,
  `TestFactoryResolveTests`, `CreateFileDeleteFileTests`, `UndoChangeTests`, `CodeTransformMissMethodTypeTests`,
  `ConstructorParameterCallSiteFixupTests`.
- Lane: `implementer-senior` for 14a (27 sites, a three-for-one constructor swap and about 9 reflective factory callers
  by hand) and for 14d (constructor swap, four seam test classes and three subclasses in one slice); `implementer` for 14b
  and 14c. 14b and 14c pair beside 14a, then 14d (Slice map).
- Effort: L

### Step 15 - Test migration inventory and prep slices
- 15a done 2026-11-29 (report; 15b prep slices not done). About 358 test call sites on old receivers in about 40 files: MemberEditEngine 118 (13 files), MemberMoveEngine 75 (12), DeclarationModifierEngine 60 (3), SignatureEditEngine 48 (8), StaticConversionEngine 11 (3), about 46 unassigned previews. Receivers: `_memberRefactoringEngine` 197, `engine` 102, `CreateEngine(workspace)` 11, `_memberEngine` 10, static 1. MemberRefactoringTests.cs alone has 160 (needs three engine fields). Manual regardless of the tool: 37 factory calls in 33 files (not 54), about 18 declarations typed MemberRefactoringEngine, 2 `Is.TypeOf<MemberRefactoringEngine>()`, 1 static call, TestFactoryResolveTests cases. Test projects use WarningLevel 1, so CS0618 is not a usable worklist (INBOX 2026-11-29).
- Files: read-only inventory, then per-fixture factory prep in the 11 call-site test files
- Depends on: Step 14 (every `Setup`/factory already has the new engine factories from Steps 5-11)
- Effect: text-neutral
- Change:
  - 15a (inventory, `explore-tier1`): build a file x engine matrix from CS0618 warnings in the test projects,
    covering ALL receivers, not only `_memberRefactoringEngine.`. Other receivers exist: a text search for
    `_memberEngine.`, `_memberEngine =` and `CreateEngine(workspace).` returns 24 matches (the first is
    `ErrorCodeFollowsCauseEngineTests.cs:30`; the review also names `CreateEngine(workspace).` in
    `MemberRefactoringMissMethodTypeTests`), and other fixtures use further names (for example `_engine`). The figures
    below were measured before Step 1b deleted the `ExtractMethodAsync` tests (3 lines in `MemberRefactoringEngineTests`, 1
    in `MemberRefactoringTests`), so re-measure; they count only the `_memberRefactoringEngine.` receiver and are a lower
    bound: 221 `_memberRefactoringEngine.` call lines in 11 test files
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
- Done when: the matrix exists as a comment in the dispatcher's plan notes with a slice list that covers every receiver
  (the sum of its rows equals the CS0618 count for `MemberRefactoringEngine` members in the test projects); `Build` 0
  errors after 15b.
- Lane: `explore-tier1` (15a), `implementer` (15b)
- Effort: M

### Step 16 - Test sweep slices (receiver retarget)
- Done: 7eb6f69e (16a, 228 sites, 14 files), 62dcc659 (16b, 53 sites, 13 files), 44edd161, d8c28658, 01bf408e, e7a57b69, 9a6fae0f, c452275c, 14f25c3a (16c: local and helper-held `engine` receivers and the factory calls retyped by seven `implementer` slices; one `RetargetForwarderCallers` call with `callSiteFixups` for the nine `ConvertMembersToStaticAsync` sites). Actual size M (est L); the tool did 281 of about 400 sites.
- Files: the 11 test files above, the files holding the other receivers (15a) and the 54 factory-site files
- Depends on: Step 15, and the `RetargetForwarderCallers` tool (Q10: designed in
  `docs/current/proposals/closed/proposal_retarget_forwarder_callers_tool.md`, then a plan-design session, then built). Status:
  blocked; the dispatcher does not start this step until the tool exists and its tool-driven slice shape is written back here.
- Effect: text-neutral
- Change: for each slice (derived from the 15a matrix; the earlier 12-15 slice estimate rested on the 221-line
  `_memberRefactoringEngine.` count and is a lower bound) retarget the callers of the `[Obsolete]` forwarders to the new
  engine, and fix the one `Setup` factory call per fixture, with the Q10 tool. Why a tool: no existing refactoring tool
  retargets a receiver (`SemanticFindReplace` has only `invertBoolean`, `replaceConstruction` and `removeNullForgiving`;
  `ReplaceSnippet` has no replace-all; `RenameSymbol` on a fixture field covers only single-engine fixtures), so the
  alternative is a hand-made `ReplaceSnippet` batch per 25 sites, which the owner chose not to do (Q10). Move the 63
  `MoveMemberAsync` callers, the 56 `ChangeSignatureAsync` callers and the 54 factory sites in the same pass as their files.
  Slicing, lane and tier for this step are set when the tool's design lands (Q12 default applies).
- Done when: `Build` shows no CS0618 for `MemberRefactoringEngine` members in the slice's files; per-slice test
  classes named by the dispatcher (the file's own class). Overall: `Build` 0 CS0618 warnings from this plan's
  forwarders in the test projects.
- Lane: set after the Q10 design (Q12 default: the tier that fits the site count, else `implementer-senior`)
- Effort: L

### Step 17 - Drop the unread MemberRefactoringEngine from AdvancedRefactoringTools
- Done: fb114ede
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

### Step 18 - Remove forwarders and the old class
- Done: 5d169af8 (test factories), ba86890a (16 BasicRefactoringEngine forwarders via removeForwarders), c2a4a377 (class, file and DI line deleted). `docs/known-impl-namespace-users.txt` had no entry for the file; `LayeringRatchetTests` passed. Actual size S.
- Files: `MemberRefactoringEngine.cs`, `BasicRefactoringEngine.cs`, DI file, `TestEngines.cs`, `RoslynSentinel.Engines.Basic` consumers
- Depends on: Steps 14, 16, 17 (Step 16 is blocked on Q10, so this step is too)
- Effect: text-neutral
- Change: after Step 1b (`ExtractMethodAsync` deleted), Step 9 (`ConvertMethodToPropertyAsync` moved, Q2) and Step 13, the old
  class holds only `[Obsolete]` forwarders, so there is no residual class to keep or rename. Delete each forwarder with
  `Member(operation: remove)` after a zero-caller `Search(mode: callers)` (zero CS0618 callers remain once Step 16
  is done), then delete the class `MemberRefactoringEngine`, its DI line
  (`EngineServiceCollectionExtensionsBasic.cs:58`) and its `TestEngines` factories (both overloads, TestEngines.cs:106-110).
  Delete the `[Obsolete]` forwarders that Step 8's keep-mode move left in `BasicRefactoringEngine` (Q5): one per moved
  closure member, including `ChangeSignatureAsync` (56 callers: 1 production + 54 tests in 14 files + 1 in the same
  file, all moved by Step 14d and Step 16) and `GetChangeSignatureTargetShapeAsync`; check each with
  `Search(mode: callers)` first. Finally, drop any `FirstMatchRatchetTests` baseline key left for a deleted old copy
  (Step 11d).
- Done when: `Build` 0 errors with no CS0618 warning from this plan; `Search(mode: callers)` of every removed forwarder
  returns zero before deletion.
- Lane: `implementer` (sequential slices of up to 15 removals)
- Effort: M

### Step 19 - Leftover search, solution build and full test run
- Done 2026-11-29: no skeleton `NotImplementedException` in the new engines; no `Obsolete("Use ...")` forwarder left in `Engines.Basic`; the 12 carried TODOs plus the Q2, Q3, Q8 and Step 5d ones are present (27 `TODO` lines in the six new files). `scripts/build.ps1 -Flavor Solution`: 0 errors, 3 CS0618 warnings in `Tests.Server` that are in the baseline with line numbers shifted by one (not this plan). Full run: 14 projects, about 13,200 tests; 4 failures in Tests.Tools.Basic under parallel load (`Close_AmbiguousId_RefusesWithoutWriting`, two `RunAsync_*RootExitsWhileGrandchildHoldsPipe*`, `LoadSolution_ForceReloadMidLoad_WaitsThenReloads`) all passed when re-run alone, so they are load flakes, not this plan.
- Files: none (verification)
- Depends on: Step 18 (blocked on Q10)
- Effect: text-neutral
- Change: `Search(mode: text, query: "NotImplementedException")` over the new engine files (none expected: this plan
  moves code, so no skeletons were introduced); `Search(mode: text, query: "Obsolete\\(\"Use ")` over
  `RoslynSentinel.Engines.Basic` (no forwarder left); `Search(mode: text, query: "TODO")` on each new engine file and
  confirm the 12 carried TODOs (580, 1283, 2037, 2253, 2286, 2597, 2858, 2969, 3481, 3506, 3634, 5960 in the old
  numbering) are all present, together with the new ones from Q2 (`ConvertMethodToPropertyAsync`), Q3
  (`AddRemoveParamsAsync`), Q8 (the tuple-signature TODOs) and Step 5d (`MakeMethodStaticAsync`); `Search(mode: text, query: "MemberRefactoringEngine")` shows only intended
  mentions in comments (rename stale ones); `scripts/build.ps1 -Flavor Solution`; full `RunTest`.
- Done when: all searches clean; `scripts/build.ps1 -Flavor Solution` 0 errors with warnings matching
  `docs/known-build-warnings.*.txt` (new CS0618 count zero); full test run 0 failures.
- Lane: dispatcher plain calls (`Build`, `RunTest`); not a model-under-test run
- Effort: S

## Out of scope

- Merging `MemberExtractionEngine`/`ExtractionSolutionOps` or `StructuralRefinementEngine` into these engines.
- Deduplicating `ChangeSignatureAsync` and `RemoveMethodParameterAsync` (TODO + INBOX line only, Step 8c).
- Splitting `PreviewInstanceMoveCallSitesAsync` (355 lines) or `MoveInstanceMembersAsync` (422 lines) internally.
- Follow-up to Q7 (not in this plan): split `PreviewInstanceMoveCallSitesAsync` (355 lines) and its guards out of
  `MemberMoveEngine` into their own class, which would also make the receiver-candidate lookup (~5622-5770) a reusable
  piece for the Q10 tool. Pointer: Decision Q7 and R7.
- Designing and building the `RetargetForwarderCallers` tool (Q10): its design is
  `docs/current/proposals/closed/proposal_retarget_forwarder_callers_tool.md` and a later plan-design session; this plan only
  waits on it (Steps 16, 18, 19).
- New tools wrapping `ConvertMethodToPropertyAsync` or `AddRemoveParamsAsync` (kept unused by Q2 and Q3; a
  `MethodSignature` option for `AddRemoveParamsAsync` is a TODO, not a step).
- The roadmap's hint-call and bare-tool-name conversion (Phase 5); this plan only avoids line-number coupling.
- Porting the extracted-text DTO fields (`BeforeSnippet`, `CallSiteReplacement`, `ExtractedMethodText`) of the deleted
  `ExtractMethodResult` (Q1).

## Risks and open decisions

- **R1 - `_config` shared-state refusal: RESOLVED (no prep needed).** `_config = config ?? new SentinelConfiguration()`
  (:47) looked like it would trip `RefuseSharedMutableState` (MemberExtractionEngine.cs:379-417), but
  `IsConstructorParameter` (MemberExtractionEngine.cs:466) unwraps parenthesized and `??` expressions down to the
  parameter, so the field counts as "assigned only from a constructor parameter" and is allowed. The former slice 2d
  is dropped. Residual check: the Step 7 dry run; if it refuses anyway, stop and report.
- **R2 - Step 1 candidates. Settled 2026-11-29, see Decision Q1, Q2, Q3.** `ExtractMethodAsync` is ported then deleted (Q1);
  `ConvertMethodToPropertyAsync` stays in `MemberEditEngine` and `AddRemoveParamsAsync` in `SignatureEditEngine`, both unused
  and with a TODO (Q2, Q3). `ReplaceMemberAsync` and `AddMemberAsync` are live and move unchanged (fold the thin wrappers
  later per TODOs 2597 and 2858). `MakeMethodStaticAsync` stays a separate method with a TODO (Step 5d). The cost of the
  Q1 deletion: 13 tests by the listed locations (the owner brief said 11) and one `ResultStatusTests` fixture swap (Step 1b).
- **R3 - Enum placement. Settled 2026-11-29, see Decision Q4.** `DeclarationModifierEngine`: the enum paths use no parse
  guards, call `BuildInsertAnchorNotFoundMessage` only via the shared helper, and are driven by the `ModifyEnum` tool in the
  `declarations` toolset beside the modifier tools. The only cost is `SymbolNavigationEngine` as a constructor dependency
  (enum 776, 821, 844).
- **R4 - Step 8 route. Settled 2026-11-29, see Decision Q5 (option a).** The facts below are why the route has an
  accessibility prep and later forwarder deletion. Original options and facts from source:
  - `RequireKeepModeEligible` (MemberRefactoringEngine.cs:3279-3342) refuses keep mode for a private, protected or
    private-protected method (the check at ~3331-3335, "it is Private, so the forwarder in '<class>' could not call it ...
    (CS0122)") and for virtual, abstract, override and interface-implementing methods.
  - In the Step 8 closure, `FindChangeSignatureTargetAsync`, `IsCommentTrivia`, `WithoutComments`,
    `AddCommentsWithIndent`, both `RefuseWhenRemovedParameterIsStillUsed`, `RequireSignatureChangeKeepsCallBindingsAsync`,
    `IsNameofInvocation`, `FindNearestCall` and `IsCalleeToken` are `private static` (verified by search), and the
    review counts about 15 of the 16 closure members as private; `GetChangeSignatureTargetShapeAsync` (:209) and the
    `ChangeSignatureAsync` root are public, and the accessibility of `HasLineBreakBetweenItems`, `ListKeepsLayout`,
    `RebuildListKeepingLayout` and `FindTargetTypedConstructorCallsAsync` was not confirmed by my search (hypothesis:
    private). So the dry run is expected to refuse unless each member is first made
    `internal` with `ModifyModifier`.
  - Keep mode leaves one `[Obsolete]` forwarder per moved member in `BasicRefactoringEngine`; Step 18 must remove them
    all (Step 18 text).
  Options that were weighed: (a) make the closure `internal`, then keep-mode `MoveMember` (adds about 14 `ModifyModifier`
  edits and one forwarder per moved member to remove later); (b) `oldMember: remove` plus the one caller fix in Step 14d,
  which needs no forwarders; (c) the manual `Member(operation: add)` batch route. The owner chose (a) (Q5).
- **R5 - Sweep sizing and the receiver-retarget gap. Settled 2026-11-29, see Decision Q12 and Q10.** Sizing: each sweep
  runs at the tier in `.claude/implementer-tiers.json` that fits its site count, else `implementer-senior`; Step 4b
  re-measures first. Receiver retargeting of the test callers (about 12-15 slices by the earlier estimate, a lower bound)
  moves to the Q10 tool, so Steps 16, 18 and 19 are blocked on it. The Step 14 constructor swaps (one parameter for
  three, with reflective `ActivatorUtilities` factory callers) remain a second `TOOL-GAP:` candidate recorded by the
  dispatcher; they are manual in this plan.
- **R6 - Does `MoveType` move a nested private type to top level? ANSWERED.** Yes, with `destination: outerScope`
  and `allowWidenToInternal: true`, then `destination: ownFile` (`MoveTypeToOuterScopeAsync`, AdvancedStructuralEngine.cs:843-884;
  tool parameters at AdvancedRefactoringTools.cs:1100). `CallSiteFixupMap` is private, so it needs the flag;
  `ConstructorParameterInfo` and `MethodParameterInfo` are public nested records and do not. Known side effects to check:
  INBOX.md:73 (an empty namespace block left behind; one-line properties expanded). Still unverified for this file:
  that those side effects do not recur here, hence the diff check in Step 2.
- **R7 - `MemberMoveEngine` remains the largest class (about 2,240 lines). Settled 2026-11-29, see Decision Q7.** Accepted
  as a design-checklist item 4 exception; the follow-up split of `PreviewInstanceMoveCallSitesAsync` is under Out of
  scope. Sizing for the others: `SignatureEditEngine`
  about 1,780 lines including the 1,000-line ChangeSignature region, `DeclarationModifierEngine` about 1,050,
  `MemberEditEngine` about 1,000, `MemberSnippetParser` about 320, `StaticConversionEngine` about 160.
- **R8 - Test-subclass retarget must share a slice with the `CoreRefactoringImpl` switch (Step 14d).** Otherwise the
  collateral and multi-agent seam tests keep compiling but stop exercising the seam, and an all-green run hides it.
  Planner gap if missed; the Step 14d acceptance names the four seam test classes.
- **R9 - Singleton `StructuralRefinementEngine` (Step 10).** Moves from per-call `new` to one injected instance. If it
  holds mutable per-call state the change is observable. Recommendation: check its fields in Step 10 before editing.
- **R10 - Concurrent edits and roadmap overlap.** The file is edited by other sessions, and roadmap Phase 5 (:218-228)
  converts about 20 hint-call and bare-tool-name lines in it. Roadmap Phase 5.2 (:259-264) moves the Basic `*Impl`
  classes (which Step 14 edits) and waits on Phase 4.1 (not started). Recommendation: run Steps 2-11 in one stretch,
  `Git status` between slices, land Step 14 before Phase 5.2, and have the Phase 5 work search by symbol. Nothing blocks
  starting this plan.
- **R11 - Forwarder shape from `ExtractClassWithForwarders`: RESOLVED.** `ForwardMethod` keeps all modifiers except
  `async` (ExtractionSolutionOps.cs:479-525), so the old-class `MoveMemberAsync` stays `virtual` and the old-class test
  subclasses keep intercepting until Step 14d. The Step 11a dry run still reads the forwarder to confirm.
- **R12 - Solution path.** The solution is `RoslynSentinel.slnx` (there is no `.sln`); a stale workspace is
  recovered with `LoadSolution(solutionPath: "RoslynSentinel.slnx", forceReload: true)`.
- **R13 - Overlapping open plans (hold and ordering).** Status lines read on 2026-11-28:
  - `plan_shared_tool_execution_pipeline.md`: DRAFT 2026-11-21, nothing built; names `RefactoringStructuralImpl` and
    `RefactoringSignatureImpl` (Step 14 edits both). Not active.
  - `plan_error_codes_follow_cause.md`: IN-PROGRESS 2026-10-19; typed throws and slices are built, the `CodeTransformTools`
    conversion is parked, the rest is out of scope. Step 14c edits `CodeTransformTools`. Partly active (open items in
    TODO.md "Error codes follow cause, remaining").
  - `plan_unknown_parameter_rejection_reduction.md`: IN PROGRESS 2026-10-24; Steps 5c-5g (Member replace and remove strict
    helpers, which touch `ReplaceMemberAsync` and `RemoveMemberAsync`) are PAUSED, Step 18 open. If 5c-5g resume while Step 9
    is running, they edit moved code.
  - `plan_central_engine_throw_and_lookup_helpers.md`: DRAFT 2026-11-21, nothing built, decisions D1-D6 open; it concerns
    the anchor and not-found builders and `BasicRefactoringEngine` (Steps 3c and 8 touch both).
  The two IN-PROGRESS plans are the only ones that can be active; I could not confirm from the Status lines whether
  either has a step running now. Recommendation: before Step 9 and Step 14, check `ListAgents` and the two plans' TODO
  entries, hold the paused Steps 5c-5g of the parameter-rejection plan until Step 9 lands (or have them search by symbol),
  and land this plan's Steps 3 and 8 before the central-throw plan starts.
- **R14 - Home of the Materialize helpers. Settled 2026-11-29, see Decision Q9.** `MoveMemberTextEdits`
  (MoveMemberTextEdits.cs:15), beside `ApplyChanges` (:214), which `MaterializeDocumentEditsWithAppliedEditsAsync` already
  calls. They stay `public static` for `MoveMemberPreservesUntouchedTextTests.cs:833` (Tests.Battery.Basic has no
  `InternalsVisibleTo`).
- **R15 - Design-checklist item 1: carried tuple signatures become public API. Settled 2026-11-29, see Decision Q8.** Several
  moved public members have tuple parameters or results, for example `ApplyModifierBatchAsync(FilePathWrapper,
  IReadOnlyList<(int Index, string ...)>, ...)` (MemberRefactoringEngine.cs:1019), `ApplyAttributeBatchAsync` (:1514),
  `ApplyBaseTypeBatchAsync` (:5978), `GetConstructorParametersAsync` and `GetMethodParametersAsync` (tuple results consumed
  at `RefactoringSignatureImpl.cs:346, 492`), `MaterializeDocumentEditsWithAppliedEditsAsync` and
  `GetChangeSignatureTargetShapeAsync`. Allowed because the signatures are moved, not new; each gets a TODO.
- **R16 - Design-checklist item 4: engines above 1,500 lines. Settled 2026-11-29, see Decision Q6 and Q7.**
  `MemberMoveEngine` (about 2,240 lines, Q7) and `SignatureEditEngine` (about 1,780 lines, 1,000 of them the ChangeSignature
  region, Q6) exceed 1,500 and are accepted as exceptions. The follow-up split of `PreviewInstanceMoveCallSitesAsync`
  is under Out of scope.
- **R17 - Design-checklist item 7: the simplest alternative. Settled 2026-11-29, see Decision Q11.** `partial class
  MemberRefactoringEngine` files, one per cluster, were considered and rejected: the owner chose separate engines (option 1b)
  on 2026-11-28. For the partial-class route: no consumer, DI line, test factory or constructor changes, and a fraction of the
  38 production and 221+ test call-site edits. Against: the class keeps one constructor, one `_config` and one DI singleton, the
  `virtual MoveMemberAsync` seam and the cluster-only fields stay shared, the consumers keep taking the whole engine, and it
  does not move the pull-ins or give `MemberSnippetParser`/`StaticConversionEngine` a separate type.
- **R18 - Step 1a changes the output of a live tool (OPEN, verify during the step).** `ExtractMethodSafeAsync` serves the
  `ExtractMethod` tool and `AsyncifyTools.cs:2570, 3855`. The port adds `async`, `Task`/`Task<T>` and `await` only when the
  selection holds an `await` outside nested functions, but any existing test that extracts an `await` selection and pins the
  old text will change. Mitigation: Step 1a's Done-when runs every test that calls `ExtractMethodSafeAsync` (including the
  `Tests.Asyncify` project) and reports a red one as a regression; the `limit` outcome (no async gap found) stops 1b.

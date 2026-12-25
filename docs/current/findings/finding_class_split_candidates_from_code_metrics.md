# Finding: 20 production classes are split candidates by complexity, coupling or size (code metrics 2026-12-17)

**Status:** OPEN 2026-12-17. Item 6 (SignatureEditEngine) is partly done: the ChangeSignature class and the decomposition landed in [plan_change_signature_phase_extraction.md](../plans/closed/plan_change_signature_phase_extraction.md) (IMPLEMENTED 2026-12-18); its open parts are listed under item 6. The pilot landed 2026-12-18 (InvocationReplacer and ConstructionReplacer helper extraction, DeclarationModifierEngine split into per-aspect engines, IntroduceParameterObject moved out of item 7; metrics measured 2026-12-25, see "Metrics deltas"): [plan_class_split_pilot_small_engines.md](../plans/closed/plan_class_split_pilot_small_engines.md), results under "Pilot results (2026-12-18)". No other split is decided; each other candidate needs its own plan-design pass.

## Context

Visual Studio code metrics export `RoslynSentinel-ScratchDir/CodeMetrics/2026-12-17.csv` (scratch root, not in the
repo). Type rows of production projects only (1,686 types; test, eval, PlanStepRunner, SubAgent, ErrorVariants and
CodeFixAnalyzer projects excluded). Each type was ranked separately on cyclomatic complexity (CC), class coupling (Cpl)
and lines of source (LOC); the 20 lowest rank sums are listed. Proposed splits come from member-level metric rows and
member names, not from reading the source: field sharing between the proposed groups is not verified and is where an
estimate is most likely wrong.

Effort: S = a few `MoveMember` calls, one slice; M = about 1-2 days, several slices; L = needs its own plan and design.

## What is broken

| # | Class | File | CC | Cpl | LOC | MI |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | AntiPatternEngine | `RoslynSentinel.Engines.Advanced/AntiPatternEngine.cs` | 974 | 198 | 3697 | 46 |
| 2 | PersistentWorkspaceManager | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs` | 587 | 220 | 3542 | 61 |
| 3 | SymbolNavigationEngine | `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs` | 575 | 220 | 2922 | 49 |
| 4 | MemberMoveEngine | `RoslynSentinel.Engines.Basic/MemberMove/MemberMoveEngine.cs` | 719 | 194 | 2838 | 42 |
| 5 | AsyncOptimizationEngine | `RoslynSentinel.Engines.Advanced/AsyncOptimizationEngine.cs` | 617 | 162 | 3918 | 38 |
| 6 | SignatureEditEngine | `RoslynSentinel.Engines.Basic/SignatureEdit/SignatureEditEngine.cs` | 553 | 206 | 2499 | 42 |
| 7 | StructuralRefactoringEngine | `RoslynSentinel.Engines.Advanced/AdvancedStructuralEngine.cs` | 546 | 206 | 2574 | 45 |
| 8 | GitEngine | `RoslynSentinel.Git/GitEngine.cs` | 768 | 132 | 4153 | 56 |
| 9 | WorkspaceFileEditService | `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs` | 485 | 196 | 2343 | 48 |
| 10 | Libgit2GitReader | `RoslynSentinel.Git/Libgit2GitReader*.cs` (8 partials) | 697 | 145 | 3472 | 59 |
| 11 | AsyncifyService | `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs` | 464 | 152 | 3585 | 41 |
| 12 | BasicRefactoringEngine | `RoslynSentinel.Engines.Basic/TypeFiles/BasicRefactoringEngine.cs` | 340 | 207 | 1987 | 47 |
| 13 | SolutionStructureEngine | `RoslynSentinel.Engines.Basic/ProjectStructure/SolutionStructureEngine.cs` | 403 | 190 | 1878 | 46 |
| 14 | WorkspaceReadNavigationService | `RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs` | 375 | 180 | 1641 | 49 |
| 15 | MemberEditEngine | `RoslynSentinel.Engines.Basic/MemberEdit/MemberEditEngine.cs` | 349 | 163 | 1741 | 47 |
| 16 | MsToolAugmentEngine | `RoslynSentinel.Engines.Basic/SmallRefactors/MsToolAugmentEngine.cs` | 278 | 183 | 1891 | 42 |
| 17 | SemanticReplaceEngine | `RoslynSentinel.Engines.Basic/SemanticReplace/SemanticReplaceEngine.cs` | 353 | 156 | 1608 | 53 |
| 18 | WholeFileWriteService | `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs` | 286 | 180 | 1428 | 49 |
| 19 | RefactoringStructuralService | `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs` | 324 | 133 | 1539 | 48 |
| 20 | CodeGenerationEngine | `RoslynSentinel.Engines.Advanced/CodeGenerationEngine.cs` | 242 | 158 | 1312 | 45 |

Just outside the cut: AsyncAnalysisEngine (CC 428), PerformanceEngine (CC 395), AsyncBatchEngine (1,909 LOC, MI 39),
EditImpactAnalyzer (CC 235).

### Per class: why nominated, proposed split, tradeoffs, effort

**1. AntiPatternEngine (M).** Highest CC of any type; #3 by LOC; 81 members, mostly independent detectors sharing only
static tables; 12 methods at CC >= 25 (`DetectMismatchedAwaitAsync` and `AnalyzeExceptionHandlingAsync` 61 each).
Split: async detectors (mismatched await, missing cancellation token, fire-and-forget, deadlocks, async void, migration
progress); exception analysis (`AnalyzeExceptionHandling`, `Infer*Exception*`, empty catch, throw in finally); naming
checks (`Check*Naming`, naming violations, async suffix); design smells (large types/methods/switches, long parameter
lists, primitive obsession, mutable public properties); obsolete callers and misbound overloads; call tree (call tree,
cycle check, unbounded recursion). `DetectAntiPatternsAsync` stays as a facade. Tradeoffs: stateless, so low risk;
Advanced tier, so low payoff; the async detectors overlap AsyncOptimizationEngine and AsyncAnalysisEngine.

**2. PersistentWorkspaceManager (L).** #2 coupling, 224 members; `ApplyProposedChangesCoreAsync` (the write chokepoint)
CC 112 over 656 lines. Split: already designed in
[proposal_pwm_composition_facade.md](../proposals/proposal_pwm_composition_facade.md) (PROPOSED 2026-11-30, P1 done):
PWM becomes a hub holding a `WorkspaceKernel` and role objects (`FileBaseline`, `PendingFoldQueue`, `DriftList`,
`WorkspaceLoadTracker`, `DebouncedFileWatcher`, `SolutionLoader`, `ReloadCoordinator`, `WriteChokepoint` pipeline).
Phases P2-P7 have no plan yet. Tradeoffs: highest value (every write passes through it) and highest risk (one lock, one
shared field set, concurrency).

**3. SymbolNavigationEngine (M-L).** Ties #1 on coupling. Split: symbol resolution (`LocateSymbol`, `GetSymbolInfo`,
`Describe*Miss`); call graph (`GetCallGraph`, `GetReverseCallGraph`, `FindCallers*`); implementations and hierarchy
(`FindImplementations*`, `GetTypeHierarchy`, interface completeness and structural matches); variable scope
(`TraceVariableLifetime`, `GetNamesInScope`); member source; extension methods. Tradeoffs: Core project with many
consumers, so a facade or caller updates; the `Describe*` error helpers need one shared home.
`proposals/closed/proposal_syntax_target_resolver_extraction.md` already suggested splitting resolution from navigation.

**4. MemberMoveEngine (M-L).** `MoveInstanceMembersAsync` CC 153 (highest method CC in the codebase), Cpl 109, 475
lines; `PreviewInstanceMoveCallSitesAsync` CC 74; `MoveMemberAsync` CC 71. Split: static mover (`MoveMember`, static
call-site edits, move to existing or new class); instance mover (instance move, its preview, `ValidateFieldMap`,
keep-mode eligibility); dependency analyzer (`RequireNoUnmovedDependencies`, `CollectTransitiveCompanions`); and
decompose the instance move into resolve, validate, plan, rewrite and apply phases. Tradeoffs: high-use Basic tool;
most of the risk is in the call-site rewrite decomposition.

**5. AsyncOptimizationEngine (M).** #2 by LOC, lowest MI of the set (38), 11 methods at CC >= 25. Split:
migration-candidate flagger (`FlagCandidatesInProject` CC 78, find/remove candidates, `ScoreMethodForPattern`);
cancellation-token propagator; async-enumerable converter; obsolete-call rewriter. Tradeoffs: maps one-to-one onto the
AsyncifyService phases; Advanced tier.

**6. SignatureEditEngine (M-L).** `ChangeSignatureAsync` CC 129 over 640 lines. Split: ChangeSignature operation class
(with `PlanCallSiteArguments` and the cref helpers) decomposed into phases; constructor-parameter editor
(`Add/RemoveConstructorParameter*`); params editor. Tradeoffs: core tool; the 640-line method is the real defect, and
moving members without decomposing it gains little.
*Update 2026-12-18:* done in [plan_change_signature_phase_extraction.md](../plans/closed/plan_change_signature_phase_extraction.md):
the cluster moved to `ChangeSignatureEngine` (`SignatureEditEngine.cs` now 1150 lines) and `ChangeSignatureAsync` is an
82-line orchestrator over about 20 phase methods (largest new method 69 lines). Still open: (a) the constructor-parameter
editor and the params editor splits; (b) `ChangeSignatureEngine.cs` is 1779 lines (above the 1500 limit and the plan's 1700
RESCOPE line): move the phase G family (reference planning, `ClassifySlots`, `PlanCallSiteArguments`, the layout and cref
helpers, and their hand-off types) into a sibling `ChangeSignatureCallSitePlanner`; (c) moved-verbatim helpers over 120
lines: `PlanCallSiteArguments` (132 lines); (d) owner follow-up: re-export the Visual Studio code metrics and compare
`ChangeSignatureAsync` CC (129 before).

**7. StructuralRefactoringEngine (S-M).** `IntroduceParameterObjectAsync` CC 92 over 391 lines; `InlineMethodAsync` CC
51. Split: IntroduceParameterObject class; method inliner (inline method, rebind checks, template names, inline
field); small refactors stay. Also rename the file: `AdvancedStructuralEngine.cs` does not match the class. Low risk,
Advanced tier.

**8. GitEngine (M).** #1 by LOC (4,153), 134 members; breadth, not depth (3 methods at CC >= 25). Split by command
family: commit (`CommitAsync` CC 55, trailers, revert); staging (stage, hunks, unstage); stash; worktree; tag, branch
and config; remote (fetch, pull, push); read-only (status, log, diff, show). Shared helpers (`CleanGitStderr`,
`ValidateRepoRoot`, `ActionRefused`, `InProgressAdvice`) go to a small support class. Tradeoffs: low risk; partial files
are a zero-risk alternative but do not reduce coupling.

**9. WorkspaceFileEditService (M).** `ReplaceSnippetBatch` CC 62, `ReplaceSnippet` 53, `ReplaceRange` 41,
`ApplyEditTailAsync` 38, `UndoChange` 36. Split: snippet edits, range edits, file reads, undo; the shared edit tail
becomes an edit-pipeline helper; single `ReplaceSnippet` becomes a batch of one. Tradeoffs: hot path for every agent
edit; the shared tail is the risky part.

**10. Libgit2GitReader (S-M, low priority).** 144 members across 8 partial files, which still count as one class and
one coupling figure; CC is spread (1 method at CC >= 25). Split: promote partials to classes: commit writer (CAS
commit, in-process commit, index writes); patch reader (patch text and attribute checks); config, commit-message config
and hooks; status, log and blob reads stay. Tradeoffs: already navigable; the main gain is dropping a misleading name
(a "Reader" that writes commits).

**11. AsyncifyService (M).** #4 by LOC; holds three layers in one class: tool entry points (`*Tool`), core operations
(`*Core`), and the phase pipeline (`Run*PhaseAsync`). Split: an Asyncify pipeline class (phases, summary) plus one
service per operation. Tradeoffs: `plans/closed/plan_move_advanced_services_into_services_advanced.md` left it unsplit
on purpose (non-goal I4); Advanced tier.

**12. BasicRefactoringEngine (M).** #3 coupling with no method above CC 30: a grab-bag. Split: type-to-file mover
(`MoveTypeToFile*`, nested-type lifting, region cleanup; matches its `TypeFiles` folder); doc-comment editor (summary
methods, `UpdateXmlDocsFromSignature`); using-directive editor; formatting; small extractions (local variable,
constant, interface, wrap in try/catch). Tradeoffs: cleanest coupling win in the set; cost is retargeting test call
sites (`plan_retarget_forwarder_callers_tool.md` counted 54 test sites for one forwarder).

**13. SolutionStructureEngine (M).** `FindStructuralSmellsAsync` CC 95; mixes analysis with project changes. Split:
structure analyzer (smells, namespace mismatches, circular dependencies, layer violations, target-framework
consistency, unused references, public API surface); project scaffolding (`CreateProject`, `SplitProjectByFolder`
stub); `ConvertToBackgroundService` moves to code generation; one check per smell.

**14. WorkspaceReadNavigationService (S-M).** `SearchSolutionText` CC 60, `ListAll` CC 49. Split: text search (with the
glob and truncation helpers); ListAll; a not-found and recovery-hint builder (`BuildRecoveryHint`,
`BuildMethodNotFoundError`, `BuildAmbiguousMethodError`, relaxation candidates), reusable by other resolvers.

**15. MemberEditEngine (S-M).** Split: member remover (unify `RemoveMember` CC 35 and `RemoveMemberSet` CC 37, which
look like duplicate logic); member replacer; method-to-property converter. Methods are a reasonable size, so moderate
value.

**16. MsToolAugmentEngine (M).** `ExtractMethodSafeAsync` CC 82 over 533 lines; #10 coupling overall. Split:
ExtractMethodSafe as its own class, decomposed into phases; the remaining "safe" wrappers grouped into string
conversions, using directives and member generation.

**17. SemanticReplaceEngine (S-M).** `CollectSitesAsync` CC 49. Split (boundaries less certain; check shared state
first): site collection (sites, references, record positional sites, alias targets); bool-member inversion
(`ResolveBoolMember`, `SetterAssigns`, `AssessDefaultValue`); read-before-static-initialization analysis.

**18. WholeFileWriteService (S-M).** `MoveFileTool` CC 52, `ApplyDiffTool` CC 49. Split: file move (namespace update,
emptied folders); diff application (`ApplyDiff`, `ApplyUnifiedDiff`, edge gate); write and delete stay. Side issue: the
`*Tool` member names are a layering smell (the Services layer must not use tool names).

**19. RefactoringStructuralService (S-M).** Three single/batch pairs (`ModifyAttribute`, `ModifyModifier`,
`ModifyBaseType`, each with a `Batch` twin) plus the Member dispatch. Split: declaration-modifier service, with each
single form implemented as a batch of one; member service (`Member`, `TypedMember`, remove, replace).

**20. CodeGenerationEngine (S).** Independent generators with high coupling. Split: pattern generators (decorator,
fluent builder, repository interface); member generators (implement interface, constructor, auto-property); config and
string generators. Low value, Advanced tier.

### Second pass: the next 20 in Engines.Basic

Same CSV and method, ranked within `RoslynSentinel.Engines.Basic` only (364 types), skipping the seven Basic classes
above. The drop-off is steep: these classes are 400-1,140 lines with CC 100-294. Seven warrant a split, seven only need
private helper extraction from one large method, six need nothing. Files are under `RoslynSentinel.Engines.Basic/`.

| Class | File | CC | Cpl | LOC | MI | Verdict |
| --- | --- | --- | --- | --- | --- | --- |
| DiscoveryEngine | `Queries/DiscoveryEngine.cs` | 258 | 150 | 1003 | 47 | split |
| CopyAndObsoleteCallerRewrite | `CopyAndObsolete/CopyAndObsoleteCallerRewrite.cs` | 294 | 111 | 1098 | 53 | split |
| InvocationReplacer | `SemanticReplace/InvocationReplacer.cs` | 243 | 114 | 905 | 53 | helpers |
| DeclarationModifierEngine | `DeclarationEdit/DeclarationModifierEngine.cs` | 163 | 96 | 1141 | 41 | split |
| ExtractionSolutionOps | `Extraction/ExtractionSolutionOps.cs` | 190 | 119 | 702 | 55 | none |
| TestCategoryTaggingEngine | `TestCategorization/TestCategoryTaggingEngine.cs` | 147 | 105 | 1001 | 55 | helpers |
| SyntaxUpgradeEngine | `Modernization/SyntaxUpgradeEngine.cs` | 130 | 131 | 910 | 48 | split |
| MemberExtractionEngine | `Extraction/MemberExtractionEngine.cs` | 152 | 128 | 600 | 52 | split |
| ThreadSafetyEngine | `Analysis/ThreadSafetyEngine.cs` | 130 | 92 | 718 | 43 | split |
| EditImpactAnalyzer | `EditValidation/EditImpactAnalyzer.cs` | 235 | 71 | 994 | 52 | split |
| CopyAndObsoleteEdits | `CopyAndObsolete/CopyAndObsoleteEdits.cs` | 125 | 89 | 601 | 55 | with CopyAndObsoleteCallerRewrite |
| FixtureFieldIntroducer | `TestRefactor/FixtureFieldIntroducer.cs` | 123 | 90 | 487 | 55 | helpers |
| DocTrailerEngine | `Docs/DocTrailerEngine.cs` | 152 | 66 | 864 | 55 | helpers |
| ChangeSignatureWrapper | `SignatureEdit/ChangeSignatureWrapper.cs` | 141 | 95 | 393 | 59 | helpers |
| ConstructionReplacer | `SemanticReplace/ConstructionReplacer.cs` | 117 | 83 | 561 | 54 | helpers |
| StructuralRefinementEngine | `DeclarationEdit/StructuralRefinementEngine.cs` | 102 | 90 | 505 | 53 | none |
| ChangeNamespaceEngine | `NamespaceEdit/ChangeNamespaceEngine.cs` | 105 | 80 | 485 | 53 | helpers |
| ForwarderCleanup | `CopyAndObsolete/ForwarderCleanup.cs` | 115 | 86 | 420 | 58 | none |
| CallBindingCheck | `EditValidation/CallBindingCheck.cs` | 101 | 86 | 445 | 58 | none |
| MoveMemberTextEdits | `MemberMove/MoveMemberTextEdits.cs` | 120 | 63 | 487 | 59 | none |

#### Split: mixed responsibilities

**DiscoveryEngine (M).** Grab-bag of unrelated queries; `FindAttributeUsagesAsync` CC 55. Split: attribute queries
(`FindAttributeUsages`, `FindTypesByAttribute`, `ResolveAttributeTypes`); code-site queries (throw sites, object-creation
sites, `FindMethodsByReturnType`, TODO/FIXME comments); `PreviewRenameImpact` and `FindBestInsertionPoint` move to rename
and placement. Possible duplicate (matched by name only): `GetPublicApiSurfaceAsync` also exists on
SolutionStructureEngine. Tradeoffs: low risk, but every consumer is touched.

**CopyAndObsoleteCallerRewrite with CopyAndObsoleteEdits (M).** `PlanFileEditsAsync` CC 61, `RewriteAsync` CC 43 (three
overloads), `SweepDanglingUsingsAsync` CC 34. Split: a using-directive sweeper (`SweepDanglingUsings`,
`UnboundUsingStarts`, `FindGlobalUsing`, `CollectUsedTypes`); the caller rewrite stays. `AddUsingEdits` exists in both
classes (by name only) and `CopyAndObsoleteEdits.CollectUsings` is CC 35: consolidate the family's using-directive code
into one helper.

**DeclarationModifierEngine (S-M).** Lowest MI of this pass (41). Four declaration aspects, each with add, remove,
replace and batch: enum (`ModifyEnumAsync` CC 30), attributes (`ApplyAttributeBatchAsync` CC 25), modifiers, base types.
Split: one class per aspect, done together with RefactoringStructuralService (#19 above, the service-layer mirror),
with each single form made a batch of one.

**EditImpactAnalyzer (M).** `Analyze` CC 50 and `AnalyzeAsync` CC 39 do the analysis; `NextStepFor` CC 21,
`SuggestedToolFor` and `BuildVerdicts` turn it into advice. Split: impact analysis vs a verdict and next-step advisor.
The advisor names tools, which the engine layer must not do, so it likely belongs above the engine layer: a layering fix
as much as a split. Verify first.

**ThreadSafetyEngine (S).** Detectors (lazy init, CAS loop, check-then-act, double-checked locking) and rewrites
(`ConvertLockToSemaphoreSlimAsync` Cpl 74, `MakeMethodThreadSafeAsync`) in one class. Split: detectors vs rewrites. Only
11 members, so low value.

**SyntaxUpgradeEngine (S).** 18 independent upgrades; `UpgradeToPrimaryConstructorAsync` CC 31,
`UseFieldBackedPropertiesAsync` CC 28. Split: declaration-shape upgrades (primary constructor, field-backed properties,
file-scoped namespace) vs expression upgrades (switch, patterns, guards, `nameof`, exception expressions, spans).
Coupling is the only driver; low value.

**MemberExtractionEngine (S-M).** `ResolveRoots` CC 29, `MarkDuplicatedCompanions` CC 23 (Cpl 62). Split: the
shared-state and companion analysis (`CheckSharedStateAndMarkCompanions`, `FieldUsage`, `RefuseSharedMutableState`) out
of the extraction flow. Compare it with MemberMoveEngine's `RequireNoUnmovedDependencies` first; one analyzer may serve
both.

#### Private helper extraction only

| Class | Hot method | Note | Effort |
| --- | --- | --- | --- |
| InvocationReplacer | `PlanAsync` CC 66, 294 lines | Shares the plan, skip-reason and describe shape with ConstructionReplacer and SemanticReplaceEngine; a shared replacer helper is an option | S |
| ConstructionReplacer | `PlanAsync` CC 42, `GetSkipReason` CC 29 | As above | S |
| DocTrailerEngine | `CloseDocCore` CC 55, 258 lines | Phases: status line, move, CLOSED/TODO update, link rewrite | S |
| TestCategoryTaggingEngine | `PlanCoreAsync` CC 35, 201 lines | | S |
| FixtureFieldIntroducer | `PlanAsync` CC 30 | | S |
| ChangeSignatureWrapper | `Prepare` CC 30 | Borderline (393 lines) | S |
| ChangeNamespaceEngine | `ShadowingFactsAsync` CC 25 | Borderline | S |

#### No action

ExtractionSolutionOps (coupling from many small Roslyn-heavy static helpers; no method above CC 13),
StructuralRefinementEngine (max CC 15), ForwarderCleanup (max 23), CallBindingCheck (max 18), MoveMemberTextEdits (max
16; already split out of MemberMoveEngine).

Side note: SyntaxUpgradeEngine (`RoslynSentinel.Engines.Modernization`) and ThreadSafetyEngine
(`RoslynSentinel.Engines.Analysis`) have namespaces without `.Basic`; not checked whether that is intended.

## Pilot results (2026-12-18)

Source: [plan_class_split_pilot_small_engines.md](../plans/closed/plan_class_split_pilot_small_engines.md), Steps 2-13, all text-neutral (gate tests unchanged;
Gates A, B and C and the ratchets ran green with the Step 1 counts at the end of each lane and again at Step 14). Metrics are under "Metrics deltas (2026-12-25)".

- **Item A (replacers), S as estimated but not trivial.** The three verbatim copies went to shared `internal static` helpers in `ConstructionReplacer`; both `PlanAsync`
  methods are orchestrators over phase methods (longest 68 lines, `InvocationScanState` and `ConstructionScanState` hold the shared collections); `GetSkipReason`
  was replaced by `DecideSite` with a `SiteDecision` record. Hand extraction (no `ExtractMethod`: it is gated and fails on exit-bearing blocks) took two
  senior slices of about 17 minutes in total.
- **Item B (DeclarationModifierEngine), M, not S-M.** Four classes now (`AttributeEditEngine` 445 lines, `EnumMemberEditEngine` 278, `ModifierEditEngine` 260,
  `BaseTypeEditEngine` 249). The constructor ripple happened once (shell step first), but `RefactoringStructuralService` grew from 1572 to 1580 lines and gained three
  engine types as predicted. `MoveMember` into a new shell class works only when the holders already have a receiver FIELD of the new type; helper-method
  receivers and inline factory calls are refused by the binding guard, and the `forwardUnresolved` forwarder was not retargeted (INBOX TOOL-GAP, commit b522c9415, and
  a second line for Step 10): the enum move took three senior dispatches, modifier and base-type moves one each. `ChangeSignature` refuses to remove a parameter the body
  still uses, so the constructor was rewritten with `ReplaceSnippet` (it worked once the body no longer used the parameter).
- **Item C (IntroduceParameterObject), S-M as estimated.** Moved with the nested `ParamToPropertyRewriter` in one `MoveMember` (5 hand-fixed test sites after a temporary
  old-type field per test class), then decomposed into phase methods and 8 named records; `IntroduceParameterObjectAsync` is a 53-line orchestrator, longest method 70
  lines. `StructuralRefactoringEngine.cs` went from 2596 to 2038 lines (still above 1500; item 7's inline-method split is the remaining lever) and `ParameterObjectEngine.cs`
  is 721 lines. The file was renamed with `MoveFile`; eight ratchet keys were re-keyed with unchanged counts.
- **Corrected estimates for the other candidates.** Treat a class split with a constructor ripple as M even when the clusters share nothing; budget a shell-class
  step first and test-class receiver fields before any `MoveMember`; expect the move to need hand fixes at the test call sites that use helper receivers. The
  "single becomes batch of one" idea (#19) was not tried. The cheapest wins were phase extraction inside one method (A) and a move-out with one nested type (C).
- **Measured 2026-12-25:** CC and class coupling per class, see the next section.

## Metrics deltas (2026-12-25)

Baseline `2026-12-18.csv` (before the pilot) against `2026-12-20_v1.csv`, the first export after it. The pilot classes are practically
the same in `2026-12-25_v1.csv`. The two that moved again did so through later work: `StructuralRefactoringEngine` is at CC 403 and
`RefactoringStructuralService` at CC 312 there.

| Class or method | CC | Cpl | LOC | MI |
| --- | --- | --- | --- | --- |
| `InvocationReplacer.PlanAsync` | 66 -> 2 | 61 -> 18 | 294 -> 21 | 17 -> 59 |
| `InvocationReplacer` | 243 -> 267 | 114 -> 125 | 905 -> 1027 | 53 -> 56 |
| `ConstructionReplacer.PlanAsync` | 42 -> 5 | 51 -> 19 | 239 -> 31 | 22 -> 55 |
| `ConstructionReplacer.GetSkipReason` -> `DecideSite` | 29 -> 5 | 40 -> 9 | 138 -> 36 | 32 -> 57 |
| `ConstructionReplacer` | 117 -> 130 | 83 -> 96 | 561 -> 647 | 54 -> 60 |
| `DeclarationModifierEngine` -> four engines | 163 -> 60, 42, 34, 30 (sum 166) | 95 -> 57, 61, 50, 54 | 1130 -> 423, 263, 243, 233 (sum 1162) | 41 -> 45, 43, 43, 45 |
| `IntroduceParameterObjectAsync` | 92 -> 7 | 94 -> 31 | 391 -> 53 | 8 -> 40 |
| `StructuralRefactoringEngine` | 546 -> 438 | 206 -> 198 | 2574 -> 2016 | 45 -> 47 |
| `ParameterObjectEngine` (new) | 127 | 110 | 702 | 55 |
| `RefactoringStructuralService` | 324 -> 334 | 132 -> 138 | 1539 -> 1598 | 48 -> 49 |

Outcome per item, in the plan's outcome classes:

- **Item A (replacers): partly improved.** The hot methods are far simpler, but each class grew by 10 to 16 percent in CC, coupling and lines.
  Phase extraction makes methods readable; it does not take a class off this list.
- **Item B (modifier engine): partly improved.** Coupling per class fell by a third or more. The hot methods moved unchanged
  (`ModifyEnumAsync` CC 30, `ApplyAttributeBatchAsync` CC 25), so total complexity is the same.
- **Item C (parameter object): improved.** Moving one feature out and extracting its phases lowered both the hot method and the old class.
  This is the kind of split to repeat; the next lever in that class is `InlineMethodAsync` (CC 51, coupling 83).
- `RefactoringStructuralService` coupling rose by 6, as expected, and is back at 131 on 2026-12-25.

New top 10 on `2026-12-25_v1.csv` by the same rank sum (project filter rebuilt from the Context section): AntiPatternEngine,
MemberMoveEngine, SymbolNavigationEngine, AsyncOptimizationEngine, WorkspaceFileEditService, GitEngine, StructuralRefactoringEngine,
Libgit2GitReader, AsyncifyService, ChangeSignatureEngine. PersistentWorkspaceManager left the list (CC 587 -> 102).

## Root cause

Not traced per class. Hypothesis: accretion. Engines and services grew one tool feature at a time, and the monolith
origin of the repo (see the architecture map) left feature families in single classes.

## Why it matters

Six classes (#2, #4, #6, #7, #13, #16) are dominated by one method of CC 80-153. Those methods are where edits are
riskiest and where review and testing are hardest. High coupling in the Basic and Core classes widens rebuild and
test blast radius for the tools agents use most.

## Recommendation

Ranked by leverage. Nothing is decided.

1. For the single-giant-method classes, extract the operation into its own class and decompose it into phases;
   member clustering alone gains less.
2. Remove the single/batch duplication (#9 snippet edits, #19 declaration modifiers, #15 member removal) by making the
   single form a batch of one, before or during the split.
3. Order by tier (CLAUDE.md): Basic and Core first - #6 SignatureEditEngine, #4 MemberMoveEngine, #2
   PersistentWorkspaceManager (proposal P2 onward), #9 WorkspaceFileEditService, #12 BasicRefactoringEngine, #8
   GitEngine. Advanced (#1, #5, #7, #11, #20) last.
4. The async code across AntiPatternEngine, AsyncOptimizationEngine, AsyncAnalysisEngine, AsyncBatchEngine and
   AsyncifyService (about 12,000 lines with overlapping detectors) is better consolidated by concern than split class
   by class; Advanced tier, so low priority.

## Out of scope

Test projects and eval harnesses (excluded from the ranking). Method-level refactoring outside these 20 classes.

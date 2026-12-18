# Finding: 20 production classes are split candidates by complexity, coupling or size (code metrics 2026-12-17)

**Status:** OPEN 2026-12-17. No split is decided; each candidate needs its own plan-design pass.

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

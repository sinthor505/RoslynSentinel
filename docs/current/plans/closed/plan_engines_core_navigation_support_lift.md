# Plan: Lift navigation, resolution and shared support from Engines.Basic to Engines.Core

**Status:** IMPLEMENTED 2026-12-17. 29993fa57, 79b0be056, bfcdd649f, d20b7b56b, cf42aeec5, 46b1cdc3b. Navigation, not-found and support code now lives in Engines.Core.

**Part of:** [proposal_engines_basic_regrouping.md](../../proposals/proposal_engines_basic_regrouping.md), decision 3,
steps 2 (using-matrix review) and 3 (Core lift).

## Problem
`Engines.Basic` holds navigation, resolution and support code that several areas build on. Advanced and Services
reach into Basic for it. The namespace slice ([closed plan](plan_engines_basic_namespace_grouping.md)) put it
into `Core.*` folders; it still lives in `Engines.Basic`, with 16 types it depends on outside those folders.

## Original intent
<!-- Only the owner changes this section. Confirmed by the owner 2026-12-17. -->
- **Goal:** review which capability namespaces use which (the using matrix), then move the foundation code
  (navigation, resolution, support), with the tests that follow it, to `Engines.Core`. (Amended by the owner
  2026-12-17 with Q18.)
- **Non-goals:** no behaviour change, no exhaustive caller analysis, no separate Navigation project, no labelling of
  unlabelled types until a slice touches them. Analysis, Modernization and the `Services`/`Tools` Core slices are
  later plans.
- **Hard requirements:** every step builds green; the same tests run before and after; `Engines.Core` gets only
  foundation code; Basic and Advanced do not reference each other.
- **Aims:** fewer Advanced-to-Basic references.
- **Why:** shared code belongs in the shared layer; the matrix checks the grouping before any project is cut.
- **Parent target state:** `*.Core` is the foundation, sliced vertically; Basic keeps the edit/refactor core.

## Decision
- 2026-12-17, scope: two plans; the test-project moves are
  [plan_infrastructure_test_projects.md](plan_infrastructure_test_projects.md).
- 2026-12-17, Q2: tests of `Engines.Core` types go to a new `RoslynSentinel.Tests.Engines.Core`.
- 2026-12-17, Q18 (supersedes Q1 = leaf helpers only): `*.Core` is the foundation, sliced vertically: the
  capabilities for workspace management and simple navigation, with their engines, services and tools. Why: owner's
  definition; D-Q50's interface would pull the result types into `Core` anyway. D-Q50 clause 2 (hubs stay put) is
  dropped; clause 1 stays. `NearMissDetector` stays in Basic (used only there).
- 2026-12-17, Q18a: this plan does the engine layer only; `Services` and `Tools` slices are later roadmap phases.
- 2026-12-17, Q18b: tool-name strings move into `Engines.Core` unchanged, a temporary exception to roadmap Q46; the
  roadmap's engine-text work removes them.
- 2026-12-17, Q19: `Engines.Workspace` is renamed `Engines.Core.Workspace`, as its own project. Done by the owner in
  `8adb8a703` (project, folder, namespaces); its leftovers were fixed in `3173b8966`.
- 2026-12-17, Q17 (default): `NearMissDetector` moves to namespace `Engines.Basic.Support`.
- 2026-12-17, families (default): Navigation (3 files, 9 result types), NotFound (3 message builders), Support (6).
- 2026-12-17, Q6 (default): `NullForgivingRemover` to the SemanticReplace folder; `// TODO:` for
  `TestCategoryTaggingEngine.IsGeneratedPath`; namespace cycles recorded only.
- 2026-12-17, visibility (default): `CompilerErrorLookupHelper.WrongNameOf` and `HideName` and
  `CorrectedLineHint.CountWithinLimit` become public.
- 2026-12-17, Q20 (raised by the owner): namespace changes and file moves run as playbooks through
  `scripts/New-MoveScript.ps1`, not as calls typed by an implementer.
- 2026-12-17, Q21 (default): `CompilerErrorLookupHelperTests` and `TestProjectDetectorTests` in `RoslynSentinel.Tests`
  follow their subjects to `Tests.Engines.Core`.

- 2026-12-17, Readiness (plan-design): independent review clean at `3173b8966`.

## Using-matrix review
`using` lines per capability folder of `Engines.Basic` (2026-12-17, `3173b8966`; `Search(mode: text)` for
`using RoslynSentinel.Engines.`). A count is the number of files with that `using`. References to types in a parent
namespace need no `using`, so edges into the project root do not show.

| Folder | Uses |
| --- | --- |
| (root) | CopyAndObsolete 6, Core.Navigation 8, Core.Support 6, Data 5, DeclarationEdit 2, EditValidation 5, Extraction 3, MemberEdit 6, MemberMove 6, ProjectStructure 3, SemanticReplace 2, SignatureEdit 2, TestCategorization 3, TypeFiles 5; 1 each: Analysis, Modernization, NamedArguments, NamespaceEdit, Queries, Rename, SmallRefactors, TestRefactor |
| Analysis | Core.Support 1, MemberEdit 1, TestCategorization 1 |
| CopyAndObsolete | Core.Support 1, Extraction 1 |
| Core.Navigation | Data 1, MemberEdit 2 |
| Core.Support | Core.Navigation 1 |
| DeclarationEdit | Core.Navigation 1, Core.Support 2, MemberEdit 2 |
| Extraction | MemberEdit 1, MemberMove 1 |
| MemberEdit | Core.Navigation 1, Core.Support 1, DeclarationEdit 2 |
| MemberMove | EditValidation 2, MemberEdit 1 |
| Modernization | Core.Support 1, MemberEdit 1, SemanticReplace 1 |
| NamedArguments | TestCategorization 1 |
| NamespaceEdit | CopyAndObsolete 1 |
| ProjectStructure | Core.Support 1, Data 1, MemberEdit 1 |
| Queries | Core.Navigation 1, Data 1, MemberEdit 1, ProjectStructure 1 |
| Rename | EditValidation 1, TypeFiles 1 |
| SemanticReplace | Modernization 1 |
| SignatureEdit | Core.Support 1, EditValidation 1, MemberEdit 1, MemberMove 1, TypeFiles 2 |
| SmallRefactors | Core.Support 2, MemberEdit 2 |
| TestRefactor | CopyAndObsolete 1 |
| TypeFiles | Core.Support 1, MemberEdit 1, Rename 1, SignatureEdit 1 |

Findings: the only edges out of `Core.*` are to `Data` and `MemberEdit`, which the 16 types of Step 4 cover.
Outliers: `NullForgivingRemover` is a SemanticReplace helper; `IsGeneratedPath` is a generic utility; the `Data`
call-graph and type-hierarchy records are navigation results. Cycles: DeclarationEdit/MemberEdit,
MemberEdit/Core.Navigation, SemanticReplace/Modernization, TypeFiles/SignatureEdit, TypeFiles/Rename.

## Execution rules
Run mode: Batched (`implement-plan` default; more than 4 steps and a senior lane).
- Order: after [plan_infrastructure_test_projects.md](plan_infrastructure_test_projects.md) (ratchets are then in
  `Tests.Ratchets`).
- Namespaces change only with `ChangeNamespace`, files move only with `MoveFile`, both run as a playbook. No text
  replace, no shell moves.
- Playbook: the dispatcher writes a move file (`{name, steps:[{id, tool, args}]}`, `args` as the tool takes them,
  paths relative to the solution) from the step's file list, under `<scratch root>\movedriver\`, runs
  `scripts/New-MoveScript.ps1 -MoveFile <it> -OutFile <runner>`, then the runner with `-DryRunOnly`, then without it.
  The runner turns gated tools on, stops at the first failure (`-StartAt <id> -AllowDirty` resumes) and refuses
  uncommitted `.cs`/`.csproj`/`.slnx` changes, so each step starts from a commit. It writes through its own server:
  afterwards `LoadSolution(forceReload: true)`, then `Build`.
- A step that changes a project file or adds a project regenerates `docs/generated/architecture_projects.md`
  (`scripts/Generate-ArchitectureMap.ps1`) in the same commit. The script runs tests, so the dispatcher runs it, not
  the implementer.
- Ratchet and baseline files (`docs/known-*.txt`, ratchet allowlists, FQN strings): change path or name keys only,
  never counts or entries, except the new `LeakDetectorSetUp.cs` entry of Step 2. A count change is a RESCOPE.

| Step | Edits | Projects | Lane |
| --- | --- | --- | --- |
| 1 | none | - | dispatcher |
| 2 | 9 new or edited files | 1 new | implementer-senior |
| 3 | 3 members in 2 files | 1 | implementer |
| 4 | playbook (16 namespaces, 21 moves), hand edits in 8 or 9 files | 3 | dispatcher, then implementer-senior |
| 5 | playbook (25 test files), 1 project file | 3 | dispatcher |
| 6 | playbook (2 files), 2 ratchet files, TODO and baseline | 2 | dispatcher and implementer |
| 7 | docs | - | dispatcher |

## Steps

### Step 1 - Baseline counts
- Files: this plan.
- Depends on: none.
- Effect: text-neutral.
- Change: (dispatcher) `RunTest(scope: project, suite: full)` on `Tests.Engines.Basic`, then on
  `RoslynSentinel.Tests`; record total, passed, skipped and HEAD.
- Done when: both recorded with 0 failures.
- Defaults: any failure is a RESCOPE.
- Effort: S
- Done: 2026-12-17 at `b47714f75`, `suite: full`. `Tests.Engines.Basic` 2785 total, 2784 passed, 1 skipped.
  `RoslynSentinel.Tests` 1501 total, 1499 passed, 2 skipped. 0 failures.

### Step 2 - Empty Tests.Engines.Core project
- Files: `RoslynSentinel.Tests.Engines.Core/{RoslynSentinel.Tests.Engines.Core.csproj, AssemblyInfo.cs,
  LeakDetectorSetUp.cs}` (new), `RoslynSentinel.slnx`, `RoslynSentinel.Engines.Core.csproj`,
  `RoslynSentinel.Common/AssemblyInfo.cs`, `RoslynSentinel.Git/AssemblyInfo.cs`,
  `RoslynSentinel.Tests.Ratchets/ProcessStateWriteRatchetTests.cs`, `docs/generated/architecture_projects.md`.
- Depends on: Step 1.
- Effect: text-neutral.
- Change: copy the target framework, platforms, configurations, packages, global usings and project references of
  `RoslynSentinel.Tests.Engines.Basic.csproj` (not its `Resources\Golden` item); add references to `Engines.Core`
  and `Engines.Core.Workspace`. `AssemblyInfo.cs` keeps the parallel attribute only; `LeakDetectorSetUp.cs` is copied
  verbatim. Add `InternalsVisibleTo` for `RoslynSentinel.Tests.Engines.Core` to the `AssemblyInfo.cs` of `Common` and
  `Git` (the setup file uses their internals) and to `Engines.Core.csproj`. Add the new setup path to the
  `ProcessStateWriteRatchetTests` allowlist.
- Done when: `Build` 0 errors; dispatcher: `RunTest` on `Tests.Ratchets`, 0 failures.
- Defaults: an unused reference is kept.
- Effort: S
- Done: 29993fa5745989f71a21b8f2a6c5d0e2bdef599b

### Step 3 - Make three members public
- Files: `Engines.Basic/Core.Support/CompilerErrorLookupHelper.cs` (`WrongNameOf`, `HideName`),
  `Engines.Basic/CorrectedLineHint.cs` (`CountWithinLimit`).
- Depends on: none.
- Effect: text-neutral.
- Change: accessibility only, `internal` to `public`; add a doc summary where the member has none.
- Done when: `Build` 0 errors.
- Defaults: nothing else changes.
- Effort: S
- Done: 79b0be05667aa763e55aa2fc754384447f273e91

### Step 4 - Give the 16 dependency types their namespaces and move 21 files into Engines.Core
- Files to re-namespace (in `RoslynSentinel.Engines.Basic/`):
  - to `RoslynSentinel.Engines.Core.Navigation` (9): `Data/CallGraphNode.cs`, `Data/ReverseCallGraphNode.cs`,
    `Data/TypeHierarchyEntry.cs`, `Data/TypeHierarchyReport.cs`, `Data/VariableAccess.cs`,
    `Data/VariableLifetimeReport.cs`, `TypeLookupItems.cs`, `InterfaceCoverageResult.cs`,
    `SymbolDeclarationSnippet.cs`
  - to `RoslynSentinel.Engines.Core.NotFound` (3): `MemberNotFoundDetail.cs`,
    `MemberEdit/MemberRefactoringNotFound.cs`, `SyntaxTargetMessages.cs`
  - to `RoslynSentinel.Engines.Core.Support` (4): `ReplaceNodesResult.cs`, `CorrectedLineHint.cs`,
    `TestProjectDetector.cs`, `DeclarationEdit/AttributeTextEditBuilder.cs`
- Files to move: those 16, `Core.Navigation/{SymbolNavigationEngine, UsageTargetResolver, SnippetSymbolLocator}.cs`,
  `Core.Support/{CompilerErrorLookupHelper, RoslynFormattingHelper}.cs`, to
  `RoslynSentinel.Engines.Core/{Navigation, NotFound, Support}/` by namespace.
- Files to edit by hand: `docs/known-services-namespace-users.txt`, `docs/known-symbol-picks.txt`,
  `docs/known-build-warnings.Solution.txt`, in `Tests.Ratchets` `NewlineLiteralRatchetTests.cs`,
  `WhitespaceRatchetTests.cs`, `ErrorPolicyKindRatchetTests.cs`; `Tests.Server/OperationResultCodeSweepTests.cs`
  (including the `InterfaceCoverageResult` string at line 42); the `TestProjectDetector` TODO comment at
  `RoslynSentinel.Common/Lookup/SymbolWireResolver.cs:167`; `Engines.BuildTest.csproj` only if it needs a `<Using>`
  for `TestProjectDetector`.
- Depends on: Steps 2, 3.
- Effect: text-neutral.
- Change: one playbook run: a `ChangeNamespace(filePath, newNamespace)` step per re-namespaced file, then one
  `MoveFile` step for the 21 (`namespaceHandling: keep`, `addProjectReferences: false`,
  `addInternalsVisibleTo: true`, which adds a temporary grant for `Tests.Engines.Basic`, removed in Step 5). Then the
  hand edits. One commit, so no commit holds a folder and namespace that disagree.
- Done when: `Build` 0 errors; dispatcher: `RunTest` on `Tests.Ratchets`, 0 failures.
- Defaults: a file declaring more than one type moves whole. A compile error beyond missing `using` lines is a
  RESCOPE. A stale full name the tool reports in code or a test string is fixed; in closed docs it is left.
- Effort: M
- Done: bfcdd649fbf4a0855374a2db037b3857f65bdcd4

### Step 5 - Tests follow their subject
- Files, from `Tests.Engines.Basic/` to `Tests.Engines.Core/` (`Tests.cs` omitted), 23:
  RoslynFormattingHelperFormatSpans, RoslynFormattingHelperFormatNewRoot, RoslynFormattingHelperFormatAnnotatedText,
  InsertMemberFormatCharacterization, InsertMembersFormatCharacterization, ReplaceNodesFormatCharacterization,
  DeclarationNotFoundFactory, SnippetResolverCrossAssembly, LocalFunctionCandidate, UsageTargetSearch,
  UsageSelectorEngine, SymbolNavigationEngine, SymbolNavigationEngineGap, SnippetDeclaredNameResolution,
  SnippetNamedSymbolResolution, AmbiguousCandidateTopLevelType, CallGraphNullReturnRegression,
  VariableTraceEngine, TypeNameLookupEngine, MemberReadScenario, MemberNotFoundDetail, MemberRefactoringNotFound,
  AttributeTextEditBuilderRender.
  From `RoslynSentinel.Tests/`, 2: CompilerErrorLookupHelper, TestProjectDetector.
  Also `RoslynSentinel.Engines.Core.csproj`.
- Depends on: Step 4.
- Effect: text-neutral.
- Change: one playbook run of two `MoveFile` steps (one per source project), `namespaceHandling: update`,
  `addProjectReferences: true`, `addInternalsVisibleTo: true`. Then remove the temporary `InternalsVisibleTo` for
  `Tests.Engines.Basic` from `Engines.Core.csproj` unless a staying test needs it.
- Done when: `Build` 0 errors; dispatcher: `RunTest` on `Tests.Engines.Core`, `Tests.Engines.Basic`,
  `RoslynSentinel.Tests`, `Tests.Ratchets`, 0 failures.
- Defaults: a listed file whose main subject turns out to be a Basic engine stays and is reported.
- Effort: S
- Done: d20b7b56bc75681bbd5459eba606a4ccbe5df572. `suite: full` totals: `Tests.Engines.Core` 370,
  `Tests.Engines.Basic` 2471 (1 skipped), `RoslynSentinel.Tests` 1445 (2 skipped); sum 4286 = Step 1. 0 failures.
  All 25 listed files moved.

### Step 6 - Leftover Core.* folders, outliers, ratchets
- Files: `Engines.Basic/Core.Support/NearMissDetector.cs` to `Engines.Basic/Support/`;
  `Engines.Basic/Modernization/NullForgivingRemover.cs` to `Engines.Basic/SemanticReplace/`;
  `Tests.Ratchets/EnginesBasicNamespaceRatchetTests.cs`, `Tests.Ratchets/CommonFamilyNamespaceRatchetTests.cs`;
  `docs/known-services-namespace-users.txt` (the `NullForgivingRemover` path);
  `Engines.Basic/TestCategorization/TestCategoryTaggingEngine.cs` (TODO only); `docs/current/INBOX.md`.
- Depends on: Step 4.
- Effect: text-neutral.
- Change: one playbook run of two `MoveFile` steps with `namespaceHandling: update`. Implementer: remove
  `Core.Navigation` and `Core.Support` from `LiftFolders`; add the test
  `CoreFamilyFolders_FilesMatchTheirFolderNamespace` to `CommonFamilyNamespaceRatchetTests`, the rule of
  `FamilyFolders_FilesMatchTheirFolderNamespace` applied to `RoslynSentinel.Engines.Core`, with no exempt folders and
  no baseline. Dispatcher: the baseline path, the `// TODO:` and its `INBOX.md` line.
- Done when: `Build` 0 errors; dispatcher: `RunTest` on `Tests.Ratchets`, 0 failures.
- Defaults: if existing `Engines.Core` folders already violate the family rule, leave the new test out and add an
  `INBOX.md` line.
- Effort: S
- Done: cf42aeec5c376b8835818841475726046be753a3. `Tests.Ratchets` 126 total (1 skipped), 0 failures; the new
  `Engines.Core` family ratchet passes.

### Step 7 - Documents and verification
- Files: `docs/generated/architecture_projects.md`, `todo_markers.md` (regenerate),
  `docs/current/references/reference_architecture_map.md`,
  `docs/current/references/reference_nunit5_test_conventions.md` (layer table),
  `plan_roadmap_layering_and_project_splits.md` (add Q18 near Q46 and a later phase for the `Services` and `Tools`
  Core slices; fix the stale `RoslynFormattingHelper` line),
  `proposal_engines_report_facts_tool_layer_writes_text.md` (addendum: D-Q50 clause 2 dropped), the regrouping
  proposal (Status and Progress; decision 2(a) as amended), `CLAUDE.md` (Core definition, one line).
- Depends on: Steps 5, 6.
- Effect: text-neutral.
- Change: (dispatcher) `suite: full` per project for `Tests.Engines.Basic`, `RoslynSentinel.Tests` and
  `Tests.Engines.Core`, then `Tests.Ratchets` and `Tests.Server`.
- Done when: the three totals sum to Step 1's two totals (same skipped count); 0 failures.
- Defaults: a count difference is a RESCOPE.
- Done: `46b1cdc3b`, 2026-12-17. 2471 + 1445 + 370 = 4286 tests, 3 skipped, as in Step 1; `Tests.Ratchets` and
  `Tests.Server` 0 failures.
- Effort: S

## Test table (checklist items 8-11)
| Test | Layer | Behaviour | Fixture | Asserts | Pass criterion |
| --- | --- | --- | --- | --- | --- |
| Per-project `totalCount` comparison (no new test) | run | same tests run before and after | none | counts | sums equal Step 1 |
| `CoreFamilyFolders_FilesMatchTheirFolderNamespace` (new) | source ratchet | `Engines.Core` folders match namespaces | none | offender list | empty |
| `EnginesBasicNamespaceRatchetTests` (existing) | source ratchet | Basic folders match namespaces | none | offender list | empty |
| `LayeringRatchetTests`, `NewlineLiteralRatchetTests`, `WhitespaceRatchetTests`, `ErrorPolicyKindRatchetTests` | source ratchet | path keys match moved files | none | stale and missing keys | empty |
| `OperationResultCodeSweepTests`, `ArchitectureDocFreshnessTests` (`Tests.Server`) | reflection and doc check | FQN strings and project table | none | equality | passes |

## Probe record (2026-12-17)
- `MoveFile` dry run (`keep`) of the 21 files into `Engines.Core`: only 9 CS0122 (the three members and
  `UsageTargetResolver`), no missing types, no new project or package reference.
- `ChangeNamespace` dry run of `MemberRefactoringNotFound.cs` to `...Core.NotFound`: validated, 19 files, 126
  references.
- `MoveFile` dry runs (`update`): `NearMissDetector` with `CompilerErrorLookupHelper` to `Support/` validated; 9 test
  files into `RoslynSentinel.Tests` validated.
- Playbook run with `-DryRunOnly` (server build `8adb8a70`): all 16 `ChangeNamespace` steps and both Step 6 moves
  validated; it reported the two stale full names listed in Step 4. The 21-file move failed only on the three members
  Step 3 makes public (7 CS0122 in `EditImpactGate.cs` and `NearMissDetector.cs`).
- Not probed: the test-file moves into the new project (it does not exist); the playbook's `-DryRunOnly` pass covers
  them at run time.

## Out of scope
- Analysis and Modernization projects; member-level splits of the grab-bag engines.
- `Services.Core` and `Tools.Core` slices; rewriting tool names in engine text; the navigation engine's size
  (`SymbolNavigationEngine.cs`, 3,118 lines, moved whole).

## Risks and open decisions
- None open for the owner.

# Plan: Group Engines.Basic types into capability namespaces (no project moves)

**Status:** IMPLEMENTED 2026-12-17. `457658432`, `23470a635`, `15b64d9b0`, `f0444c3c7`, `33be54c71`, `aac553415`, `013fbf430` (Steps 1-7); 22 capability folders, solution builds with 0 errors, fast-suite counts equal the baseline (plus 1 for `Tests.Engines.Basic`), 0 failures.

**Part of:** [proposal_engines_basic_regrouping.md](../../proposals/proposal_engines_basic_regrouping.md), decision 3, step 1 (the namespace slice). Later slices (using-matrix review, Core lift, Analysis, Modernization, test projects) are separate plans.

## Problem
`RoslynSentinel.Engines.Basic` holds 366 top-level types (plus 40 nested) in 176 files: all but 17 (`...Basic.Data`) and
1 (the DI extension) in the single flat namespace `RoslynSentinel.Engines.Basic`. A reader cannot tell a type's capability
from its namespace, and the namespace-to-namespace `using` matrix that exposes outliers cannot be built while everything
is in one namespace. Evidence and per-type dispositions: the proposal (the top 50 types are 75% of LOC; the other 356
are unlabelled).

## Original intent
<!-- Only the owner changes this section. Confirmed by the owner 2026-12-16. -->
- **Goal:** group the `Engines.Basic` types into capability namespaces (and matching folders) inside the existing
  project, per the proposal's ledger Labels, so a later `using` matrix shows which types cross capabilities.
- **Non-goals:** no new project, no move between projects, no splitting of the four grab-bag types by member (they are
  parked in their dominant capability with a `// TODO:`), no test-project moves, no behaviour change.
- **Hard requirements:** every step builds green; the Basic/Advanced no-reference rule holds; tests that ran before run
  after (test-name set unchanged).
- **Aims:** namespaces are already the final ones where the target home is known, so later lifts move files and not
  namespaces again.
- **Why:** namespaces make the next slices cheap to review and reversible; the churn is mechanical and tool-driven.
- **Parent target state:** Basic keeps the edit/refactor core; navigation and support move to `Engines.Core`, Analysis
  and Modernization get their own projects (proposal decisions 2 and 3).
- **Interim:** the namespaces and folders are interim for types that later leave Basic; the Core lift, Analysis and
  Modernization slices replace them.

## Decision
- 2026-12-16 Intake: the Original intent above is confirmed by the owner.
- 2026-12-16 Q1: types with a known target home get their final namespace now (for example
  `RoslynSentinel.Engines.Core.Navigation`), even while they still sit in the Basic project, so the later lift moves files
  and not namespaces. Why: renaming twice doubles consumer churn.
- 2026-12-16 Q2: only the 123 types in the labelled files (50 labelled plus riders in the same files) are grouped in this
  slice; the other types stay in the flat namespace and appear as the "unlabelled" row of the later `using` matrix, whose
  edges show labelling candidates. Why: quick win first; edge cases when they bite.
- 2026-12-16 Q3: final namespaces for known destinations are `RoslynSentinel.Engines.Core.Navigation`,
  `RoslynSentinel.Engines.Core.Support`, `RoslynSentinel.Engines.Analysis` and `RoslynSentinel.Engines.Modernization`
  (they follow `RoslynSentinel.Engines.<Flavor>`).
- 2026-12-16 Q4 (probe): `MoveFile(namespaceHandling: update, dryRun: true)` on the 5 member-move files reported
  "41 file(s) rewritten, 137 reference(s) updated, 36 outside the move set", `dry_run_ok`. `ChangeNamespace(dryRun: true,
  newNamespace: RoslynSentinel.Engines.Core.Navigation)` on `SymbolNavigationEngine.cs` (the widest consumer set) reported
  118 files, 317 references, `dry_run_ok`; on `SnippetSymbolLocator.cs` 10 files, 14 references. All far under the 500-file
  RESCOPE rule. `ChangeNamespace` was enabled for the session with `McpToolsetControl`; `MoveFile` is active in claude-lean.
- 2026-12-16 Q5 (probe): `ChangeNamespace` accepts an explicit namespace that differs from the folder. IDE0130 is not
  build-enforced (`.editorconfig:98` sets `dotnet_style_namespace_match_folder = true` with no severity; no
  `TreatWarningsAsErrors`; `EnforceCodeStyleInBuild` is True only in `Tests.Tools.Basic`), so no suppression is needed.
- 2026-12-16 Q6 (probe): `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Server, filter:
  FullyQualifiedName~ToolHintRatchetTests)` = 4 of 4 passed. The `INBOX.md:13` "red at HEAD" report is stale; baseline 0.
- 2026-12-16 Q7 (implementer default): a folder `X` directly under `RoslynSentinel.Engines.Basic/` gives namespace
  `RoslynSentinel.Engines.Basic.X`, except the four lift folders `Core.Navigation`, `Core.Support`, `Analysis` and
  `Modernization`, whose namespace is `RoslynSentinel.Engines.<folder>`. A lift folder is filled with `MoveFile(keep)` and
  then `ChangeNamespace(newNamespace)`, because `MoveFile(update)` would give it `...Basic.Core.Navigation`.
- 2026-12-16 Q8 (implementer default): the type-placement grouping is namespace `TypeFiles`, because the enum `Placement`
  and the record `TypePlacement` (both in `TypePlacementModels.cs`) already exist in `RoslynSentinel.Engines.Basic`
  and a namespace of the same name would collide (CS0101).
- 2026-12-16 Q9 (implementer default): grab-bags are parked by dominant capability, each with a `// TODO:` and an
  `INBOX.md` line: `BasicRefactoringEngine` in `TypeFiles`, `MsToolAugmentEngine` in `SmallRefactors`,
  `SolutionStructureEngine` in `ProjectStructure`, `DiscoveryEngine` in `Queries`. `ProjectStructureEngine.cs` is renamed
  to `SolutionStructureEngine.cs` in the same move (settles proposal open item 9; only path-keyed baselines name files,
  Recipe 4).
- 2026-12-16 Q10 (implementer default, revised after grounding): no mixed-file split in this slice. Types that share a
  file with a labelled type move with it; `TypeConsumersResult` sits in the unlabelled `TypePlacementModels.cs`, which
  stays flat. A rider that clearly belongs to another capability gets an `INBOX.md` line for the matrix review.
- 2026-12-16 Q11 (implementer default): string-literal type names and path-keyed baselines are fixed in the same commit
  as the move that breaks them (the closed `plan_common_hub_family_namespace_sweep` recipe).
- 2026-12-16 Q12 (implementer default): a folder-equals-namespace ratchet for `Engines.Basic` (Step 1), reusing the scan
  of `CommonFamilyNamespaceRatchetTests`. Why: the rule is then generated, not hand-kept (checklist item 15).
- 2026-12-16 Q13 (implementer default): one sequential step per group of capability folders, committed per step; Batched
  run mode. No pairs: every step rewrites the same shared consumer files (`Services.*`, tests, the DI extension).
- 2026-12-16 Intent requirement "test-name set unchanged" is checked as: solution `Build` 0 errors (a namespace change cannot
  rename a test or drop one without a compile error) plus equal `totalCount` per project before and after (Step 1 and
  Step 8). This is an implementation of the owner-set requirement, not a weaker one; a name listing was judged not worth
  its cost.
- 2026-12-16 Checklist item 7 (simplest version): change namespaces only with `ChangeNamespace` and no folders. Not chosen,
  because `.editorconfig:98` expects folder equals namespace and the project lifts would then also have to sort files into
  folders; the folder moves cost the same number of tool calls. The file rename in Q9 is related growth (proposal open item
  9), listed here and not asked; it is covered by `Build` and the path-keyed ratchets.
- 2026-12-16 Readiness (plan-design): independent review (explore-tier2, sonnet), two rounds; round 1 findings all fixed in
  the plan, round 2 marked them fixed and raised five small points, all fixed or accepted in the plan text (not re-reviewed
  a third time). HEAD `8a177ff67`.
- 2026-12-16 Folder names for the labelled files (the ledger Label, then Q7-Q9): `ChangeNamespaceEngine` goes to
  `NamespaceEdit` (a folder named `Namespace` would read as a keyword-like segment), `TestCategoryTaggingEngine` to
  `TestCategorization`, `DocTrailerEngine` to `Docs`. Tentative proposal calls (`NamedArgumentsEngine`,
  `FixtureFieldIntroducer`, `CallBindingCheck`, `EditImpactAnalyzer`, `RenameLifter`, `NullForgivingRemover`,
  `CompilerErrorLookupHelper`, `NearMissDetector`) go where the proposal table puts them and are revisited in the
  later matrix review, not here.

- 2026-12-17 Run (owner): Steps 2-7 are run from the main session with `scripts/New-MoveScript.ps1` instead of one
  `implementer-senior` per step; one commit per step stays. Owner away: decisions are deferred. Baseline re-pinned to
  `5a0568072`.

## Execution rules
Run mode: Batched - 22 folder moves in 7 sequential steps that need supervision for commits and baseline fixes.

**Overlap.** No open plan moves `Engines.Basic` files (grounding 2026-12-16). Peer sessions at planning time: one
"Roadmap layering tool boundary design" (busy, touches docs), one idle. At planning time `Git status` is clean under
`Engines.Basic` and its consumers. Each step starts with `Git(status)`: a file the step will rewrite that is dirty from
another session is a `BLOCKED` report, never an overwrite. Baseline pin: HEAD `8a177ff67` (tests green for the named
ratchets as probed); each step's commit is the next baseline.

**Recipe (every step 2-7).** Items 1-4 are the implementer's; items 5-6 are the dispatcher's (implementers never run
tests; the dispatcher runs and commits). For each target folder of the step:
1. `Git(status)` clean for the files to be rewritten.
2. Tool calls. `MoveFile` takes `moves: [{sourcePath, destinationPath}, ...]` (up to 200), `namespaceHandling` and
   `dryRun`. Basic folder `X`: `MoveFile(namespaceHandling: update, dryRun: true)` with each source file moved to
   `RoslynSentinel.Engines.Basic/X/<File>.cs`, then the same call with `dryRun: false`. Lift folder: first
   `McpToolsetControl(names: ["ChangeNamespace"], enabled: true)` (the tool is gated and the enablement can lapse on a
   server restart; re-enable if the call is refused as inactive), then `MoveFile(namespaceHandling: keep)` into
   `RoslynSentinel.Engines.Basic/<folder>/`, then `ChangeNamespace(filePath: <folder path>, newNamespace:
   RoslynSentinel.Engines.<folder>, dryRun: true)`, then `dryRun: false`. A dry run reporting more than 500 files is a
   RESCOPE. One namespace per call. Only dry runs were probed; the first real call of a step is checked with `Build`
   before the next folder starts.
3. `Build` (solution) 0 errors. `Engines.BuildTest` gets its simple names from a csproj global using
   (`RoslynSentinel.Engines.BuildTest/RoslynSentinel.Engines.BuildTest.csproj:25`): when it fails to compile for a moved
   type, add `<Using Include="<new namespace>" />` there at once (not counted as a hand fix; the "more than 5" check below is made
   after that entry is added; `Tests.Integration.csproj:30`
   is stale, not in `RoslynSentinel.slnx`, and is left alone). Any other compile error the tools left is fixed by hand with
   `Member`/`ReplaceSnippet` and noted in the step report; more than 5 such errors is a RESCOPE.
4. Strings and paths. Stale names: `MoveFile(update)` and `ChangeNamespace` report the comments, strings and non-source
   files that still spell an old qualified name (`residualMentions`, on dry runs too; nothing is rewritten), so no name
   search is needed. Update each entry the report shows as stale; the known sites are the FQN lists in
   `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs:40-63`. A partially qualified name that still reads
   correctly is left. Bare type names do not change with a namespace. Paths are not covered by the report: search each
   moved file's bare name (case-insensitive, `/` and `\` forms)
   in `docs/known-*.txt`, the `.cs` ratchets under `RoslynSentinel.Tests*` and `docs/current`, and fix path-keyed entries to
   the new path (the baselines that matter are
   `docs/known-services-namespace-users.txt` and `docs/known-symbol-picks.txt`, which the named ratchets check).
   `docs/known-build-warnings.*.txt` entries carry backslash paths and line numbers: update the path, and the line from the
   `Build` output if the warning moved.
5. (Dispatcher) Run the ratchets, one `RunTest` at a time: `Tests.Engines.Basic` filter
   `FullyQualifiedName~LayeringRatchetTests|FullyQualifiedName~FirstMatchRatchetTests|FullyQualifiedName~NewlineLiteralRatchetTests|FullyQualifiedName~PathComparisonRatchetTests|FullyQualifiedName~WhitespaceRatchetTests|FullyQualifiedName~ErrorPolicyKindRatchetTests|FullyQualifiedName~EnginesBasicNamespaceRatchetTests`;
   `Tests.Server` filter `FullyQualifiedName~OperationResultCodeSweepTests|FullyQualifiedName~ToolHintRatchetTests`;
   `Tests.Tools.Basic.BuildRunTest` filter `FullyQualifiedName~BuildIsolationTests`. A failure that names a stale baseline path
   or key is fixed by editing the baseline (back to the implementer); any other failure is reported, not fixed around.
6. (Dispatcher) Commit with `Git` scope `listed`, an explicit file list, the `Plan: engines_basic_namespace_grouping`
   trailer and the `Co-Authored-By` trailer.

Rules for all steps: the "Files" lists name the moved files; in every step 2-7 the tools also rewrite consumer files
(measured counts above), and `RoslynSentinel.Engines.BuildTest/RoslynSentinel.Engines.BuildTest.csproj` and the
baselines of Recipe 4 may be edited; ASCII only; no behaviour change; a new `// TODO:` gets an `INBOX.md` line; never delete a tracked
file with a shell command (`MoveFile` only); a `Search` of a file for `TODO` before editing it.

**Sizing (plan-writer section 3; `.claude/implementer-tiers.json`, sweep tier 3 = 2 operations, 25 files, 100 call
sites, 3 projects).** Every namespace step rewrites far more files and projects than the sweep tier allows (measured:
41 files for 5 moved files; 118 for the widest type), so Steps 2-7 are `implementer-senior`, one operation family per step.

| Step | Moved files | Rewritten files (measured or est.) | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 ratchet and baseline | 0 | 3 | 1 | test-writer |
| 2 singleton folders | 5 | est. 30 | 3-5 | implementer-senior |
| 3 edit folders | 14 | est. 120 (member-move alone 41) | 8-10 | implementer-senior |
| 4 replace/extract/copy/validate/rename | 15 | est. 100 | 6-8 | implementer-senior |
| 5 grab-bag parking | 6 | est. 100 | 8-10 | implementer-senior |
| 6 Core.Support, Modernization, Analysis | 7 | est. 60 | 5-8 | implementer-senior |
| 7 Core.Navigation | 3 | 118 (measured for `SymbolNavigationEngine`) | 10+ | implementer-senior |
| 8 verification and docs | 0 | docs | 0 | main session |

## Steps

### Step 1 - Folder-equals-namespace ratchet and baseline counts
- Files: `RoslynSentinel.Tests.Engines.Basic/CommonFamilyNamespaceRatchetTests.cs` (extract its private static
  `NamespaceByFile()` scan at `:80`, which is fixed to `CommonFolder` and reads the first `namespace X;` per file, into a
  shared helper), `RoslynSentinel.Tests.Engines.Basic/NamespaceDeclarationScan.cs` (new, internal static helper),
  `RoslynSentinel.Tests.Engines.Basic/EnginesBasicNamespaceRatchetTests.cs` (new), and this plan (the Progress note).
- Depends on: none.
- Effect: text-neutral (a test and a test-helper extraction).
- Change:
  - First, before any edit, with HEAD unchanged since this plan's commit (otherwise re-pin): the dispatcher runs `RunTest`
    (fast suite, `scope: project`, one project at a time; six runs, the nightly-sized projects are not included) for
    `Tests.Engines.Basic`, `Tests.Tools.Basic`, `Tests.Services.Basic`, `Tests.Server`, `Tests.Tools.Basic.BuildRunTest` and
    `Tests` and writes each `totalCount` into the Progress note below (counts taken before this step adds its test).
  - Extract the helper as `NamespaceDeclarationScan.ByFile(string repoRoot, string projectFolder)` returning the same
    path-to-first-namespace map the old method built (same regex, same results for `RoslynSentinel.Common`);
    `CommonFamilyNamespaceRatchetTests` calls it with `CommonFolder` and its results are unchanged.
  - New test `EnginesBasicNamespaceRatchetTests.CapabilityFolders_FilesMatchTheirFolderNamespace`: for every `.cs` file under
    a direct subfolder of `RoslynSentinel.Engines.Basic/`, the declared namespace must equal
    `RoslynSentinel.Engines.<folder>` when `<folder>` is in the constant `LiftFolders` = `Core.Navigation`, `Core.Support`,
    `Analysis`, `Modernization`; otherwise `RoslynSentinel.Engines.Basic.<folder>`. Offenders are collected as a list of
    `path declares X, expected Y` and the test asserts the list is empty. Root-level files are not checked. The existing
    `Data/` folder satisfies the rule today.
  - A `.cs` file in such a folder for which the helper returns no namespace is also an offender (`path declares no
    file-scoped namespace`), decided in the new test, not in the helper.
- Done when: `Build` 0 errors; the Progress note below holds six counts; `RunTest` `Tests.Engines.Basic` filter
  `FullyQualifiedName~CommonFamilyNamespaceRatchetTests|FullyQualifiedName~EnginesBasicNamespaceRatchetTests` passes.
- Defaults: the helper keeps the existing regex for `namespace X;` (file-scoped; the repo has no block-scoped
  namespaces in `Engines.Basic`).
- Effort: S

### Step 2 - Singleton folders: Docs, TestCategorization, TestRefactor, NamedArguments, NamespaceEdit
- Files: possibly `RoslynSentinel.Engines.BuildTest/RoslynSentinel.Engines.BuildTest.csproj` (a `<Using>` entry, Recipe 3);
  moved `DocTrailerEngine.cs` to `Docs/`, `TestCategoryTaggingEngine.cs` to `TestCategorization/`,
  `FixtureFieldIntroducer.cs` to `TestRefactor/`, `NamedArgumentsEngine.cs` to `NamedArguments/`,
  `ChangeNamespaceEngine.cs` to `NamespaceEdit/` (all under `RoslynSentinel.Engines.Basic/`); consumer rewrites by the tool.
- Depends on: Step 1.
- Effect: text-neutral (namespaces and paths only).
- Change: run the Recipe once per folder (five folders, five `MoveFile(update)` calls). Types sharing a file move along.
- Done when: `Build` 0 errors; the Recipe step 5 test runs pass; `EnginesBasicNamespaceRatchetTests` lists no offender; commit made.
- Defaults: `TestCategoryTaggingModels.cs` stays flat; a folder name that collides with an existing type (checked with
  `Search(mode: symbol)` per name) is a RESCOPE, not a rename.
- Effort: M

### Step 3 - Edit folders: MemberMove, SignatureEdit, MemberEdit, DeclarationEdit
- Files (moved, under `RoslynSentinel.Engines.Basic/`): `MemberMove/` = `MemberMoveEngine.cs`, `MovePositionMap.cs`,
  `MoveMemberTextEdits.cs`, `MoveMemberCallBindingCheck.cs`, `MoveSetEdgeAnalyzer.cs`; `SignatureEdit/` = `SignatureEditEngine.cs`,
  `ChangeSignatureWrapper.cs`; `MemberEdit/` = `MemberEditEngine.cs`, `MemberRefactoringNotFound.cs`, `MemberSelection.cs`,
  `MemberSnippetParser.cs`; `DeclarationEdit/` = `DeclarationModifierEngine.cs`, `AttributeTextEditBuilder.cs`,
  `StructuralRefinementEngine.cs`.
- Depends on: Step 2.
- Effect: text-neutral.
- Change: the Recipe once per folder (four `MoveFile(update)` calls). Probe reference: the `MemberMove` dry run reported 41
  files and 137 references rewritten (2026-12-16). Also fix `ErrorPolicyKindRatchetTests.cs:29` (`FactoryFile` names the
  `MemberRefactoringNotFound.cs` path).
- Done when: `Build` 0 errors; Recipe step 5 tests pass; ratchet reports no offender; commit made.
- Defaults: a `Services.*` consumer left with a redundant own-namespace `using` is left as is (known tool defect,
  `TODO.md:82`); more than 5 hand-fixed compile errors is a RESCOPE.
- Effort: M

### Step 4 - SemanticReplace, Extraction, CopyAndObsolete, EditValidation, Rename
- Files (moved): `SemanticReplace/` = `SemanticReplaceEngine.cs`, `InvocationReplacer.cs`, `ConstructionReplacer.cs`;
  `Extraction/` = `MemberExtractionEngine.cs`, `ExtractionSolutionOps.cs`; `CopyAndObsolete/` =
  `CopyAndObsoleteCallerRewrite.cs`, `CopyAndObsoleteEdits.cs`, `CopyAndObsoleteMigration.cs`, `ForwarderCleanup.cs`,
  `ForwarderShapeReader.cs`; `EditValidation/` = `EditImpactAnalyzer.cs`, `EditImpactSymbolDiff.cs`, `CallBindingCheck.cs`;
  `Rename/` = `RenameLifter.cs`, `ResidualMentionScanner.cs`.
- Depends on: Step 3.
- Effect: text-neutral.
- Change: the Recipe once per folder (five `MoveFile(update)` calls). The grounding found
  `CopyAndObsoleteCallerRewriteResult.cs` (type `CallerRewriteResult`, shared by ChangeNamespace and CopyAndObsolete) in the
  root; it stays flat (Q10).
- Done when: as Step 3.
- Defaults: the sixth CopyAndObsolete type named in the proposal is not searched for here; a type found by the build or the
  matrix later joins the folder in its own slice.
- Effort: M

### Step 5 - Grab-bag parking: TypeFiles, SmallRefactors, ProjectStructure, Queries
- Files (moved): `TypeFiles/` = `NestedTypeReferenceLifter.cs`, `BasicRefactoringEngine.cs`; `SmallRefactors/` =
  `SemanticRefactoringEngine.cs`, `MsToolAugmentEngine.cs`; `ProjectStructure/` = `ProjectStructureEngine.cs` renamed to
  `SolutionStructureEngine.cs` (one `MoveFile` pair with a new file name); `Queries/` = `DiscoveryEngine.cs`. Four
  `// TODO:` lines (one per grab-bag class, via `Member`/`ReplaceSnippet`; `Search` each file for `TODO` first) and four
  `docs/current/INBOX.md` lines (format in its header).
- Depends on: Step 4.
- Effect: text-neutral. The four parked classes are over 1500 lines (`BasicRefactoringEngine` 1986, `MsToolAugmentEngine`
  1890, `SolutionStructureEngine` 1877); only the namespace line, usings and one `// TODO:` change.
- Change: the Recipe once per folder (four calls). TODO texts: `BasicRefactoringEngine`: `// TODO: grab-bag, rename and extraction members
  belong in Rename/Extraction (proposal_engines_basic_regrouping.md)`; `MsToolAugmentEngine`: `// TODO: grab-bag,
  SwitchToPattern/StringFormatToInterpolated/ForeachToLinq belong in Modernization`; `SolutionStructureEngine`: `// TODO:
  grab-bag, analysis members belong in Analysis, ConvertToBackgroundService in Modernization`; `DiscoveryEngine`: `// TODO:
  grab-bag, Find*Sites belong in Analysis, FindBestInsertionPoint in Core`.
- Done when: as Step 3; `Search(mode: text, query: "grab-bag")` finds exactly four TODO lines in `RoslynSentinel.Engines.Basic`.
- Defaults: the namespace `TypeFiles` must not collide with a type (`Search(mode: symbol)`); if it does, use `TypeFileMoves`
  and say so in the report.
- Effort: M

### Step 6 - Lift folders: Core.Support, Modernization, Analysis
- Files (moved): `Core.Support/` = `RoslynFormattingHelper.cs`, `CompilerErrorLookupHelper.cs`, `NearMissDetector.cs`;
  `Modernization/` = `SyntaxUpgradeEngine.cs`, `NullForgivingRemover.cs`; `Analysis/` = `ThreadSafetyEngine.cs`,
  `TypeConsumersEngine.cs`; all under `RoslynSentinel.Engines.Basic/`. Possibly `RoslynSentinel.Engines.BuildTest/RoslynSentinel.Engines.BuildTest.csproj:25`
  (`<Using Include=...>`).
- Depends on: Step 5.
- Effect: text-neutral.
- Change: the Recipe lift-folder form per folder: `MoveFile(keep)` then `ChangeNamespace(newNamespace: RoslynSentinel.Engines.Core.Support`
  / `RoslynSentinel.Engines.Modernization` / `RoslynSentinel.Engines.Analysis`). If `Engines.BuildTest` fails to compile for a
  missing using, add `<Using Include="<new namespace>" />` there.
- Done when: as Step 3; the ratchet's `LiftFolders` branch has found each of these three folders consistent.
- Defaults: `CompilerErrorLookupHelper` and `NearMissDetector` are tentative Core.Support calls (proposal open item 1);
  they move here and are re-judged in the matrix review. `ChangeNamespace` was probed only for `Core.Navigation`; if its
  first real call here is refused or leaves more than 5 errors, that is a RESCOPE.
- Effort: M

### Step 7 - Lift folder Core.Navigation
- Files (moved): `Core.Navigation/` = `SymbolNavigationEngine.cs`, `UsageTargetResolver.cs`, `SnippetSymbolLocator.cs`. The tool
  rewrites about 118 files in 10+ projects (measured on `SymbolNavigationEngine`).
- Depends on: Step 6.
- Effect: text-neutral.
- Change: first `McpToolsetControl(names: ["ChangeNamespace"], enabled: true)` (gated tool, Recipe 2); then `MoveFile(keep)` of the three files into `RoslynSentinel.Engines.Basic/Core.Navigation/`, then `ChangeNamespace(filePath:
  <folder>, newNamespace: RoslynSentinel.Engines.Core.Navigation)`. Types sharing the files move along (`UsageTarget*` records,
  `UsageTargetPurpose`). If a consumer ends up with ambiguity between `RoslynSentinel.Engines.Core.Resolution` and the new
  namespace, qualify by hand and note it (proposal open item 10 is settled later, in the Core lift).
- Done when: as Step 3.
- Defaults: more than 5 hand-fixed compile errors is a RESCOPE.
- Effort: M

### Step 8 - Verification and documents
- Files: `docs/current/proposals/proposal_engines_basic_regrouping.md`, `docs/current/INBOX.md`, `docs/current/TODO.md`,
  this plan.
- Depends on: Step 7.
- Effect: text-neutral.
- Change: (dispatcher) run the fast suite one project at a time for the six projects of the Progress note and compare each
  `totalCount` with the Step 1 baseline (Step 1's new test adds 1 to `Tests.Engines.Basic`; expected there = baseline + 1)
  and failures (0); then update the proposal Status line (namespace slice done), mark its open item 9 settled (file renamed)
  and note item 10 still open; add `INBOX.md` lines for riders found in other capabilities and for the stale roadmap line
  (`plan_roadmap_layering_and_project_splits.md:11` puts `RoslynFormattingHelper` into `Engines.Basic`; another session
  holds that file); set this plan to IMPLEMENTED and move it to `closed/` per its doc lifecycle; add the follow-up line for the
  `using`-matrix slice to `TODO.md`. The parent is a proposal, which has no Progress table; the layering roadmap
  (`plan_roadmap_layering_and_project_splits.md`) is not edited.
- Done when: the six test projects pass with counts equal to the baseline (plus 1 for `Tests.Engines.Basic`); `Build` 0 errors.
- Defaults: a count difference is a RESCOPE (a namespace change must not change test discovery).
- Effort: S

### Progress note: baseline test counts (the dispatcher fills these in Step 1, before any edit)
`Tests.Engines.Basic` = 3715, `Tests.Tools.Basic` = 1846, `Tests.Services.Basic` = 404, `Tests.Server` = 1514,
`Tests.Tools.Basic.BuildRunTest` = 18, `Tests` = 1429 (fast suite, `totalCount`; taken 2026-12-17 at `5a0568072`, 0 failures).

## Test table (checklist items 8-11)
| Test | Layer | Behaviour | Fixture | Asserts | Pass criterion |
| --- | --- | --- | --- | --- | --- |
| `EnginesBasicNamespaceRatchetTests.CapabilityFolders_FilesMatchTheirFolderNamespace` (new, Step 1) | source ratchet over the engine project | every file in a capability folder declares the namespace its folder (or `LiftFolders` entry) gives | none; reads `.cs` files via `RepoRootLocator` | list of offenders (path, declared, expected) | list empty |
| `CommonFamilyNamespaceRatchetTests.FamilyFolders_FilesMatchTheirFolderNamespace` (existing) | source ratchet | unchanged after the helper extraction | none | offenders list | empty |
| `LayeringRatchetTests`, `FirstMatchRatchetTests`, `NewlineLiteralRatchetTests`, `PathComparisonRatchetTests`, `WhitespaceRatchetTests`, `ErrorPolicyKindRatchetTests` (existing) | source ratchets | path-keyed baselines still match after each move | none | stale and missing key lists | empty |
| `OperationResultCodeSweepTests`, `ToolHintRatchetTests` (existing, `Tests.Server`), `BuildIsolationTests` (existing, `BuildRunTest`) | reflection and text ratchets | string FQN lists still match | none | stale and missing entries | empty |
Heavy fixtures and out-of-process work: none added. Every behaviour in the Decision log that is a rule (Q7, Q12) maps to the new
ratchet; Q8-Q11 are covered by `Build` and the existing ratchets.

## Out of scope
- New projects, project-reference or solution changes; csproj edits other than a `<Using>` entry in `Engines.BuildTest.csproj`.
- Member-level splits of the four grab-bag classes (the later Analysis and Modernization slices).
- Labelling the other (flat) types; the `using` matrix slice generates the candidates.
- Moving tests (they move with their subject in the later slices); the infrastructure-test track.
- Settling the tentative calls, `Core.Navigation` versus `Core.Resolution` naming, and the DTO namespaces of
  `proposal_dto_ownership_role_lineage` (Phase 3); the names here are meant to be reused there.

## Risks and open decisions
- None open for the owner. Implementer-level risks, each a RESCOPE trigger: a dry run over 500 files; more than 5 hand-fixed
  compile errors after a tool call; a namespace or folder name colliding with a type found at run time; a test-count difference.
- Known tool defects accepted: `ChangeNamespace` has no compile rounds; `MoveType` is not used. Stale qualified names are
  reported since `2f60b8c2e` (Recipe step 4).
- `RoslynFormattingHelper` has 16 `Engines.Advanced` consumers; noted, not fixed here.
- Low-likelihood edge: a moved file in `RoslynSentinel.Engines.Core.*` silently rebinds a simple name to a same-named type in
  the enclosing `RoslynSentinel.Engines.Core` namespace (only `LinkedDocuments` is declared there). The `Build` gate catches
  a changed meaning only if it stops compiling; accepted, fixed if it bites.
- `INBOX.md:13` is stale (probe Q6).

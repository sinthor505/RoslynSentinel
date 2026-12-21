# Regroup Engines.Basic and Tests.Engines.Basic by capability

**Status:** APPROVED 2026-12-17 for decision 3 steps 2 and 3 and decision 4. Decision 4 IMPLEMENTED 2026-12-17 ([test projects](../plans/closed/plan_infrastructure_test_projects.md)). Decision 3 steps 2 and 3 IMPLEMENTED 2026-12-17 ([Core lift](../plans/closed/plan_engines_core_navigation_support_lift.md); commits bfcdd649f, d20b7b56b, cf42aeec5). Decision 3, step 4: first slice IMPLEMENTED 2026-12-19 [plan](../plans/closed/plan_engines_analysis_modernization_projects.md) (its Decision log supersedes decision 2c). Second slice (mixed test files): IMPLEMENTED 2026-12-19 [plan](../plans/closed/plan_engines_mixed_test_files_organization.md). The rest stays PROPOSED 2026-12-16. Namespace slice (decision 3, step 1): IMPLEMENTED 2026-12-17, see [plans/closed/plan_engines_basic_namespace_grouping.md](../plans/closed/plan_engines_basic_namespace_grouping.md). Decisions below are owner-made (2026-12-16); the tentative type calls, the 356 unlabelled types and the noisy test-to-subject mapping are open and not yet reviewed against code.

## Progress

| Item | State | Effort |
| --- | --- | --- |
| Engines.Basic regrouping, namespace slice (decision 3, step 1): [plan](../plans/closed/plan_engines_basic_namespace_grouping.md) | done 2026-12-17 | L |
| Engines.Basic regrouping, using-matrix review (decision 3, step 2): table in the [Core lift plan](../plans/closed/plan_engines_core_navigation_support_lift.md) | done 2026-12-17 | S |
| Engines.Basic regrouping, lift Core.Navigation and Core.Support to `Engines.Core` (decision 3, step 3): [plan](../plans/closed/plan_engines_core_navigation_support_lift.md) | done 2026-12-17 (bfcdd649f, d20b7b56b, cf42aeec5) | M |
| Engines.Basic regrouping, Analysis and Modernization projects, first slice (decision 3, step 4): [plan](../plans/closed/plan_engines_analysis_modernization_projects.md) | done 2026-12-19 (415ddb612..7f20e24bb) | L |
| Engines.Basic regrouping, organize the related mixed test files (second slice): [plan](../plans/closed/plan_engines_mixed_test_files_organization.md) | done 2026-12-19 (2ffdf8dd4..5a37eb131) | M |
| Engines.Basic regrouping, later moves: impact analyzer, flow methods, Augment conversions, Architecture, Safety, CodeQuality | open, not planned | DS |
| Engines.Basic regrouping, infrastructure tests to `Tests.Common` and `Tests.Ratchets` (decision 4): [plan](../plans/closed/plan_infrastructure_test_projects.md) | done 2026-12-17 | M |

## Motivation

`RoslynSentinel.Engines.Basic` is the original monolith's engine layer plus coarse splits. It holds unrelated
capabilities side by side, and its tests sit in an equally mixed project.

Measured on 2026-12-16 from a Visual Studio Code Metrics export (`2026-12-16_basic.csv`):

| Measure | Engines.Basic | Tests.Engines.Basic |
| --- | --- | --- |
| LOC | 56,043 | 71,083 |
| Types / files | 406 types | 307 files |
| Namespaces | 388 types in the single flat `RoslynSentinel.Engines.Basic`, 17 in `...Basic.Data`, 1 in `Microsoft.Extensions.DependencyInjection` | one namespace |

Concrete example of the mix: `RoslynSentinel.Engines.Basic/ProjectStructureEngine.cs:19` declares
`SolutionStructureEngine` (file and type name differ). Its 33 members (outline, 1,896 lines) combine project
scaffolding (`CreateProjectAsync` :1778, `SplitProjectByFolderAsync` :1879), signature printing
(`GetMemberSignature` :545), a syntax-upgrade style transform (`ConvertToBackgroundServiceAsync` :562) and a
family of read-only analyses (`FindStructuralSmellsAsync` :131, `FindCircularDependenciesAsync` :630,
`DetectLayerViolationsAsync` :1074, `CheckTargetFrameworkConsistencyAsync` :1621, `GetPublicApiSurfaceAsync` :396,
`DetectBreakingChangesAsync` :473).

Consequences: a reader cannot tell from the namespace which capability a type belongs to; code several areas use
(navigation, resolution, formatting helpers) lives in a project that Advanced and Services reach into
("Advanced still sees `Engines.Basic`: add no new use", CLAUDE.md layering rule); and 91 test files
(15,220 LOC) in `Tests.Engines.Basic` reference no `Engines.Basic` type at all, so they sit in the wrong project.

### Method (and its limits)

A cheap names-and-metrics overview, deliberately not an exhaustive caller analysis (decision 1 below).
- Per-type ledger: the Code Metrics CSV (LOC, cyclomatic complexity, coupling, maintainability index, member
  names) plus a name-based text scan that adds the declaring file, access, and **consumer counts as file counts
  per project** (e.g. `Services.Basic:10`). There is no call graph; a consumer count is "files in project X that
  mention the type name".
- The top 50 types by LOC (42,289 of 56,043 LOC, 75%) were given a Label, Disposition and Note by hand from names,
  member lists and consumers. The other 356 types are blank.
- Per-test-file ledger: LOC, members, the Engines.Basic type name mentioned most (`TopSubjects`) and the subject's
  disposition. Name-based and noisy (see Open questions).
- The scripts (`make-type-ledger.ps1`, `add-file-and-consumers.ps1`, `fill-top50.ps1`, `test-ledger.ps1`,
  `infra-tests.ps1`) and the CSVs (`engines-basic-ledger-filled.csv`, `tests-engines-basic-ledger.csv`) live in
  the scratch directory (`RoslynSentinel-ScratchDir\CodeMetrics`), not in the repo. This doc embeds the condensed
  results because the scratch files are not durable.

## Proposal

### Decisions (owner-made)

1. **Heuristic.** What is "basic / always needed" is judged by the `claude-lean` toolset
   (`RoslynSentinel.Common/ToolSurface/Shipped/claude-lean.json`). Unclear cases wait; edge cases are handled when
   they bite.
2. **Target homes.**
   - (a) **Navigation, resolution and shared support** go into their own namespaces inside `Engines.Core`:
     `Navigation` and `Support`. Namespaces only for now; a separate project is possible later.
     Amended 2026-12-17 (owner): `*.Core` is the foundation, sliced vertically (workspace management and simple
     navigation), so the code moves into the `Engines.Core` project, with a `NotFound` namespace beside the two.
     As built: `NearMissDetector` stays in `Engines.Basic` (namespace `Support`, used only there) and
     `NullForgivingRemover` sits in the `SemanticReplace` folder; the `Services` and `Tools` Core slices are roadmap
     Phase 5.5.
   - (b) **Analysis** = diagnostic and smell-finding code used to investigate specific concerns. New project,
     later.
   - (c) **Modernization** = syntax-upgrade style transforms (`SyntaxUpgradeEngine`, `ConvertToBackgroundService`,
     switch-to-pattern, string-format-to-interpolated, foreach-to-LINQ; `NullForgivingRemover` tentative). The
     separate project is held until the long tail shows more than a handful of members.
   - (d) **Edit / refactor core** stays in `Engines.Basic`.
   - (e) **`DocTrailerEngine` is docs**, left for the docs-engine line of work (see Open questions for what that
     refers to now).
3. **Sequence: namespace-first**, each step a separate slice:
   1. Inside `Engines.Basic`, group types into namespaces/folders per the ledger Labels. Grab-bags are parked in
      their dominant capability with a `// TODO:`.
   2. Review a namespace-to-namespace "using" matrix to expose outliers (types whose consumers or dependencies
      cross capabilities unexpectedly).
   3. Lift `Core.Navigation` and `Core.Support` to `Engines.Core`.
   4. Lift Analysis, then Modernization, to their own projects as separate later slices.
   - **Tests move with their production subject inside each slice** (a test follows its subject).
4. **Infrastructure tests** (separate track, no production dependency; see the Tests section).

### Target map (summary of the top-50 dispositions)

| Disposition | Types | LOC | Members |
| --- | --- | --- | --- |
| Basic (stays; capability folders below) | 34 | 24,349 | see table |
| SPLIT (grab-bags) | 4 | 6,755 | BasicRefactoringEngine, SolutionStructureEngine, MsToolAugmentEngine, DiscoveryEngine |
| Core.Navigation | 3 | 4,796 | SymbolNavigationEngine, UsageTargetResolver, SnippetSymbolLocator |
| Core.Support | 3 | 2,257 | RoslynFormattingHelper, CompilerErrorLookupHelper (tentative), NearMissDetector (tentative) |
| Modernization | 2 | 1,229 | SyntaxUpgradeEngine, NullForgivingRemover (tentative) |
| Analysis | 2 | 1,039 | ThreadSafetyEngine, TypeConsumersEngine |
| Other | 1 | 1,000 | TestCategoryTaggingEngine (TBD) |
| Other.Docs | 1 | 864 | DocTrailerEngine |
| **Total** | **50** | **42,289** | |

Capability folders inside `Engines.Basic` (Labels from the ledger): member-move, signature-edit, member-edit,
declaration-edit, semantic-replace, extraction, copy-and-obsolete, edit-validation, rename, type-placement,
namespace, small-refactors, project-structure (from the `SolutionStructureEngine` split), plus the tentative
named-arguments and test-refactor.

Rules applied in the table:
- **Helpers follow their parent engine** ("Basic (follows X)"): `MovePositionMap`, `MoveMemberTextEdits`,
  `MoveMemberCallBindingCheck`, `MoveSetEdgeAnalyzer`, `CallBindingCheck` follow `MemberMoveEngine`;
  `ChangeSignatureWrapper` follows `SignatureEditEngine`; `MemberSnippetParser`, `MemberSelection`,
  `MemberRefactoringNotFound` follow `MemberEditEngine`; `AttributeTextEditBuilder` follows
  `DeclarationModifierEngine`; `InvocationReplacer`, `ConstructionReplacer` follow `SemanticReplaceEngine`;
  `ExtractionSolutionOps` follows `MemberExtractionEngine`; `EditImpactSymbolDiff` follows `EditImpactAnalyzer`;
  `ResidualMentionScanner` and `NestedTypeReferenceLifter` follow `BasicRefactoringEngine` (rename and
  type-placement members respectively).
- **CopyAndObsolete group:** `CopyAndObsoleteCallerRewrite`, `CopyAndObsoleteEdits`, `CopyAndObsoleteMigration`,
  `ForwarderCleanup`, `ForwarderShapeReader` (five of the six types the ledger note counts) go into one folder;
  the sixth is not in the top 50 and is found when the folder is built (open).
- **Grab-bags:** split by member; the ledger notes are reproduced verbatim in the table. Parked in their dominant
  capability with a `// TODO:` until each member group is moved.

### Top-50 production dispositions

Source: `engines-basic-ledger-filled.csv`, sorted by LOC. "Basic" means stays in `Engines.Basic` under the Label's
folder. Notes are the ledger Note column; consumer detail is in the CSV only (scratch).

| Type | LOC | Label | Disposition | Note |
| --- | --- | --- | --- | --- |
| SymbolNavigationEngine | 2922 | navigation | Core.Navigation | widest consumers (Core, Advanced, Services, Tools); own namespace in Engines.Core |
| MemberMoveEngine | 2838 | member-move | Basic | keep |
| SignatureEditEngine | 2499 | signature-edit | Basic | keep |
| BasicRefactoringEngine | 1986 | grab-bag | SPLIT | MoveAllTypesToFiles*, MoveTypeToFile, LiftNestedTypeReferences -> type-placement (Basic); ExtractInterface/Constant/LocalVariable -> extraction (Basic); RenameSymbol, FindResidualMentions -> rename (Basic); ConvertIndexerToMethod -> small-refactors; FormatDocument -> Core.Support |
| MsToolAugmentEngine | 1890 | grab-bag | SPLIT | SwitchToPattern, StringFormatToInterpolated, ForeachToLinq -> Modernization; EncapsulateField, ExtractMethod, ExtractConstant, GenerateToString, SortUsings, FormatDocument -> Basic or Advanced refactor; consumers are Advanced/Experimental tools only |
| SolutionStructureEngine | 1877 | grab-bag | SPLIT | CreateProject, SplitProjectByFolder, FixMismatchedNamespaces, PreviewMoveFileToNamespaceFolder, GetMemberSignature -> Basic project-structure; FindStructuralSmells, FindCircularDependencies, DetectLayerViolations, CheckTargetFrameworkConsistency, GetPublicApiSurface, DetectBreakingChanges -> Analysis; ConvertToBackgroundService -> Modernization; file is ProjectStructureEngine.cs, type name differs |
| MemberEditEngine | 1741 | member-edit | Basic | keep |
| SemanticReplaceEngine | 1608 | semantic-replace | Basic | keep |
| CompilerErrorLookupHelper | 1211 | compiler-error-hints | Core.Support | TENTATIVE; 7 Services.Basic consumers; pairs with NearMissDetector |
| UsageTargetResolver | 1176 | resolution | Core.Navigation | internal; moves with SymbolNavigationEngine |
| DeclarationModifierEngine | 1141 | declaration-edit | Basic | keep |
| CopyAndObsoleteCallerRewrite | 1098 | copy-and-obsolete | Basic (CopyAndObsolete group) | group the 6 CopyAndObsolete/Forwarder types in one folder |
| DiscoveryEngine | 1002 | queries | SPLIT | FindAllThrowSites, FindObjectCreationSites, FindTodoFixmeComments, FindAttributeUsages, FindMethodsByReturnType, FindTypesByAttribute -> Analysis; GetPublicApiSurface duplicates SolutionStructureEngine; FindBestInsertionPoint -> Core; owner call on the Core-versus-Analysis line for read-only queries |
| TestCategoryTaggingEngine | 1000 | test-categorization | Other | TBD; not lean; 1 Services.Basic consumer |
| EditImpactAnalyzer | 994 | edit-validation | Basic | TENTATIVE; self-only consumers, probably write validation not investigation; verify |
| SyntaxUpgradeEngine | 910 | syntax-upgrade | Modernization | only Tools.Experimental consumes it |
| InvocationReplacer | 905 | semantic-replace | Basic (follows SemanticReplaceEngine) | internal helper |
| DocTrailerEngine | 864 | docs | Other.Docs | see the docs-engine plan; not C# analysis |
| ThreadSafetyEngine | 718 | thread-safety | Analysis | Find* detectors are Analysis; MakeMethodThreadSafe and ConvertLockToSemaphoreSlim are transforms (Modernization or Advanced); no Tools.Basic consumer |
| ExtractionSolutionOps | 702 | extraction | Basic (follows MemberExtractionEngine) | internal helper |
| SnippetSymbolLocator | 698 | resolution | Core.Navigation | used by Server.Advanced and Services.Basic |
| MovePositionMap | 615 | member-move | Basic (follows MemberMoveEngine) | internal helper |
| CopyAndObsoleteEdits | 601 | copy-and-obsolete | Basic (CopyAndObsolete group) | see CopyAndObsoleteCallerRewrite |
| MemberExtractionEngine | 600 | extraction | Basic | keep |
| RoslynFormattingHelper | 591 | formatting-util | Core.Support | 16 Engines.Advanced files use it |
| ConstructionReplacer | 561 | semantic-replace | Basic (follows SemanticReplaceEngine) | internal helper |
| RenameLifter | 550 | rename | Basic | TENTATIVE group with rename; Services.Basic:2 |
| StructuralRefinementEngine | 505 | declaration-edit | Basic | SyncTypeAndFilename, SafeDelete |
| NamedArgumentsEngine | 488 | named-arguments | Basic | TENTATIVE; own non-lean toolset; style refactor, candidate Modernization |
| MoveMemberTextEdits | 487 | member-move | Basic (follows MemberMoveEngine) | internal helper |
| FixtureFieldIntroducer | 487 | test-refactor | Basic | TENTATIVE; Tools.Basic:1 only |
| NearMissDetector | 455 | compiler-error-hints | Core.Support | TENTATIVE; see CompilerErrorLookupHelper |
| EditImpactSymbolDiff | 448 | edit-validation | Basic (follows EditImpactAnalyzer) | internal helper |
| CallBindingCheck | 445 | edit-validation | Basic (follows MemberMoveEngine) | TENTATIVE; verify who calls it |
| MoveSetEdgeAnalyzer | 434 | member-move | Basic (follows MemberMoveEngine) | cross-project move analysis; 1 Services.Basic consumer |
| ForwarderCleanup | 420 | copy-and-obsolete | Basic (CopyAndObsolete group) | see CopyAndObsoleteCallerRewrite |
| ResidualMentionScanner | 419 | rename | Basic (follows BasicRefactoringEngine) | used by FindResidualMentionsAsync |
| ChangeSignatureWrapper | 393 | signature-edit | Basic (follows SignatureEditEngine) | internal helper |
| ChangeNamespaceEngine | 386 | namespace | Basic | group with FixMismatchedNamespaces from SolutionStructureEngine |
| SemanticRefactoringEngine | 371 | small-refactors | Basic | InlineVariable, PropertyToMethods, WrapInUsing; consider merging with other small refactors |
| MemberSnippetParser | 368 | member-edit | Basic (follows MemberEditEngine) | internal helper |
| CopyAndObsoleteMigration | 360 | copy-and-obsolete | Basic (CopyAndObsolete group) | see CopyAndObsoleteCallerRewrite |
| MemberRefactoringNotFound | 336 | member-edit | Basic (follows MemberEditEngine) | not-found message builder; 17 Basic files use it |
| ForwarderShapeReader | 321 | copy-and-obsolete | Basic (CopyAndObsolete group) | see CopyAndObsoleteCallerRewrite |
| TypeConsumersEngine | 321 | type-analysis | Analysis | AnalyzeAsync, SuggestPlacementAsync; own non-lean toolset |
| NullForgivingRemover | 319 | cleanup | Modernization | TENTATIVE; internal helper |
| MemberSelection | 312 | member-edit | Basic (follows MemberEditEngine) | 1 Engines.Advanced consumer |
| AttributeTextEditBuilder | 311 | declaration-edit | Basic (follows DeclarationModifierEngine) | internal helper |
| MoveMemberCallBindingCheck | 304 | member-move | Basic (follows MemberMoveEngine) | internal helper |
| NestedTypeReferenceLifter | 301 | type-placement | Basic (follows BasicRefactoringEngine) | used by LiftNestedTypeReferences |

Not covered by any Note: the 17 types then in `RoslynSentinel.Engines.Basic.Data` (moved to
`RoslynSentinel.Engines.Core/Navigation` on 2026-12-21, a8b053011) and the DI extension type in
`Microsoft.Extensions.DependencyInjection` are not dispositioned (they are in the unlabelled 356).

### Tests

The test side has two independent tracks.

**Track 1 - tests follow their production subject.** Of the 307 files, 144 (25,633 LOC) have no mapped subject
(of which 91 are the infrastructure files below); the rest map by name: Core.Navigation 20 files / 7,730 LOC,
Basic and "follows" groups 64 files / 18,534 LOC, SPLIT 53 files / 14,000 LOC (subjects that are being
split, so they are assigned per member group when that slice runs), Core.Support 8, Modernization 6,
Analysis 8, Other/Other.Docs 4. Within each production slice the owning tests move with the subject; the
file-level mapping is re-derived at slice time from references, because the name-based mapping is noisy.

**Track 2 - infrastructure tests (decided).** 91 files, 15,220 LOC reference no `Engines.Basic` type. They leave
`Tests.Engines.Basic` for projects matching their real subject:

| Group | Files | LOC | Destination |
| --- | --- | --- | --- |
| A write pipeline, stale-read, fold, edit effects, locks, diff | 34 | 7,388 | new `Tests.Common` |
| B EOL handling | 6 | 948 | new `Tests.Common` |
| C config, options, startup settings | 15 | 2,290 | new `Tests.Common` |
| D error and result types | 10 | 807 | new `Tests.Common` |
| E ratchets (source-text scanners) and their scan helpers | 16 | 2,631 | new `Tests.Ratchets` |
| F elsewhere or staying | 10 | 1,156 | see below |

- `Tests.Common` (owner: "as recommended"; the alternatives were `Tests.Common` or `Tests.Workspace`). Subjects
  are `Common` and `Engines.Workspace`. A later `Tests.Workspace` split is possible; not decided.
- `Tests.Ratchets`: the about-12 files that scan production source text. They share `RepoSourceScan`,
  `TestSourceScan`, `SourceCountBaseline`, so these helpers move with them (see Open questions for three more
  scanner files that are not in the subject-less set).
- Group F: the four `Engines.BuildTest` tests (`TestRunEngineTrxOutputTests`, `TestRunFileStoreTests`,
  `TestRunOutcomeTests`, `TestProjectSchedulerTests`) go to the existing `Tests.Tools.Basic.BuildRunTest`.
  `LocalFunctionCandidateTests` (Engines.Core subject) and `AgentIdentityHookTransformTests` stay where they are
  for now.

Group letters E and F, and the assignment of each file to A-D, are this doc's grouping of the owner's categories
(name-based, regenerated from the ledger rows with empty `TopSubjects`); the file lists are in the appendix. A
borderline file can be reshuffled inside `Tests.Common` without re-deciding anything.

## Alternatives considered, not pursued

- **Exhaustive caller analysis first** (call graph per type, then decide). Rejected by the owner: cost far above
  value for a hobby project; the lean-toolset heuristic plus names and metrics is enough to place about 75% of
  the LOC, and unclear cases can wait.
- **Create the new projects first** (Analysis, Modernization, Core navigation as projects, then move types).
  Lost to namespace-first: it makes every grouping decision irreversible at once and forces project-reference
  and DI plumbing before the grouping is validated. Folders/namespaces are cheap to correct, and the using
  matrix (decision 3, step 2) is the check before any project is cut.
- **A separate `Engines.Navigation` project now.** Held: only three types (4,796 LOC) and the `Engines.Core`
  layering already fits them; revisit if the namespace grows.
- **Modernization as a project now.** Held until the long tail shows more than a handful of members (today: about
  six candidates, one tentative).
- **Leave tests in place and only move production.** Rejected: 91 of 307 test files would keep referencing
  nothing in the project, and the split would leave the biggest test project mislabelled.
- **Tolerate the grab-bags** (move whole engines to their dominant capability, never split by member). Not
  chosen: `SolutionStructureEngine` and `MsToolAugmentEngine` would drag Analysis and Modernization members into
  Basic. Parking with a `// TODO:` first is the compromise.

## Open questions

Not decided; none of these should be treated as settled by this doc.

1. **Tentative production calls** - verify members and callers before moving: `CompilerErrorLookupHelper`,
   `NearMissDetector` (Core.Support or stay with their consumers), `CallBindingCheck` (who calls it),
   `EditImpactAnalyzer` (write validation vs investigation; self-only consumers), `RenameLifter` (grouped with
   rename), `NamedArgumentsEngine` (style refactor, Modernization candidate, own non-lean toolset),
   `FixtureFieldIntroducer` (one Tools.Basic consumer), `NullForgivingRemover` (Modernization or Basic).
2. **DiscoveryEngine read-only queries: Core or Analysis?** First pick is Analysis (owner call still pending for
   the general Core-versus-Analysis line for read-only queries). `GetPublicApiSurfaceAsync` is declared twice
   with different shapes: `DiscoveryEngine.cs:243` returns `List<ApiSurfaceEntry>`,
   `ProjectStructureEngine.cs:396` returns `List<PublicApiMember>` and feeds `DetectBreakingChangesAsync`
   (:475). Which survives, or whether both stay, is open.
3. **SolutionStructureEngine members the ledger Note does not place.** The outline (33 members) also contains
   `FindNamespacePathMismatchesAsync` (:1293), `FindCircularTypeReferencesAsync` (:1194),
   `GetProjectDependenciesAsync` (:1496), `FindUnusedReferencesAsync` (:1521), `CheckPackageInconsistencyAsync`
   (:1567), `CheckNamingConventions` (:1700) and `GetProjectFrameworkSummaryAsync` (:1747). They look like
   Analysis or project-structure; unassigned until the split slice.
4. **The 356 unlabelled types** (25% of LOC, 13,754 LOC) have no Label or Disposition. Plan-design decides
   whether they are labelled by an automated name-and-folder pass, by a per-slice pass, or left in the flat
   namespace until touched. The default under decision 1 is: leave them, and label when a slice touches them.
5. **Test-to-subject mapping is noisy.** 144 of 307 test files are unmapped. Known mismatches: 
   `MemberRefactoringTests.cs` (4,015 LOC, 44 classes) is member-edit testing but matched `SymbolNavigationEngine`
   (42 mentions; the nav engine is used as test setup), so it would wrongly travel to Core.Navigation by name;
   ten `ChangeSignature*Tests` files mention `BasicRefactoringEngine` more than `SignatureEditEngine` (e.g.
   `ChangeSignatureLayoutTests.cs`: `BasicRefactoringEngine` 21 mentions), so the ledger maps them to SPLIT
   rather than signature-edit; only `ChangeSignatureCallBindingTests.cs` and a few others map to
   `SignatureEditEngine` (4 mentions there). Mapping must be re-verified per slice from references, not taken
   from the CSV.
6. **Ratchet-style files outside the subject-less set.** `ProcessStateWriteRatchetTests`,
   `TestPlacementRatchetTests`, `BroadCatchFamilyFilterTests` and `ErrorPolicyKindRatchetTests` use
   `RepoSourceScan`/`TestSourceScan` (verified by text search) but matched a noise word as `TopSubjects`, so they
   are not in the 91. Moving the scan helpers to `Tests.Ratchets` without them breaks the build; whether they move
   too (probably yes) is open. Also: `AppliedChangeSummaryConstructionRatchetTests` and
   `DocumentEditResultInitializerScanTests` are in group E in the appendix (name and `RepoRootLocator` use) but
   were not in the owner's named list - confirm. `RunTestBlameHangTests` and `GateBusyDetailTests` also have
   `Engines.BuildTest` subjects (listed in group F, not among the four the owner named) - confirm.
7. **Test-support files that every test project needs:** `LeakDetectorSetUp.cs` and `AssemblyInfo.cs`
   (appendix group F). Do new projects copy them, or share them through a support project? Open.
8. **Group D files with an `Engines.Core` subject:** `DeclarationNotFoundFactoryTests` and
   `SnippetResolverCrossAssemblyTests` test `Engines.Core` types like `LocalFunctionCandidateTests`. Whether
   Engines.Core tests get their own project, and whether these two stay with that one file, is open (the owner
   only named `LocalFunctionCandidateTests`).
9. **Type-to-file name mismatch:** settled 2026-12-17. The file is now
   `ProjectStructure/SolutionStructureEngine.cs`; the type name is unchanged.
10. **Namespace collision in Engines.Core.** `Engines.Core` already has `Resolution` (13 files, e.g.
    `Resolution/SyntaxTargetResolver.cs`), `NotFound`, `SnippetMatching` and `CompilationWarmup`
    namespaces. The decided `Navigation` namespace holds `UsageTargetResolver` and `SnippetSymbolLocator`
    (ledger label "resolution"); whether those belong in `Navigation` (decided) or join the existing
    `Resolution` namespace is a naming question to settle in the slice.
11. **Does `Core.Navigation` later become its own project?** Open; decision 2(a) says namespaces only for now.
12. **Layering must hold.** `Engines.Core` takes only code several areas use, in sub-namespaces, never top-level
    `Common` (CLAUDE.md). `SymbolNavigationEngine` has consumers in `Engines.Advanced`, `Engines.Core`,
    `Services.Basic/Advanced` and `Tools.Basic/Advanced` per the ledger, so it passes; `RoslynFormattingHelper`
    (16 `Engines.Advanced` files) passes. The tentative Core.Support entries pass less clearly per the ledger
    consumer counts: `CompilerErrorLookupHelper` has 7 `Services.Basic` files, 1 `Services.Advanced`, 1
    `Tools.Advanced` and 4 inside `Engines.Basic`; `NearMissDetector` has 2 files inside `Engines.Basic` and 1 in
    `Common` (a `Common` consumer of an `Engines` type is itself a layering oddity to check). They are the
    likeliest to be reversed. `Engines.*` must also stay free of tool names.
13. **DocTrailerEngine and "the Phase 4.1 docs-engine plan".** `docs/current/plans/closed/plan_services_docs_engine_pilot.md`
    (Phase 4.1 docs-engine pilot, closed 2026-12-01 per `CLOSED.md`) already moved the writing side to
    `Services.Basic`; `DocTrailerEngine` (864 LOC) stays in `Engines.Basic` as the fact-reporting half. No open
    docs-engine plan was found in this audit, so "left for the existing plan" has no owner plan to attach to
    unless a later phase is meant. Which plan is intended is open; until then the type is simply parked in a
    `Docs` folder.

## Cost / risk

- **Churn is high and mechanical.** The namespace-first slice touches namespaces and `using`s of up to 388 types
  and their consumers (Services, Tools, Advanced, tests). It is a rename-class change; every slice must build
  green on its own. Wire, text and golden changes toward the target design are accepted (no compatibility
  burden) and not separately listed.
- **Namespace renames risk silent drift** in reflection-based discovery. Tool classes are discovered by
  reflection (CLAUDE.md) and some tests, goldens and docs name types by namespace; the using matrix and a full
  build catch most of it, not strings in goldens or docs.
- **Advanced consumers of lifted code.** Lifting navigation and support to `Engines.Core` reduces, not adds,
  Advanced-to-Basic references - the intended direction.
- **Grab-bag parking leaves `// TODO:` markers** and temporary misplacement until the member-level split slices
  run; each marker needs an `INBOX.md` line per CLAUDE.md.
- **Test slices share a risk with the production slices:** a test that follows the wrong subject still passes,
  because test runs only prove the code compiles and behaves, not that the file is in the right project. The
  coverage the plan must specify per slice is "the tests that exercised this type before the move are the tests
  that run after it" (a test-count and name-set diff for the project pair), and the reviewer should confirm that
  diff.
- **Ratchets are path-sensitive.** The source-scanning ratchets read repo files by relative path and project
  names (`IncludeProject` predicates, baseline files). Moving them to `Tests.Ratchets` and adding new projects
  must keep their baselines and project filters valid; moving production code between projects can also change
  what a ratchet counts.
- **Harder afterwards:** more projects (Tests.Common, Tests.Ratchets, later Analysis and Modernization) means
  more build and test-filter surface, and `scripts/build.ps1` flavours and the nightly test list must know them.
  A new `Engines.*` project needs the usual solution, reference and tool-catalog plumbing.

## Related

- `docs/current/plans/plan_roadmap_layering_and_project_splits.md` - the layering roadmap this serves (project
  splits, `Engines.Core` placement).
- `docs/current/plans/closed/plan_services_docs_engine_pilot.md` - the Phase 4.1 docs-engine pilot (DocTrailerEngine).
- `docs/current/findings/finding_roslyn_features_engine_audit.md` - an earlier engine-by-engine audit
  (Roslyn-domain vs not); overlaps in `DocTrailerEngine` and `TestCategoryTaggingEngine`.
- Memory: "Monolith origin: patterns are not precedent" (existing coupling is split history, design to the target
  layering) and "Common placement" (sub-namespaces only).
- To be produced from this: a `plan-design` session cutting the slices (namespace grouping, using-matrix review,
  Core lift, Analysis project, Modernization project, Tests.Common, Tests.Ratchets).

## Appendix - infrastructure test files (91 files, 15,220 LOC)

Regenerated from `tests-engines-basic-ledger.csv` rows with empty `TopSubjects` (name-based). Format:
`File (LOC)`. All files are in `RoslynSentinel.Tests.Engines.Basic/`.

**A - write pipeline, stale-read, fold, edit effects, locks, diff (34 files, 7,388 LOC) -> Tests.Common**
StaleReadGuardTests.cs (706), DiffEngineTests.cs (461), FoldPendingGuardTests.cs (448),
RuntimeStateRetentionTests.cs (423), AppliedChangeSummaryTests.cs (382), ApplyPostImagesTests.cs (382),
EditEffectChokepointTests.cs (347), StaleReadLedgerRefreshTests.cs (330), FoldOnReadTests.cs (320),
EditAttributionConflictRefusalTests.cs (306), FileLineChangeTests.cs (291), EditEffectSeederTests.cs (263),
DiffEngineCreateDiffTests.cs (259), WriteRefusalTests.cs (242), CrossProcessWriteLockChokepointTests.cs (238),
OperationOutcomeRoutingTests.cs (227), AppliedChangeSummaryFromTests.cs (199), EdgeGateLeaseTests.cs (190),
CrossProcessWriteLockTests.cs (176), EditEffectIndexTests.cs (151), ToolCallContextEffectsTests.cs (110),
LargeResultSweepTests.cs (109), UndoLastOnlyGuardTests.cs (107), DiffHunkAnalyzerTests.cs (105),
WorkspaceWatcherFoldTests.cs (99), ToolCallContextTests.cs (92), DocumentChangeSetTests.cs (91),
ApplyDeleteValidationTests.cs (86), ChangedContentOffloadTests.cs (79), LinkedDocumentsTests.cs (59),
ApplyChangesResultSummaryTests.cs (36), FilePathLockTests.cs (34), CountResultItemsTests.cs (21),
PreImageComparerTests.cs (19)

**B - EOL handling (6 files, 948 LOC) -> Tests.Common**
EolChokepointConversionTests.cs (377), WorkspaceResolveEolTests.cs (146), EolWritePolicyTests.cs (127),
EolFileWriterTests.cs (114), EditorConfigEolReaderTests.cs (99), EolResolverTests.cs (85)

**C - config, options, startup settings (15 files, 2,290 LOC) -> Tests.Common**
StartupSettingRegistryTests.cs (267), StartupSettingParserTests.cs (260), ScratchRootTests.cs (232),
LatestBuildFileAndIdleRestartOptionsTests.cs (198), ErrorPolicyOptionsTests.cs (195),
ErrorPolicyDocumentTests.cs (194), AnalyzerRuleStoreTests.cs (177), IdleRestartPolicyTests.cs (154),
NotFoundInventoryOptionsTests.cs (132), CompilationWarmupOptionsTests.cs (124), ServerActivityTrackerTests.cs (122),
AgentOperatingModeOptionsTests.cs (118), TestRunRetentionOptionsTests.cs (51), TryGetSolutionTests.cs (41),
AnalyzerRuleStoreWorkspaceLoadTests.cs (25)

**D - error and result types (10 files, 807 LOC) -> Tests.Common**
NameCandidatesTests.cs (178), SentinelExceptionTests.cs (129), MissingTargetKindsTests.cs (92),
ToolErrorDetailTests.cs (84), SnippetResolverCrossAssemblyTests.cs (68; Engines.Core subject, open item 8),
DeclarationNotFoundFactoryTests.cs (62; Engines.Core subject, open item 8), AppliedChangeSummaryWireShapeTests.cs (62),
ErrorPolicySymbolWireResolverRouteTests.cs (53), ErrorPolicyDocumentLookupRouteTests.cs (53),
ResultErrorFactsTests.cs (26)

**E - ratchets and scan helpers (16 files, 2,631 LOC) -> Tests.Ratchets**
MessageTextRatchetTests.cs (566), IntentSelectionBanTests.cs (367), FirstMatchRatchetTests.cs (337),
LiteralErrorCodeRatchetTests.cs (200), StaleReadPolicyRatchetTests.cs (193), BareFileWriteRatchetTests.cs (170),
SourceCountBaseline.cs (113; helper), TransportFieldSetterRatchetTests.cs (108), EolAuditRatchetTests.cs (100),
ResultErrorExceptionRatchetTests.cs (97), ExceptionCodeUseRatchetTests.cs (93), EnvelopeReferenceRatchetTests.cs (80),
DocumentEditResultInitializerScanTests.cs (73; not in the owner's named list), AppliedChangeSummaryConstructionRatchetTests.cs
(69; not in the owner's named list), TestSourceScan.cs (33; helper), RepoSourceScan.cs (32; helper).
Owner-named `ProcessStateWriteRatchetTests` is not in the 91 (see open item 6).

**F - elsewhere or staying (10 files, 1,156 LOC)**
- To `Tests.Tools.Basic.BuildRunTest` (decided): TestRunEngineTrxOutputTests.cs (228), TestRunFileStoreTests.cs (223),
  TestRunOutcomeTests.cs (146), TestProjectSchedulerTests.cs (82)
- Same destination, not yet confirmed (open item 6): RunTestBlameHangTests.cs (77), GateBusyDetailTests.cs (40)
- Stay for now (decided): LocalFunctionCandidateTests.cs (217), AgentIdentityHookTransformTests.cs (133)
- Per-project test setup (open item 7): LeakDetectorSetUp.cs (10), AssemblyInfo.cs (0)

# Plan: Move the Basic `*Service` classes from `Tools.Basic` into `RoslynSentinel.Services.Basic`

**Status:** IMPLEMENTED 2026-12-03. Steps 1-13: 35ccc908, 146a5e02, 0287d5b6, 458098e9, 0b41b973, 2ada3095, 6fb63306, 7d2bf181, b4348d60, a4a41ff8, 222195d2, f6f78f59, b396c6f4. Closing full run: 13,974 tests, no failure caused by this plan.

## Problem

Roadmap [Phase 5.2](../plan_roadmap_layering_and_project_splits.md): the Basic `*Service` classes still live in `RoslynSentinel.Tools.Basic`,
although the layer project meant to hold them, `RoslynSentinel.Services.Basic`, exists since Phase 4.1 (D-Q79, D-Q49, D-Q66, D-Q85 of
[the layering proposal](../../proposals/proposal_engines_report_facts_tool_layer_writes_text.md)). Phases 4.1 and 5.1 closed on 2026-12-02.

Goal: `Tools.Basic` holds only tool classes, its DI registration file, and types that only tools use. Wire text, DTO properties and tool
schemas do not change. Log category strings of the moved classes change with their namespace (no filter on them was found).

Grounding (2026-12-02, two `explore-tier2` passes, sonnet; text search, nothing compiled):

- 35 files, 16,578 lines move: 20 `*Service` classes (14,639; the roadmap's "18 plus `DocumentationService`" is stale) and 15 helper files
  (1,939), every one used by a service. `Tools.Basic` has 60 `.cs` files today (24 tool files, 1 DI file).
- Upward dependencies that block the move (no others found): `ILogger<XxxTools>` in 7 services; five types declared in tool files; an unused
  `WorkspaceTools` constructor parameter in `WholeFileWriteService`.
- Since Phase 4.1, `RoslynSentinel.Services.` is missing from the stale-server path lists and from three ratchets.
- `CLAUDE.md` is 15,367 bytes against a 15,360 budget (`scripts/Test-GuidanceHygiene.ps1`).

## Decision

- **2026-12-02 D1 (owner):** test moves are a later item. Tests in the `*Tools` test projects that call a `*Service` directly later move into
  new `*Service` test projects; recorded in the roadmap and TODO.md at finalize. Size today (tests calling a service only):
  `Tests.Tools.Basic` 31 files / 311 tests, `Tests.Git` 7 / 171, `Tests` 1 / 6.
- **2026-12-02 D2 (owner, Q1 = A):** seven area sub-namespaces, one folder each under `RoslynSentinel.Services.Basic` (D-Q53). Map: Appendix A.
- **2026-12-02 D3 (owner, Q2 = A):** Phase 5.2 runs before Phases 4.1c and 4.2.
- **2026-12-02 D4 (owner, Q3 = A):** a guard test fails if `Tools.Basic` declares a type named `*Service`, plus one CLAUDE.md line. Advanced
  tool projects are not covered.
- **2026-12-02 D5 (owner):** no throwaway-worktree spike (`MoveFile` and `ChangeNamespace` have been used in earlier phases). The run's main
  session performs one file move and its namespace change from this plan itself, before dispatching anyone (Step 2). Reading confirmed by the
  owner 2026-12-02. The owner also saw the step list, including the CLAUDE.md edit of Step 12, and asked for the readiness review.
- **2026-12-02 defaults (owner, "all a", none reclassified):** I1 the 7 services take a plain `ILogger` (wrappers pass their own logger).
  I2 the five shared types get own files and move; types only tools use stay. I3 remove the unused `WorkspaceTools` parameter. I4 DI
  registration stays in `Tools.Basic`. I5 `Services.*` joins the stale-server lists and ratchets. I6 accessibility is kept;
  `InternalsVisibleTo` entries are added. I7 no class renames or file splits beyond I2. I8 baseline full run first.
- **2026-12-03 D6 (owner, Q4 = A): checklist item-2 exception.** The server-source project list stays hand-kept in four places (C# array, text
  file, `GetSourceRoots`, `ReadGitStamp`); the duplication predates this plan. Logged in INBOX.md; Step 3 adds the `// TODO`.
- **Design review (checklist 1-7):** pass, with the one exception D6. Four moved classes exceed 1,500 lines; nothing is added to them. The
  simplest version (move, keep the old namespace) is ruled out by D-Q53.
- **Readiness (plan-design): independent review clean at db8fdb28** (2026-12-02; round 1 found 5 blockers and 8 smaller points, round 2 no
  blockers and 4 smaller points, all applied; the only later commit, 506a5dbb, is the generated doc below).
- **2026-12-02 probe (`MoveType`, dry run, `destination: "ownFile"`):** `DocReadResult`, `RenameSymbolFileRenamed` and
  `ChangeSignatureParameterInput` all `dry_run_ok`, new file beside the source, namespace kept, no usings added. XML doc comments travel. A
  plain `//` comment above a type is dropped (the one on `RenameSymbolFileRenamed`; also the section comment above `DocReadResult`). The source
  file is reformatted (auto-properties of `DocWriteResult`/`DocListResult` expanded).

## Execution rules

- Run mode: Batched. The main session does Steps 1, 2 (D5), 12 and 13; one orchestrator runs batch A (Steps 3-7), a second batch B (Steps
  8-11). Only Steps 4 and 5 pair.
- Commits: one per step that changes files, `Plan: plan_move_basic_services_into_services_basic` trailer; the last adds `Closes:`.
- `Build` 0 errors before every commit. After a step that moves files or edits a csproj, run `ArchitectureDocFreshnessTests`
  (`RoslynSentinel.Tests.Server`); if red, run `scripts/Generate-ArchitectureMap.ps1` and commit the changed `docs/generated/architecture_*`
  files with that step. The dispatcher (orchestrator or main session) runs the script and the test, never an implementer (the script runs
  `dotnet test`).
- Precondition for Step 1: `docs/generated/configuration.md` has no uncommitted change (the script rewrites it too). It was committed clean at
  506a5dbb; if dirty again, ask the owner before starting the run.
- "Clean tree" means no modified or untracked `.cs`, `.csproj`, `.slnx` or script file. The dirty files named under Overlap and this plan do
  not count.
- `TestInstanceLauncherTests` and `TestInstanceLauncherGitStampTests` are `[Category("OutOfProcess")]`: run them with `suite: full` and a
  filter, or they match zero tests silently.
- Overlap: before Steps 2, 9 and 10 run `Git(status)` and `ListAgents`. Another session's uncommitted edits in `Tools.Basic`,
  `Services.Basic` or a test project: coordinate (`peer-coordination`, `HOLD`) first. The Git tests wall-time plan of peer session 238c4d51 closed
  at 0b6d4c56 (it could not be messaged during design). Dirty files that predate this plan (`.claude/hooks/usage-nudge.ps1*`) are
  never staged.
- Do not start roadmap Phase 4.1c or 4.2 before this plan closes (D3).
- Baseline: the Step 1 run at the pre-change commit. The 2026-12-02 nightly run at 6489f3e2 already had 5 failures.
- Tools to enable before Step 2 (main session): `McpToolsetControl(names: ["ChangeNamespace", "MoveType"], enabled: true)`. `MoveFile`
  is active.

| Step | Files | Edits | Projects | Lane (tier limit) |
| --- | --- | --- | --- | --- |
| 1 | 0 | 0 | - | main session |
| 2 | 1 moved, 5 rewritten | 2 tool calls | 3 | main session |
| 3 | 3 | 5 | 3 | implementer (depth tier 1: 3 files / 15 edits) |
| 4 | 3 | 3 | 1 | test-writer |
| 5 | 3 | 4 | 1 | implementer (depth tier 1) |
| 6 | 12 | about 17 | 1 | implementer-senior |
| 7 | 3 -> 5 new | 5 `MoveType` | 1 | implementer-senior (same dispatch as 6) |
| 8 | 9 csproj, generated docs | about 14 | 9 | implementer-senior (same dispatch as 9) |
| 9 | 39 moved, 3 edited | 1 `MoveFile`, 5 entries | 3 | implementer-senior |
| 10 | 40 plus referencers | 7 `ChangeNamespace` | many | implementer-senior |
| 11 | 1 new | 1 | 1 | test-writer |
| 12 | docs | - | - | main session |
| 13 | docs | - | - | main session |

## Steps

### Step 1 - Baseline full run
- Files: none
- Depends on: none
- Effect: none
- Change: `RunTest` full suite on a clean tree at HEAD, nothing else building.
- Done when: run id, commit, per-project test counts and the failing set are written into this step.
- Defaults: a failure is recorded, not fixed.
- Effort: S
- Done: run 2026-12-03 00:14-00:39 at 76fbe632, result id `ce3dec153f2e4a05bf3ca273bccc6f22`. 13,971 tests: 13,428 passed, 6 failed,
  537 skipped. Per project total: `Tests` 1086, `Advanced` 1406, `Asyncify` 151, `Basic` 2748, `Battery.Advanced` 349, `Battery.Basic` 237,
  `ErrorVariants` 404, `Git` 1265, `Git.ProcessState` 145, `Harness` 1022, `ModelEval` 643, `Server` 1219, `Tools.Advanced` 548,
  `Tools.Basic` 2748. Failing set: `CsprojEdgeWriterTests.Splice_LfFileWithoutBom_KeepsLfAndIsIdempotent`;
  `EditArmToolSurfaceTests.ArmHiddenTools_ReturnsAFreshCaseInsensitiveSetPerCall`;
  `ClaudeLeanModeTests.ParseHideTools_SplitsTrimsDropsEmptyEntries_AndIsCaseInsensitive`;
  `EditEffectNoteWiringTests.Enter_SymbolTool_SetsTermAndIndex_ButNoTargetFile` (3 cases: LocateSymbol, RenameSymbol, MoveMember).

### Step 2 - First move and namespace change, by the main session (D5)
- Files: `RoslynSentinel.Tools.Basic/SearchRelationshipResults.cs` -> `RoslynSentinel.Services.Basic/Navigation/SearchRelationshipResults.cs`
- Depends on: 1
- Effect: text-neutral
- Change: `MoveFile(moves: [that pair], namespaceHandling: keep, dryRun: true)`, then the real call. Then
  `ChangeNamespace(filePath: <new path>, newNamespace: "RoslynSentinel.Services.Basic.Navigation", dryRun: true)`, then the real call. No
  project wiring is needed: `Tools.Basic` and `Tests.Tools.Basic` already reference `Services.Basic`. Expected referencers:
  `SymbolRelationshipService.cs` and, in `Tests.Tools.Basic`, `SearchRelationshipResultsWireTests`, `ConstructionSiteFindingsTests`,
  `BatteryTwentyTests`, `ZeroHitSearchHintToolTests`.
- Done when: `Build` 0 errors; those four test classes pass; the dry runs matched the real calls; commit.
- Defaults: a refusal, a mismatch between dry run and real call, or a rewritten file outside the expected referencers stops the run for the
  owner (report as `TOOL-GAP:` if a tool defect).
- Effort: S
- Done: 146a5e02

### Step 3 - `Services.*` is server source
- Files: `RoslynSentinel.Common/Lifecycle/ServerBinaryStaleness.cs` (`SourcePathPrefixes`, :45-54), `scripts/server-source-paths.txt`,
  `RoslynSentinel.Engines.Basic/TestInstanceLauncher.cs` (`GetSourceRoots` condition :635-640 and its doc comment :626-627; `ReadGitStamp`
  pathspecs :761)
- Depends on: 2
- Effect: behaviour-changing: a commit or edit under `RoslynSentinel.Services.*` now counts toward server staleness and the dirty stamp.
- Change: add `"RoslynSentinel.Services."` (prefix lists) and `"RoslynSentinel.Services.*"` (pathspecs) between the Engines and Tools
  entries. The text file keeps the same order as the C# array (`SourcePathPrefixes_MatchScriptsServerSourcePathsFile` checks it). Add
  `// TODO server-source project list is hand-kept in four places (see INBOX 2026-12-03)` above the `GetSourceRoots` condition (D6).
- Done when: `Build` 0 errors; `ServerBinaryStalenessTests` passes; `TestInstanceLauncherTests` and `TestInstanceLauncherGitStampTests` pass
  with `suite: full` and a filter.
- Defaults: no other list is edited here; the duplication is not refactored.
- Effort: S
- Done: 0287d5b6

### Step 4 - Tests for the staleness lists
- Files (all in `RoslynSentinel.Tests.Tools.Basic/`): `TestInstanceLauncherGitStampTests.cs`, `TestInstanceLauncherTests.cs`,
  `ServerBinaryStalenessTests.cs`
- Depends on: 3
- Effect: text-neutral
- Change: add a `[TestCase]` for an untracked file under `RoslynSentinel.Services.Basic/` to `ChangeUnderServerSource_IsDirty`; extend the
  source-root assertions at `TestInstanceLauncherTests.cs:119-137` with a `Services.*` project; add
  `ParseGitLog_CommitTouchingServices_IsIncluded` (new), modelled on `ParseGitLog_CommitTouchingGit_IsIncluded` (:132).
- Done when: the three classes pass (the two OutOfProcess classes with `suite: full` and a filter).
- Defaults: no other new test.
- Effort: S
- Done: 458098e9
- Pairs with: Step 5

### Step 5 - Ratchets scan `Services.*`
- Files (all in `RoslynSentinel.Tests.Basic/`): `FirstMatchRatchetTests.cs` (:21-25, comment :50-51), `WhitespaceRatchetTests.cs`
  (:176-180, comment :145-146), `ErrorPolicyKindRatchetTests.cs` (`ScannedProjects` :28)
- Depends on: 2
- Effect: text-neutral (test scope only)
- Change: include `RoslynSentinel.Services.` projects in the first two; add `Services.Core` and `Services.Basic` to `ScannedProjects`.
  `MinimumKindSites` stays 194 (the moved files hold no counted site).
- Done when: the three classes pass.
- Defaults: a new violation in existing `Services.*` code is a RESCOPE, not a baseline entry.
- Effort: S
- Done: 0b41b973

### Step 6 - Remove the upward dependencies in place
- Files (all in `RoslynSentinel.Tools.Basic/`): `CoreRefactoringService.cs`, `DocumentationService.cs`, `GitService.cs`,
  `GitRemoteService.cs`, `NamedArgumentsService.cs`, `SemanticFindReplaceService.cs`, `WholeFileWriteService.cs`, `WholeFileWriteTools.cs`,
  `RefactoringSignatureService.cs`, `RefactoringStructuralService.cs`, `TestCategoryTaggingService.cs`, `TypePlacementService.cs`
- Depends on: 2
- Effect: text-neutral (log categories unchanged here)
- Change: (a) `ILogger<XxxTools>` -> `ILogger`: `CoreRefactoringService.cs:33`, `DocumentationService.cs:19,26`, `GitService.cs:16`,
  `GitRemoteService.cs:18`, `NamedArgumentsService.cs:26`, `SemanticFindReplaceService.cs:27`, `WholeFileWriteService.cs:21,28`.
  (b) Drop the `WorkspaceTools workspaceTools` constructor parameter (`WholeFileWriteService.cs:28`) and its argument
  (`WholeFileWriteTools.cs:20`); keep the field `WholeFileWriteTools._workspaceTools` (`TestFactoryResolveTests` relies on it). (c) Add explicit
  `using ModelContextProtocol.Protocol;` / `using ModelContextProtocol.Server;` where `RefactoringSignatureService` and
  `RefactoringStructuralService` rely on the project's global usings. (d) Turn the `<see cref>` to a tool class in
  `TestCategoryTaggingService.cs:9` and `TypePlacementService.cs:9` into plain text.
- Done when: `Build` 0 errors; no `ILogger<\w+Tools>` in any `*Service.cs`.
- Defaults: no other clean-up in these files.
- Effort: S
- Done: 2ada3095

### Step 7 - The five shared types get their own files
- Files: `DocumentationTools.cs` (`DocReadResult` :10-49, `DocWriteResult` :51-79, `DocListResult` :81-107), `CoreRefactoringTools.cs`
  (`ChangeSignatureParameterInput` :9-18), `RefactoringStructuralTools.cs` (`RenameSymbolFileRenamed` :7-8)
- Depends on: 6
- Effect: text-neutral
- Change: one `MoveType(filePath, typeName, destination: "ownFile")` call per type, each with `dryRun: true, returnDiff: true` first. Then
  restore the dropped comment above `RenameSymbolFileRenamed` in its new file: `// A top-level type's file is renamed together with the type
  (paths relative to the solution root where one is loaded).`
- Done when: `Build` 0 errors; each of the five files exists with its XML doc comment and attributes; the restored comment is there; the source
  files' diffs hold only the removals and whitespace reformatting.
- Defaults: the `// Result types` section comment above `DocReadResult` is not restored; a stray empty namespace block is removed.
- Effort: S
- Done: 6fb63306

### Step 8 - Project wiring
- Files: the csproj of `Services.Basic`, `Common`, `Git`, `Tests`, `Tests.Advanced`, `Tests.Asyncify`, `Tests.Git`, `Tests.Tools.Advanced`,
  `Tests.Support.Basic`; `docs/generated/architecture_*`
- Depends on: 7
- Effect: text-neutral
- Change: `Services.Basic`: add `ProjectReference` to `Common`, `Git`, `Engines.Core`, and `InternalsVisibleTo` for `Tools.Basic`,
  `Tests.Tools.Basic`, `Tests.Git`. `Common` and `Git`: add `InternalsVisibleTo` for `Services.Basic`. The six test projects: add a direct
  `ProjectReference` to `Services.Basic` (a cross-project `MoveFile` gate fails consumers that reach the destination only transitively;
  splitting reference, section 4). No global `<Using>` for any `Services` namespace (`LayeringRatchetTests`). `Tests.Git.ProcessState` needs
  no grant (it names moving types only in comments). The new references change the generated project table: run
  `scripts/Generate-ArchitectureMap.ps1` and commit the `architecture_*` changes.
- Done when: `LoadSolution(forceReload: true)` loads; `Build` 0 errors on the solution; `ArchitectureDocFreshnessTests` passes.
- Defaults: no existing reference or grant is removed.
- Effort: S
- Done: 7d2bf181

### Step 9 - Move the 39 remaining files
- Files: Appendix A except `SearchRelationshipResults.cs`; plus `PathComparisonRatchetTests.cs:215-216`,
  `StaleReadPolicyRatchetTests.cs:25-26`, `OutlineMeasurementTests.cs:52`
- Depends on: 3, 5, 8
- Effect: text-neutral
- Change: one `MoveFile(moves: [39 pairs], namespaceHandling: keep, dryRun: true)`, then the real call, so there is one compile gate and one
  `UndoChange` id. Expected dry-run fact: the kept namespace. A missing project reference or `InternalsVisibleTo` fact: add that edge by hand
  to the csproj, record it, dry-run again. Then re-key the five path entries to `RoslynSentinel.Services.Basic/FileEdits/` or `/Navigation/`.
- Done when: `Build` 0 errors; `RoslynSentinel.Tools.Basic` holds 25 `.cs` files (24 tool files and the DI file) outside `bin`/`obj`;
  `PathComparisonRatchetTests`, `StaleReadPolicyRatchetTests`, `BareFileWriteRatchetTests`, `FirstMatchRatchetTests`,
  `WhitespaceRatchetTests`, `ErrorPolicyKindRatchetTests`, `LayeringRatchetTests`, `ArchitectureDocFreshnessTests` pass; the re-keyed path in
  `OutlineMeasurementTests` (an `[Explicit]` method) resolves to an existing file (`Glob`); the `UndoChange` id is recorded.
- Defaults: no per-file fallback; a refusal the facts do not explain is `TOOL-GAP:` and stops the run.
- Effort: M
- Done: b4348d60 (UndoChange ids: move `2ad30052`, path re-keys `bea53301`; after Step 10 use git revert)

### Step 10 - Area namespaces
- Files: every file under the seven folders of `RoslynSentinel.Services.Basic`, plus their referencers
- Depends on: 9
- Effect: text-neutral on the wire; log categories of moved classes change.
- Change: one `ChangeNamespace` per folder (`Refactoring`, `Navigation`, `FileEdits`, `GitOps`, `BuildTest`, `ProjectAdmin`, `Docs`) to
  `RoslynSentinel.Services.Basic.<Area>`, each dry run first, in Appendix A order. The two renderer files at the project root keep
  `RoslynSentinel.Services.Basic`. `Navigation` already holds one file in the target namespace (Step 2); the folder call skips files
  already there (`ChangeNamespaceEngine.PlanMovesAsync`, read in source, not run).
- Done when: `Build` 0 errors; no file under the seven folders declares `RoslynSentinel.Tools.Basic`; no string literal holds
  `RoslynSentinel.Tools.Basic.<moved type>`; `LayeringRatchetTests` and the `Tests.Server` project pass (tool schemas unchanged).
- Defaults: leftover `using RoslynSentinel.Tools.Basic;` lines that still compile are left.
- Effort: M
- Done: a4a41ff8

### Step 11 - Guard test (D4)
- Files: `RoslynSentinel.Tests.Tools.Basic/ToolsBasicProjectContentTests.cs` (new)
- Depends on: 9
- Effect: text-neutral
- Change: `ToolsBasicProjectContentTests.ToolsBasic_DeclaresNoTypeNamedService`: reflect over `typeof(WorkspaceTools).Assembly.GetTypes()`
  (pattern: `ToolClassRegistrationTests.cs:50-55`) and assert the list of type full names whose `Name` ends in `Service` is empty. A comment
  says where such a type goes (`Services.Basic.<Area>`).
- Done when: the test passes.
- Defaults: no allow-list.
- Effort: S
- Done: 222195d2

### Step 12 - Docs
- Files: `CLAUDE.md`; in `docs/current/references/`: `reference_architecture_map.md`, `reference_exception_wire_routes.md`,
  `reference_tool_response_pipeline.md`, `reference_changing_claude_lean_tools.md`, `reference_code_file_write_paths.md`;
  `docs/current/INBOX.md`; `docs/generated/`
- Depends on: 10
- Effect: text-neutral
- Change: CLAUDE.md, Architecture: after "Tools hold `[McpServerToolType]` classes;" add "Basic `*Service` classes live in `Services.Basic`;"
  and delete the sentence "Tool and project tables are generated into `docs/generated/`." (net about -11 bytes; 7 are needed). Architecture
  map: the rows at :24, :27, :28 describe the new homes. `reference_code_file_write_paths.md:159-160`: the project column becomes
  `Services.Basic`. Other references and every INBOX line naming a moved file: new paths. Run `scripts/Generate-ArchitectureMap.ps1`.
- Done when: `scripts/Test-GuidanceHygiene.ps1` reports no budget finding; `ArchitectureDocFreshnessTests` passes; a `Grep` of
  `docs/current/references/` for `Tools\.Basic[/\\.]<moved name>` (Appendix A) returns nothing (14 hits in 4 files on 2026-12-02).
- Defaults: closed plans, findings and the dated survey tables of `reference_not_found_error_inventory.md` are not edited.
- Effort: S
- Done: this commit (CLAUDE.md 15,355 bytes; the generator script changed no `docs/generated/` file)

### Step 13 - Verify and close
- Files: this plan, the roadmap, TODO.md
- Depends on: 4, 11, 12
- Effect: none
- Change: full run; compare with Step 1. Then restart the own server on the committed HEAD and make one call into each area it can reach:
  `RenameSymbol` dry run (Refactoring), `Search` references (Navigation), `ReplaceSnippet` dry run (FileEdits), `Git` status (GitOps),
  `Build` (BuildTest), `LoadSolution` (ProjectAdmin), `ProjectDoc` list (Docs; enable it with `McpToolsetControl`, disable after).
- Done when: the failing set equals Step 1's; total tests equal Step 1's plus 3 (the guard test, one `TestCase`, one
  `ServerBinaryStalenessTests` test); `servedSha` is the final commit and every live call succeeds. Then close the plan (`plans/closed/`), update the roadmap and TODO.md, and close TODO.md's "CLAUDE.md is 7 bytes over" entry (Step 12 fixes it).
- Defaults: a new failure is fixed only if this plan caused it, in its own commit.
- Effort: S
- Done: full run at f6f78f59, result id `7228e86899644232b13afb88b375ce91`: 13,974 tests (Step 1 plus 3), 13,427 passed, 10 failed,
  537 skipped. Six are the Step 1 set. Four more, none caused by this plan: `ParityN1_Property` and
  `AddTopLevelType_NoNamespace_CrlfDocument_IsLfResultInCrlf_ByteExact` pass alone (noted b396c6f4);
  `ProjectsArchitectureDocFreshness` and `McpServerStatusWireSizeTests.ListingAndSettingsFitWholeThreshold` pass in a clean worktree of
  f6f78f59 (the main tree held another change: `RoslynSentinel.slnx` plus three untracked `CodeFixAnalyzer` projects). Live: `servedSha`
  a4a41ff8, the last commit that touched server source (not stale); one call per area succeeded.

## Out of scope

- Moving or splitting tests (D1), a new test project.
- New renderers or fact conversions (Phases 4.1c, 4.2, 5); `AdminTools`, `ServerStatusTools`, `ToolsetControlTools` (Phase 6).
- `*Service` classes in `Tools.Advanced`.
- Splitting the moved classes over 1,500 lines.

## Risks and open decisions

- No dry run of the 39-file move exists; the Step 9 dry run is its first check (D5).
- `InternalsVisibleTo` needs were found by name search; the compiler may find more. Add the grant and record it.
- `ChangeNamespace` known defects (INBOX): type names in string literals are left stale; a redundant using can appear.

## Appendix A - Move map

From `RoslynSentinel.Tools.Basic/` to `RoslynSentinel.Services.Basic/<Area>/`, file names unchanged.

| Area | Files |
| --- | --- |
| `Refactoring` (16) | `CoreRefactoringService`, `RefactoringSignatureService`, `RefactoringStructuralService`, `RefactoringExtractionDocsService`, `SemanticFindReplaceService`, `NamedArgumentsService`, `QualifyCrefsService`, `TypePlacementService`, `TestCategoryTaggingService`, `ResidualMentionSummarizer`, `ExtractClassWithForwardersResult`, `RetargetForwarderCallersResult`, `QualifyCrefsReport`, `TestCategoryApplyReport`, `ChangeSignatureParameterInput`, `RenameSymbolFileRenamed` |
| `Navigation` (6) | `WorkspaceReadNavigationService`, `SymbolNavigationService`, `SymbolRelationshipService`, `SearchRelationshipResults` (Step 2), `EnvelopePageResult`, `EnclosingMemberResolver` |
| `FileEdits` (6) | `WorkspaceFileEditService`, `WholeFileWriteService`, `MoveFileCopyAndObsolete`, `MoveFileOperation`, `ExistingTextReader`, `RewrittenLineMemory` |
| `GitOps` (5) | `GitService`, `GitRemoteService`, `GitHintText`, `GitStatusRenameHints`, `GitHintApplyingOperations` |
| `BuildTest` (1) | `WorkspaceBuildTestService` |
| `ProjectAdmin` (2) | `WorkspaceProjectManagementService`, `WorkspaceHealthMiscService` |
| `Docs` (4) | `DocumentationService`, `DocReadResult`, `DocWriteResult`, `DocListResult` |

## Appendix B - Tests

| Test | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- |
| `ToolsBasicProjectContentTests.ToolsBasic_DeclaresNoTypeNamedService` (new) | D4 | reflection only | offending type names list is empty | green after Step 9 |
| `TestInstanceLauncherGitStampTests.ChangeUnderServerSource_IsDirty` (new case) | I5 | existing temp git repo (already out-of-process in that class) | dirty flag true for a `Services.*` file | green |
| `TestInstanceLauncherTests` (extended) | I5 | existing | `Services.*` is a source root | green |
| `ServerBinaryStalenessTests.ParseGitLog_CommitTouchingServices_IsIncluded` (new) | I5 | in-process parse | a `Services.*` commit is included | green |
| `ServerBinaryStalenessTests.SourcePathPrefixes_MatchScriptsServerSourcePathsFile` | I5 | existing | lists equal | green |
| ratchets (`FirstMatch`, `Whitespace`, `ErrorPolicyKind`) | I5 | existing | no new violations | green |
| Step 1 vs Step 13 full runs | move is behaviour-neutral | full suite | same failing set; count +3 | equal |

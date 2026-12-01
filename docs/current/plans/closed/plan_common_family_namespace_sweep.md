# Plan: Common family namespace sweep (easy and medium families; the hubs follow in a second plan)

**Status:** IMPLEMENTED 2026-12-01. Steps 1 and 3-15 committed (98df24d4 .. f2e87011, run notes in the roadmap Phase 4.0b); Step 16 closing commit follows. 18 families moved, 155 files remain in the root namespace for the hub plan and Phase 6. Full run on f2e87011: 6 failures, all also failing on the pre-sweep commit e87b0509 (INBOX).

## Problem

Phase 4.0b of [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md) (layering proposal D-Q91, owner 2026-11-28,
[proposal_engines_report_facts_tool_layer_writes_text.md](../../proposals/proposal_engines_report_facts_tool_layer_writes_text.md)). `RoslynSentinel.Common`
is 324 files / 37,726 lines (the roadmap's 308 / 39,583 is stale) doing about 30 jobs under one namespace, and 297 of the files sit in the
project root folder. Phase 4.0 proved the namespace-first route on the hint machinery. This plan gives the easy and medium families their own
folder and namespace so the `using` lines show each cross-family dependency; those lines are the evidence Phase 6 (rest of Common) is planned from.

Goal: every file of the families in scope sits in `RoslynSentinel.Common/<Family>/` with namespace `RoslynSentinel.Common.<Family>`, a
shrink-only ratchet lists the files still in the root namespace, and the hub, tool-layer and multi-concept files are what remains.
Non-goals: moving any file out of the `Common` project, wire text changes, the hub families (second plan), the tool-layer families (Phase 6).

## Decision

- **2026-12-01, Q1 = A (owner). D-Q1: one namespace per family, `RoslynSentinel.Common.<Family>`.** Never `Services.*` (layering ratchet). Rejected: coarser groups.
- **2026-12-01, Q2 = A (owner). D-Q2: each slice moves the folder and the namespace together.** Path-keyed ratchet baselines are updated in the same slice; `ToolSurface/Shipped` stays put.
- **2026-12-01, Q3 = A (owner). D-Q3: two plans.** This plan covers the easy and medium families; the hubs (Workspace manager and contracts, result envelope, edit application, operation ledger, not-found) get a later plan after Phase 4.1 and PWM P1 settle.
- **2026-12-01, Q4 = A (owner). D-Q4: a shrink-only ratchet lists `Common` files still in the root namespace**; each slice shrinks it.
- **2026-12-01, Q5 = A (owner). D-Q5: split a multi-concept file only across families;** `ToolEnums`, `BatchTypes`, `ToolException` are deferred to the hub plan or Phase 6. The four MULTI files of the map (`SentinelCallToolResult.cs`, `BatchTypes.cs`, `DocumentLookup.cs`, `SolutionLoadState.cs`) all belong to deferred families, so they move whole in the later plans and no file is split here.
- **2026-12-01, Q6 probe (dry runs, nothing written; the toolset `ChangeNamespace` was enabled for this session).**
  - `MoveFile(namespaceHandling: keep)` of 8 line-endings files into `Common/LineEndings/`: ok, no new errors; the tool notes the folder convention would give `RoslynSentinel.Common.LineEndings`.
  - `ChangeNamespace` of `EolUtilities.cs` to `RoslynSentinel.Common.LineEndings`: ok, 22 files / 110 references, +1 using line per consumer file.
  - Failing case, now fixed (D-Q16): `ChangeNamespace` of `WorkspaceMutatorEolExtensions.cs` and `MoveFile(update)` of the family refused with 143-166 CS1061 errors at unqualified `ResolveEolAsync` extension call sites.
  - `ChangeNamespace` takes one file or a folder, never a file set, so the route per slice is `MoveFile(keep)` into the family folder, then `ChangeNamespace(filePath: folder, matchFolder: true)`.
- **2026-12-01, Q7-Q9 investigations.** Consumer counts are measured for 12 of about 110 types only (`TypeConsumers` is gated); each slice measures itself with its own dry run. `Common/Configuration/` and `Common/Workspace/` files declare plain `Common` (folders not aligned). Strings: the two `"RoslynSentinel.Common.IOperationResult.Status"` literals and the 112 `"RoslynSentinel.Common.X"` literals of `PersistentWorkspaceManagerApiSnapshotTests.cs` belong to deferred hub types, so nothing in this plan breaks them; `Configuration/StartupSettings.cs:88` orders discovered groups by `Type.FullName` (`ConfigurationReferenceRenderer.cs:102` only keys titles by `type.Name`), so a family holding a `[StartupSettingGroup]` type runs the configuration guards (Q22). `Process` is the only risky family name (unqualified `System.Diagnostics.Process` in `ChildProcessCapture.cs`, `SolutionLoadState.cs`); the family is named `ChildProcess`. Not verified: type names written into JSON blobs or ledgers (none found by `$type`/`GetType().Name` searches), so each slice greps the family's types for `FullName` and `nameof`/string uses.
- **2026-12-01, Q16 = A (owner). D-Q16: extension-method classes wait for a `ChangeNamespace` fix.** Done outside this plan by a dispatched senior implementer, commit `dc2b9343` (`CopyAndObsoleteCallerRewrite` now also finds call sites of extension methods of moved static classes and adds the `using`; 2 tests in `ChangeNamespaceEngineTests`, class 27 of 27 green). Not yet verified live: the server runs committed HEAD, so Step 2 restarts it and repeats the failing dry run. Known leftover (INBOX): a global using of the new namespace in another file is not detected, so a harmless redundant using can be added.
- **2026-12-01, Q18 = A (owner). D-Q18: tool-layer families are not swept here** (ToolSurface, Hints, ToolMetadata, ToolVocabulary, ResultDelivery; 65 files). Phase 6 moves them to `Services.*` in one rename.
- **2026-12-01, Q19 = A (owner). D-Q19: error vocabulary, lookup and call context go to the hub plan** with the five hubs (Phase 4.1b rewrites the exception channel; `ToolCallContext` has eight role users).
- **Implementer defaults (no longer open):**
  - Q10: the family folder name is the namespace segment is the family column of [reference_common_family_map.md](../../references/reference_common_family_map.md) (the one definition).
  - Q11: one commit per family; `HOLD` on the family's files and the dry run's affected files while it runs.
  - Q12: the map doc supersedes roadmap Appendix B; a row that a dry run proves wrong is corrected in the map in the same commit.
  - Q13: order is the step order below (smallest and most leaf first, extension-class families last).
  - Q14: no global `<Using>` for a family namespace (D-Q91); each consumer file gets an explicit `using`.
  - Q15: path-keyed baselines (`docs/known-*.txt` keys such as `RoslynSentinel.Common/File.cs::Member`, and the ratchet tests that name Common paths) are updated in the same slice as the folder move.
  - Q17: `Data` is one namespace (`Common.Data`) for the 54 leaf records; per-type moves to the consumer's area are Phase 6 DTO moves.
  - Q21: the recipe tries `MoveFile(namespaceHandling: update)` first (one call moves and sets the folder namespace); Step 2 probes it after the fix. If its dry run is not ok, the recipe falls back to `MoveFile(keep)` then `ChangeNamespace(matchFolder: true)`.
  - Q22: a family that contains a `[StartupSettingGroup]` type (`StartupSettings.Discover` orders groups by `Type.FullName`, `StartupSettings.cs:88`) also runs `ConfigurationReferenceFreshnessTests` and `EnvVarDeclarationGuardTests` in Tests.ModelEval, which the script excludes by default: pass `-Projects RoslynSentinel.Tests.Basic,RoslynSentinel.Tests.ModelEval` (the list replaces the default set, so Tests.Basic with the ratchet fixture is named too; a `-Projects` run does not reset the full-run marker). Steps 6, 7, 9, 10, 11, 13 and 14 hold such types (`RepoRootLocator`, `ScratchRoot`, `ServerInstancePaths`, `LlmOptions`, `ToolTelemetry`, `NearMissOptions`, `ReplaceSnippetOptions`, `IdleRestartOptions`, `LoopLatchOptions`, `OrientationBreakerOptions`, `ErrorPolicyOptions`, `EolPolicyOptions`), so their Done-when includes that run.
  - Q23: a type name inside error text (`ToolResultMarshaller.cs:145` writes `returnType.FullName`) changes with its namespace; the Data slice greps the tests for that wording and records the change in its commit message. No other wire text changes.
- **2026-12-01, Q20 (revised after the readiness review, owner). D-Q20: the RESCOPE cap counts files only: a slice whose dry run rewrites more than 500 files (production and test) is a RESCOPE to the owner.** No project cap. `FilePathWrapper` (1520 reference sites, 14 projects, blastRadius) moves last, in its own final Paths commit. Rejected: exempting it, keeping the 250-file / 6-project cap.

- **2026-12-01, Readiness (plan-design): independent review clean at dc2b9343.** Round 1 found 10 items, round 2 found 5 more (stale Q7-Q9 wording, `-Projects` replacing the default project set, commit-before-run order, ModelEval coverage per family, Step 12 route); all fixed in this revision. Accepted open item: the unique-file count of the `FilePathWrapper` commit against the 500-file cap is unmeasured (a defined RESCOPE if exceeded).

## Execution rules

Run mode: Batched, one orchestrator for the whole plan. The slices are sequential (each rewrites consumer files across projects), a slice is a few tool calls, and a final verification run is needed; no step needs the owner.

**Slice recipe** (every family step; `X` = the family, rows from the map doc where the family column = `X`):
1. Dispatcher: `Git(status)` clean for the affected files; `ListAgents` for peer sessions; no slice starts while a peer holds affected files.
2. `MoveFile(namespaceHandling: update, dryRun: true)`: one `{sourcePath, destinationPath}` pair per file, `RoslynSentinel.Common/<file>` (or its current subfolder path, e.g. `RoslynSentinel.Common/Workspace/<file>`) -> `RoslynSentinel.Common/X/<file>`. If ok, run it for real; the destination folder gives `RoslynSentinel.Common.X`. If not ok (Q21), use `MoveFile(keep)` for real, then step 3.
3. (fallback route) `ChangeNamespace(filePath: "RoslynSentinel.Common/X", matchFolder: true, dryRun: true)`, then for real. Apply the D-Q20 cap (500 files) to the dry run's `affectedFiles`.
4. `Build` 0 errors. Fix path-keyed baselines (Q15): the ratchets keyed by `"RoslynSentinel.Common/<File>.cs::Member"` (`BareFileWriteRatchetTests`, `NewlineLiteralRatchetTests`, `WhitespaceRatchetTests`, `FirstMatchRatchetTests`, `AppliedChangeSummaryConstructionRatchetTests`, `ToolHintRatchetTests`) and the bare-path `docs/known-*.txt` lists such as `known-services-namespace-users.txt`; find the stale keys by running the ratchet filter below. Grep the moved types for `FullName`/`nameof`/string uses (Q23, Q22).
5. Remove the moved files from `docs/known-common-root-namespace-files.txt`.
6. Dispatcher: commit first (`Plan: plan_common_family_namespace_sweep` and the `Co-Authored-By` trailer), then start the ratchet run on that commit detached: `Start-Process pwsh -ArgumentList '-NoProfile','-File','<repo>\scripts\Invoke-WorktreeTests.ps1','-WorktreeRoot','c:\tmp\rs-testtrees','-Ref','<commit>','-Filter','FullyQualifiedName~CommonFamilyNamespaceRatchetTests','-WithRatchets' -WindowStyle Hidden` (add `'-Projects','RoslynSentinel.Tests.Basic,RoslynSentinel.Tests.ModelEval'` when Q22 applies); read earlier results (`c:\tmp\rs-testtrees\_results\...\summary.json`) before the next commit.

| Step | Families (files) | Edits and tools | Call sites measured (blastRadius 2026-12-01, readiness review) | Lane |
| --- | --- | --- | --- | --- |
| 1 | ratchet test, baseline | 2 new files | none | implementer D1 |
| 2 | gate | server restart, 3 dry runs | none | dispatcher |
| 3 | RepoQuery 1, ContentHash 3, Utilities 2, AnalyzerRules 3 | 4 recipes | not measured; dry run per family | implementer-senior |
| 4 | Data 54 | 1 recipe | `ReferenceInfo` 7 sites / 3 projects; union not measured | implementer-senior |
| 5 | ChildProcess 2, Locking 2 | 2 recipes | `ChildProcessCapture` 29 sites / 10 projects (grounding) | implementer-senior |
| 6 | Paths 7 | 1 recipe, `FilePathWrapper` last | `FilePathWrapper` 1520 sites / 14 projects | implementer-senior |
| 7-13 | one to two families each, 3 to 17 files | 1-2 recipes | `ToolTelemetry` 42 sites / 5 projects, `HaltInfo` 12 / 3; rest not measured | implementer-senior |
| 14-15 | LineEndings 12, BuildModel 3 (extension classes) | 1 recipe each | `EolUtilities` 22 files / 110 references (dry run) | implementer-senior |
| 16 | closing | doc edits, runs | none | dispatcher |

Dry runs are measured per slice; the D-Q20 cap (500 files) turns a surprise into a RESCOPE.

Why senior and not sweep: the sweep lane's current tier (`implementer-tiers.json`, S0) allows one operation and 8 files; a family slice is two operations plus baseline fixes, so a Haiku slice would fail its own preflight. The senior implementer does the recipe in one foreground dispatch.

Overlap: a peer session holds the untracked draft `plan_services_docs_engine_pilot.md` (Phase 4.1: `DocumentationTools`, `DocTrailerEngine`, new `Services.*` projects). Every slice here edits `using` lines in consumer files across all projects, so a slice that finds a peer-held file in its dry run's `affectedFiles` waits (recipe step 1); the baseline is pinned by the commit each slice starts from, not by a HOLD message. PWM P1 (`plan_pwm_di_role_registration`, APPROVED, not started) edits the Workspace family, which this plan does not touch.

## Steps

### Step 1 - Ratchet test and baseline
- Files: `RoslynSentinel.Tests.Basic/CommonFamilyNamespaceRatchetTests.cs` (new), `docs/known-common-root-namespace-files.txt` (new). The map doc [reference_common_family_map.md](../../references/reference_common_family_map.md) is already committed with this plan.
- Depends on: none
- Effect: text-neutral (test and data only).
- Change: a source-scan fixture mirroring `LayeringRatchetTests` (baseline plus shrink-only; its helpers `RepoRoot`, `IsExcludedPath`, `LoadBaseline` are private, so the new fixture carries its own small copies: it scans `namespace` declarations, not usings). Two tests: (1) `RootNamespaceFiles_AreExactlyTheBaseline`: the set of `RoslynSentinel.Common/**/*.cs` files whose namespace is exactly `RoslynSentinel.Common` equals the baseline, in both directions (a new root file fails; a baseline entry that no longer qualifies fails, so the list only shrinks). (2) `FamilyFolders_FilesMatchTheirFolderNamespace`: every file under a `RoslynSentinel.Common/<Folder>/` folder, except the exempt folders `ToolSurface`, `Workspace`, `AgentLoop` (mixed or hub content) and `Configuration` (its 3 files declare plain `Common` until Step 12, which removes this exemption), declares `RoslynSentinel.Common.<Folder>`. Mark the fixture `[Category("Ratchet")]` like `LayeringRatchetTests` (`:19-20`) so the dispatcher's `-WithRatchets` runs pick it up. The baseline starts as every current root-namespace file (312 on 2026-12-01: 324 minus 12 files in other namespaces), one repo-relative path per line, sorted; `.txt` is not git-ignored (checked).
- Test table: `RootNamespaceFiles_AreExactlyTheBaseline` (behaviour: D-Q4, D-Q1; fixture: in-process source scan of `RoslynSentinel.Common/**/*.cs`; asserts: set of root-namespace files equals the baseline set, reporting extra and missing paths; pass: both differences empty); `FamilyFolders_FilesMatchTheirFolderNamespace` (D-Q2, D-Q1, Q17; same fixture; asserts: list of files whose namespace differs from `RoslynSentinel.Common.<Folder>` is empty outside the exempt folders; pass: empty list). No process, no text assert.
- Done when: `Build` 0 errors; `RunTest` of the class passes (dispatcher); the baseline lists exactly the files declaring plain `RoslynSentinel.Common`.
- Defaults: baseline paths use forward slashes like `known-services-namespace-users.txt`; a file with a block-scoped single namespace counts as that namespace.
- Effort: S

### Step 2 - Gate: the ChangeNamespace fix works live
- Files: none (probe).
- Depends on: none (commit `dc2b9343` is in HEAD).
- Effect: text-neutral.
- Change: dispatcher restarts its own server (`RESTART` standing authorization; no subagent mid-operation), checks `lastLaunch.servedSha` in `McpServerStatus`, enables `ChangeNamespace` (`McpToolsetControl`) and repeats the two dry runs: `ChangeNamespace(filePath: "RoslynSentinel.Common/WorkspaceMutatorEolExtensions.cs", newNamespace: "RoslynSentinel.Common.LineEndings", dryRun: true)` must report ok with the `ResolveEolAsync` caller files gaining a using; the same dry run on `EolUtilities.cs` must still report 22 files / 110 references; then `MoveFile(namespaceHandling: update, dryRun: true)` of the 12 LineEndings files into `RoslynSentinel.Common/LineEndings/` is probed (Q21) and its result recorded in the commit message of Step 3, which names the route the recipe uses; `ChangeNamespace(filePath: <folder>, matchFolder: true)` is first probed in Step 3 after the move.
- Done when: the dry runs are ok (the `MoveFile(update)` probe may fail without failing the step: the recipe then uses the fallback route). If the extension dry run still refuses, Steps 14-15 are removed from this run and reported to the owner; Steps 3-13 proceed.
- Defaults: a changed affected-file count within 10% is not a failure.
- Effort: S

### Step 3 - RepoQuery, ContentHash, Utilities, AnalyzerRules (9 files)
- Files: the map rows with family `RepoQuery`, `ContentHash`, `Utilities`, `AnalyzerRules` (9 files in all), plus the baseline txt.
- Depends on: Step 1
- Effect: text-neutral.
- Change: four recipes, one commit each; the first is the route pilot (note affected-file counts and any tool finding in the commit message).
- Done when: the four folders exist with matching namespaces, `Build` 0 errors, `CommonFamilyNamespaceRatchetTests` green.
- Defaults: a wrong map row (a file belongs to another family) is moved to the right family and the map doc corrected.
- Effort: S

### Step 4 - Data (54 files)
- Files: the map rows with family `Data`, plus the baseline txt and any path-keyed baseline the dry run names.
- Depends on: Step 3
- Effect: text-neutral.
- Change: one recipe; `MoveFile` takes up to 200 files per call, `ChangeNamespace` one folder call.
- Done when: `Common/Data/` holds the 54 files in `RoslynSentinel.Common.Data`; build and ratchet green.
- Defaults: a file whose type turns out to have behaviour is left out and its row corrected; Q20 cap applies.
- Effort: M

### Step 5 - ChildProcess, Locking (4 files)
- Files: map rows `ChildProcess` (2), `Locking` (2). `ChildProcessCapture.cs` uses unqualified `System.Diagnostics.Process`; the namespace is `ChildProcess`, not `Process`.
- Depends on: Step 4
- Effect: text-neutral.
- Change: two recipes. Both families touch process spawning, so the final full run (Step 16) must cover them.
- Done when: both folders match; build and ratchet green.
- Defaults: none beyond the recipe.
- Effort: S

### Step 6 - Paths (7 files)
- Files: map row family `Paths` (7), including `Workspace/SolutionPathResolver.cs` (it moves out of the `Workspace/` folder, so its source path is `RoslynSentinel.Common/Workspace/SolutionPathResolver.cs`). `FilePathWrapper` has the widest consumer set (1520 sites / 14 projects) and moves last.
- Depends on: Step 5
- Effect: text-neutral.
- Change: two commits: first the six other files (one recipe), then `FilePathWrapper` alone (a second recipe on the same folder). Stale keys to fix: `BareFileWriteRatchetTests.cs:159` (`FileIoHelper`) and any other the ratchet run names. (`PathComparisonRatchetTests:155` and `:207` key `DocumentLookup.cs` and `PersistentWorkspaceManager.cs`, which are deferred files: untouched here.)
- Done when: build and ratchet green after each commit.
- Defaults: D-Q20 cap (500 files) applies per commit; over it for `FilePathWrapper` is a RESCOPE to the owner.
- Effort: S

### Step 7 - Llm, Telemetry (8 files)
- Files: map rows `Llm` (5), `Telemetry` (3).
- Depends on: Step 6
- Effect: text-neutral.
- Change: two recipes. 26 of the 33 files of project AgentLoop declare `Common.AgentLoop`; do not touch them.
- Done when: both folders match; build and ratchet green.
- Defaults: none beyond the recipe.
- Effort: S

### Step 8 - Migration (8 files)
- Files: map row family `Migration` (8). `BatchTypes.cs` is a deferred MULTI file and stays.
- Depends on: Step 7
- Effect: text-neutral.
- Change: one recipe.
- Done when: build and ratchet green.
- Defaults: `MigrationEnvelope<T>` has one test consumer only; move it with its family.
- Effort: S

### Step 9 - Snippets (17 files)
- Files: map row family `Snippets` (17; the batch-miss and near-miss types left in Common by the Engines.Core move).
- Depends on: Step 8
- Effect: text-neutral.
- Change: one recipe; `DiffEngine` and `BatchFailureMessage` are judgement rows (map notes): if the dry run shows edit-application consumers dominate, correct the row and leave the file for the hub plan.
- Done when: build and ratchet green.
- Defaults: the family stays `Snippets` even if it ends below 17 files.
- Effort: S

### Step 10 - Lifecycle (12 files)
- Files: map row family `Lifecycle` (12; for example `ServerBinaryStaleness`, `RuntimeStateRetention`, `ResponseGatedProcessExit`, `LaunchBuildMarker`; read the exact rows from the map). `UnrecoverableBreakerAttribute` is CallGuards (Step 11), not here.
- Depends on: Step 9
- Effect: text-neutral.
- Change: one recipe. `ServerBuildInfo` is a type of the deferred `SentinelCallToolResult.cs` and stays. Stale key to fix: `docs/known-services-namespace-users.txt` entry `LaunchBuildMarker`.
- Done when: build and ratchet green.
- Defaults: none beyond the recipe.
- Effort: S

### Step 11 - CallGuards (12 files)
- Files: map row family `CallGuards` (12, including `UnrecoverableBreakerAttribute.cs`, which declares plain `namespace RoslynSentinel;` today, and `HaltInfo`, `OrientationCircuitBreaker`).
- Depends on: Step 10
- Effect: text-neutral.
- Change: one recipe. Stale keys to fix: `docs/known-services-namespace-users.txt` entries `HaltInfo` and `OrientationCircuitBreaker`. The attribute's users resolved it through the parent namespace `RoslynSentinel`; the dry run must show them gaining a `using` (or the build fails and the file is left for a RESCOPE). Its reflection (`UnrecoverableBreakerAttribute.cs:84`, assembly-name filter) is namespace-independent.
- Done when: build and ratchet green.
- Defaults: a file the dry run shows tied to the deferred `ToolCallContext` is left out and its map row corrected.
- Effort: S

### Step 12 - Configuration (9 files, 3 already in the folder)
- Files: map row family `Configuration` (9, of which `ExternalEnvironmentSettings.cs`, `StartupSetting.cs`, `StartupSettings.cs` already sit in `Common/Configuration/` declaring plain `Common`, so 6 files move and the folder ends with 9); remove `Configuration` from the exempt folders of `FamilyFolders_FilesMatchTheirFolderNamespace` (Step 1) in this commit (`RoslynSentinel.Tests.Basic/CommonFamilyNamespaceRatchetTests.cs`).
- Depends on: Step 11
- Effect: text-neutral.
- Change: `MoveFile` of the 6 (`keep`, by design: `update` would give the 3 existing files no namespace change), then `ChangeNamespace(filePath: "RoslynSentinel.Common/Configuration", matchFolder: true)` over the folder, which covers all 9. `StartupSettings.Discover` orders groups by `Type.FullName` (`StartupSettings.cs:88`); `ConfigurationReferenceRenderer.cs:102` only builds a title dictionary by `type.Name`, and `docs/generated/configuration.md` is alphabetical by title, so no doc pins the discovery order (hypothesis: nothing depends on it; verify by the tests below).
- Done when: build and ratchet green; `EnvVarDeclarationGuardTests` (scans `RoslynSentinel.Common/Configuration/`, `:32`) and `ConfigurationReferenceFreshnessTests`, both in `RoslynSentinel.Tests.ModelEval`, green (run with `-Projects RoslynSentinel.Tests.ModelEval`).
- Defaults: a test that pins the group order is fixed to order by `Name` in the same commit.
- Effort: S

### Step 13 - ErrorPolicy (3 files move)
- Files: map row family `ErrorPolicy` (4 rows; `AgentLoop/ErrorPolicyDocument.cs` is one of them and stays in `Common/AgentLoop` with namespace `Common.AgentLoop` because it is shared with AgentLoop, so 3 files move).
- Depends on: Step 12
- Effect: text-neutral.
- Change: one recipe over the 3 files. `ErrorPolicyKindRatchetTests.cs:26` lists project names and `:115-120` helper code for the deferred `MissingTargetKinds`, so neither is stale; run the class anyway.
- Done when: build and ratchet green; `ErrorPolicyKindRatchetTests` green.
- Defaults: none beyond the recipe.
- Effort: S

### Step 14 - LineEndings (12 files, one extension class)
- Files: map row family `LineEndings` (12; `WorkspaceMutatorEolExtensions` is the extension class; `Workspace/EolPrePass.cs` and `EolPrePassResult.cs` move out of the `Workspace/` folder).
- Depends on: Step 2 passed, Step 13
- Effect: text-neutral.
- Change: one recipe. Probe record: the `MoveFile(keep)` dry run of 8 of these files was ok and `EolUtilities` alone rewrites 22 files / 110 references; the extension class needs the Step 2 fix.
- Done when: build and ratchet green; `WorkspaceResolveEolTests` and the `EolUtilitiesTests` class green.
- Defaults: if the Q20 cap is hit, move the 8 non-extension files first and the extension and Workspace-folder files in a second commit.
- Effort: M

### Step 15 - BuildModel (3 files, one extension class)
- Files: map row family `BuildModel` (3; `DiagnosticReport.cs` holds extension classes).
- Depends on: Step 2 passed, Step 14
- Effect: text-neutral.
- Change: one recipe.
- Done when: build and ratchet green.
- Defaults: none beyond the recipe.
- Effort: S

### Step 16 - Closing
- Files: `docs/known-common-root-namespace-files.txt`, [reference_common_family_map.md](../../references/reference_common_family_map.md), the roadmap, `docs/current/TODO.md`.
- Depends on: Steps 3-15
- Effect: text-neutral.
- Change: dispatcher verifies the baseline holds exactly the deferred files (hub, tool-layer, MULTI, and the two folders `Workspace/` and `ToolSurface/` that this plan exempts); corrects the map doc; updates the roadmap (Phase 4.0b done for these families, the remaining sweep named as the hub plan, Appendix B counts replaced by the map's totals); adds a TODO.md line for the hub plan (written after Phase 4.1 and PWM P1); checks `docs/generated/todo_markers.md` (it links Common file paths; regenerate it if a generator or freshness test flags it); starts `-Suite fast` and then `-Suite full` (process-spawning code moved, Step 5), each as two runs: the default set, and `-Projects RoslynSentinel.Tests.ModelEval` alone for the configuration guards (the default set excludes ModelEval; a `-Projects` run does not reset the full-run marker, so the default full run is the one that counts). Records the results.
- Done when: fast and full runs show 0 failures (re-run a failure alone); roadmap and TODO updated; plan closed.
- Defaults: the findings from the slices (tool gaps, wrong rows) are recorded as lines in INBOX, not fixed here.
- Effort: S

## Out of scope

- Moving files out of `Common` (Phase 6); wire text changes; the exception channel (Phase 4.1b).
- Hub families, tool-layer families, the four MULTI files, `ToolEnums.cs`, `BatchTypes.cs`, `ToolException.cs` (see D-Q3, D-Q5, D-Q18, D-Q19).
- The `ChangeNamespace` leftover (redundant using when a global using exists) and other tool limits in TODO.md.

## Risks and open decisions

- Overlap with Phase 4.1 (peer session): see Execution rules; a long-held peer file stalls a slice, not the plan.
- The map is name-based for most rows (body-unverified); wrong rows are corrected as slices run.
- Consumer counts are unmeasured for most families; the Q20 cap turns a surprise into a RESCOPE.
- Step 2 can fail (live fix not as unit-tested); Steps 14-15 then drop out of the run.
- Text-neutral caveats found by the readiness review: `ILogger<ToolTelemetryFlusher>` (`ServiceRegistrationExtensionsBasic.cs:104`) changes its logged category string (log text only; no `AddFilter` or category config exists); `ToolResultMarshaller.cs:145` writes `returnType.FullName` into an error message (Q23). Not traced: type names written into JSON blobs (`MigrationLedger`, `LedgerData`); the Migration slice checks them.
- Decisions D-Q10 (folder = map family), D-Q14 (no global using) and D-Q16 have no automated check: they are verified by each slice's review and Step 2.
- Readiness gate: round 1 found 10 items (fixed in this revision); round 2 pending.

# Plan: Convert the Advanced services to domain results and move them into `RoslynSentinel.Services.Advanced`

**Status:** DRAFT 2026-12-13. Part 2 (Steps 4-8). Readiness review not run; it waits for the rewrite tool.

**Part of:** [layering roadmap](plan_roadmap_layering_and_project_splits.md), the `Services.Advanced` extraction, part 2 of 2. Part 1
(Steps 1-3, [plan_extract_advanced_services.md](plan_extract_advanced_services.md)) must be IMPLEMENTED first.

## Problem

`RoslynSentinel.Services.Basic` holds the Basic `*Service` classes and `Tools.Basic` holds only tool classes and their wiring (roadmap
Phases 5.1 and 5.2, [plan_move_basic_services_into_services_basic.md](closed/plan_move_basic_services_into_services_basic.md)). The Advanced
flavor has no counterpart. Owner request 2026-12-12: do the same for `Tools.Advanced` with a new `RoslynSentinel.Services.Advanced`.

Goal: `Tools.Advanced` holds tool classes (thin, building the envelope), its DI file and types only tools use; services return domain
results. Wire text, DTO properties and tool schemas do not change. `Tools.Experimental` is not included.

Grounding (2026-12-12/13, `explore-tier2` sonnet passes, at or after 3af3afca; nothing built):

- 9 tool classes, 50 tools; only the two SubAgent classes have a service. Over 1,500 lines: only `AsyncifyTools` (4,060).
- `EnvelopeReferenceRatchetTests` counts `SentinelCallToolResult` tokens per file name in `Services.*` and `Engines.*`, not in `Tools.*`.
- 320 `new SentinelCallToolResult` sites: 181 success, 59 catch blocks, 80 others.
- `Tools.Advanced` does not reference `Services.Basic`; `Services.Advanced` does not need it.
- Overlap: an uncommitted split of `Common/Data` by another session was in the tree on 2026-12-13 (touches a `using` in `ScanTools.cs` and
  four `Tests.Tools.Advanced` files). `plan_common_hub_family_namespace_sweep.md` rewrites `using` lines.

### Tool probes (dry runs)

| Route | Target | Result |
| --- | --- | --- |
| `ExtractClassWithForwarders` (2026-12-12, e8044386) | `AsyncifyTools` (16), `AdvancedRefactoringTools` (10), `QualityTools` (5), `IntelligenceTools` (7), `GenerationTools` (4), `CommentingTools` (1) | `dry_run_ok`; `AsyncifyTools` warns `DuplicatedCompanion` for two uplift helpers |
| `ExtractClassWithForwarders` | `ScanTools` (6) | refused `SharedMutableState` on static `scan_descriptors` |
| move runner over HTTP (2026-12-13, build 72e751eb, throwaway worktree) | extract, `MoveFile`, `ChangeNamespace`, quick build on `CommentingTools`; `UndoChange` from a new server | all applied |
| `MoveType(outerScope)` (2026-12-13) | `ScanTools.DetectorId` | fails: `NotFound` for a nested enum (INBOX) - hand edit instead |
| `MoveType(outerScope)` | `ScanTools.ScanDescriptor` | rejected while `DetectorId` is still nested |
| `MoveMember` | `scan_descriptors`, `ScanOptions`, `WithRuleStates` | refused (they use `ScanDescriptor`, `_config`); rerun for `scan_descriptors` alone after the two types move (not probed) |

## Decision

- **2026-12-12 D1 (owner, Q1 = B):** convert the Advanced services to domain results while extracting; no envelope baseline rows.
- **2026-12-12 D2 (owner, Q2):** implementer defaults I1-I6 below.
- **2026-12-12 D3 (owner):** wanted: a script that takes the list of moves and generates a script driving an HTTP instance of the server.
- **2026-12-13 D4 (owner, Q3 = A):** a pass-through exception carries a finished `ResultError` to the wire unchanged.
- **2026-12-13 D5 (owner, Q4):** generator outline approved. Built: `scripts/New-MoveScript.ps1`, `scripts/roslynsentinel-movedriver.ps1`.
- **2026-12-13 D6 (owner, Q5 = A):** the envelope rewrite gets a tool first:
  [plan_envelope_unwrap_tool.md](plan_envelope_unwrap_tool.md) (Q6 = A, a separate on-demand tool), which also adds the pass-through
  exception. The extraction does not wait for it.

Implementer defaults:

- I1 Sub-namespaces by area: `Asyncify`, `Scan`, `Refactoring` (advanced refactoring, commenting), `Generation`, `Analysis` (quality,
  intelligence), `SubAgent`.
- I2 `ILogger<XxxTools>` becomes a plain `ILogger`; tools build services with `new`; DI registration and `TaskEnabledToolsHelper` stay.
- I3 Statics the services need move to the service side first; the duplicated uplift helpers keep only the service copy.
  `DescribeAdvancedToolOptions` (synchronous, sets `Hints`, describes the tool surface) stays in `QualityTools` with its option builders,
  so `ScanTools.ScanOptions` and `GenerationTools.GenerateOptions` stay where they are.
- I4 No class splits, including `AsyncifyService` (about 3,950 lines).
- I5 Moving tests into `Tests.Services.Advanced` is a later item; a guard test keeps `*Service` types out of `Tools.Advanced`.
- I6 Not run concurrently with the namespace sweep or another session's edits to `Tools.Advanced`.

### Design review (checklist 1-7, 2026-12-13)

| Item | Result |
| --- | --- |
| 1-3 types, shared values, reuse | pass: no new DTO; the pass-through exception and rewrite tool are reused |
| 4 layering, size | justified: `AsyncifyService` moves over 1,500 lines unsplit (I4), as Basic did |
| 5 blast radius | tool signatures unchanged; tests that name statics or reflect on tool fields are listed per step |
| 6 structured | pass |
| 7 simplicity | the simplest version (move, add baseline rows) was rejected by D1 |

## Execution rules

Run mode: Batched. Main session: the runner and tool calls of Steps 4 and 6, and Step 8. Orchestrator: Step 4's refused methods, Steps 5
and 7.

- `Build` 0 errors before every commit; one commit per step, `Plan: plan_move_advanced_services_into_services_advanced` trailer.
- Extraction, moves and conversion are run with `scripts/New-MoveScript.ps1` (dry run with `-DryRunOnly` first). Move files are kept under
  the scratch root and quoted in the step's Done note.
- "Clean tree" means no modified or untracked `.cs`, `.csproj`, `.slnx`. Run `Git(status)` and `ListAgents` before Steps 4 and 6.
- Line anchors are from 2026-12-13 and are re-checked before each step.

| Step | Files | Lane | Effort |
| --- | --- | --- | --- |
| 4 conversion | 8 services, 7 tool classes | main session (tool), implementer-senior (refusals) | L |
| 5 project wiring | about 10 | implementer-senior | S |
| 6 move and namespaces | about 17 moved | main session (runner) | M |
| 7 guard test and docs | about 5 | implementer | S |
| 8 verify and close | docs | main session | S |

## Steps

### Step 4 - Convert the services to domain results
- Files: the 7 new services, `SubAgentService.cs`, `SubAgentEvalService.cs`, their tool classes
- Depends on: part 1 IMPLEMENTED, and `plan_envelope_unwrap_tool` IMPLEMENTED with the server restarted on its commit
- Effect: text-neutral on the wire, except that a cancelled call may rethrow instead of returning a `Cancelled` envelope
- Change: `UnwrapResultEnvelope` per service (`errorPolicy` keep-valid) through the move runner; then hand-convert the refused methods. Known
  hand work: the synchronous `GetAsyncMigrationState`, `ResetMutationBreaker`, `GetMutationBreakerStatus`, `GenerateClassesFromJson`;
  `RunScanDetector` (reads its own envelope, `ScanTools.cs:74-94`); `.Ok`/`.Fail` sites (`ScanTools.cs:697,797,839,900`); `Task.FromResult`
  (`ScanTools.cs:845,850`); the SubAgent `Failure` helpers; `ArgumentException` mapping (`ScanTools.cs:805`) so
  `BatteryTwentyTwoTests` (:66) still gets `InvalidArgument`.
- Done when: `Build` 0 errors; `Search` finds no `SentinelCallToolResult` in any `*Service.cs` of the project;
  `EnvelopeReferenceRatchetTests`, `Tests.Tools.Advanced`, `Tests.Asyncify`, `Tests.Harness` pass; no service returns an envelope inside a
  `Task<object>`.
- Defaults: more than 15 refused methods stops the step (`TOOL-GAP:`); a test pinning cancellation
  (`MigrationScanResultTests` T9) is updated only if it fails for that reason alone.
- Effort: L

### Step 5 - Create `Services.Advanced`
- Files: new `RoslynSentinel.Services.Advanced.csproj`, `RoslynSentinel.slnx`, csproj of `Tools.Advanced`, `Tests.Asyncify`,
  `Tests.Harness`, `Tests.Tools.Advanced`, `Tests.ModelEval`, `Tests.Services.Advanced` (stale comment);
  `TestPlacementRatchetTests.cs:25-31`, `ErrorPolicyKindRatchetTests.cs:29`, `OperationResultCodeSweepTests.cs:16-33`; generated docs
- Depends on: 4
- Effect: text-neutral
- Change: properties copied from `Services.Basic`; `ProjectReference` to `AgentLoop`, `Common`, `Git`, `Engines.Core`, `Engines.Basic`,
  `Engines.Advanced`, `Services.Core`; global usings `RoslynSentinel.Common`, `.Common.Utilities`; no `Services.*` global using;
  `InternalsVisibleTo RoslynSentinel.Tools.Advanced`; `Tools.Advanced` and the test projects reference it; add it to the three lists; run
  `scripts/Generate-ArchitectureMap.ps1`.
- Done when: solution loads and builds with 0 errors; `ArchitectureDocFreshnessTests`, `LayeringRatchetTests` and the three list tests pass.
- Defaults: a compile-found missing reference or grant is added and recorded.
- Effort: S

### Step 6 - Move files and namespaces
- Files: to `Services.Advanced/<Area>/`: `Asyncify`: `AsyncifyService`, `AsyncMigrationDiagnostic`; `Scan`: `ScanService`, `DetectorId`,
  `ScanDescriptor`, `ScanDetectorCatalog`, `ScanDetectorRuleMap`, `ScanDetectorResult`; `Refactoring`: `AdvancedRefactoringService`,
  `CommentingService`; `Generation`: `GenerationService`; `Analysis`: `QualityService`, `IntelligenceService`; `SubAgent`:
  `SubAgentService`, `SubAgentEvalService`, `SubAgentModelRun`, `SubAgentRunNaming`, `SubAgentChildServerLauncher`.
  Stays: the 9 `*Tools.cs`, `ToolServiceCollectionExtensionsAdvanced.cs`, `TaskEnabledToolsHelper.cs`
- Depends on: 5
- Effect: text-neutral on the wire; log categories change
- Change: move file with one `MoveFile` (`namespaceHandling: keep`) and one `ChangeNamespace` per area folder to
  `RoslynSentinel.Services.Advanced.<Area>`; add explicit `ModelContextProtocol.Protocol`/`.Server` usings where moved code relied on the
  project's global ones; re-key `BareFileWriteRatchetTests.cs:64`.
- Done when: `Build` 0 errors; `Tools.Advanced` holds 11 `.cs` files; no moved file declares `RoslynSentinel.Tools.Advanced`; the test
  projects of Step 4, `Tests.Server` and the ratchets pass.
- Defaults: a refusal the facts do not explain is `TOOL-GAP:` and stops.
- Effort: M

### Step 7 - Guard test and docs
- Files: new `Tests.Tools.Advanced/ToolsAdvancedProjectContentTests.cs`, `CLAUDE.md`, `reference_architecture_map.md`
- Depends on: 6
- Effect: none
- Change: `ToolsAdvanced_DeclaresNoTypeNamedService`, copied from `ToolsBasicProjectContentTests.cs:6-21`, over
  `typeof(ScanTools).Assembly`; CLAUDE.md "Architecture" names `Services.Advanced` within the 15 KB budget.
- Done when: the test passes; `scripts/Test-GuidanceHygiene.ps1` reports no budget finding.
- Defaults: no allow-list.
- Effort: S

### Step 8 - Verify and close
- Files: this plan, the roadmap, TODO.md
- Depends on: 7
- Effect: none
- Change: run the test projects of part 1 Step 1; restart on the final commit and make one call per area; record the later test move (I5).
- Done when: no failure (baseline is 0); live calls succeed; plan closed.
- Defaults: a new failure is fixed only if this plan caused it.
- Effort: S

## Tests

| Test | Behaviour | Asserts | Pass |
| --- | --- | --- | --- |
| `ToolsAdvancedProjectContentTests.ToolsAdvanced_DeclaresNoTypeNamedService` (new) | guard | offending names empty | after Step 6 |
| existing `Tests.Tools.Advanced`, `Tests.Asyncify`, `Tests.Harness` | behaviour unchanged by conversion and move | as today | green after Steps 4, 6 |
| `EnvelopeReferenceRatchetTests` | D1 | no new rows | green after Step 5 |

## Out of scope

- `Tools.Experimental`; moving tests to `Tests.Services.Advanced` (I5); splitting large classes; converting `Services.Basic`.

## Risks and open decisions

- The cross-project `MoveFile` into the new project (Step 6) has not been tried.
- Anchors in Steps 4-6 are re-grounded before this part is approved.

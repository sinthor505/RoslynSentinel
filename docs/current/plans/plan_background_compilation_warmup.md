# Plan: warm project compilations in the background after LoadSolution

**Status:** IN PROGRESS 2026-11-30. Steps 1-11 done (140e44f0, d4064eb1, d260225a, a4942351, a3a48f81, b38f0afd, c7de10cb, 1281dd37, e631fba3, 285f28ea, 23aec696); full suite 0 failures at 23aec696. Step 12 A/B done 2026-11-30 (result note in Step 12: keep `models` as default depth). Reload experiment decided 2026-12-07: the reload toggle defaults on. Left: that default flip and closing this plan (see "Decisions (todo review 2026-12-07)").

## Problem
The first tool call that needs compilations after a load or restart pays for building all of them.
`TypeConsumers(RoslynSentinel.Common)` took 44.5 s cold and 20.0 s warm on the live 27-project solution
(about 24 s of compilation build). Source: [idea_background_compilation_warmup.md](../ideas/idea_background_compilation_warmup.md).
Likely also affects `Search` (references, callers), `GetDiagnostics` and `Build` (unmeasured).

## Decision
After a load (and, opt-in, after a reload swap) the server runs a cancellable background warm-up of the loaded `Solution`: stage 1 builds
every C# project's compilation in parallel (about 5 s), stage 2 binds every tree's semantic model project by project in dependency
order (about 19 s more). The logic lives in `Engines.Core` (`CompilationWarmupEngine`, `CompilationWarmupCoordinator`); `Common` holds the
contracts, three startup settings and five one-line hook calls in `PersistentWorkspaceManager`; the production hosts register the
coordinator (test hosts get none). Depth (`off|compilations|models`, default `models`), the reload toggle (default off) and the reload
debounce (default 30 s) are startup settings. `McpServerStatus` reports the last pass. Measured in a scratch spike: first TypeConsumers
walk 33 s cold to 16 s warmed (warm 15 s); first `Search` references 7.2 s to about 4 s. See "Current design" and the Decision log.

### Decision log
- 2026-11-30 Q1 (investigation, settled): `PersistentWorkspaceManager._compilationCache` (`GetCompilationAsync`,
  `PersistentWorkspaceManager.cs:3947`) has zero production callers (`Search(references)` on the method and on
  `IWorkspaceReader.GetCompilationAsync`: only the two implementations, manager and `FakeWorkspaceManager`).
  `TypeConsumersEngine` (lines 45, 71, 97), `SymbolNavigationEngine`, `DiagnosticEngine` and quick `Build` call
  Roslyn `Project.GetCompilationAsync` on the `Solution` directly. Warming the server cache would help nothing;
  a warm-up must target the Roslyn `CurrentSolution`. Full `Build` shells out to `dotnet build` and is not helped.
- 2026-11-30 Q2 (investigation, settled): the cold/warm comparison is fair for the walk (`TypeConsumersEngine.cs:131`:
  planning always covers every kind). Caveat: the cold call was also the first after a restart, so the 24 s gap
  includes MSBuild load, JIT and metadata-reference loading, not only compilation (feeds Q3).

- 2026-11-30 Q10 (investigation, settled): no conflict today. Restore runs synchronously before load
  (`issues/issue_background_project_restore.md`, "What is known"); a future background restore reloads projects through
  the same workspace swap, so a per-swap cancel token (Q9) composes with it.
- 2026-11-30 Q3 (probe, settled): scratch spike `<scratch>\plan_design_background_compilation_warmup\spike`
  (MSBuildWorkspace, live 27-project `RoslynSentinel.slnx`, 10 logical cores, 2026-11-30 11:20-11:31, results in
  `spike_results.txt`, `spike_walk_results.txt`, `spike_walk_results2.txt`). Proxy walk = every `IdentifierName`/
  `GenericName` node `GetSymbolInfo`, projects in sequence like `TypeConsumersEngine.cs:~93`, trees parallel (8).
  | Warm-up before the walk | Warm-up wall | First walk | Second walk |
  | none (cold) | - | 33.1, 33.5 s (7.2, 7.6 s of it awaiting compilations serially) | 14.7 s |
  | `GetCompilationAsync` all projects, parallel | 5.2 s | 29.5, 28.6 s | 14.7, 15.7 s |
  | `Compilation.GetDiagnostics` all, parallel | 18.2 s | 22.9 s | 14.8 s |
  | per-tree `GetSemanticModel(tree).GetDiagnostics()`, parallel | 24.5 s | 16.2 s | 15.1 s |
  Conclusion: compilations alone remove only 4-5 s of the 18.5 s cold gap; binding method bodies through the per-tree
  semantic models removes all of it (first walk 16.2 vs warm 15.1). Peak working set about 1 GB in every mode, the
  walk itself reaches it, so a warm-up adds no peak. Engine-side parallel prefetch of compilations would save only
  about 2 s (5.2 s parallel vs 7.2-7.6 s serial). Hypothesis (to verify in acceptance): the models stay cached for
  the life of the compilation across a long idle gap and a GC.
- 2026-11-30 Q4 (probe, partly settled): first `FindReferencesAsync(ReadSource)` after open costs 7.2 s cold, 3.1-4.0 s
  after a compilation warm-up (about 6 s penalty, borderline against the idea doc's 5 s bar). Cold `GetDiagnostics`
  penalty not measured; becomes an acceptance measurement.

- 2026-11-30 Q5 (owner, settled): go. Rejected: no-go, opt-in-only, compilations-only. Why: the spike shows a measured full fix
  for the cold TypeConsumers gap and a 6 s cut on the first `Search` references.
- 2026-11-30 Q6 (owner, settled): staged warm-up. Stage 1 builds every project's compilation (about 5 s, parallel); stage 2
  binds every tree's semantic model (about 19 s more), projects in dependency order. Why (owner): Search is the more
  likely first call, so it gets the compilation gain quickly. Contention of stage 2 with a concurrent first call is Q12.

- 2026-11-30 Q12 (probe, settled): same spike, mode `staged` (stage 1 all compilations parallel, then stage 2 per-tree
  models project by project in dependency order, trees parallel at cap N; a first `FindReferencesAsync(ReadSource)` timed
  500 ms into stage 2; two runs each, 12:44-12:48, `spike_staged_results.txt`):
  | Stage-2 cap | Stage 1 | First Search references during stage 2 | Stage 2 total | Peak MB |
  | unbounded | 5.8, 5.9 s | 4.7, 4.9 s | 22.6, 23.2 s | 806, 799 |
  | 5 (half of 10 cores) | 5.7, 5.4 s | 4.7, 3.9 s | 28.3, 24.7 s | 772, 777 |
  | 2 | 5.6, 5.4 s | 4.1, 4.6 s | 37.0, 38.4 s | 778, 769 |
  Idle reference (compilations warmed, no stage 2): 3.1-4.0 s; cold with no warm-up: 7.2 s (Q3 table). Conclusion: stage 2
  adds at most about 1 s to a concurrent first Search, and the cap does not change that; a cap of half the cores costs only
  2-5 s of stage-2 time. Sequential projects in dependency order also lower peak memory (about 780 MB vs about 1040 MB for
  all-projects-parallel). Stage-2 cap candidate: `max(2, ProcessorCount / 2)` (source: this table).

- 2026-11-30 Q9 (owner, settled): trigger scope. The pass also starts after reload swaps (debounced reloads included), behind a
  debounce, controlled by environment variables: a toggle and the debounce delay, the reload-triggered pass off by default,
  switched on in the launch script to observe real usage. Rejected: load-only (the recommended option). Why (owner): reload
  frequency under peer edits is unmeasured, so measure it in live use. Consequences: the plan needs the env-var wiring (one
  definition per name, checklist item 2), a launch-script step, and a journal or telemetry way to read the effect (Q11: settled, a typed status field).
  Defaults stated for the implementer: a pass is cancelled on every swap and on `Dispose`; a write neither cancels nor restarts
  a pass; the pass snapshots `CurrentSolution` without holding `_solutionLock`. Debounce restarts on each swap; its default
  delay has no measured source (hypothesis, tunable through the env var).

- 2026-11-30 Q7 (owner, settled): option A. `CompilationWarmupEngine` in `Engines.Core` holds the logic (stage 1, stage 2, dependency
  order, cap); one small interface in `Common` (hook only); `PersistentWorkspaceManager` calls it from its post-load/swap code and
  cancels it per swap and in `Dispose`. Rejected: hosted service (needs a new signal anyway, polling lag), all inside the manager
  (fails item 4 and "Common is not a junk drawer"). Item-4 justification: about 15 lines in a 3,975-line `Common` class, because only
  the manager owns the swap.
- 2026-11-30 Q8 (owner, settled for defaults): the load-triggered pass (after LoadSolution or startup auto-load, stages 1-2) is on by
  default; the reload-triggered pass is off by default. Rejected: both off, both on. Implementer defaults for the knobs, following
  the `IdleRestartOptions` env-var plus `--arg` pattern (one definition per name, item 2): depth `off|compilations|models` (default
  `models`, applies to every pass), reload toggle (default false), reload debounce delay (default 30 s, no measured source,
  hypothesis). The stage-2 cap is computed, `max(2, ProcessorCount / 2)` (Q12 table), with no knob of its own: a knob needs a
  concrete user (item 7) and none is named.

- 2026-11-30 Q11 (owner, settled): typed warm-up status on `McpServerStatus` (named DTO: stage, trigger load/reload, per-stage
  milliseconds, outcome of the last pass). Rejected: log lines only. Why: the launch-script experiment must be readable and
  comparable without logs. Needs the schema-budget delta in phase 6 and agreement with the restore issue's status question.

- 2026-11-30 Q13 (owner, settled): leave the unused `_compilationCache` in place. A `// TODO` marker at its declaration plus one
  `docs/current/INBOX.md` line (steps below); the warm-up bypasses it. Rejected: correcting comment and proposal only, removal
  (a separate later step with the `PersistentWorkspaceManager` split). Why: the warm-up does not depend on it.

- 2026-11-30 Q14 (owner, settled): the reload-triggered pass runs after swaps only, not after in-place `.cs` folds (v1). Rejected:
  also after folds (churn unmeasured). A later `OnWorkspaceFolded(solution, version)` hook is the route if the live experiment asks for it.
- 2026-11-30 Q15 (owner, settled): live A/B thresholds as proposed (arms and counts superseded by Q17: three arms, two restarts per measurement, counts in Q17, same commit;
  metrics: first TypeConsumers, first `Search` references, `Search` references during stage 2). Outcome-to-action table:
  | Result | Action |
  | median first TypeConsumers (models) <= 32 s and in-window Search no more than 1 s worse than the `compilations` arm (Q17) | keep `models` as the default |
  | in-window Search more than 2 s worse than the `compilations` arm, or `Build` wall time up more than 10% | change the default depth to `compilations` |
  | recovery under a quarter of the cold-warm gap (models not retained) | park the feature (set default depth `off`, keep code) |
  | `off` arm already within 25 s of warm | uninformative: re-run after a long idle gap or a GC; do not decide |
  32 s = midpoint of 44.5 s cold and 20.0 s warm (`plans/closed/plan_type_consumers_tool.md:740`); the 10%, 1 s, 2 s and 25 s figures are
  owner-agreed guards without a measured source. Arm budget: 4 restarts, about 1 hour (superseded by Q17: 17 restarts, about 2
  hours). Stop rule: one repeat if the result is uninformative, then decide by owner.
- 2026-11-30 Q16 (owner, settled; from readiness finding F1): the coordinator is registered in the production hosts only, through a new
  extension method `AddCompilationWarmup` in `RoslynSentinel.Server.Advanced` called from `ServerStdio.cs` and `ServerHttp.cs` beside
  the `AddRoslynSentinelEnginesAdvanced()` line (lines 103 and 75 of the two host files). Rejected: registering it in `AddRoslynSentinelEnginesBasic` (43 call sites in 37
  files, including `TestEngines`, which builds the real manager: a pass would start in hundreds of tests, and test hosts would need an
  override). Test hosts therefore pass no warm-up (the manager and `ServerStatusTools` parameters are optional). Consequence: Step 4
  loses its DI edit; a new Step 4b adds the registration; a `ProjectReference` from `Server.Advanced` to `Engines.Core` is added only if
  the transitive reference through `Engines.Basic` does not compile (then `architecture_projects.md` regenerates in Step 10).
- 2026-11-30 Q17 (owner, settled; from readiness finding F3): the live A/B has three arms, `off`, `compilations`, `models`, two restarts
  per measurement (17 restarts, about 2 hours; the first estimate of 6 restarts was wrong: readiness review 2 found the first TypeConsumers, the 8 s Search and the 8 s Build each need their own restart). The in-window `Search` references (called 8 s after load, during stage 2) is compared with the
  same call in the `compilations` arm (no stage 2 running), so contention is measurable. Rejected: two arms (the contention rule
  could not trigger: the `off` arm's first Search is cold, 7.2 s, and a warm-up can only make it faster). The Q15 table reads
  "in-window Search more than 1 s (keep) or 2 s (change default) worse than the `compilations` arm".
- 2026-11-30 Readiness (plan-design): independent review clean at ec36cf5d (three rounds with the same explore-tier2 sonnet reviewer;
  round 1 findings F1-F9, round 2 findings N1-N6, round 3 three consistency findings; every finding fixed and the last round
  re-verified fixed; nothing built or run by the reviewer). Anchors in `PersistentWorkspaceManager.cs`, the host files and
  `ServerStatusTools.cs` probed with `ReplaceSnippet(action: validate)`.
- 2026-11-30 Readiness review 1 (explore-tier2, sonnet): findings F1-F9 applied: Q16 and Q17 added; F2 (constructor forwarding needs an
  explicit cast), F4 (reload test route), F5 (tests for stage order, pending-timer cancel, `Failed`, depth pass-through), F6 (logger
  resolved with `GetService ?? NullLogger`), F7 (`CatchAsync`, depth `Models`), F8 (line numbers, counts, stale text) and F9 (clear the
  stored reload solution after the timer fires) fixed in the steps below.

- 2026-11-30 Tool probes: `McpServerStatus(toolListing: inactive)` lists `ApplyDiff`, `ApplyUnifiedDiff` and others as inactive in
  claude-lean; `ReplaceSnippet`, `CreateFile`, `ReadFile` and `Member` are not in the inactive list, so the plan's routes are
  `CreateFile` (new files), `ReplaceSnippet` (`batchEdits`, `action: validate` dry run) and `Member`. `ReplaceSnippet(action: validate)`
  on `PersistentWorkspaceManager.cs` with anchors `SeedEditEffectsInBackground(GetSolutionRoot());` + `AttachAnalyzerRuleStore(...)`
  (post-load block) and `_compilationCache.Clear();` + `_lastLoadedAt = DateTime.UtcNow;` (swap) returned no diagnostics
  (2026-11-30). No tool needs `McpToolsetControl`. `CreateFile` has no dry run; new files are covered by the contract-skeleton
  `Build` gate.

## Current design (after Q1-Q17)
Built:
- `Common`: enums `CompilationWarmupDepth {Off, Compilations, Models}`, `CompilationWarmupTrigger {Load, Reload}`,
  `CompilationWarmupState {NotRun, RunningCompilations, RunningModels, Completed, Cancelled, Failed}`; records `CompilationWarmupResult`
  (projects compiled, trees bound, compilations ms, models ms) and `CompilationWarmupSnapshot` (state, trigger, depth, started UTC,
  workspace version, result); interface `IWorkspaceWarmup` (`OnSolutionLoaded(solution, version)`, `OnSolutionReloaded(solution, version)`,
  `OnWorkspaceSwapped()`, `OnManagerDisposed()`, `Status`); static `CompilationWarmupOptions` (`[StartupSettingGroup]`, scope
  `SettingScope.Server`): `--warmup-depth`/`ROSLYNSENTINEL_WARMUP_DEPTH` (default `Models`), `--warmup-on-reload`/
  `ROSLYNSENTINEL_WARMUP_ON_RELOAD` (default false), `--warmup-reload-debounce-ms`/`ROSLYNSENTINEL_WARMUP_RELOAD_DEBOUNCE_MS`
  (default 30000, min 0).
- `Engines.Core/CompilationWarmup/`: `CompilationWarmupEngine` (stage 1 all C# projects' compilations in parallel; stage 2 per-tree
  `GetSemanticModel(tree).GetDiagnostics()` project by project in dependency order, trees parallel at `max(2, ProcessorCount / 2)`;
  throws `OperationCanceledException` on cancel) and `CompilationWarmupCoordinator : IWorkspaceWarmup` (per-generation
  `CancellationTokenSource`, reload debounce timer, status). Registered in the production hosts only (Q16), through
  `AddCompilationWarmup` in `Server.Advanced`.
- `PersistentWorkspaceManager`: optional ctor parameter `IWorkspaceWarmup? warmup = null`; five one-line calls (post-load block after
  line 1097, `SwapInFreshWorkspaceLocked`, the reload swap call sites at 1822 and 3524, `Dispose`); no status accessor on the manager:
  `ServerStatusTools` reads `IWorkspaceWarmup.Status` directly.
- `McpServerStatusResult`: appended `CompilationWarmupSnapshot? CompilationWarmup = null`.
- `_compilationCache`: `// TODO` marker and one INBOX line (Q13).
Left out: removal of `_compilationCache`; any restart after a write or in-place fold; a stage-2 knob; a rebuild after writes.
Refinement of Q7 (not a reopen): the interface carries the lifecycle calls so the manager gains about 12 lines, not the 60-70 that
cancellation, debounce and status would add if kept in `Common`.
Fact found in phase 5: `OnDebounceTimerElapsed` folds changed `.cs` files in place (no swap; `ApplyInMemoryDocumentUpdatesAsync` call at
`PersistentWorkspaceManager.cs:1880`); only `.sln`/`.slnx`/`.csproj` changes, watcher overflow and writes to project files swap the
workspace. So the reload-triggered pass (Q9) fires only on swaps, not on ordinary `.cs` edits (Q14: settled, swaps only).

## Execution rules
Overlap: peer session roslynsentinel-4f (tab "PersistentWorkspaceManager slimming") has a DRAFT
`plans/plan_split_persistent_workspace_manager.md` that moves the code this plan edits (constructor, post-load block,
`SwapInFreshWorkspaceLocked`, the reload swap call sites at about 1822 and 3524, `Dispose`). Its owner decision on ordering is
pending; its recommendation is that this plan lands first and its plan relocates the hook calls unchanged. So the hook calls stay
one-line calls. It keeps `_compilationCache` removal out of scope (agrees with Q13). It also looked at a second file watcher to drive
the reload pass and rejected it (fires before the swap completes, never fires for `forceReload`/`LoadSolution`/startup, cannot hand
over the new `Solution` and version, restarts on the server's own writes), which confirms `IWorkspaceWarmup`. Q14 is settled as no; if the live experiment later asks for it, the route
is one more hook `OnWorkspaceFolded(solution, version)` called after the fold updates `CurrentSolution` (the `ApplyInMemoryDocumentUpdatesAsync`
call at line 1880 and its other callers), debounced in the coordinator. The pinned base for any step is the commit current at run
start; no run depends on the peer's draft.

Run mode: Batched. Thirteen steps (1-12 and 4b) in project lanes (`Common`, `Engines.Core`, `Server.Advanced`, tests), executed as
1; 2; (3 and 4); (5 and 6); (4b and 8); (7 and 9); 10; 11; 12 (out of run). The dispatcher builds and tests, implementers only edit.

Rules for every step:
- `Build` 0 errors before each commit; the test baseline is 0 failures (report any failing test as new); compare build warnings with
  `docs/known-build-warnings.*.txt`. One `Build`/`RunTest` at a time; the dispatcher builds, lanes edit.
- All C# reads and writes go through the MCP tools: `CreateFile` for new files, `ReplaceSnippet` (`batchEdits`) or `Member` for
  existing ones, `Search`/`GetFileOutline`/`ReadFile` for reads (probe record in the Decision log).
- ASCII-only punctuation. Pinned base: the commit current when the run starts.
- Step 1 is a contract skeleton: every later step relies on the final signatures written there. A signature that must change goes
  to RESCOPE, not a silent edit.
- Names marked `(new)` are created by the plan; every other name below was verified against source on 2026-11-30.

Sizing table (`.claude/implementer-tiers.json`: depth tier 1 = 3 files, 15 edits, 1 acceptance, 35 tool calls):
| Step | Files | Edits | Call sites | Projects | Lane |
| 1 | 3 new | 3 `CreateFile` | 0 | Common | implementer |
| 2 | 3 new | 3 `CreateFile` | 0 | Engines.Core | implementer |
| 3 | 1 | about 3 (`Member` bodies) | 0 | Engines.Core | implementer |
| 4 | 1 | about 8 (`Member` bodies, a `using`) | 0 | Engines.Core | implementer |
| 4b | 3 (1 new) | 1 `CreateFile`, 2 `ReplaceSnippet` | 0 | Server.Advanced | implementer |
| 5 | 3 new | 3 `CreateFile` | 0 | Tests | test-writer |
| 6 | 1 | 9 batch items | 5 hook sites | Common | implementer |
| 7 | 1 new | 1 `CreateFile` | 0 | Tests | test-writer |
| 8 | 1 | 4 | 0 (13 constructor call sites unchanged, optional parameter) | Tools.Basic | implementer |
| 9 | 2 new | 2 `CreateFile` | 0 | Tests.Basic, Tests.Server | test-writer |
| 10 | 3 | 3 | 0 | docs | dispatcher |
| 11 | 0 | 0 | 0 | all | dispatcher |
| 12 | 0 | 0 | 0 | live | owner, out-of-run |

Test table (items 8-11: in-process fixtures only; none runs `dotnet`, git or another process; asserts are typed fields and counts):
| Test (class.method) | Fixture | Asserts | Pass criterion |
| `CompilationWarmupEngineTests.Compilations_BuildsEveryProject` | `TestSolutionBuilder.CreateSolution`, 3 chained projects | `ProjectsCompiled`, `TreesBound` | 3 and 0 |
| `CompilationWarmupEngineTests.Models_BindsEveryTree` | same, 2 files per project | `TreesBound` | equals the tree count (6) |
| `CompilationWarmupEngineTests.DepthOff_DoesNothing` | same | result | all counts 0 |
| `CompilationWarmupEngineTests.OrderProjects_ListsReferencesFirst` | same | `OrderProjects` ids | each project after every project it references |
| `CompilationWarmupEngineTests.Cancelled_Throws` | same, depth `Models`, pre-cancelled token | exception | `await Assert.CatchAsync<OperationCanceledException>` (a pre-cancelled `Parallel.ForEachAsync` throws the subclass `TaskCanceledException`) |
| `CompilationWarmupCoordinatorTests.Loaded_RunsPassAndReportsCompleted` | fake `ICompilationWarmupPass`, `Settings(Models, false, 0)` | `Status.State`, `Status.Trigger`, `Status.Result` | `Completed`, `Load`, the fake's result |
| `...DepthOff_StartsNothing` | fake pass counts calls | call count, state | 0, `NotRun` |
| `...Swapped_CancelsRunningPass` | gated fake pass | the pass token, `Status.State` | token cancelled, `Cancelled` |
| `...Reloaded_OnReloadFalse_StartsNothing` | fake pass | call count | 0 |
| `...Reloaded_OnReloadTrue_RunsAfterDebounce` | fake pass, debounce 50 ms | call count, trigger | 1, `Reload` |
| `...Reloaded_Twice_WithinDebounce_RunsOnce` | fake pass, debounce 200 ms | call count | 1, with the later solution |
| `...Disposed_CancelsPassAndIgnoresLaterCalls` | gated fake pass | token, later call count | cancelled, 0 |
| `...StaleCompletion_DoesNotOverwriteNewerStatus` | two gated passes | `Status.WorkspaceVersion` | the newer pass's version |
| `...Loaded_ReportsStageSequence` | fake pass calling `onStageStarted` for both stages, gated between them | `Status.State` at each gate | `RunningCompilations`, then `RunningModels`, then `Completed` |
| `...Swapped_CancelsPendingReloadTimer` | fake pass, debounce 200 ms | call count after the debounce | `OnSolutionReloaded` then `OnWorkspaceSwapped` within the debounce: 0 passes |
| `...PassThrowsException_ReportsFailed` | fake pass throwing `InvalidOperationException` | `Status.State`, a later load still runs a pass | `Failed`; the next `OnSolutionLoaded` starts a pass |
| `...DepthCompilations_PassesDepthToPass` | fake pass recording the depth argument | recorded depth | `Compilations` |
| `WorkspaceWarmupWiringTests.Load_CallsOnSolutionLoadedOnce` | real manager, `OpenSolutionOverride`, `FakeWorkspaceWarmup` | recorded calls | one `OnSolutionLoaded` with the loaded solution and `WorkspaceVersion` |
| `WorkspaceWarmupWiringTests.ReloadSwap_CallsSwappedThenReloaded` | same, a project-file write through `ApplyProposedChangesAsync` (pattern of `WorkspaceReloadTrackingTests.cs:53-54`, `SetTestSolutionRoot`, temp directory) | recorded calls after the load | the calls after `[Swapped, Loaded]` are `OnWorkspaceSwapped` then `OnSolutionReloaded` |
| `WorkspaceWarmupWiringTests.Dispose_CallsOnManagerDisposed` | same | recorded calls | one `OnManagerDisposed` |
| `WorkspaceWarmupWiringTests.NoWarmup_LoadStillSucceeds` | manager without the optional parameter | load status | `Loaded` |
| `CompilationWarmupOptionsTests` (6 tests: defaults, flag form, env form, bad depth value, debounce minimum, flag wins over env) | real environment variables and `Configure`, pattern of `IdleRestartOptionsTests` (`LatestBuildFileAndIdleRestartOptionsTests.cs:93`) | `Depth`, `OnReload`, `ReloadDebounceMs`, configuration problems | defaults `Models`, false and `CompilationWarmupOptions.DefaultReloadDebounceMs` (no literal) |
| `ServerStatusCompilationWarmupTests.StatusReportsSnapshot` | `ServerStatusTools` with `FakeWorkspaceWarmup` | `CompilationWarmup.State`, `.Trigger` | equals the fake's snapshot |
| `ServerStatusCompilationWarmupTests.StatusWithoutWarmup_OmitsField` | `ServerStatusTools` without it | `CompilationWarmup` | null |
Heavy fixture justification: the wiring tests use the real `PersistentWorkspaceManager` with the `OpenSolutionOverride` seam (no MSBuild
process), because the behaviour under test is where the manager calls the hook; a fake manager cannot show that.
Not covered by a unit test: an in-place fold neither cancels nor restarts a pass (Q9 default), and the debounce swap call site at line 1822
(`OnDebounceTimerElapsed`): both need the debounce seams of `WorkspaceDebounceReloadTests` in `Tests.Tools.Basic`. Step 12 covers them
(a `.cs` edit during a pass leaves the status `Completed`; a `.csproj` edit with the reload toggle on shows a `Reload` trigger).
Test counts: Step 5 = 5 engine + 12 coordinator = 17; Step 7 = 4; Step 9 = 6 + 2 = 8.

Size, schema and docs: blast radius of every changed member is 0 existing callers (new optional constructor parameter on
`PersistentWorkspaceManager`, one direct `new` call site in `AnalyzerRuleStoreWorkspaceLoadTests.cs:24` that uses named arguments;
new optional constructor parameter and result field on `ServerStatusTools`, 13 constructor call sites in 10 test files unchanged).
Schema budget: delta 0 characters (the `McpServerStatus` description is untouched and no tool emits an output schema, so DTO fields do
not count); `ClaudeLeanSchemaBudgetTests.CoreSurface_TotalSchemaSize_IsWithinBudget` (unit: serialized characters of the claude-lean
tools) is run in Step 11 and must pass unchanged. `McpServerStatusWireSizeTests.ListingAndSettingsFitWholeThreshold` calls `ConfigureAll`
for the `Server` scope, so the three new settings add rows to its `settings=all` payload; Step 11 runs it, and if it fails the step
is a RESCOPE: report the measured length and the product threshold `LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Whole)` (raising a product threshold, or slimming the status payload, is an owner decision, not the step's). New settings add rows to
`docs/generated/configuration.md` (Step 10). Baseline for the live A/B: Step 12.

Overlap: see the Overlap block above. Pinned base: HEAD at run start.

## Steps
Definitions before call sites. Text-neutral steps (1-5, 7, 9) come first or beside; behaviour changes land in Step 4b (production DI
registration), Step 6 (hook calls) and Step 8 (status field). Nothing runs until Step 6 and Step 4b are both in.

### Step 1 - Common contracts (new, text-neutral)
- Done: 140e44f0
- Files: `RoslynSentinel.Common/CompilationWarmupModels.cs` (new), `RoslynSentinel.Common/IWorkspaceWarmup.cs` (new),
  `RoslynSentinel.Common/CompilationWarmupOptions.cs` (new). Placement: the manager lives in `Common` and must name these types; only
  contracts and options go here, the logic is in `Engines.Core` (Step 2-4).
- Depends on: none.
- Effect: text-neutral (no caller).
- Change: one `CreateFile` per file, namespace `RoslynSentinel.Common`, with exactly:
  - `CompilationWarmupModels.cs`: `public enum CompilationWarmupDepth { Off, Compilations, Models }`;
    `public enum CompilationWarmupTrigger { Load, Reload }`;
    `public enum CompilationWarmupState { NotRun, RunningCompilations, RunningModels, Completed, Cancelled, Failed }`;
    `public sealed record CompilationWarmupResult(int ProjectsCompiled, int TreesBound, long CompilationsMs, long ModelsMs);`
    `public sealed record CompilationWarmupSnapshot(CompilationWarmupState State, CompilationWarmupTrigger? Trigger, CompilationWarmupDepth Depth, DateTime? StartedUtc, int WorkspaceVersion, CompilationWarmupResult? Result);`
    (NEW-DTO: no existing type carries a background pass state; `GitBackendSnapshot` and `SolutionLoadState` do not fit.) Each member gets a one-line `<summary>`.
  - `IWorkspaceWarmup.cs`: `public interface IWorkspaceWarmup` with
    `void OnSolutionLoaded(Solution solution, int workspaceVersion);`
    `void OnSolutionReloaded(Solution solution, int workspaceVersion);`
    `void OnWorkspaceSwapped();`
    `void OnManagerDisposed();`
    `CompilationWarmupSnapshot Status { get; }`
    Doc comments: every method returns at once (the caller holds `_solutionLock`); a method never throws.
  - `CompilationWarmupOptions.cs`: a full implementation (not a stub), copy of the `IdleRestartOptions.cs` shape:
    `[StartupSettingGroup("Compilation warm-up")] public static class CompilationWarmupOptions` with public static readonly fields
    `DepthSetting = StartupSetting.Enum("--warmup-depth", "ROSLYNSENTINEL_WARMUP_DEPTH", CompilationWarmupDepth.Models, "<description>", SettingScope.Server)`,
    `OnReloadSetting = StartupSetting.Bool("--warmup-on-reload", "ROSLYNSENTINEL_WARMUP_ON_RELOAD", false, "<description>", SettingScope.Server)`,
    `ReloadDebounceMsSetting = StartupSetting.Int("--warmup-reload-debounce-ms", "ROSLYNSENTINEL_WARMUP_RELOAD_DEBOUNCE_MS", DefaultReloadDebounceMs, "<description>", SettingScope.Server, minValue: 0)`
    with `public const int DefaultReloadDebounceMs = 30000;` (the one definition the tests also use);
    accessors `Depth`, `OnReload`, `ReloadDebounceMs`; `public static void Configure(string[] args) => StartupSettings.ConfigureGroup(typeof(CompilationWarmupOptions), args);`.
    Descriptions: depth `off`, `compilations` (build every project's compilation) or `models` (also bind every tree's semantic model);
    on-reload: also run a pass after a workspace swap from a reload; debounce: quiet time after a reload swap before that pass starts.
    No `ResetForTests`: the setting fields are public and `StartupSetting.Reset()` is `internal` with `InternalsVisibleTo` from `Common` to
    `RoslynSentinel.Tests.Basic`, so the options tests call `.Reset()` on them (the existing `ResetToDefaults` helper at
    `RoslynSentinel.Tests.Basic/LatestBuildFileAndIdleRestartOptionsTests.cs:123` is the fallback if it is not visible).
- Done when: `Build` 0 errors; `Search(mode: text, query: "SettingScope.Server")` shows the three new settings; the settings are discovered
  automatically (reflection, `StartupSettings.Discover`), no wiring file edited.
- Defaults: the setting descriptions are the implementer's wording (ASCII); the enum member order is as written; a signature doubt is a RESCOPE.
- Effort: S

### Step 2 - Engines.Core skeleton (new, text-neutral)
- Done: d4064eb1
- Files: `RoslynSentinel.Engines.Core/CompilationWarmup/CompilationWarmupSettings.cs` (new),
  `RoslynSentinel.Engines.Core/CompilationWarmup/CompilationWarmupEngine.cs` (new),
  `RoslynSentinel.Engines.Core/CompilationWarmup/CompilationWarmupCoordinator.cs` (new). Namespace `RoslynSentinel.Engines.Core.CompilationWarmup`;
  `Engines.Core` references only `Common`, which already carries the Roslyn packages.
- Depends on: Step 1.
- Effect: text-neutral.
- Change: three `CreateFile` calls:
  - `CompilationWarmupSettings.cs`: `public sealed record CompilationWarmupSettings(CompilationWarmupDepth Depth, bool OnReload, int ReloadDebounceMs);` and
    `internal interface ICompilationWarmupPass { Task<CompilationWarmupResult> RunAsync(Solution solution, CompilationWarmupDepth depth, Action<CompilationWarmupState> onStageStarted, CancellationToken cancellationToken); }`
  - `CompilationWarmupEngine.cs`: `public sealed class CompilationWarmupEngine : ICompilationWarmupPass` (a public class may implement an `internal` interface) with
    `public static int DefaultStage2Parallelism => Math.Max(2, Environment.ProcessorCount / 2);`,
    `public Task<CompilationWarmupResult> RunAsync(...)` and `internal static IReadOnlyList<ProjectId> OrderProjects(Solution solution)` as stubs
    `throw new NotImplementedException(); // TODO implement (Step 3)`.
  - `CompilationWarmupCoordinator.cs`: `public sealed class CompilationWarmupCoordinator : IWorkspaceWarmup` with the constructor
    `internal CompilationWarmupCoordinator(ICompilationWarmupPass pass, CompilationWarmupSettings settings, ILogger<CompilationWarmupCoordinator> logger)` plus a public constructor
    `(CompilationWarmupEngine engine, CompilationWarmupSettings settings, ILogger<CompilationWarmupCoordinator> logger)` that forwards with an explicit cast,
    `: this((ICompilationWarmupPass)engine, settings, logger)` (without the cast the call binds to this same constructor, CS0516), and all five interface members as stubs
    `throw new NotImplementedException(); // TODO implement (Step 4)` (`Status` getter included).
- Done when: `Build` 0 errors for `Engines.Core`; no `TODO implement` outside these two files.
- Defaults: the public constructor takes only public types (`CompilationWarmupEngine`, `CompilationWarmupSettings`, `ILogger<>`), so the registration in Step 4b calls it; the internal constructor is for tests (`InternalsVisibleTo RoslynSentinel.Tests`). Any other compile problem is a RESCOPE.
- Effort: S

### Step 3 - CompilationWarmupEngine logic (pairs with Step 4)
- Done: d260225a
- Files: `RoslynSentinel.Engines.Core/CompilationWarmup/CompilationWarmupEngine.cs`.
- Depends on: Step 2.
- Effect: text-neutral (not registered until Step 4b, not called until Step 6).
- Change: implement `RunAsync` and `OrderProjects`:
  - `Off` returns `new CompilationWarmupResult(0, 0, 0, 0)` at once.
  - C# projects only (`project.Language == LanguageNames.CSharp`). Stage 1: call `onStageStarted(CompilationWarmupState.RunningCompilations)`, then
    `Parallel.ForEachAsync` over the projects with `ParallelOptions { CancellationToken = cancellationToken }` (the framework default degree of parallelism, `ProcessorCount`, which is what the spike measured), awaiting `project.GetCompilationAsync(ct)`; time it with a `Stopwatch`; count the projects whose compilation is not null.
  - `Depth == Models`: call `onStageStarted(CompilationWarmupState.RunningModels)`; for each id in `OrderProjects(solution)` in sequence, get the compilation and run
    `Parallel.ForEachAsync(compilation.SyntaxTrees, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = DefaultStage2Parallelism }, ...)` calling
    `compilation.GetSemanticModel(tree).GetDiagnostics(cancellationToken: ct)`; count the trees; time the stage.
  - `OrderProjects`: `solution.GetProjectDependencyGraph().GetTopologicallySortedProjects()` filtered to C# projects of the solution (dependencies first).
  - Cancellation propagates as `OperationCanceledException`; no other exception is caught here. This is the measured spike shape (`spike/Program.cs`, modes `comp` and `staged`).
- Done when: `Build` 0 errors; no `TODO implement (Step 3)` left (`Search(mode: text, query: "implement (Step 3)")` returns 0 hits).
- Defaults: default-parallelism stage 1 is the measured configuration (5.2-5.9 s, Q3 and Q12); stage-2 cap per `DefaultStage2Parallelism`; a project whose `GetCompilationAsync` returns null is skipped, not an error.
- Effort: S

### Step 4 - CompilationWarmupCoordinator logic (pairs with Step 3)
- Done: a4942351 (a workspace swap cancels the pass without bumping the generation, so the cancelled pass records `Cancelled`)
- Files: `RoslynSentinel.Engines.Core/CompilationWarmup/CompilationWarmupCoordinator.cs`.
- Depends on: Step 2 (contract only; it does not need Step 3's body).
- Effect: text-neutral (not registered until Step 4b).
- Change:
  - `OnSolutionLoaded`: `Depth == Off` returns; else cancel any pass and any pending reload timer, start a pass with `Trigger.Load`.
  - `OnSolutionReloaded`: `Depth == Off` or `!OnReload` returns; else store the latest solution and version and (re)arm a `System.Threading.Timer` for `ReloadDebounceMs` (0 means start at once); when it fires, take the stored solution, clear the stored reference (so a replaced `Solution` is not kept alive), and start a pass with `Trigger.Reload`.
  - `OnWorkspaceSwapped`: cancel the running pass and the pending reload timer, and clear the stored solution. Cancelling runs the token's registered callbacks synchronously; they are only the pass's own cheap `Parallel.ForEachAsync` registrations.
  - `OnManagerDisposed`: cancel, dispose the timer, and make every later call a no-op.
  - Starting a pass: a new `CancellationTokenSource` and a generation number under one private lock held only for the swap of fields; then `_ = Task.Run(...)` calling `pass.RunAsync(solution, settings.Depth, stage => set the Running state, token)`;
    on success set `Completed` with the result, `OperationCanceledException` sets `Cancelled`, any other exception is logged as a warning (no stack trace in `Status`) and sets `Failed`. A completion whose generation is no longer current never overwrites a newer status.
  - `Status`: returns the current `CompilationWarmupSnapshot` (initially `NotRun` with `settings.Depth`).
  - No method blocks or throws (the manager calls them while holding `_solutionLock`).
- Done when: `Build` 0 errors; `Search(mode: text, query: "implement (Step 4)")` returns 0 hits.
- Defaults: log at `Information` for pass start and finish with the per-stage milliseconds, `Warning` on failure; a stale generation is discarded silently; `Failed` keeps no exception text in `Status`.
- Effort: M

### Step 4b - Production DI registration (pairs with Step 8)
- Done: c7de10cb (no ProjectReference needed: `Engines.Core` visible transitively)
- Files: `RoslynSentinel.Server.Advanced/CompilationWarmupServiceExtensions.cs` (new), `RoslynSentinel.Server.Advanced/ServerStdio.cs`,
  `RoslynSentinel.Server.Advanced/ServerHttp.cs`.
- Depends on: Step 4 (Step 2 suffices to compile; Step 4 makes it work).
- Effect: behaviour-changing once Step 6 lands: the production hosts hand the coordinator to the manager and the status tool; test hosts do not call this method (Q16).
- Change: one `CreateFile` for a `public static class CompilationWarmupServiceExtensions` (namespace `RoslynSentinel.Server.Advanced`) with
  `public static IServiceCollection AddCompilationWarmup(this IServiceCollection services)` registering
  `services.AddSingleton<CompilationWarmupEngine>();` and
  `services.AddSingleton<IWorkspaceWarmup>(sp => new CompilationWarmupCoordinator(sp.GetRequiredService<CompilationWarmupEngine>(), new CompilationWarmupSettings(CompilationWarmupOptions.Depth, CompilationWarmupOptions.OnReload, CompilationWarmupOptions.ReloadDebounceMs), (ILogger<CompilationWarmupCoordinator>?)sp.GetService(typeof(ILogger<CompilationWarmupCoordinator>)) ?? NullLogger<CompilationWarmupCoordinator>.Instance));`
  and returns `services`; the file needs `using Microsoft.Extensions.DependencyInjection;`, `using Microsoft.Extensions.Logging;`,
  `using Microsoft.Extensions.Logging.Abstractions;` and `using RoslynSentinel.Engines.Core.CompilationWarmup;` (implicit usings do not
  include them). One `ReplaceSnippet` per host adds `builder.Services.AddCompilationWarmup();` on the line after
  `builder.Services.AddRoslynSentinelEnginesAdvanced();` (`ServerStdio.cs:103`, `ServerHttp.cs:75`); anchors probed with
  `action: validate` (2026-11-30): in `ServerStdio.cs` the two lines `builder.Services.AddRoslynSentinelEnginesAdvanced();` +
  `builder.Services.AddHostedService<IdleRestartMonitor>();`, in `ServerHttp.cs` the two lines `...EnginesAdvanced();` +
  `builder.Services.AddRoslynSentinelLlmClient();`. Step 8 anchor `LastCheckedUtc: IdleRestartState.LastCheckedUtc),` in
  `ServerStatusTools.cs` also probed (no diagnostics).
- Done when: `Build` 0 errors; `Search(mode: references, query: "AddCompilationWarmup")` lists exactly the two host call sites.
- Defaults: if `Server.Advanced` cannot see `Engines.Core` types through `Engines.Basic`, the implementer stops and reports; the dispatcher then adds `<ProjectReference Include="..\RoslynSentinel.Engines.Core\RoslynSentinel.Engines.Core.csproj" />` to `RoslynSentinel.Server.Advanced.csproj` (a non-C# edit, outside the slice) so Step 10 regenerates `architecture_projects.md` (transitive visibility was confirmed in review: plain `ProjectReference`s, no `PrivateAssets`); settings are read when the singleton is created (after `StartupSettings.ConfigureAll`, `ServerStdio.cs:44`, `ServerHttp.cs:32`); the logger is resolved with `GetService ... ?? NullLogger` like the neighbouring registrations.
- Effort: S

### Step 5 - Engine and coordinator tests, shared fake (pairs with Step 6)
- Done: a3a48f81 (17 tests pass)
- Files: `RoslynSentinel.Tests/CompilationWarmupEngineTests.cs` (new), `RoslynSentinel.Tests/CompilationWarmupCoordinatorTests.cs` (new),
  `RoslynSentinel.Tests/Fakes/FakeWorkspaceWarmup.cs` (new; records calls to the four methods and exposes a settable `Status`).
- Depends on: Steps 3 and 4.
- Effect: text-neutral.
- Change: the engine and coordinator rows of the test table (5 engine tests, 12 coordinator tests). Fixture: `TestSolutionBuilder.CreateSolution(root, params TestProjectSpec[])` (`RoslynSentinel.Tests/TestSolutionBuilder.cs:174`), `TestProjectSpec(Name, References, Files, AssemblyName?)`, `TestSourceFile(Name, Content)`. Coordinator tests use a private fake `ICompilationWarmupPass` (internals are visible to `RoslynSentinel.Tests` through `InternalsVisibleTo`), gated with `TaskCompletionSource` and `WaitAsync(timeout)` upper bounds, no sleeps; they construct the coordinator through the internal constructor with a literal `CompilationWarmupSettings` and `NullLogger<CompilationWarmupCoordinator>.Instance`. Assert typed fields only. NUnit 5: await every `Assert.ThrowsAsync`/`CatchAsync`.
- Done when: `RunTest` filter `CompilationWarmupEngineTests|CompilationWarmupCoordinatorTests` passes (17 tests).
- Defaults: debounce values 50 ms and 200 ms as in the table; a fixture that needs a different solution shape uses `CreateSolution` with more `TestSourceFile`s, no new builder.
- Effort: M

### Step 6 - Manager hook wiring (pairs with Step 5)
- Done: b38f0afd
- Files: `RoslynSentinel.Common/PersistentWorkspaceManager.cs` (3975 lines; item-4 justification: about 12 added lines, the manager alone owns the swap).
- Depends on: Step 1.
- Effect: behaviour-changing: a warm-up pass runs after load once the Step 4b registration exists.
- Change: nine `ReplaceSnippet` batch items in one `batchEdits` call (anchors probed with `action: validate`, 2026-11-30; every anchor must be unique, use the two-line anchors given):
  1. a field `private readonly IWorkspaceWarmup? _warmup;` beside `_repoProbe` (line 409) and a TODO marker at the `_compilationCache` declaration (line 56):
     `// TODO _compilationCache has no production readers (GetCompilationAsync callers: 0); see docs/current/INBOX.md`.
  2. the constructor (line 413): append the optional parameter `IWorkspaceWarmup? warmup = null` after `SentinelConfiguration? analyzerRuleConfig = null` and assign `_warmup = warmup;` after `_repoProbe = repoProbe;`.
  3. post-load block (after `SeedEditEffectsInBackground(GetSolutionRoot());`, line 1097): `if (CurrentSolution is { } warmSolution) { _warmup?.OnSolutionLoaded(warmSolution, _workspaceVersion); }`.
  4. `SwapInFreshWorkspaceLocked` (line 3589): `_warmup?.OnWorkspaceSwapped();` right after `_compilationCache.Clear();`; the anchor is the two lines
     `_compilationCache.Clear();` + (blank line) + `_lastLoadedAt = DateTime.UtcNow;` because `_compilationCache.Clear();` alone also matches lines 2207 and 2891.
  5. `OnDebounceTimerElapsed` swap call (line 1822, `SwapInFreshWorkspaceLocked(newWorkspace, newSolution, pruneInternalChanges: false);`): the next line `_warmup?.OnSolutionReloaded(newSolution, _workspaceVersion);`.
  6. `ReloadWorkspaceFromDiskAsync` swap call (line 3524, `SwapInFreshWorkspaceLocked(newWorkspace, newSolution, pruneInternalChanges: true);`): the next line `_warmup?.OnSolutionReloaded(newSolution, _workspaceVersion);`.
  7. `Dispose` (declaration at line 3669, `_disposed = true;` at 3671): `_warmup?.OnManagerDisposed();` right after `_disposed = true;`.
  (The batch has nine items: items 1 and 2 split into four anchors (the field, the `_compilationCache` TODO marker, the constructor
  signature, the constructor assignment) and items 3-7 are the five hook calls.)
  Every call is one line and never awaited, so the split plan (`plan_split_persistent_workspace_manager.md`, peer 4f) can relocate them mechanically.
- Done when: `Build` 0 errors; `Search(mode: references, query: "_warmup", containingType: "PersistentWorkspaceManager")` lists the five call sites plus the field and the constructor assignment; `Search(mode: text, query: "implement (Step", fileGlob: "RoslynSentinel.Common/**")` returns 0 hits.
- Defaults: the in-place fold paths (`ApplyInMemoryDocumentUpdatesAsync` callers, for example line 1880) get no call (Q14); `_workspaceVersion` is read plainly (the field is `volatile int`, existing reads are plain); the load path calls `OnWorkspaceSwapped` (through the swap) before `OnSolutionLoaded`.
- Effort: S

### Step 7 - Manager wiring tests (pairs with Step 9)
- Done: e631fba3 (4 tests pass)
- Files: `RoslynSentinel.Tests/WorkspaceWarmupWiringTests.cs` (new).
- Depends on: Steps 5 (the fake) and 6.
- Effect: text-neutral.
- Change: the `WorkspaceWarmupWiringTests` rows. Construct the manager with `new PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance, warmup: fake)` (named arguments, as `AnalyzerRuleStoreWorkspaceLoadTests.cs:24` does), set `OpenSolutionOverride` (internal, `PersistentWorkspaceManager.cs:3542`) to return a `TestSolutionBuilder` solution, and reach the reload swap the way `WorkspaceReloadTrackingTests` does: a project-file write through the public `ApplyProposedChangesAsync`
(`WorkspaceReloadTrackingTests.cs:53-54`) with `SetTestSolutionRoot` and a temp directory, gated with `ArmGatedReload` (line 215) after
`LoadFixtureSolutionAsync` (line 207). `ReloadWorkspaceFromDiskAsync` is private and a forced load emits `Swapped, Loaded`, never `OnSolutionReloaded`.
- Done when: `RunTest` filter `WorkspaceWarmupWiringTests` passes (4 tests).
- Defaults: the recorded calls after a load are `[OnWorkspaceSwapped, OnSolutionLoaded]`; the reload test asserts the calls after that prefix. No sleeps, upper-bound waits only. The debounce swap site (line 1822) is not covered here (see the test table note).
- Effort: M

### Step 8 - McpServerStatus warm-up field (pairs with Step 4b)
- Done: 1281dd37
- Files: `RoslynSentinel.Tools.Basic/ServerStatusTools.cs` (439 lines).
- Depends on: Step 1.
- Effect: behaviour-changing: `McpServerStatus` gains a `compilationWarmup` block when a warm-up is registered.
- Change: (a) `McpServerStatusResult` (line 385): append `CompilationWarmupSnapshot? CompilationWarmup = null` after `Configuration` with a one-line comment;
  (b) constructor (line 31): append `IWorkspaceWarmup? warmup = null`, store it in a field `_warmup`, and add the matching `<param>` doc line;
  (c) the result construction (the `IdleRestart: new McpServerStatusIdleRestart(...)` block, lines 212-218): add `CompilationWarmup: _warmup?.Status`.
  The tool `[Description]` text is unchanged (schema budget delta 0).
- Done when: `Build` 0 errors; the 13 existing `new ServerStatusTools(` call sites still compile (the new parameter is optional).
- Defaults: the field is the Common snapshot record itself (precedent: `GitBackendSnapshot`), no new status DTO; `IWorkspaceWarmup` is resolved by DI in the production hosts (registered in Step 4b) and is null in test hosts.
- Effort: S

### Step 9 - Options and status tests (pairs with Step 7)
- Done: 285f28ea (8 tests pass; options tests reset through `Configure` with empty args plus env restore, since `CompilationWarmupOptions` has no `Reset()`)
- Files: `RoslynSentinel.Tests.Basic/CompilationWarmupOptionsTests.cs` (new), `RoslynSentinel.Tests.Server/ServerStatusCompilationWarmupTests.cs` (new).
- Depends on: Steps 5 (the fake) and 8.
- Effect: text-neutral.
- Change: the options and status rows. Options tests follow `IdleRestartOptionsTests` (`RoslynSentinel.Tests.Basic/LatestBuildFileAndIdleRestartOptionsTests.cs:93`): set real environment variables (`Environment.SetEnvironmentVariable`, as that class does; `StartupSettings.EnvironmentReader` at `StartupSettings.cs:29` is the alternative seam), call `CompilationWarmupOptions.Configure`, reset each setting with `.Reset()` in `[SetUp]`/`[TearDown]` and mark the fixture `[NonParallelizable]` as that class does (the settings are process-wide statics). The bad-value test asserts a `ConfigurationProblem` through `StartupSettings.ConfigureAll`/the registry accessor the existing tests use (`ServerStatusSettingsTests.cs:87`, `StatusConfiguration`). The status tests build `ServerStatusTools` the way `ServerStatusSettingsTests.StatusConfiguration` does.
- Done when: `RunTest` filter `CompilationWarmupOptionsTests|ServerStatusCompilationWarmupTests` passes (8 tests).
- Defaults: a static-state leak between tests is a defect in the test (reset in both `[SetUp]` and `[TearDown]`), not a reason to skip it.
- Effort: M

### Step 10 - Docs and INBOX (dispatcher)
- Done: 23aec696 (only `configuration.md` regenerated; `architecture_projects.md` unchanged)
- Files: `docs/generated/configuration.md`, `docs/current/INBOX.md`, `docs/current/TODO.md`.
- Depends on: Steps 1, 4b and 9.
- Effect: text-neutral.
- Change: (a0) if Step 4b added a `ProjectReference`, regenerate `docs/generated/architecture_projects.md` too (`ArchitectureDocFreshnessTests`); (a) regenerate `docs/generated/configuration.md` (three new rows in a "Compilation warm-up" group; the renderer decides the position; the idle-restart rows are at lines 190-195): run the freshness test `RoslynSentinel.Tests.ModelEval/ConfigurationReferenceFreshnessTests` with `ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1`; if `RunTest` cannot set the variable, add the three rows by hand to match the failing test's diff; (b) one `INBOX.md` line under `## Untriaged` (format in its header): `- <date> <time> PersistentWorkspaceManager._compilationCache has zero production readers - GetCompilationAsync callers 0 (Search references 2026-11-30), proposal_compilation_cache.md premise stale - PersistentWorkspaceManager.cs:56 TODO marker`; (c) a `TODO.md` line: reload-triggered warm-up decision after the live experiment (Step 12).
- Done when: `ConfigurationReferenceFreshnessTests` and `ArchitectureDocFreshnessTests` pass; the INBOX line exists.
- Defaults: an unrelated generated-doc diff is left out of the commit and reported.
- Effort: S

### Step 11 - Final verification (dispatcher)
- Done: verified at 23aec696 on 2026-11-30: no stub, `Build` 0 errors and 0 warnings, full suite 0 failures (12 projects, 1,248 s; includes the schema-budget and wire-size tests). Skipped ratchet `LongMessagePins_NeverExceedTheBaseline` is unrelated (baseline in `docs/known-long-message-pins.txt`).
- Files: none.
- Depends on: Steps 1-10 (including 4b).
- Effect: verification only.
- Change: `Search(mode: text, query: "NotImplementedException")` over `RoslynSentinel.Common/Compilation*`, `RoslynSentinel.Common/IWorkspaceWarmup.cs` and `RoslynSentinel.Engines.Core/CompilationWarmup/**` finds no stub; `Build` 0 errors; full `RunTest` 0 failures; build warnings compared with `docs/known-build-warnings.*.txt`; `ClaudeLeanSchemaBudgetTests.CoreSurface_TotalSchemaSize_IsWithinBudget` and `McpServerStatusWireSizeTests.ListingAndSettingsFitWholeThreshold` pass (a failure is a RESCOPE: report the measured length and the threshold; `McpServerStatusWireSizeTests` asserts against the product constant `LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Whole)`, and the schema-budget test constants are raised only by owner approval, to the measured value rounded up to the next 500 as that test's comment says); commit with the `Plan: plan_background_compilation_warmup` trailer, then `Closes:` only after Step 12 or the owner's decision to close without it.
- Done when: all of the above are clean.
- Defaults: any stub or unexpected warning is a RESCOPE.
- Effort: S

### Step 12 - Live A/B and reload experiment (out-of-run, owner)
- Result note, A/B part (2026-11-30, run by the main session with `scripts/Measure-CompilationWarmup.ps1 -Snapshot`, harness commit `3fa7b20c` plus the
  `-Snapshot` switch; production binary `builds\1281dd37`; 17 restarts, one call each, arms interleaved, machine gated to under 25% CPU before each
  restart, workspace version unchanged in all 17 rows; results `<scratch>\warmup-ab\20261130-180815\results.csv`). Run 1 on the shared tree was
  discarded for the decision: 10 of 17 rows were contaminated by a peer session's edits (workspace version changed); its clean rows agreed in direction.
  | Measure (seconds) | off | compilations | models |
  | first `TypeConsumers(RoslynSentinel.Common)` | 42.9, 37.6 (median 40.3) | 34.6, 36.7 (35.7) | 21.5 (within 2 s of Completed), 17.2 (after 10.1 min idle) (median 19.4) |
  | first `Search` references on `ReadSource`, 8 s after load | 14.2, 15.1 (cold) | 6.3, 7.2 (6.75) | 6.4, 7.3 (6.85; stage 2 running) |
  | `Build(quickBuild)`, 8 s after load | - | 28.5, 27.9 (28.2) | 30.6, 30.9 (30.75; stage 2 running) |
  | `GetDiagnostics` on `RoslynSentinel.Common` right after load | 6.1 (one restart) | - | - |
  Warm-up passes: stage 1 5.1-6.2 s, stage 2 24.2-32.0 s (stage 2 is slower while the 8 s `Build` runs).
  Q15 table: median first `TypeConsumers` (models) 19.4 s is at or under 32 s; in-window `Search` on `models` is 0.1 s worse than the `compilations`
  arm (limit 1 s); `Build` on `models` is 2.55 s (9.0%) slower than the `compilations` arm (limit 10%, narrow); recovery exceeds the cold-warm gap
  (40.3 s cold, 19.4 s models, prior warm figure 20.0 s). Outcome: keep `models` as the default depth; no code change. Model retention: the idle sample
  (17.2 s after about 10 minutes, no other call in between) shows the warmed semantic models survived the gap (hypothesis confirmed on one sample).
  Reading note: the "`off` arm within 25 s of warm" uninformative rule was read as the `off` arm's absolute time at or under 25 s (cold 40.3 s, so
  informative); read literally as a gap it would always trigger on the 24.5 s baseline gap, so the owner may want to reword it.
  Not yet done: the reload experiment (see Change below), a multi-day owner activity that needs the `.mcp.json` env edit.
- Files: none (journal and a short result note in this plan).
- Depends on: Step 11 committed, server restarted from that commit (`McpServerStatus.lastLaunch.servedSha` equals it).
- Effect: measurement.
- Change: three arms `depth=off`, `depth=compilations` and `depth=models` (`ROSLYNSENTINEL_WARMUP_DEPTH`), same commit, two restarts per measurement per arm (Q17), one measurement per restart so calls do not contaminate each other: (a) per restart wait for `compilationWarmup.state` `Completed` in `McpServerStatus` (the `off` arm waits 25 s instead), then time the first `TypeConsumers(RoslynSentinel.Common)`; (b) time the first `Search` references on `ReadSource` called 8 s after load (stage 1 is done, stage 2 is running in the `models` arm and absent in the `compilations` arm; the `off` arm's call is cold); (c) a `Build` 8 s after load in the `compilations` and `models` arms; also time `GetDiagnostics` on one project in the `off` arm (the unmeasured cold penalty) in one extra restart. Restarts: `off` 5, `compilations` 6, `models` 6, 17 in all (the `models` arm runs it during stage 2; the `compilations` arm is its baseline). Model retention: in the second `models` TypeConsumers restart wait 10 minutes after `Completed` before the call (same restart, no extra restart; adds about 10 minutes to the budget); a first call within 5 s of the warm-up's end is the other `models` sample. Reload experiment: add `ROSLYNSENTINEL_WARMUP_ON_RELOAD=true` to the `env` block of `C:\Users\Administrator\.mcp.json` (outside the repo, owner step) and read `compilationWarmup` (trigger, state, per-stage ms) over several days.
- Outcome classes (Q15 table): keep `models` (median first TypeConsumers in the `models` arm <= 32 s and its in-window Search no more than 1 s worse than the `compilations` arm); default to `compilations` (in-window Search more than 2 s worse than the `compilations` arm, or the `Build` wall time up more than 10% against the `compilations` arm); park (recovery under a quarter of the cold-warm gap: set default depth `off`); uninformative (`off` arm within 25 s of warm: repeat after a long idle gap).
- Done when: the result note is in this plan and the TODO line from Step 10 is updated.
- Defaults: budget 17 restarts, about 2 hours plus the 10-minute idle gap; one repeat if uninformative, then the owner decides. Baseline for this step: the arms run on one commit, so no older baseline is used (prior figures 44.5 s cold and 20.0 s warm are context only).
- Effort: M

## Decisions (todo review 2026-12-07)

- **Reload warm-up is on by default.** Evidence (the Step 12 reload experiment): 132 reload passes from 2026-12-01 to 2026-12-07, 130
  completed, median 15.5 s.
- **Unchanged:** the 30 s reload debounce default and the `models` default depth.
- **Work left (effort S):** flip the default of `CompilationWarmupOptions.OnReloadSetting` (`RoslynSentinel.Common/CompilationWarmupOptions.cs:18`),
  update the defaults test, regenerate `docs/generated/configuration.md`, set this plan's Status to IMPLEMENTED, move it to
  `plans/closed/` and commit with the `Closes: plan_background_compilation_warmup` trailer.

## Out of scope
- Debounced rebuild after a write (idea option 2), unless a measurement shows the first call after a write is slow.
- A faster type walk (per-document result caching): separate idea.
- Changing the per-project invalidation in `ApplyProposedChangesAsync`.
- Removing or migrating readers to the unused `_compilationCache` (Q13: TODO marker and INBOX line only).
- A pass after in-place `.cs` folds (Q14); a stage-2 parallelism knob; a status field beyond `CompilationWarmupSnapshot`.

## Risks and open decisions
Open (numbers fixed for the session): none.
- Hypothesis to verify in acceptance: warmed semantic models stay cached across a long idle gap and a GC.
- Hypothesis: Roslyn reuses unchanged-project compilation state across snapshots after a write (so a write need not restart a pass).
- Hypothesis: the 30 s reload debounce default has no measured source (tunable).
- Hypothesis: warming through `compilation.GetSemanticModel(tree)` populates the same semantic-model cache the real engines read through
  `Document.GetSemanticModelAsync` (the spike used a proxy walk, not `TypeConsumersEngine`); Step 12 measures it on the real tool.
- Hypothesis: `Parallel.ForEachAsync` over `SyntaxTrees` for stage 2 matches the spike (spike: projects in sequence, trees at cap 5 of 10 cores).
- Peer ordering: `plan_split_persistent_workspace_manager.md` (peer 4f) may relocate Step 6's hook calls; its owner decision is pending
  (see the Overlap block).
- Out-of-run dependencies: Step 12 needs a restarted server from the committed result and the owner's `.mcp.json` edit.

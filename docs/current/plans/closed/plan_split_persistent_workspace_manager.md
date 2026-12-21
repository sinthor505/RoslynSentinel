# Plan: Slim PersistentWorkspaceManager by extracting internal helpers, public API unchanged

**Status:** IMPLEMENTED 2026-11-30. All 14 run steps: affecad0, 9cb63e6f, ef84cf4b, d67b3e76, edf1db9c, b2f7294f, 8b72a252, 028a321d, 6c9bc51d, bb5648dd, a32dcc8a, 31b2358e, 0926d8c2, eccedbf8, 9b9fb5b0, 8d6f6741; full suite green at 8d6f6741. PWM 3,975 -> 3,551 lines. Deferred designs F1-F7 (kernel, stateful helpers, partial files, watcher, chokepoint stages, cleanup, _compilationCache removal) remain below and are tracked in TODO.md.

**Status note 2026-12-20:** the helpers and PWM now live in `RoslynSentinel.Engines.Core.Workspace/` (moved by [plan_move_persistent_workspace_manager_into_own_project](plan_move_persistent_workspace_manager_into_own_project.md)); PWM is about 3,430 lines (class ends at line 3431). F5 (`_compilationCache`) was removed in cf7142aed. Later PWM P2 plans (`plan_pwm_p2_role_interface_removal`, `plan_pwm_p2_followup_ledger_and_symbol_resolver`) removed the breaker, rate limiter, observed-ledger, scoped-ledger and symbol-resolver interfaces from PWM, so the API snapshot baseline moved. Deferred F1-F4 (residual), F6 and F7 are tracked in `docs/current/TODO.md` and `proposals/proposal_pwm_composition_facade.md`.

## Problem

`RoslynSentinel.Common/PersistentWorkspaceManager.cs` is 3,975 lines, 209 members, and implements 18
interfaces including `IDisposable` (`IWorkspaceManager`, `ISolutionProvider`, three breaker interfaces,
`IWorkspaceMutator`, `IScopedOperationLedger`, ...; verified at `PersistentWorkspaceManager.cs:26`). It mixes independent concerns on one field set: file watching and
debounce, content-hash and observed-content baselines, load-status tracking, the write chokepoint
(`ApplyProposedChangesCoreAsync`, ~660 lines), workspace open/swap/reload, and interface-forwarding
boilerplate. Two methods besides the chokepoint exceed 200 lines (`LoadSolutionAsync`,
`OnDebounceTimerElapsed`), and write-lock acquisition and refusal-result construction are repeated inline.

Source: owner request plus the review in the session that created this plan (no prior doc).

Goal: the class stays the facade implementing every interface with every public and explicit-interface
member unchanged except the removal of two dead members (`CachePendingChangeset`, `TakePendingChangeset`; Step 7, Q24), the
`GetSolutionFolderItems` return type becoming a DTO (Step 10a, Q23) and the later F5 removal; logic moves to `internal` helpers beside it. Non-goals: behaviour change, new features,
changing any interface, moving the class to another project.

"It worked": `Build` 0 errors, the test baseline (0 failures) holds after each slice, public API surface
is unchanged except the Q23 and Q24 exceptions (verified by a reflection/API snapshot). After the 2026-11-30 scope cut this run is a first slice of easy
wins: about 400 lines leave the main file (estimate from the moved members' line ranges, not measured), leaving roughly
3,500-3,600. The earlier goal of 1,500-1,700 lines needs the deferred partial files (F7).

## Current design

Original request (history; narrowed on 2026-11-30, see the Decision log "Scope cut" entry: only the easy wins in groups 1 and the two in-place helpers stay in this run):
- Slice group 1: delegation partial, small static helpers (`SolutionPathResolver`,
  `SolutionFolderItemReader`, `WorkspaceStatusBuilder`, `WorkspaceStartupMaintenance`),
  `PendingConfirmationStore`.
- Slice group 2: `WorkspaceLoadTracker`.
- Slice group 3: `ExternalChangeTracker` then `FileHashBaseline`.
- Slice group 4: file watcher and debounce.
- Slice group 5: write-chokepoint guards and stages; open/swap/reload.
- Method-level splits: `ApplyProposedChangesCoreAsync` stages, `LoadSolutionAsync` and
  `OnDebounceTimerElapsed` splits, shared `TryAcquireWriteLock`, `Refuse()` factory.
- Cleanup (open owner decisions): dead `_sessionHalted` latch, `AllowExactRestoreWhenWorkspaceStale`
  const, field-comment trimming.

## Decision

Scope cut (owner, 2026-11-30): this run covers only the easy wins: Tier 0 statics, the kernel-free hand-authored helpers and
two in-place cleanups (Steps 1-5, 7-11, 15, 16, 22). Steps 6 and 12-14 (kernel and stateful helpers) and 17-21 (partial
files) are kept below as `#### Deferred` design blocks and are not run. Tiered route (Q21, settled; see Decision log). Extract what does not touch the mutable kernel first, give the
kernel its own type so the remaining helpers depend on one readonly reference, hand-author the helper classes
(manager members become one-line forwarders), and move what stays kernel-bound into partial files last.
Extending `ExtractClassWithForwarders` (Q21 option B) is parked: it would fully handle none of the five clusters
and has one consumer (review 2026-11-30, recorded in the Q21 entry).

1. **Tier 0, stateless statics** (Steps 2-5): `MoveMember` into new `internal static` classes created first as
   empty shells under `RoslynSentinel.Common/Workspace/`, so `MoveMember` targets an existing static class
   (the new-class path emits `public class` in the source folder: `MemberMoveEngine.cs:1088-1148`).
2. **Kernel type** (Step 6, DEFERRED to F6): `WorkspaceKernel` (new) holds `_workspace`, `_solutionLock`, `_workspaceVersion`,
   `_lastLoadedAt`, `_lastSuccessfulLoadUtc` and the `CurrentSolution` value. The manager keeps same-named
   private forwarding properties, so the ~100 read/write sites stay unchanged; only the six
   `Interlocked.Increment(ref _workspaceVersion)` sites (PWM 1639, 1731, 1907, 2880, 3322, 3601) become
   `_kernel.BumpVersion()`. `_compilationCache` stays on the manager (Q3; it is a readonly reference already).
3. **Tier 1, hand-authored helpers** (Steps 7-10 in this run; 12-14 DEFERRED to F6): kernel-free first (`ObservedHashLedger`, `EolPrePass`, `SolutionFolderItemReader`, `WorkspaceStatusBuilder`), then the
   kernel-enabled ones (`WorkspaceLoadTracker`, `EditAttributionGuard`, `WorkspaceStartupMaintenance`).
4. **In-place cleanups** (Steps 15-16): FoldOnRead lock helper (Q20), `Refuse()` factory (Q8).
5. **Tier 2, partial files** (Steps 17-21, DEFERRED to F7): `ExtractMembers partialClass` for the delegation forwarders,
   watcher, write chokepoint, reload/fold and load code. Last, because keep-mode moves refuse partial classes
   (Q13 finding 4). Fields stay in the main file.
6. **Follow-ups, not in this run** (F1-F7): cluster-2 API (`ExternalChangeTracker`/`FileHashBaseline`), the
   parameterised `DebouncedFileWatcher` (Q4, Q5), chokepoint stage and long-method splits (Q7), cleanup (Q9, Q10).
   Each needs its own design pass; every step above leaves a green, shippable state, so the run can stop after any step.

Helper conventions (all steps): `internal sealed class` (or `internal static class`) in
`RoslynSentinel.Common/Workspace/`, file-scoped `namespace RoslynSentinel.Common;` (Q16; matches
`Configuration/` and `ToolSurface/`). Moved members keep their names and signatures. Public and interface
members stay on the manager as one-line forwarders; private members the manager still calls get private
one-line forwarders (folded later, not in this run). Helpers that need the logger take `ILogger` in their
constructor and are constructed in the manager constructor; helpers with no dependency use a field initializer.

## Execution rules

Run mode: Batched - 14 steps (1-5, 7-9, 10a, 10, 11, 15, 16, 22), one small `implementer-senior` job (Step 2b), a handoff from the warm-up plan (already landed at `b38f0afd`; it landed
first); an orchestrator per batch keeps churn out of the main session.

Overlap: `plan_background_compilation_warmup.md` (APPROVED; manager Step 6 committed at `b38f0afd`; sessions roslynsentinel-23 and roslynsentinel-00, tab
"Background compilation warmup") edits the manager ctor (optional `IWorkspaceWarmup? warmup`), the post-load block
(anchors `SeedEditEffectsInBackground(GetSolutionRoot());` and `AttachAnalyzerRuleStore(...)`),
`SwapInFreshWorkspaceLocked`, the reload swap sites and `Dispose`. Q2 (owner, revised): the warm-up plan's manager
step lands first; this plan's baseline is pinned at that commit hash (never a HOLD message) and the Step 1 API-snapshot
baseline is generated there, so it already includes the optional `IWorkspaceWarmup? warmup` ctor parameter. Steps 2-5,
7, 8, 10, 11, 15 and 16 touch none of the warm-up anchors; Steps 1 and 9 depended on that commit, which has landed (the ctor edit
and the public ctor parameter in the API baseline). Every step keeps the warm-up's hook calls (`_warmup` call sites)
where they are or moves them unchanged with their enclosing member.

Gates per slice: `Build` 0 errors (Solution flavor, `scripts/build.ps1 -Flavor Solution`; `Common` feeds every
project); the dispatcher runs `PersistentWorkspaceManagerApiSnapshotTests` (Step 1) plus the step's named tests;
0 failing tests against the pinned baseline; build warnings compared with `docs/known-build-warnings.Solution.txt`.
One commit per step.

Plan-wide defaults: ties go to the lower-risk option; steps name members, not line numbers (lines quoted here are
from HEAD at 2026-11-30 and shift after the warm-up plan); behaviour the step does not specify is a RESCOPE;
private forwarders over call-site retargeting when the counts are equal.

| Step | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 1 new test | 1 | 0 | 1 | D1 (3/10) | test-writer |
| 2a | 1 new, PWM, INBOX | 1 create + 1 accessibility + 1 TODO + 1 INBOX line | 0 | 1 | D1 | implementer |
| 2b | PWM, 1 new, 2 tests | 1 move | 12 (auto) | 3 (Common, Tests, Tests.Tools.Basic) | over S0 (limit 2 projects) | implementer-senior (one `MoveMember` call) |
| 3 | 1 new, PWM, 1 test | 1 + 1 + 1 | 7 (auto) | 2 | D1 | implementer |
| 4 | 1 new, PWM | 1 + 5 + 1 | 19 (auto) | 1 | D1 | implementer |
| 5 | 1 new, PWM | 1 + 6 | 2 | 1 | D1 | implementer |
| 6 | 1 new, PWM | 14 | 6 | 1 | over D1 | implementer-senior |
| 7 (a / b / c) | interface / PWM + fake / snapshot test | 1 / 1 sweep operation (removals) / 1 | 0 | 1 / 2 / 1 | D1 / S0 (2/0) / D1 | implementer / implementer-sweep / test-writer |
| 8 | 1 new, PWM | 8 | 0 | 1 | D1 | implementer |
| 9 | 2 new, PWM | 6 | 1 | 1 | D1 | implementer |
| 10a (i / ii / iii) | DTO / interface + PWM + fake / snapshot test | 1 / 1 sweep operation / 1 | 4 (expected unchanged) | 1 / 2 / 1 | D1 / S0 (3/4) / D1 | implementer / implementer-sweep / test-writer |
| 10 | 2 new, PWM | 4 | 0 | 1 | D1 | implementer |
| 11 | 1 new test file | 2 | 0 | 1 | D1 | test-writer |
| 12a / 12b | 1 new / PWM + 1 test | 1 / ~30 | 4 | 2 | 12b over D1 | implementer / implementer-senior |
| 13a / 13b | 1 new / PWM | 1 / ~14 | 4 | 1 | 13b over D1 | implementer / implementer-senior |
| 14 | 1 new, PWM | 10 | 4 | 1 | D1 | implementer |
| 15 | PWM | 3 | 2 | 1 | D1 | implementer |
| 16 | PWM (+ DTO per Q8) | 1 + 11 | 11 | 1 | S0 (8/25) | implementer-sweep (`ReplaceSnippet` batch) |
| 17-21 | PWM, 1 new partial, 0-1 ratchet test | 2-3 | 0 | 1-2 | D1 | implementer |
| 22 | docs | n/a | n/a | 0 | D1 | implementer |

Rows 6, 12-14 and 17-21 are deferred (F6, F7) and are not part of this run.

## Steps

### Step 1 - Public API snapshot test (Q14)
- Done: affecad0
- Files: `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs` (new).
- Depends on: the warm-up plan's Step 6 (manager hook wiring), committed at `b38f0afd` (Q2 revised; it added the optional ctor parameter); the baselines are generated at or after that commit.
- Effect: text-neutral (test only).
- Change: two in-process tests on `typeof(PersistentWorkspaceManager)` (no instance needed; IVT from `Common`
  covers `RoslynSentinel.Tests`, `RoslynSentinel.Common.csproj:29-45`). `PublicSurface_MatchesBaseline`: the set of
  public members declared on the type as `(MemberType, Name, return type FullName, parameter type FullNames)` tuples
  equals an inline baseline. `InterfaceMaps_MatchBaseline`: for each interface in `GetInterfaces()` (20: the 18 declared plus base interfaces `ICircuitBreaker` and `IEolResolver`), `GetInterfaceMap` maps
  every interface member to a method declared on `PersistentWorkspaceManager`, and the `(interface, member, target
  name)` set equals an inline baseline. Baselines generated once at the pinned HEAD. Precedent for member reflection:
  `RoslynSentinel.Tests.Git/GitReaderEnvironmentTests.cs:208-213`.
- Done when: `Build` 0 errors; both tests pass at the pinned HEAD. The lane generates the baselines with a throwaway `[Explicit]` dump test that writes the tuples under the scratch root, pastes them inline, and deletes the dump test.
- Defaults: plan-wide. Tuples, not signature strings (checklist item 11); type names are the structured value under test. Property accessors are excluded from the member baseline; interface-map tuples include parameter types so overloads (`StateMessage` x2, `LoadSolutionAsync` x3, `ClearExternalFileChanges` x2) stay distinct. Steps 7 and 10a update the baseline inside their own commits (Q24 and Q23 exceptions).
- Effort: S.

### Step 2 - Watcher path filters to `WatcherPathFilters` (Tier 0; 2a implementer, 2b implementer-senior)
- Done: 9cb63e6f, ef84cf4b
- Files: `RoslynSentinel.Common/Workspace/WatcherPathFilters.cs` (new); PWM;
  `RoslynSentinel.Tests.Tools.Basic/WorkspaceBuildConfigAndFoldTests.cs`; `RoslynSentinel.Tests/PersistentWorkspaceManagerWatcherPathTests.cs`.
- Depends on: none (Step 1 recommended first).
- Effect: text-neutral.
- Change: 2a (implementer): `McpToolsetControl(toolSet: declarations, enabled: true)`; `CreateFile` an empty `internal static class WatcherPathFilters`; `Declaration(operation: accessibility, accessibility: internal)` on `IsUnderDirectory`
  (`private static bool IsUnderDirectory(string candidate, string root)`, PWM 1381) to `internal` (its callers at
  1325, 1333 stay). 2b (implementer-senior because the move touches 3 projects against the sweep limit of 2; one operation, 4 files, 12 call sites: 6 in PWM, 5 in tests, 1 internal): `MoveMember(memberNames: [WatchedFilePatterns, IsWatchedExtension, IgnoredWatcherDirectoryNames,
  IsIgnoredWatcherPath, IsUnderDirectory], targetClassName: "WatcherPathFilters")`, `oldMember: remove`,
  `autoResolveCallSites: true` (probe Q13: `dry_run_ok`, rewrote the 2 test files).
- Done when: `Build` 0 errors; `Search(mode: text, query: "PersistentWorkspaceManager.IsWatchedExtension|PersistentWorkspaceManager.IsIgnoredWatcherPath|PersistentWorkspaceManager.WatchedFilePatterns", includeTests: true)` returns 0 hits.
- Tests (dispatcher): `WorkspaceBuildConfigAndFoldTests`, `PersistentWorkspaceManagerWatcherPathTests`.
- Defaults: plan-wide. `IsWatchedExtension` and `WatchedFilePatterns` are two hand-maintained definitions of one list ("must stay
  in step" comment, checklist item 2): move them unchanged. Step 2a (before the move) adds `// TODO derive IsWatchedExtension from WatchedFilePatterns
  (single definition)` directly above `IsWatchedExtension` (the leading comment travels with the member; 2b verifies it is in `WatcherPathFilters.cs`) and
  appends one INBOX line (append-only, format in the INBOX header; the file may be dirty from other sessions).
- Effort: S.

### Step 3 - Reload-trigger classification to `ReloadTriggerClassifier` (Tier 0)
- Done: d67b3e76
- Files: `RoslynSentinel.Common/Workspace/ReloadTriggerClassifier.cs` (new); PWM; `WorkspaceBuildConfigAndFoldTests.cs`.
- Depends on: none.
- Effect: text-neutral.
- Change: empty `internal static class` shell; `McpToolsetControl(declarations)` then `Declaration(operation: accessibility, accessibility: internal)` on `RequiresFullReload`
  (`private static bool RequiresFullReload(IEnumerable<string> changes)`, PWM 1755) to `internal`; `MoveMember`
  `ClassifyReloadTrigger` (`internal static WorkspaceReloadTriggerKind ClassifyReloadTrigger(IReadOnlyList<string> changes, bool watcherErrored, bool overflowed, out string? triggerFile)`)
  and `RequiresFullReload`, `oldMember: remove` (7 call sites: 5 in PWM, 2 in tests `:39,48`). Both methods hand-enumerate extension rules
  (a second copy of the list in Step 2): move unchanged; Step 22 appends the INBOX line for this duplicate (keeps this step within 3 files).
- Done when: `Build` 0 errors.
- Tests (dispatcher): `WorkspaceBuildConfigAndFoldTests`, `WorkspaceDebounceReloadTests`.
- Defaults: plan-wide.
- Effort: S.

### Step 4 - File-content statics to `WorkspaceFileContent` (Tier 0)
- Done: edf1db9c
- Files: `RoslynSentinel.Common/Workspace/WorkspaceFileContent.cs` (new); PWM.
- Depends on: none.
- Effect: text-neutral.
- Change: empty `internal static class` shell; `Declaration(operation: accessibility, accessibility: internal)` on each (toolset `declarations`), then one `MoveMember` of:
  `ComputeContentHash` (619), `DiskReadView` (622), `ReadAllTextShared` (669), `HasUtf8BomAsync` (830),
  `DocumentTextMatchesDisk` (678). 19 call sites, rewritten by the move. `ObservedAgentKey` is not moved here (Step 8).
- Done when: `Build` 0 errors.
- Tests (dispatcher): `CreateFileDeleteFileTests`, `StaleReadLedgerRefreshTests`, `FoldOnReadToolTests`.
- Defaults: plan-wide. `HasUtf8BomAsync` keeps its misleading name (synchronous; out of scope).
- Effort: S.

### Step 5 - `SolutionPathResolver` (Tier 0)
- Done: b2f7294f
- Files: `RoslynSentinel.Common/Workspace/SolutionPathResolver.cs` (new); PWM.
- Depends on: none.
- Effect: text-neutral.
- Change: empty `internal static class` shell (`McpToolsetControl(declarations)` first). Make `ResolveSolutionPath`
  (`private string ResolveSolutionPath(string solutionPath, string? baseRepoDirOverride = null)`, one caller in
  `LoadSolutionAsync`) static, in this order, with (1)-(3) as one `ReplaceSnippet` `batchEdits` call because the server refuses an edit that leaves the caller uncompilable: (1) `ReplaceSnippet` the signature to
  `(string solutionPath, string? baseRepoDirOverride, string? baseRepoDirectory)`, both parameters required, so the
  single caller stops compiling until it passes `BaseRepoDirectory` (an appended defaulted parameter would let a stale caller build
  silently, and `ParameterEdit` only appends); (2) `ReplaceSnippet` the two `BaseRepoDirectory` reads to use `baseRepoDirectory`;
  (3) fix the caller to pass `BaseRepoDirectory`; (4) `Declaration(operation: modifier, modifier: static, action: add)` and
  `Declaration(operation: accessibility, accessibility: internal)`; (5) `Declaration(accessibility: internal)` on
  `IsSameSolutionFile` (caller stays); (6) `MoveMember` `SanitizePathArgument`, `ResolveSolutionPath`, `IsSameSolutionFile`.
- Done when: `Build` 0 errors; `Search(mode: text, query: "ResolveSolutionPath(")` shows `LoadSolutionAsync` passing `BaseRepoDirectory`.
- Tests (dispatcher): `LoadSolutionPathSanitizationTests`, `WorkspaceReloadTrackingTests`, and the new `SolutionPathResolverTests` (Step 11), which is the only test reaching the base-directory fallback.
- Defaults: plan-wide.
- Effort: S.

#### Deferred (F6, not a step of this run) - Step 6: `WorkspaceKernel` type and adoption
- Files: `RoslynSentinel.Common/Workspace/WorkspaceKernel.cs` (new); PWM.
- Depends on: the warm-up plan's manager step (it edits `SwapInFreshWorkspaceLocked`, which holds one increment site).
- Effect: text-neutral (same values, same lock, same memory semantics).
- Change: `CreateFile`:
  `internal sealed class WorkspaceKernel { private int _version; public SemaphoreSlim Lock { get; } = new(1, 1);
  public MSBuildWorkspace? Workspace { get; set; } public Solution? Solution { get; set; }
  public int Version => Volatile.Read(ref _version); public int BumpVersion() => Interlocked.Increment(ref _version);
  public DateTime LastLoadedAt { get; set; } = DateTime.MinValue; public DateTime? LastSuccessfulLoadUtc { get; set; } }`.
  In PWM, one `batchEdits` call: add `private readonly WorkspaceKernel _kernel = new();` (field initializer, ctor
  untouched); replace the declarations `private MSBuildWorkspace? _workspace;` (30),
  `private readonly SemaphoreSlim _solutionLock = new(1, 1);` (31), `private volatile int _workspaceVersion = 0;` (161),
  `private DateTime _lastLoadedAt = DateTime.MinValue;` (162), `private DateTime? _lastSuccessfulLoadUtc;` (167) with
  same-named private properties forwarding to `_kernel` (`_workspaceVersion` get-only); change the
  `CurrentSolution` accessors (`public Solution? CurrentSolution { get; private set; }`, 1979-1982) to forward to
  `_kernel.Solution` with the same accessibility; replace the six `Interlocked.Increment(ref _workspaceVersion)`
  with `_kernel.BumpVersion()`. Comment the forwarding properties once as an intentional deviation (underscore-named
  properties keep ~100 sites unchanged; folded when the partial split lands).
- Done when: `Build` 0 errors; `Search(mode: text, query: "ref _workspaceVersion", fileGlob: "RoslynSentinel.Common/**")` returns 0 hits.
- Tests (dispatcher): API snapshot, `WorkspaceDebounceReloadTests`, `WorkspaceReloadTrackingTests`, `FoldPendingGuardTests`, `StaleReadLedgerRefreshTests`.
- Defaults: plan-wide. No test reflects on any kernel field by name (verified 2026-11-30).
- Effort: M.

### Step 7 - Remove the dead confirmation-code members (public-API exception, Q24)
- Done: 8b72a252
- Files: `RoslynSentinel.Common/IWorkspaceMutator.cs`; PWM; `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`;
  `PersistentWorkspaceManagerApiSnapshotTests.cs` (Step 1).
- Depends on: Step 1.
- Effect: behaviour-neutral, API-visible removal of `IWorkspaceMutator.CachePendingChangeset` and `IWorkspaceMutator.TakePendingChangeset`
  with their manager and fake implementations. Evidence (2026-11-30): the confirmation-code replay was removed (comment at
  `Common/ToolEnums.cs:124-131`; `Tests.Tools.Basic/ApplyDiffSizeGuardTests.cs:13-18,107-109`), and a text search finds both members only in
  their declarations (interface, manager, fake) plus one `<see cref>`; no caller. `DocumentChangeSet` stays: it has 465 uses.
- Change, in this order so each edit compiles (probe 2026-11-30: `Member(operation: remove)` refuses an interface member that has implementers or a doc cref,
  even with `skipPrecheck`, and refuses a symbol with usages): (a) `implementer`: one `ReplaceSnippet` removes both interface members and their XML docs from
  `IWorkspaceMutator.cs` (the manager and fake methods then remain as plain public methods); (b) `implementer-sweep`, one operation (`Member(operation: remove)`):
  the manager methods `CachePendingChangeset` and `TakePendingChangeset`, then the field `_pendingConfirmations` with its doc comment, then `PendingConfirmationTtl`,
  then the private nested record `PendingChangeset`, then the two fake methods; (c) `test-writer`: update the API-snapshot baseline. (a), (b) and (c) commit together.
- Done when: `Build` 0 errors; `Search(mode: text, query: "CachePendingChangeset|TakePendingChangeset|_pendingConfirmations|PendingConfirmationTtl", includeTests: true)`
  returns 0 hits; the API-snapshot tests pass with the updated baseline.
- Tests (dispatcher): API snapshot.
- Defaults: plan-wide. A caller found by the build is a RESCOPE. Other confirmation-code leftovers (`ProposedChangeAction.confirmationCode`,
  `ToolOptionAttribute.ConfirmationCode`, the `SentinelCallToolResult.ConfirmationRequired` doc, the dead tests in `ApplyDiffSizeGuardTests`) are not removed here;
  one INBOX line records them.
- Effort: S.

### Step 8 - `ObservedHashLedger` (Tier 1, kernel-free)
- Done: 028a321d
- Files: `RoslynSentinel.Common/Workspace/ObservedHashLedger.cs` (new); PWM.
- Depends on: none.
- Effect: text-neutral.
- Change: new class holding `_observedHashes` (103), `ObservedAgentKey` (624), `RecordObserved` (626, the only
  `IObservedContentLedger` member), `TryGetObservedHash` (628-638), `RefreshObservedForWriter` (643-654),
  `RemoveObservedForAllAgents` (657-663); only these touch the field (verified). PWM, in this order so each edit compiles:
  add a `private readonly ObservedHashLedger` field initializer; turn the four other members into forwarders
  (`RecordObserved` public, `TryGetObservedHash` internal - 17 test callers on the manager - the two private ones private);
  then remove `_observedHashes` and `ObservedAgentKey`.
- Done when: `Build` 0 errors.
- Tests (dispatcher): `StaleReadLedgerRefreshTests`, `ObservedContentLedgerFakeParityTests`, `ObservedContentLedgerStoreTests`, `ReadNavigationRecordsObservedTests`, `FoldOnReadToolTests`.
- Defaults: plan-wide.
- Effort: S.

### Step 9 - `EolPrePass` (Tier 1, kernel-free)
- Done: 6c9bc51d
- Files: `RoslynSentinel.Common/Workspace/EolPrePass.cs` (new), `.../EolPrePassResult.cs` (new); PWM.
- Depends on: none (the warm-up plan's ctor edit is committed at `b38f0afd`).
- Effect: text-neutral.
- Change: new class with ctor `(ILogger logger)`, property `EolMode? ModeOverride`, and `ResolveEol`
  (`public string ResolveEol(string filePath, string? preImageText)`, 3204-3207) and `ComputeEolPrePass`
  (3214-3262) moved verbatim except its result (Q22 = B): the 4-field tuple
  `(Dictionary<string, string> ContentsToWrite, List<Finding> Findings, string? Refusal, string? RefusalFile)` becomes the new
  `internal sealed record EolPrePassResult(Dictionary<string, string> ContentsToWrite, List<Finding> Findings, string? Refusal, string? RefusalFile)`
  (reason block `NEW-DTO: EolPrePassResult (Result, Common.Workspace)` /
  `Evaluated: ApplyChangesResult - the final write result, not an input to the write step; Finding - one element only` / `Wire impact: none`);
  its one caller uses `var prePass` and the same names, so call sites stay. PWM: construct in the ctor; `EolModeOverride` (`public EolMode? EolModeOverride { get; set; }`, 76;
  160 test uses) forwards get/set to `ModeOverride`; `ResolveEol` (reached via `IEolResolver` through `IWorkspaceMutator`
  and `IWorkspaceReader`) and `ComputeEolPrePass` become forwarders. `BuildUnobservedTargetFinding` stays (not EOL).
- Done when: `Build` 0 errors.
- Tests (dispatcher): `WorkspaceResolveEolTests` (only `ResolveEol` and the override), `EolChokepointConversionTests` (exercises `ComputeEolPrePass`), API snapshot.
- Defaults: plan-wide.
- Effort: S.

### Step 10a - `GetSolutionFolderItems` returns `List<SolutionFolderItem>` (Q23; public-API exception)
- Done: bb5648dd
- Files: `RoslynSentinel.Common/SolutionFolderItem.cs` (new); `RoslynSentinel.Common/ISolutionProvider.cs`; PWM;
  `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`; `PersistentWorkspaceManagerApiSnapshotTests.cs`.
- Depends on: Step 1.
- Effect: behaviour-neutral, API-visible: `ISolutionProvider.GetSolutionFolderItems()` changes from
  `List<(string RelativePath, string SolutionFolder)>` to `List<SolutionFolderItem>`. Measured blast radius (2026-11-30): the interface
  member, the manager, the fake, 3 call sites in `Tools.Basic/WorkspaceProjectManagementService.cs` (`ListSolutionItems` x2,
  `BuildPostLoadHint`) and 1 in `Tests.Tools.Basic/BatteryTwentyTests.cs`. The callers use `var` and the element names `RelativePath`
  and `SolutionFolder`, which become the record's property names, so they are expected to compile unchanged (the wire output goes through
  `SolutionItemFile`, so it does not change).
- Change: `CreateFile` `public sealed record SolutionFolderItem(string RelativePath, string SolutionFolder)` in `Common`; reason block
  `NEW-DTO: SolutionFolderItem (Item, Common)` /
  `Evaluated: SolutionItemFile (Common/SolutionItemFile.cs) - holds an absolute FilePathWrapper, while the manager reports paths relative to the solution root and the three callers compute the absolute path themselves, so reuse would move that computation into the manager (out of scope)` /
  `Wire impact: none`. Sub-steps, committed together: (i) `implementer`: `CreateFile` the record; (ii) `implementer-sweep`, one operation: change the return type in the interface member, the manager (including its body: `List<(string, string)>` and `items.Add((relativePath, currentFolderName))` become `List<SolutionFolderItem>` and `new SolutionFolderItem(...)`) and the fake; (iii) `test-writer`: update the
  API-snapshot baseline in the same commit.
- Done when: `Build` 0 errors (all four projects); the API-snapshot tests pass with the updated baseline.
- Tests (dispatcher): API snapshot, `BatteryTwentyTests`, the tests for `ListSolutionItems`.
- Defaults: plan-wide. A caller that does not compile (for example one that deconstructs) is fixed in place and reported; more than 2 such sites is a RESCOPE.
- Effort: S.

### Step 10 - `SolutionFolderItemReader` and `WorkspaceStatusBuilder` (Tier 1, kernel-free)
- Done: a32dcc8a
- Files: `RoslynSentinel.Common/Workspace/SolutionFolderItemReader.cs` (new), `.../WorkspaceStatusBuilder.cs` (new); PWM.
- Depends on: none.
- Effect: text-neutral.
- Change: `SolutionFolderItemReader.Read(Solution? solution, string? solutionPath)` (static) takes the body of
  `GetSolutionFolderItems` (2018-2074, `ISolutionProvider`), with its `CurrentSolution`/`SolutionPath` reads
  replaced by the parameters; the manager member forwards. `WorkspaceStatusBuilder.BuildHealthComponents()`
  (static) takes the body of `GetHealthComponents` (2230-2249, `IWorkspaceHealthReporter`, reads no manager state).
  `GetWorkspaceStatus` stays (reads kernel and tracker state; revisit after Step 12, not in this run).
- Done when: `Build` 0 errors.
- Tests (dispatcher): API snapshot, `Tests.Tools.Basic/BatteryTwentyTests.cs` (`:226` parses a real .sln, `:253` in-memory), `Tests.Advanced/BugFixTests.cs:72` (`GetHealthComponents`). Depends on: Step 10a (the reader returns `List<SolutionFolderItem>`).
- Defaults: plan-wide.
- Effort: S.

### Step 11 - Unit tests for the new helpers
- Done: 31b2358e
- Files: `RoslynSentinel.Tests/SolutionPathResolverTests.cs` (new).
- Depends on: Step 5. Pairs with: Step 8.
- Effect: text-neutral.
- Change: in-process, no fixture. `SolutionPathResolverTests.Resolve_RelativePath_FallsBackToBaseRepoDirectory`
  (a temp directory under the scratch root holding `x.slnx`; `SolutionPathResolver.ResolveSolutionPath("x.slnx", null, tempDir)` returns its
  full path) and `Resolve_MissingFile_ThrowsToolNotFound`. Assertions on values and counts only. (The kernel
  tests, `Version_StartsAtZero` and `BumpVersion_ConcurrentIncrements_CountsEach`, go with Step 6 to F6.)
- Done when: `Build` 0 errors; the two tests pass.
- Defaults: plan-wide.
- Effort: S.

#### Deferred (F6, not a step of this run) - Step 12: `WorkspaceLoadTracker` (Tier 1, kernel-enabled; Q6 recommendation: add a `SeedFoldRefusedForTest` seam)
- Files: 12a `RoslynSentinel.Common/Workspace/WorkspaceLoadTracker.cs` (new); 12b PWM and
  `RoslynSentinel.Tests.Basic/FoldPendingGuardTests.cs` (per Q6).
- Depends on: Step 6, Q6, the warm-up plan's manager step (ctor).
- Effect: text-neutral.
- Change: 12a creates the class with ctor `(WorkspaceKernel kernel)` holding the ten fields (171-194) and the 14
  members `BackgroundReloadInProgress`, `LoadState`, `ReloadFailure`, `RecordReloadFailure`, `ClearReloadFailure`,
  `HasUnfoldedFiles`, `RecordUnfoldedFile`, `NoteFileFolded`, `SolutionLoadStatus`, `WaitForLoadAsync`,
  `BeginLoadTracking`, `EndLoadTracking`, `RunTrackedBackgroundReload`, `EndBackgroundReloadTracking` (spans 184-374),
  with `_lastSuccessfulLoadUtc` (in `LoadState`) read as `_kernel.LastSuccessfulLoadUtc` and `CurrentSolution`
  (in `EndBackgroundReloadTracking`, 371) as `_kernel.Solution`; adds internal read-only `FoldedAtUtc` and
  `FoldRefusedFiles` properties. 12b: construct in the ctor; remove the ten fields; the 14 members become forwarders
  (interface members public: `ISolutionProvider` `LoadState`/`SolutionLoadStatus`/`WaitForLoadAsync`,
  `IBackgroundReloadSource`, `IWorkspaceReloadFailureProvider`); rewrite the four outside sites:
  `Volatile.Read(ref _reloadFailure)` (2383) to `ReloadFailure`, `_foldedAtUtc` (2268) to `_loadTracker.FoldedAtUtc`,
  `_foldRefusedFiles` (3302, 3343) to `_loadTracker.FoldRefusedFiles`; update `FoldPendingGuardTests.cs:393` per Q6.
- Done when: `Build` 0 errors; `Search(mode: text, query: "_foldRefusedFiles|_reloadFailure|_loadsInProgress", fileGlob: "RoslynSentinel.Common/PersistentWorkspaceManager.cs")` returns 0 hits.
- Tests (dispatcher): `FoldPendingGuardTests`, `WorkspaceReloadFailureTests`, `WorkspaceReloadFailureStatusTests`,
  `WorkspaceStaleRefusalTests`, `WorkspaceStaleStampFilterTests`, `WorkspaceBuildConfigAndFoldTests`, `WorkspaceReloadTrackingTests`, API snapshot.
- Defaults: plan-wide. A moved body that uses `_logger` adds an `ILogger` ctor parameter.
- Effort: M.

#### Deferred (F6, not a step of this run) - Step 13: `EditAttributionGuard` (Tier 1, kernel-enabled; Q7: the guards stay in the class for now)
- Files: 13a `RoslynSentinel.Common/Workspace/EditAttributionGuard.cs` (new); 13b PWM.
- Depends on: Step 6, Q7 (this step is the guard-level extraction; stage splits are F3), the warm-up plan's manager step (ctor).
- Effect: text-neutral.
- Change: 13a: class with ctor `(WorkspaceKernel kernel, ConcurrentDictionary<FilePathWrapper, string> knownFileHashes, ILogger logger)`
  (`_knownFileHashes` is `private readonly`, PWM 99, so the shared reference is safe), holding `_editAttributions`
  (80, replaceable through a `SetLedger` method), `_editEffects` (87) and `CheckConcurrentEditConflict` (3006-3066),
  `DescribeWriter` (3068-3072), `RevalidateAfterForeignWriteAsync` (3080-3126), `CommitEditEffects` (3133-3159),
  `RecordEditAttributions` (3164-3201), with `_workspaceVersion` (3054, 3113) read as `_kernel.Version` and
  `CurrentSolution` (3086) as `_kernel.Solution`. 13b: construct in the ctor; `EditAttributions`/`EditEffects`
  (`IEditAttributionLedgerProvider`/`IEditEffectIndexProvider`) and `SetTestEditAttributionLedger` forward; the four
  private methods become forwarders; `DescribeWriter` removed from the manager; `_editEffects` uses at 1047 and 1229 go through `EditEffects`.
- Done when: `Build` 0 errors; `Search(mode: text, query: "_editAttributions|_editEffects", fileGlob: "RoslynSentinel.Common/PersistentWorkspaceManager.cs")` returns 0 hits.
- Tests (dispatcher): `EditAttributionRecordingTests`, `StaleReadLedgerRefreshTests`, `CreateFileDeleteFileTests`, API snapshot.
- Defaults: plan-wide.
- Effort: M.

#### Deferred (F6, not a step of this run) - Step 14: `WorkspaceStartupMaintenance` (Tier 1)
- Files: `RoslynSentinel.Common/Workspace/WorkspaceStartupMaintenance.cs` (new); PWM.
- Depends on: Step 13 (`_editEffects` lives in the guard), the warm-up plan's manager step (its post-load hook call
  sits beside two of these calls, `SeedEditEffectsInBackground` and `AttachAnalyzerRuleStore`; the hook call stays in
  place and in the same order relative to the retargeted calls).
- Effect: text-neutral.
- Change: class with ctor `(ILogger logger, SentinelConfiguration? analyzerRuleConfig, EditEffectIndex editEffects)` holding
  `SweepLargeResultsInBackground` (1138-1163), `SweepRuntimeStateInBackground` (1165-1188), `AttachAnalyzerRuleStore`
  (1205-1213), `SeedEditEffectsInBackground` (1218-1240), all private today and called only from the post-load
  block (1094-1098). PWM: construct in the ctor, retarget the four calls, remove the four methods.
- Done when: `Build` 0 errors.
- Tests (dispatcher): `AnalyzerRuleStoreWorkspaceLoadTests`, the warm-up plan's `WorkspaceWarmupWiringTests`.
- Defaults: plan-wide (retarget: no forwarders needed, the callers are the only users).
- Effort: S.

### Step 15 - Shared FoldOnRead lock helper (Q20)
- Done: 0926d8c2
- Files: PWM.
- Depends on: none.
- Effect: text-neutral.
- Change: the two identical `CrossProcessWriteLock.AcquireAsync` FoldOnRead sites (grounding: 1616, 1684, in
  `SyncFileFromDiskIfStaleAsync` and `FlushPendingFoldsAsync`) call one new private helper returning the existing `WriteLockAcquireResult?` (null: no lock root; `Acquired` false: busy, the caller returns; else `Lease`; no tuple); the debounce and
  chokepoint sites keep their own busy handling.
- Done when: `Build` 0 errors.
- Tests (dispatcher): `FoldOnReadToolTests`, `WorkspaceDebounceReloadTests`.
- Defaults: plan-wide. Re-verify the two sites are still identical before editing; if not, RESCOPE.
- Effort: S.

### Step 16 - `Refuse()` factory for `ApplyChangesResult` refusals (Q8 = A: private helper in the manager)
- Done: eccedbf8
- Files: PWM only (Q8 = A: no DTO change; `dto-conventions` not needed).
- Depends on: none.
- Effect: text-neutral (same codes, same text).
- Change: one private helper `Refuse(string? code, string summary, Dictionary<FilePathWrapper, string> failedFiles, ...optional named extras)` (`ToolErrorCode` is a static class of string constants; `string?` and the map type are those of `ApplyChangesResult.RefusalCode` and `FailedFiles`), then the 11 refusal
  construction sites call it through one `ReplaceSnippet` batch. The 13 `new ApplyChangesResult(` sites are: 10 with a `RefusalCode` (8 distinct
  values: WorkspaceStale, ScopedLedgerBlocked x2, InvalidArgument, WriteLockBusy, StaleRead, EolChangeRefused, ConcurrentEditRefused x2, FoldPending),
  1 validation failure (no code, sets `ValidationResult`), and 2 non-refusals (the final result and the retry no-match), which stay as they are.
  Extras as optional named parameters (defaults false, 0, null): `WorkspaceInSync`, `WorkspaceVersion` (passed explicitly from the
  manager), `PreImages`, `ValidationResult`. Summary text and failed-file maps are passed through unchanged.
- Done when: `Build` 0 errors.
- Tests (dispatcher): `FoldPendingGuardTests`, `WorkspaceStaleRefusalTests`, `CreateFileDeleteFileTests`, `EditAttributionConflictRefusalTests`,
  `EditAttributionRevalidationTests`, `CrossProcessWriteLockChokepointTests`, `ScopedOperationLedgerRefusalTests`, `StaleReadGuardTests`,
  `EolChokepointConversionTests`, `WriteRefusalTests`.
- Defaults: plan-wide.
- Effort: S.

#### Deferred (F7, not a step of this run) - Steps 17-21: Partial files (Tier 2)
Probe 2026-11-30 (dry runs, no writes): `ExtractMembers partialClass` validated the watcher cluster (471 lines) and the
whole write chokepoint with its guards (1,069 lines) in one call each; bare names of overloaded explicit
implementations (`StateMessage`) are refused as Ambiguous and need their signatures.
Common to all five: `ExtractMembers(newType: partialClass, memberNames: [...])` writes
`PersistentWorkspaceManager.Partial.cs` (name hardcoded, `AdvancedStructuralEngine.cs:994`), then `MoveFile`
(`namespaceHandling: keep`) renames it to the final name in the same folder before the next step. Only methods and properties are selectable; fields stay in the main file.
Step 17 adds `partial` to the class. Depends on: Steps 1-16 (keep-mode moves refuse partial classes). Effect:
text-neutral. Done when: `Build` 0 errors and the named ratchet tests pass. Defaults: plan-wide; a member
`ExtractMembers` cannot select stays in the main file (report it). Effort: S each. The warm-up plan's hook calls move
unchanged with their enclosing members (swap and reload hooks into `.Reload.cs` and `.Watcher.cs`, the post-load hook
into `.Load.cs`); the dispatcher also runs `WorkspaceWarmupWiringTests` after Steps 18, 20 and 21.
- **Step 17 - `PersistentWorkspaceManager.Delegation.cs`** (Q17): the breaker and orientation forwarders (3698-3778,
  including explicit interface implementations) and the public forwarders added by Steps 7-13. First action: a
  `dryRun` to confirm explicit implementations are selectable and that a second extraction would collide on the
  file name (both unverified); report the result before writing.
- **Step 18 - `.Watcher.cs`**: `SetupWatcher`, `SetupOutOfTreeWatchers`, `OnWatcherError`, `OnFileSystemChanged`,
  `OnDebounceTimerElapsed`.
- **Step 19 - `.WriteChokepoint.cs`**: `ApplyProposedChangesAsync`, `ApplyProposedChangesCoreAsync`,
  `CheckFoldPendingAsync`, `RecordFoldedDocumentBaseline` and the guard forwarders. Re-key
  `WhitespaceRatchetTests.cs:30` to `PersistentWorkspaceManager.WriteChokepoint.cs::ApplyProposedChangesCoreAsync` (Q11).
- **Step 20 - `.Reload.cs`**: `ApplyInMemoryDocumentUpdatesAsync`, `ReloadWorkspaceFromDiskAsync` (name and
  `(CancellationToken)` signature pinned by `WorkspaceDebounceReloadTests` reflection; a partial keeps it on the class),
  `OpenFreshWorkspaceAsync`, `SwapInFreshWorkspaceLocked`, `RetryFailedChangesAsync`, `SyncFileFromDiskIfStaleAsync`,
  `FlushPendingFoldsAsync`. Re-key `FirstMatchRatchetTests.cs:150` and `PathComparisonRatchetTests.cs:207` (`::c`)
  to the new file (Q11; the `::c` site is inferred at PWM 3429-3430).
- **Step 21 - `.Load.cs`**: the four `LoadSolutionAsync` overloads (889-1136).

### Step 22 - Docs and close-out
- Done: 9b9fb5b0, 8d6f6741
- Files: `docs/generated/todo_markers.md` (`scripts/Get-TodoMarkers.ps1`). The Q12 reference docs
  (`reference_file_watcher_and_drift_detection.md`, `reference_architecture_map.md` 168-211 and 255-288,
  `reference_code_file_write_paths.md`) describe code this run does not move; they update with F6/F7.
- Depends on: Steps 1-5, 7-9, 10a, 10, 11, 15, 16.
- Effect: text-neutral.
- Change: append one INBOX line for the extension rules hand-enumerated in both `ClassifyReloadTrigger` and `RequiresFullReload` (Step 3);
  regenerate the TODO markers; record the main-file line count against the goal (expected ~3,500-3,600 after this
  run, estimate); mention in the plan Status which follow-ups remain.
- Done when: `scripts/Test-GuidanceHygiene.ps1` passes; `Search(mode: text, query: "implement \\(Step", fileGlob: "RoslynSentinel.Common/**")` returns 0 hits.
- Defaults: plan-wide.
- Effort: S.

### Follow-ups (not in this run; each needs its own design pass)
- **F1 - `ExternalChangeTracker` and `FileHashBaseline`** [DS]: about 25 outside sites touch `_internalChanges`,
  `_externalChanges`, `_knownFileHashes`, `_knownFileBomPresence` (watcher, chokepoint, swap); needs an accessor API
  and a decision on the `_knownFileHashes` reflection in `CreateFileDeleteFileTests.cs:494,588,669,735` (Q6).
  `RegisterOwnWrites` stays on the manager as the orchestrator (Q15).
- **F2 - `DebouncedFileWatcher`** [DS]: Q4 settled (parameterised watcher), Q5 (event-filter shape) open.
- **F3 - chokepoint stages and long-method splits** [DS]: `ApplyProposedChangesCoreAsync` stages, `LoadSolutionAsync`,
  `OnDebounceTimerElapsed` (Q7).
- **F4 - cleanup** [S]: `_sessionHalted` latch (Q9), `AllowExactRestoreWhenWorkspaceStale` (Q10), field-comment trimming (Q18).
- **F5 - remove `_compilationCache`** [S-M]: Q3 = B, with an explicit public-API exception (see the Q3 Decision entry): delete
  `_compilationCache`, the manager's public `GetCompilationAsync(ProjectId, ReadSource)`, `IWorkspaceReader.GetCompilationAsync`
  (`IWorkspaceReader.cs:73`) and `FakeWorkspaceManager.GetCompilationAsync` (`FakeWorkspaceManager.cs:437`); the cache is
  touched at the chokepoint, `SwapInFreshWorkspaceLocked`, `RemoveDocumentByPathAsync` and `SetTestSolution`; update the Step 1
  API-snapshot baseline in the same commit. Runs after this run and after the warm-up plan's `// TODO` marker lands.
- **F6 - kernel and stateful helpers** [DS]: the `#### Deferred` blocks for Steps 6, 12, 13 and 14 (`WorkspaceKernel`,
  `WorkspaceLoadTracker`, `EditAttributionGuard`, `WorkspaceStartupMaintenance`). Hand-authored, three of them
  `implementer-senior` size. Q6 (test seam for `_foldRefusedFiles`, recommendation: `SeedFoldRefusedForTest`) and Q7 return here.
- **F7 - partial files** [M]: the `#### Deferred` block for Steps 17-21. Mechanical (`ExtractMembers`, `MoveFile`); reaches the
  ~1,450-line goal. Needs the warm-up plan's manager step committed first and re-keys the three ratchets (Q11).

## Out of scope

- Any change to public or explicit-interface members of `PersistentWorkspaceManager`, except the Step 7 removals (Q24), the Step 10a return type (Q23) and the F5 removal.
- Behaviour changes, including lock ordering, refusal codes and refusal text.
- Extending `ExtractClassWithForwarders` (Q21 option B, parked with evidence in the Q21 entry).
- Moving `WorkspaceKernel` or the helpers into a project below `Common` (roadmap Phase 6, D-Q106; Q1).
- Removing `_compilationCache` in this run (Q3 = B: follow-up F5, after the run, with an explicit public-API exception).
- Renaming `HasUtf8BomAsync` (synchronous despite the name).
- Scope cut 2026-11-30: `WorkspaceKernel`, the load tracker, the attribution guard, the startup-maintenance helper and
  all partial files (F6, F7); cluster-2 API, `DebouncedFileWatcher`, chokepoint stage splits, cleanup (F1-F4).

## Risks and open decisions

### Grounding facts (2026-11-30, explore-tier2, verified against HEAD 47469033 unless noted)

- Overlap: `plan_background_compilation_warmup.md` (untracked draft, session roslynsentinel-b4) edits the ctor
  (optional `IWorkspaceWarmup?`), post-load block (~1091), `SwapInFreshWorkspaceLocked`, two reload-swap sites
  (~1822, ~3524) and `Dispose`; its Q13 defers removing `_compilationCache` to this split.
- Overlap: `plan_roadmap_layering_and_project_splits.md:288-297` Phase 6 says this class "is taken apart last, under
  its own proposal" and floats a kernel project below `Common` (D-Q106).
- No dirty files in the area; no other open plan splits this class. Prior carve-outs (breakers, rate limiter, symbol
  resolver) are closed plans; forwarders at 3700-3780 are what remains of them.
- Helpers must live in `RoslynSentinel.Common` (`Engines.Core` references only `Common`). `Common/` is flat (292
  files); partial-class precedent is `Libgit2GitReader.<Part>.cs` in `Git`.
- `RegisterOwnWrites` (570-595) writes `_knownFileHashes` and `_knownFileBomPresence` and clears external changes:
  it spans the tracker and the baseline.
- Test coupling that breaks silently: reflection on `_foldRefusedFiles` (`FoldPendingGuardTests.cs:393`),
  `_knownFileHashes` (`CreateFileDeleteFileTests.cs:493,587,668,734`) and the method name
  `ReloadWorkspaceFromDiskAsync` (`WorkspaceDebounceReloadTests.cs:273`); ratchets keyed `PersistentWorkspaceManager.cs::<member>`
  (`FirstMatchRatchetTests.cs:150`, `WhitespaceRatchetTests.cs:30`, `PathComparisonRatchetTests.cs:207`); static internals called by
  tests (`WatchedFilePatterns`, `IsWatchedExtension`, `ClassifyReloadTrigger`, `IsIgnoredWatcherPath`); `TestEngines.cs:53`
  builds the manager via `ActivatorUtilities`, so ctor shape is load-bearing.
- No public-API snapshot test exists. `ApplyChangesResult` has 13 construction sites (10 coded refusals with 8 distinct codes, 1 validation failure, 2 non-refusals; corrected by gate round 1), no factory.
  `CrossProcessWriteLock.AcquireAsync` has 4 sites; the two FoldOnRead sites (1616, 1684) are identical.
- `_sessionHalted` is never set true (only `ClearSessionHalt` writes it); public users: `IWorkspaceHealthReporter`,
  `HaltInfo`, `IdleRestartMonitor`, `AdminTools`, `ServerStatusTools`. `AllowExactRestoreWhenWorkspaceStale` is a `const false`
  read once (2384); `WorkspaceStaleRefusalTests.cs:107` pins the off state. `TODO.md:55` already parks the latch cleanup.
- Watcher facts: it already subscribes to `*.cs *.csproj *.sln *.slnx *.props *.targets`; only sln/slnx/csproj/props/targets,
  overflow and force-reload swap the workspace, `.cs` changes fold in place (1907). Debounce is 500 ms in three places.
- Warmup fit (checked against the draft plan, phase 5 of that plan): its triggers are workspace-state events (load, swap,
  and possibly in-place fold per its Q14), not file events, and it needs the new `Solution` and version at the moment of the
  swap. A second file watcher cannot supply that (it fires before the swap completes, never fires for `forceReload` or
  `LoadSolution`). The reusable part is a trailing-edge debounce primitive, not the `FileSystemWatcher`. See Q2/Q4/Q5 write-up.
- Unchecked: docs that cite manager line numbers (Q12); ratchet mechanics (Q11).

### Decision log

- 2026-11-30 Q4 (owner, settled): D4 "parameterised watcher". The watcher extraction is a reusable `DebouncedFileWatcher`
  (roots, patterns, ignored directory names, debounce delay, notify filter, buffer size, injected event filter, batch callback;
  several instances allowed). Rejected: manager-only extraction. Why (owner): timing and filters as parameters, multiple
  instances as needed. Note: it is not the warmup plan's trigger (see grounding "Warmup fit"); the manager is its only consumer for now.
  Consequence: Q5 (event-filter shape) is now live; Q2 no longer depends on a watcher, only on ordering.
- 2026-11-30 (coordination): warmup session (roslynsentinel-b4) told by message: hook design stands; optional
  `OnWorkspaceFolded` hook for its Q14; recommended ordering warmup first. Not yet an owner decision (Q2 open).

- 2026-11-30 Q11 (investigation, settled): all three ratchets are exact-match (any count change, an unlisted key with matches, or a
  key with no match fails). Keys: FirstMatch and Whitespace `<file>::<nearest enclosing member>` (inline dictionaries,
  `FirstMatchRatchetTests.cs:145-183`, `WhitespaceRatchetTests.cs:22-41`); PathComparison `<file>::<kind>` (`PathComparisonRatchetTests.cs:197-216`).
  New files under `Common/Workspace/` are scanned automatically. Consequence for the plan: a slice that moves
  `ApplyInMemoryDocumentUpdatesAsync` re-keys FirstMatch line 150 and PathComparison line 207 (`::c`) to the new file; the one raw
  `Formatter.Format` at `PersistentWorkspaceManager.cs:2709` (inside `ApplyProposedChangesCoreAsync`) re-keys Whitespace line 30 to
  whichever helper receives it. The ratchet edits ride in the same slice as the move. No other test or script pins this file.
- 2026-11-30 Q12 (investigation, settled): nothing in `scripts/`, `.claude/` or `CLAUDE.md` pins a manager line or member, so no
  check fails except the ratchets. `<see cref>` tags that name manager members (`EdgeGateLease.cs:91` `DefaultLoadTimeout`,
  `IWorkspaceReader.cs:6` `ApplyProposedChangesAsync`, `TestSolutionFixture.cs:6,27` `LoadSolutionAsync`) stay valid because those
  are public members that stay. Docs that go stale and get one doc step: `reference_file_watcher_and_drift_detection.md` (whole doc,
  lock rules), `reference_architecture_map.md:168-211,255-288` (write-chokepoint and lock-order section), `reference_code_file_write_paths.md`,
  and `docs/generated/todo_markers.md` (regenerate with `scripts/Get-TodoMarkers.ps1`). About 25 open plans/proposals/findings cite
  line numbers; left to drift (out of scope).
- 2026-11-30 Q13 (probe, settled; `MoveMember`, `ExtractMembers`, `ExtractClassWithForwarders`, `MoveFile` dry runs on HEAD 47469033,
  toolset moveExtract enabled):
  | Route | Target | Result |
  | `MoveMember` static members to a new static class | `IsWatchedExtension`, `IsIgnoredWatcherPath`, `IgnoredWatcherDirectoryNames`, `WatchedFilePatterns` -> `WatcherPathFilters` | works: `dry_run_ok`, rewrote callers in 2 test files; new file lands in the `Common/` root |
  | `MoveFile` `namespaceHandling: keep` | `FoldComparison.cs` -> `Common/Workspace/` | works; namespace stays `RoslynSentinel.Common` (Info finding notes the folder convention) |
  | `ExtractMembers` `partialClass` | breaker/forwarder members -> partial file | works: names the new file `PersistentWorkspaceManager.Partial.cs` (rename after with `MoveFile`) |
  | `MoveMember` fields + methods cluster | `_pendingConfirmations`, `PendingConfirmationTtl`, record, Cache/Take -> new class | refused: `UnresolvedCallSites` (move-order), then with a fixup `CS0535` because `CachePendingChangeset`/`TakePendingChangeset` implement `IWorkspaceMutator` |
  | `MoveMember` interface-implementing method | `GetSolutionFolderItems` | refused: `keepDelegator` ("implements an interface member"); `remove` refused (4 callers would bind to the interface) |
  | `MoveMember` stateful method | `CheckConcurrentEditConflict` | refused: body uses `_editAttributions`, `_logger`, `_workspaceVersion`, `DescribeWriter` not in the batch |
  | `MoveMember` field + methods | `_reloadFailure`, Record/ClearReloadFailure | refused: bodies also use `_foldRefusedFiles`, `_unfoldedFiles`; `keepDelegator` refused for fields |
  | `ExtractClassWithForwarders` | any method of the manager | refused: `UnsupportedSourceShape`, "has a base list" |
  Findings: (1) only stateless static clusters, `MoveFile` and the partial extraction are mechanical routes. (2) Moving state needs the whole closed
  cluster (every field plus every user) in one batch, and members shared with the rest of the class (`_logger`, `_workspaceVersion`) block it.
  (3) Interface-implementing members cannot be moved by any tool tried; their bodies must be rewritten by hand to forward. (4) Keep modes
  are refused for partial classes, so any keep-mode move precedes the partial extraction.
  Tool-gap record (CLAUDE.md "Tool gaps"): TOOL-GAP: extract a state-bearing cluster of a class that has a base list and interface members into a new class
  with forwarders; tried `MoveMember`, `ExtractClassWithForwarders`; limit above; measured about 5 classes and 1,200 lines in this plan;
  suggested change: let `ExtractClassWithForwarders` accept a source with a base list, move private fields the extracted methods use,
  and emit forwarders for interface-implementing members (see `proposals/proposal_extract_class_with_forwarding_members_tool.md`).
- 2026-11-30 Q21 (owner, settled): tiered route - Tier 0 statics by `MoveMember`, a `WorkspaceKernel` type with
  same-named forwarding properties, hand-authored helpers (kernel-free first), partial files last; cluster-2 API,
  `DebouncedFileWatcher` and stage splits become follow-ups F1-F3. Rejected: B (extend `ExtractClassWithForwarders`
  first) and A as five big classes. Why (review, session roslynsentinel-a6, verified against source):
  - B fully handles none of the five clusters: the manager's mutable kernel (`_workspaceVersion` is `volatile` and
    passed by `ref` to `Interlocked.Increment` at six sites) cannot be ctor-injected; cluster 2 has ~25 outside sites
    on its dictionaries; the watcher handlers are bound to the manager. Its minimum slice is base-list stripping plus a
    constructor-synthesis mode (the tool copies the whole source ctor, which would duplicate `new SymbolResolver(this)`,
    the debounce `Timer` and the MSBuild registration lock), about 500-800 engine lines and 15-25 tests
    (`MemberExtractionEngine.cs:247-250` base-list refusal, `:232` partial refusal; `ExtractionSolutionOps.cs:379`
    shared-mutable-state refusal, `:528` ctor assignment).
  - One consumer: the other split candidates (`WorkspaceFileEditService`, `WorkspaceReadNavigationService`,
    `RefactoringStructuralService`) have no base list and only readonly dependencies, which the current tool handles;
    `MemberRefactoringEngine` was split with keep-mode `MoveMember`.
  - A kernel type turns the shared mutable fields into one readonly reference, which makes the load tracker and the
    attribution guards plain extractions, at the cost of one ~60-line class and 13 edits.
  The TOOL-GAP record above stays as evidence; revisit B only if a second stateful, interface-implementing split appears.

- 2026-11-30 Q1 (owner, settled): A "proceed now". The split runs now, with `internal` helpers and `WorkspaceKernel` in
  `RoslynSentinel.Common/Workspace/`. Rejected: B (defer to the roadmap's Phase 6 kernel-project design, `plan_roadmap_layering_and_project_splits.md:288-297`).
  Why: the manager stays at 3,975 lines otherwise; the folder is isolated, so a later move to a kernel project is a `MoveFile`
  plus a visibility change. Premise (hypothesis): Phase 6 is not scheduled soon; not read beyond the cited lines.
- 2026-11-30 Q2 (owner, superseded by "Q2 revised" below; kept as history): B "this plan first". Rejected: A (warm-up's manager step lands first; Steps 2-5 early).
  Why (owner choice): the split lands before the warm-up plan's manager edits. Consequences: the "depends on the warm-up
  plan" lines are removed from Steps 1, 6, 9, 12 and 14; the baseline is the run's starting HEAD; the warm-up plan needs
  a rewrite against the moved code (handoff map in Execution rules); warm-up session roslynsentinel-23 informed by message.
- 2026-11-30 Q3 (owner, settled): B "remove later". `_compilationCache` stays through this run and is removed in
  follow-up F5. Public-API exception, approved with this answer (the option text named it): F5 deletes the public method
  `PersistentWorkspaceManager.GetCompilationAsync(ProjectId, ReadSource)` and the `IWorkspaceReader` member. Rejected: A
  (keep it permanently). Evidence: zero production callers (warm-up plan Q1; only the interface, manager and fake reference it);
  the engines call Roslyn's own `Project.GetCompilationAsync`.
- 2026-11-30 Q2 revised (owner, settled; confirmed to sessions roslynsentinel-a6 and roslynsentinel-4f): A "warm-up plan
  first". The warm-up plan's manager step lands first and runs as written (its anchors are pre-split); this plan's baseline
  and the Step 1 API snapshot are pinned at that commit. Why (owner): the warm-up plan is APPROVED and is the recommended
  next step. Review evidence: under B the warm-up plan waited on Step 21, which depends on Steps 12, 13 and 16, gated by
  the open Q6-Q8, so it could block indefinitely; the warm-up's manager edits are small (optional ctor parameter, five
  one-line hook calls). Consequences: Steps 1, 6, 9 and 12-14 depend on the warm-up's manager step again; the handoff map
  is removed; Step 14 and Steps 17-21 keep the hook calls and run `WorkspaceWarmupWiringTests`. Warm-up session
  roslynsentinel-23 informed by both sessions.

- 2026-11-30 Scope cut (owner, settled): easy wins only. Chosen: B "statics + small helpers" (Steps 1-5, 7-11, 15, 16, 22).
  Rejected: C (B plus partial files 17-21; recommended by me, ~1,450-line result) and A (statics and safety net only).
  Why (owner): the manager is complex to split; start with the low-risk wins. Consequences: Steps 6 and 12-14 become
  deferred F6, Steps 17-21 deferred F7; Q6 (test seam for `_foldRefusedFiles`) and Q7 (guard depth) are moot for this run and
  return with F6; the three `implementer-senior` jobs drop out; the main file shrinks by about 400 lines, not about 2,500
  (estimate); the original 1,500-1,700-line goal needs F7.

- 2026-11-30 Q8 (owner, settled): A "private helper in the manager". `Refuse(code, summary, failedFiles, ...optional named extras)` stays
  inside `PersistentWorkspaceManager`; no `ApplyChangesResult` change. Rejected: B (static factory on the DTO). Why: all 13
  constructions are in the manager (grounding; the one other construct in `Tools.Basic/WorkspaceFileEditService.cs:1915` is a success no-op, not a refusal), so the lowest layer that needs it is the manager (checklist item 3).
- 2026-11-30 Design review (plan-design phase 5, checklist 1-7 and 12): 1 pass (no tuple crosses a boundary; Step 1's tuples are
  local to the test); 2 pass with one pre-existing violation moved unchanged (`IsWatchedExtension` vs `WatchedFilePatterns`; Step 2
  leaves a TODO and an INBOX line); 3 pass (helpers placed in `Common/Workspace/` because the manager lives in `Common`;
  `Engines.Core` cannot be referenced from there; nothing near the change duplicates them); 4 pass (the plan only removes
  code from a class over 1,500 lines; new code is forwarders plus small helper files; the only plan touching the target is the
  warm-up plan, ordered by Q2); 5 pass (blast radius per step in the sizing table; a refusal-text change touches one place after
  Step 16; hot paths: `Refuse()` is on the refusal path only and the lock helper adds one call per fold; no performance test,
  because neither is on a success path of the write chokepoint); 6 n/a (no wire change); 7 recorded: the simplest version is Steps
  1-5 alone (statics and safety net), and Steps 7-10, 15, 16 are kept because each is an S-size, kernel-free move covered by
  existing tests; 12: every step edits `PersistentWorkspaceManager.cs`, so implementing steps run one at a time and only the
  test-only steps (1, 11) pair with the next step.

- 2026-11-30 Readiness gate round 1 (fresh explore-tier2, sonnet): NOT ready. Fixes below were APPLIED to the Steps on 2026-11-30 after Q22/Q23 (next:
  re-run the gate with `SendMessage` to the same reviewer asking for each finding marked fixed or not):
  1. Steps 2-5 name `ModifyModifier`/`MethodSignature`, gated off on claude-lean (toolset `declarations`, enabled this session
     with `McpToolsetControl`). Use `McpToolsetControl(declarations, enabled)` first, then `Declaration(operation: accessibility, accessibility: internal)`
     and `Declaration(operation: modifier, modifier: static, action: add)`; `ParameterEdit(operation: method, action: add)` only appends.
  2. Step 5: `baseRepoDirOverride = null` is optional, so an appended required parameter gives CS1737 and a defaulted one lets a stale
     caller build silently (no test reaches the `BaseRepoDirectory` fallback). Fix: `ReplaceSnippet` the signature to
     `(string solutionPath, string? baseRepoDirOverride, string? baseRepoDirectory)` (both required, so the single caller in
     `LoadSolutionAsync` fails to compile until it passes `BaseRepoDirectory`), replace the two `BaseRepoDirectory` reads, then
     `Declaration` static and internal, then `MoveMember`. Add a Step 11 test `SolutionPathResolverTests` for the base-directory
     fallback (relative path, a temp file under a temp base directory).
  3. Step 16: 13 construction sites = 10 with a `RefusalCode` (8 distinct values: WorkspaceStale, ScopedLedgerBlocked x2, InvalidArgument,
     WriteLockBusy, StaleRead, EolChangeRefused, ConcurrentEditRefused x2, FoldPending), 1 validation failure (no code, sets
     `ValidationResult`), 2 non-refusals (final result, retry no-match). Default: `Refuse` takes a nullable code and covers the 11
     refusals; extras (`WorkspaceInSync`, `WorkspaceVersion`, `PreImages`, `ValidationResult`) are optional named parameters. Add
     tests: `EditAttributionConflictRefusalTests`, `EditAttributionRevalidationTests`, `CrossProcessWriteLockChokepointTests`,
     `ScopedOperationLedgerRefusalTests`, `StaleReadGuardTests`, `EolChokepointConversionTests`, `WriteRefusalTests`.
  4. Steps 7 and 8 list edits in a non-compiling order: add the field and forwarders first, then remove the declarations.
  5. Step 1: `GetInterfaces()` returns 20 (adds base interfaces `ICircuitBreaker`, `IEolResolver`): baseline all of them; tuples include
     parameter types so overloads (`StateMessage` x2, `LoadSolutionAsync` x3, `ClearExternalFileChanges` x2) stay distinct; exclude property
     accessors; baseline generation: the lane runs a throwaway `[Explicit]` dump test writing the tuples under the scratch root and pastes them inline.
  6. Step 9: add `EolChokepointConversionTests`; `ComputeEolPrePass` returns a 4-field named tuple (checklist item 1): owner question Q22.
     Interface-fixed tuples (Step 7 `TakePendingChangeset`, Step 10 `List<(string, string)>`): owner question Q23.
  7. Step 10 tests: `Tests.Tools.Basic/BatteryTwentyTests.cs` and `Tests.Advanced/BugFixTests.cs` (`GetHealthComponents`).
  8. Sizing: Step 2 is 4 files (limit 3) and 12 call sites (6 PWM, 5 tests, 1 internal): split 2a (shell + `Declaration` accessibility, implementer)
     and 2b (the `MoveMember`, implementer-sweep S0). Step 3: 7 call sites. Step 4: 19 real call sites. Step 8: 17 test callers of
     `TryGetObservedHash`. Step 11 table row says one new test file.
  9. Gate prerequisites: name the warm-up plan's Step 6 (manager hook wiring, uncommitted in the tree at review time; its Steps 1-4 are committed);
     add the `Readiness (plan-design)` entry only after a clean re-review.
  10. Step 15: the helper returns the existing `WriteLockAcquireResult?` (null = no lock root, `Acquired` false = busy, else `Lease`); no tuple;
      drop the Q20 "holder factory" wording or add the edit.
  11. Risks bullet at the end contradicts Q2 revised and Q14: Step 1's baseline is generated before any move.
  12. Q11/Q12 correction: `docs/known-services-namespace-users.txt:20` lists `PersistentWorkspaceManager.cs` (enforced by `LayeringRatchetTests`); relevant to F7.

- 2026-11-30 Readiness (plan-design): independent review clean at 23aec696a8012156ab7c083df0c0c878df61975f. Rounds 1-3 findings were all fixed in the
  Steps; the round-4 reviewer (same reviewer resumed, then a fresh read) reported no remaining question, mismatch or checklist failure.
  13. `ClassifyReloadTrigger` and `RequiresFullReload` each hand-enumerate extension rules: Step 3 moves them unchanged and adds one INBOX line.
  Unchecked by the gate: test-writer lane limits, `TestPlacementRatchetTests` rules for the two new test files, whether `MoveMember` widens
  private members itself, whether `Member remove` handles the nested record, the `ReplaceSnippet` batch limit for Step 16.

- 2026-11-30 Baseline pin (peer message from the warm-up session): the warm-up plan's Step 6 (manager hook calls) is committed at
  `b38f0afde0118c3ff51bbbc767696c8e40320f88` (its plan Status records it at 9d3b2300). That is the manager-step commit this plan
  waits on (Steps 1 and 9); the run's baseline, the Step 1 API-snapshot baseline and the 0-failure test baseline are taken at or after
  that commit. The five `_warmup?.On...` hook sites (post-load block, `SwapInFreshWorkspaceLocked`, two reload swap sites, `Dispose`)
  now exist in the file; none of the run steps move them. Its Steps 4b, 7, 8, 9 do not touch the manager.

- 2026-11-30 Q22 (owner, settled): B "named record". `ComputeEolPrePass` moves with its result as the new internal
  `EolPrePassResult` record (Step 9). Rejected: A (leave `ComputeEolPrePass` in the manager; recommended) and C (drop Step 9).
  Why (owner choice): no tuple across the new class boundary (checklist item 1). NEW-DTO justification is in Step 9.
- 2026-11-30 Q23 (owner, settled; explicit public-API exception; narrowed by Q24): the interface-fixed tuples were to become DTOs instead of passing
  through; `TakePendingChangeset` turned out to be dead (Q24, removed in Step 7), so only `ISolutionProvider.GetSolutionFolderItems`
  returns `List<SolutionFolderItem>` (Step 10a). Rejected: accept the tuples as an item-1 exception (recommended). Why (owner): move these
  to DTOs. This breaks the plan's "public API unchanged" non-goal for `GetSolutionFolderItems`; measured blast radius:
  3 declarations plus 3 production callers (all in `WorkspaceProjectManagementService`, confirmed by the owner) and 1 test caller, expected to compile unchanged. The API-snapshot
  baseline is updated inside Step 10a. The DTO is a new `Common` type with a `NEW-DTO:` block in its step.

- 2026-11-30 Q24 (owner, settled, confirmed explicitly: A "remove them"; rejected B keep them): `CachePendingChangeset` and `TakePendingChangeset` are stale dead code
  from the removed confirmation-code replay; remove them in Step 7 instead of extracting a `PendingConfirmationStore` (the earlier Steps 7a and 7
  and the `PendingConfirmationStoreTests` are gone). Public-API exception: two interface members and their implementers are deleted. Owner's
  first remark that `DocumentChangeSet` looks dead was corrected by the owner and by a search: it has 465 uses and stays.
  Evidence: no caller outside the declarations (search 2026-11-30); removal comment at `Common/ToolEnums.cs:124-131`.

- 2026-11-30 Run result: all 14 run steps done in 3 batches (A ~26 min, B ~29 min, C ~10 min). PWM 3,975 -> 3,551 lines. Step 4 had 24 call sites (plan said 19). The run's commits up to 9b9fb5b0 carry the trailer `Plan: split_persistent_workspace_manager` (missing the `plan_` prefix, dispatcher slip); 8d6f6741 and the close commit use the correct ID. Follow-ups F1-F7 stay as designs below and get a TODO.md line.
- 2026-11-30 Run start (owner): Batched, owner away. Pre-run staleness review clean (HEAD 58dfd56c, no manager commit since b38f0afd);
  no owner decision open. Brief defaults found by the review: `CreateFile` with explicit `content:` for `internal static` shells (the
  `typeKind` path seeds `public static class`); `MoveMember` also needs `filePath` and `className`; `EolPrePass` needs a `DTO-EXEMPT`
  reason; Step 15 uses `withinMember` (the two sites are textually identical); Step 7 dry-runs the nested-record removal.

### Test table (checklist 8-11)

| Test | Behaviour covered | Fixture | Asserts | Pass criterion |
| --- | --- | --- | --- | --- |
| `PersistentWorkspaceManagerApiSnapshotTests.PublicSurface_MatchesBaseline` (Step 1) | public members of the manager unchanged | none (reflection on the type) | set of `(MemberType, Name, return type, parameter types)` tuples | equals the inline baseline |
| `PersistentWorkspaceManagerApiSnapshotTests.InterfaceMaps_MatchBaseline` (Step 1) | every member of the 20 interfaces still maps to a manager method | none | set of `(interface, member, target name)` | equals the inline baseline |
| `SolutionPathResolverTests.Resolve_RelativePath_FallsBackToBaseRepoDirectory` (Step 11) | the base-directory fallback survives the static conversion in Step 5 | none (temp directory under the scratch root) | returned path | full path of the temp `x.slnx` |
| `SolutionPathResolverTests.Resolve_MissingFile_ThrowsToolNotFound` (Step 11) | missing relative file | none | exception type and `MissingTargetKind` | `ToolNotFoundException`, kind File |
| Existing fixtures named in Steps 2-5, 7-10a, 15, 16 | each move is behaviour-neutral | existing | existing asserts | 0 failing against the pinned baseline |

No Decision-log entry changes behaviour, so each maps to the snapshot tests or an existing fixture. The Step 7 removals are covered by the snapshot baseline update. Baseline: 0 failing tests (`reference_known_failing_tests.md`) and
`docs/known-build-warnings.Solution.txt`, both taken at the warm-up manager-step commit that pins this run (Q2 revised).
No schema, description, response-size or eval work.

### Question inventory

Owner decisions (grouped, upstream first):
- Group A, scope against other plans: Q1 relation to roadmap Phase 6; Q2 coordination with the warmup plan
  (depends on Q4); Q3 `_compilationCache` removal (interface-visible).
- Group B, watcher: Q4 reusable parameterised watcher vs manager-only extraction; Q5 event-filter shape (depends on Q4).
- Group C, structure and tests: Q6 how tests coupled to private members are handled (with Q11); Q7 how deep the chokepoint
  extraction goes; Q8 home of the `Refuse()` factory.
- Group D, cleanup: Q9 dead `_sessionHalted` latch; Q10 `AllowExactRestoreWhenWorkspaceStale`.

Investigations: Q11 ratchet-key mechanics (explore-tier1); Q12 docs and generated files citing manager members or lines (explore-tier1).

Probe: Q13 tool route for moving members into a new class (`MoveMember`/`MoveType`, toolset `moveExtract` active, private-field access,
static vs instance target) on a throwaway worktree.

Which steps each open question gates (after the scope cut): Q1, Q2 (revised), Q3 settled (Decision log); the warm-up plan's
manager step gates Steps 1 and 9 (Q2 revised). Q8 settled (A, Step 16); no open question gates this run. Q5 gates F2, Q9 and Q10 gate F4. Q6 and Q7 are moot for this run and
return with F6 (Q6 recommendation: a `SeedFoldRefusedForTest` seam next to the three existing `*ForTest` members,
`FoldPendingGuardTests.cs:393`; Q7: guards stay in the class). Q21 settled (Decision log).

Risks (unverified tool behaviour, each checked by the step that relies on it; the `ExtractMembers` and forwarding-property
risks below apply to the deferred F6/F7 blocks only):
- `ExtractMembers` hardcodes `PersistentWorkspaceManager.Partial.cs`; a second extraction before a rename may overwrite
  the first (unverified) - Steps 17-21 rename after each run; Step 17 dry-runs first.
- Whether `ExtractMembers` can select explicit interface implementations (Step 17 dry run).
- Whether `MoveMember` widens a moved `private` member that callers left behind still use (unverified) - Steps 2-5
  widen with `Declaration(operation: accessibility)` before the move.
- Underscore-named forwarding properties (Step 6) may raise naming warnings; compare with the known-warnings file.
- `CachePendingChangeset`/`TakePendingChangeset` have no production or test caller (text search, 2026-11-30); possibly
  dead interface members: confirmed dead by the owner (Q24), removed in Step 7.
- Line numbers quoted in the steps shift once the warm-up plan lands and as earlier steps land; every step names members.
- The warm-up plan's manager step is committed (`b38f0afd`); the run starts at or after it. The warm-up plan's remaining steps do not
  touch the manager.
- Q24 removes two interface members and Q23 changes one return type (public API); the Step 1 baseline is updated inside Steps 7 and 10a.
  `docs/known-services-namespace-users.txt:20` lists `PersistentWorkspaceManager.cs` (enforced by `LayeringRatchetTests`): a new file that uses
  `Services.Core.Hints` needs a line there; no run step needs that using.
- Not checked: `TestPlacementRatchetTests` rules for the new test files, whether `MoveMember` widens private members itself, whether
  `Member remove` handles the nested record, the `ReplaceSnippet` batch limit for Step 16, DTO-catalog or doc-freshness tests that list `Common` types.

Implementer defaults (no longer open; stated in the steps):
- Q14 Step 1 adds an in-process public-API snapshot test (members and `GetInterfaceMap` for all 20 interfaces, inline baseline) that is green before any move.
- Q15 `RegisterOwnWrites` stays on the manager as a short orchestrator over two classes (`ExternalChangeTracker`, `FileHashBaseline`).
- Q16 Helpers go in `RoslynSentinel.Common/Workspace/`, namespace stays `RoslynSentinel.Common`, all `internal`.
- Q17 The delegation partial is `PersistentWorkspaceManager.Delegation.cs` (precedent `Libgit2GitReader.<Part>.cs`).
- Q18 Comments move with their fields; only duplicated history is trimmed; doc pointers stay.
- Q19 Run mode Batched; baseline pinned at the starting HEAD hash; 0 failing tests; each slice ends with `Build` 0 errors plus the affected fixtures.
- Q20 The two identical FoldOnRead lock sites share one helper; the debounce and chokepoint sites keep their own busy handling and share nothing with the helper.

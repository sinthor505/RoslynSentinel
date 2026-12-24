# Plan: move drift tracking, status reporting and solution-candidate finding off PersistentWorkspaceManager

**Status:** IMPLEMENTED 2026-12-24. Steps 1-8 done (d05bc0c63, e698112d3, e682e9f84, c62c42417, c34719103, 552e5e259, fa81e2289, b63786f16); PWM is 525 lines.

**Part of:** [proposal_pwm_composition_facade](../../proposals/proposal_pwm_composition_facade.md), the first plan after P7.

## Problem

`PersistentWorkspaceManager` (PWM) still does work that is not "hold, load, read and write the solution": drift
tracking (including the watcher accept logic), status reporting and finding candidate solutions. See the proposal,
"P7" row in its Progress table, and plans/closed/plan_pwm_p7_write_chokepoint_pipeline.md (Decision Q16).

Two kinds of interface sit on PWM and were not told apart in earlier documents and discussions:

- **View:** narrows what a caller sees of the workspace itself. PWM is meant to implement it; removing one moves no
  code. `IWorkspaceManager`, `ISolutionProvider`, `IWorkspaceReader`, `IWorkspaceMutator` (and their base
  `IEolResolver`).
- **Extra responsibility:** work outside the workspace proper that happens to live in PWM.
  `IWorkspaceHealthReporter` (drift members and status members) and `ISolutionCandidateSource`.

## Original intent

- **Goal:** PWM is responsible for holding, loading, reading and writing the solution. Drift tracking (with the
  watcher accept logic), status reporting and candidate-solution finding move to their own objects.
  `IWorkspaceManager` stops inheriting the health interface and exposes the new objects as accessors. Also: each
  workspace interface and PWM carry a comment saying whether an interface is a view, so later plans stop counting
  views as responsibilities PWM implements.
- **Non-goals:** other changes to the views; removing or merging `IWorkspaceMutator`; `LoadSolutionAsync` and other
  one-line forwarders of view members; rebuilding `FakeWorkspaceManager` as the real hub (own plan, it changes here
  only as far as needed to compile and pass); lock-free reads; retiring `_internalChanges`; namespace moves
  (plan_common_phase6c_hub_families_move.md).
- **Hard requirements:** drift, load-error, status and candidate-solution behaviour is unchanged; every step builds
  with 0 errors and passes tests.
- **Aims:** PWM shrinks toward the 300-500 line end state (re-estimate in this design; not a gate). Interface counts
  and line counts are side effects, not goals.
- **Why:** these are the last separate responsibilities in PWM, and counting views as responsibilities keeps
  misleading designs.
- **Parent target state:** PWM is a facade holding the kernel and role objects and implementing the 4 views as
  forwarders ([proposal](../../proposals/proposal_pwm_composition_facade.md), "End state").

## Decision

- 2026-12-23 (intake, owner): the goal above, stated by responsibility, not by interface or line count. Why: "PWM
  implements X interfaces" mixed views with extra work.
- 2026-12-23 (intake, owner): the watcher accept logic moves with drift. Why: it writes the drift list the drift
  members read and clear.
- 2026-12-23 (intake, owner): views stay as they are apart from `IWorkspaceManager` dropping the health inheritance;
  `LoadSolutionAsync` stays; merging `IWorkspaceMutator` is out. Why: view questions move no work.
- 2026-12-23 (intake, owner): comments on each workspace interface and on PWM mark views. Why: stop the repeated
  mislabelling.
- 2026-12-23 Q3 (decided, report): delete `GetDiagnostics` from the interface, PWM and the fakes. Why: `[Obsolete]`,
  no caller in production or tests.
- 2026-12-23 Q4 (investigation): the candidate source becomes a small internal class in
  `RoslynSentinel.Engines.Core.Workspace` over the static `SolutionCandidateFinder`, given the loader's last
  requested path and `BaseRepoDirectory`; reached through an accessor like the other roles.
- 2026-12-23 Q5 (decided, report): this plan goes before the test-double plan; no required order with
  plan_common_phase6c_hub_families_move.md (whichever lands second re-keys the PWM API snapshot). Why: the double can
  then use real role objects.
- 2026-12-23 (decided, report): test call sites move to the role accessors; PWM keeps no forwarders for the moved
  members. Why: forwarders would leave the responsibility visible on PWM.

- 2026-12-23 Q1 and Q2 (owner): two objects. A drift object (the drift members plus the watcher accept logic) and a
  status object (`GetWorkspaceStatus`, `GetHealthComponents`, `GetWorkspaceLoadErrors`) replace
  `IWorkspaceHealthReporter`. Why: they share no state.
- 2026-12-23 Q6 (owner): views carry a comment and a `[WorkspaceView]` attribute, and a test asserts that every
  interface PWM declares, apart from `IDisposable`, has it. Why: the rule then holds without anyone reading comments.
- 2026-12-23 (implementer default): names are `IWorkspaceDrift` (accessor `Drift`) and `IWorkspaceStatusReporter`
  (accessor `Status`); the candidate source accessor is `Candidates`.
- 2026-12-23 Q7 (probe): test call sites are rewritten with `RetargetForwarderCallers` (registered, off by default).
  Per member: a PWM forwarder through a field (`=> _status.X()`), a dry run without fixups to list the sites, then
  `callSiteFixups` with `"<file>:*": "<receiver>.Status"` (or `.Drift`) and `removeForwarders`. Evidence, dry runs on
  `GetWorkspaceLoadErrors`: without fixups 0 rewritten, 6 listed (`NoCandidateIntroducible`); with fixups all 6
  receivers in 5 files rewritten, refused only because the stand-in accessor `LoadTracking` lacks the member.
  Not probed: `removeForwarders` on a member an interface still requires, so the interface base goes first. The about 14
  production sites are edited by hand (their injected type changes).
- 2026-12-23 (estimate, reported): PWM is 746 lines; this plan leaves it at about 500 to 550 (from the moved member
  ranges). Reaching the 300-500 end state is left to later plans; the line count is not a gate.

- 2026-12-23 Readiness (plan-design): independent review clean at e9e20a161 (two rounds).
- 2026-12-24 (owner, run start): run Batched, owner away. Staleness check at 712123da8: no production C# changed since
  e9e20a161, all anchors match.

## Current design

- **Built:** `manager.Drift` and `manager.Status` objects in `RoslynSentinel.Engines.Core.Workspace`, their interfaces
  and `WorkspaceViewAttribute` in `RoslynSentinel.Common.WorkspaceManagement`; a small candidate-source class.
- **Removed:** `IWorkspaceHealthReporter`, `GetDiagnostics`, `QueueExternalChangeNoArm`.
- **Left as is:** the views, `LoadSolutionAsync`, `DriftList` (shared with `SolutionLoader`).
- **Order notes for phase 7:** the view attribute and comments go on the views early (text-neutral); the test lands
  after `ISolutionCandidateSource` and the health interface have left PWM. The test also covers inherited
  `IEolResolver`.

## Design review (phase 5, 2026-12-23)

Items 1, 2, 3, 6, 7, 14, 15 pass. Item 4 passes with a reason: the new interfaces replace one already in
`Common.WorkspaceManagement` and Services must see them; logic lives in `Engines.Core.Workspace`. Item 5: the next
drift change touches one object; the about 73 test call sites have a probed tool route (Decision Q7). Item 7: the
simplest version is one `Health` object behind the old interface with the candidate source left on PWM; no change
elsewhere makes it enough, because drift and status share no state (Q1, Q2) and candidate finding is not workspace
work. Items 8-11: see Tests. Item 12: no contract skeleton or stub sweep, the steps are sequential and move existing
code. Item 13: no new envelope key (no wire change).

## Tests (phase 6, 2026-12-23)

| # | Test (project) | Layer | Behaviour | Fixture and asserts | Pass when | When |
| --- | --- | --- | --- | --- | --- | --- |
| T1 | `WorkspaceWatcherFoldTests.ContentDrift_ExternalEdit_ListsOnlyTheEditedFile` (Tests.Common) | integration | content drift, untested on the real manager today | existing on-disk fixture; edit one tracked file | the result is exactly that path | step 1 |
| T2 | `WorkspaceWatcherFoldTests.ManagerCandidates_SearchItsBaseRepoDirectory` (Tests.Common) | integration | manager wiring of the finder | temp dir with one `.slnx` as `BaseRepoDirectory` | `SearchDirectory` is that dir, `Paths` holds that file | step 1 |
| T3 | `PersistentWorkspaceRegistrationTests.DriftStatusAndCandidates_ResolveToTheManagersObjects` (Tests.Server) | DI composition | `GetService` sites fail silently if unregistered | existing container | each new interface resolves to the accessor's instance | step 5 (drift, status), step 8 (candidates) |
| T4 | `WorkspaceViewRatchetTests.EveryManagerInterfaceExceptIDisposable_IsMarkedAsView` (Tests.Ratchets) | ratchet | views stay marked, extra work does not come back as an interface | reflection over `typeof(PersistentWorkspaceManager).GetInterfaces()` | no interface but `IDisposable` lacks `[WorkspaceView]` | step 8 |

T1 and T2 use a real on-disk manager because the behaviour is the manager's own wiring (file hashes on disk,
`BaseRepoDirectory`), which `FakeWorkspaceManager` does not have. Both sit in `WorkspaceWatcherFoldTests` because
`RealWorkspaceManagerRatchetTests` already allows that file and its list may only shrink.

Changed existing tests: `PersistentWorkspaceManagerApiSnapshotTests` (surface, maps, interface count 8 to 6);
`SolutionNotLoadedHintRendererTests.WorkspaceManager_IsRegisteredAsTheCandidateSource` (assert through the container);
`RoleTypes` in the three role-injection fixtures; about 70 receiver-only rewrites; `FakeWorkspaceManager` and
`StubHealth`.

Already covered (unchanged asserts): drift record and read, own writes, clear by path, watcher accept, status, health,
load errors. Not covered and not added: drift cleared on reload (`SolutionLoader` is not changed).

Baseline: 0 failures. Size: about 14 production and 70 test call sites. No tool schema, description or wire change.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager` | exists |
| type | `RoslynSentinel.Common.WorkspaceManagement.IWorkspaceHealthReporter` | exists |
| type | `RoslynSentinel.Common.WorkspaceManagement.ISolutionCandidateSource` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.SolutionCandidateFinder` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.DriftList` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.PendingFoldQueue` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.FileBaseline` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceStatusBuilder` | exists |
| path | `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceDrift.cs` | absent (new) |
| path | `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceStatusReporter.cs` | absent (new) |
| path | `RoslynSentinel.Common/WorkspaceManagement/WorkspaceViewAttribute.cs` | absent (new) |
| path | `RoslynSentinel.Engines.Core.Workspace/WorkspaceDriftTracker.cs` | absent (new) |
| path | `RoslynSentinel.Engines.Core.Workspace/WorkspaceStatusReporter.cs` | absent (new) |
| path | `RoslynSentinel.Engines.Core.Workspace/SolutionCandidateSource.cs` | absent (new) |
| path | `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs` | exists |
| path | `RoslynSentinel.Tests.Common/WorkspaceWatcherFoldTests.cs` | exists |
| path | `RoslynSentinel.Tests.Common/SolutionCandidateFinderTests.cs` | exists |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `WatcherPathFilters.CreateDefaultOptions(), AcceptWatcherEvent,` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`: `(typeof(IEditEffectIndexProvider), m => m.EditAttribution),` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/Response/OutcomeStages.cs`: `GetService<IWorkspaceHealthReporter>()` | 1 match |
| probe | `RetargetForwarderCallers` with `callSiteFixups` | probe record: Decision 2026-12-23 Q7 |

Grounding facts (2026-12-23, explore-tier2):

- No production caller reaches a moved member through the concrete PWM type. Production call sites: about 14
  (`ExternalFileDriftService`, `WorkspaceBuildTestService`, `WorkspaceHealthMiscService`, `ProjectSetupEngine`,
  `OutcomeStages`, `CallToolFailureHandler`, `RenderingResultMarshaller`; the last two need no edit). Test call sites:
  about 73, mostly on the concrete type.
- `OutcomeStages`, `CallToolFailureHandler` and `ServiceRegistrationExtensionsBasic` use `GetService`, so a missed
  registration fails silently. A new role needs an accessor on `IWorkspaceManager`, PWM and `FakeWorkspaceManager`,
  an `AccessorRoleTypes` entry, `RoleHolder` and the role-injection test lists.
- The accept logic writes both the drift list and the pending-fold queue. `SolutionLoader` also clears the drift
  list, so `DriftList` stays a helper shared with the loader.
- No touched production class is over 1500 lines; in `Common` only interfaces and records change.
- Overlap: plan_apply_changes_result_outcome.md also edits `FakeWorkspaceManager`;
  plan_pwm_test_double_real_hub.md depends on the new drift and status classes.

## Execution rules

Run mode: Batched - eight dependent steps; a dispatcher builds and tests between them.

- Strictly sequential, no paired lanes: every step touches `PersistentWorkspaceManager` or what the previous one added.
- Every step ends with `Build` 0 errors; the dispatcher runs the named fixtures and commits. Obsolete warnings added
  by the retarget tool last only until step 8.
- Overlap: plan_apply_changes_result_outcome.md also edits `FakeWorkspaceManager`; rebase on whichever landed first.
  plan_common_phase6c_hub_families_move.md may move the Common files; use current paths.
- Defaults for every step: lower-risk option on a tie; behaviour the step does not specify is a RESCOPE.

| Step | Content | Lane | Effort |
| --- | --- | --- | --- |
| 1 | pin tests T1, T2 | test-writer | S |
| 2 | mark the views | implementer-senior | S |
| 3 | drift object | implementer-senior | M |
| 4 | status and candidate objects | implementer-senior | M |
| 5 | DI and role fixtures | implementer-senior | S |
| 6 | production consumers | implementer-senior | M |
| 7 | test call sites | implementer-senior | M |
| 8 | remove the old surface, register the candidate source | implementer-senior | M |

## Steps

### Step 1 - Pin the two untested behaviours
- Files: `RoslynSentinel.Tests.Common/WorkspaceWatcherFoldTests.cs`
- Depends on: none
- Effect: text-neutral (tests only)
- Change: add T1 and T2 (Tests table) against the current members (`manager.GetContentExternalFileChangesAsync`,
  `manager.GetSolutionCandidates`); steps 7 and 8 move the calls.
- Done when: `Build` 0 errors; both tests and `RealWorkspaceManagerRatchetTests` pass.
- Defaults: a test that fails against current code is reported, not adjusted to pass.
- Effort: S
- Done: d05bc0c63

### Step 2 - Mark the views
- Files: `WorkspaceViewAttribute.cs` (new), `IWorkspaceManager.cs`, `ISolutionProvider.cs`, `IWorkspaceReader.cs`,
  `IWorkspaceMutator.cs` (all `Common/WorkspaceManagement`), `Common/LineEndings/IEolResolver.cs`,
  `PersistentWorkspaceManager.cs`
- Depends on: none
- Effect: text-neutral
- Change: add `[AttributeUsage(AttributeTargets.Interface, Inherited = false)] public sealed class
  WorkspaceViewAttribute : Attribute` in `RoslynSentinel.Common.WorkspaceManagement`; put `[WorkspaceView]` and a
  `<remarks>` line on the five interfaces ("View: narrows what a caller sees of the workspace; adds no work to the
  manager"). On the PWM class doc comment list the views and state that it only holds, loads, reads and writes the
  solution; other work lives in role objects reached through accessors.
- Done when: `Build` 0 errors.
- Defaults: no wording changes to other doc comments.
- Effort: S
- Done: e698112d3

### Step 3 - Drift object
- Files: `IWorkspaceDrift.cs` (new), `WorkspaceDriftTracker.cs` (new), `IWorkspaceManager.cs`,
  `PersistentWorkspaceManager.cs`, `FakeWorkspaceManager.cs`, `SolutionLoader.cs`,
  `PersistentWorkspaceManagerApiSnapshotTests.cs`
- Depends on: 2
- Effect: text-neutral (moved logic, same behaviour)
- Change:
  - `public interface IWorkspaceDrift`: `GetExternalFileChanges()`, both `ClearExternalFileChanges` overloads,
    `RegisterOwnWrites`, `GetContentExternalFileChangesAsync`, with the doc comments from
    `IWorkspaceHealthReporter`.
  - `internal sealed class WorkspaceDriftTracker : IWorkspaceDrift`, constructed with `WorkspaceKernel`,
    `DriftList`, `PendingFoldQueue`, `FileBaseline`, `ILogger`. Move into it the five members, `AcceptWatcherEvent`
    (`internal`), `QueueExternalChange` and `IsTrackedDocumentUnchangedOnDisk` (both private), bodies unchanged except
    `CurrentSolution` becomes `kernel.Solution`.
  - PWM: field `_drift`, constructed before `_fileWatcher`; the watcher takes `_drift.AcceptWatcherEvent`; property
    `public IWorkspaceDrift Drift => _drift;`; the five public members become `=> _drift.X(...)` forwarders (through
    the field, which the retarget tool needs). Delete `QueueExternalChangeNoArm`. Test seams and `TryGetObservedHash`
    stay.
  - `IWorkspaceManager`: add `IWorkspaceDrift Drift { get; }` with a doc comment.
  - `FakeWorkspaceManager`: implement `IWorkspaceDrift`; `Drift => this`.
  - `SolutionLoader`: the comment above `_driftList.Clear()` names a `ClearExternalFileChanges` call that does not
    exist; make it describe the line that is there.
- Done when: `Build` 0 errors; `WorkspaceWatcherFoldTests`, `StaleReadGuardTests`, `CreateFileDeleteFileTests`,
  `PersistentWorkspaceManagerApiSnapshotTests` (surface and map rows for `Drift` added) pass.
- Defaults: no behaviour or log-text change.
- Effort: M
- Done: e682e9f84

### Step 4 - Status and candidate objects
- Files: `IWorkspaceStatusReporter.cs` (new), `WorkspaceStatusReporter.cs` (new), `SolutionCandidateSource.cs` (new),
  `IWorkspaceManager.cs`, `PersistentWorkspaceManager.cs`, `FakeWorkspaceManager.cs`,
  `PersistentWorkspaceManagerApiSnapshotTests.cs`
- Depends on: 3
- Effect: text-neutral
- Change:
  - `public interface IWorkspaceStatusReporter`: `GetWorkspaceStatus()`, `GetHealthComponents()`,
    `GetWorkspaceLoadErrors()`.
  - `internal sealed class WorkspaceStatusReporter`, constructed with `WorkspaceKernel`, `WorkspaceLoadTracker`,
    `SolutionLoader`; bodies moved unchanged (`ProjectCount` = `kernel.Solution?.ProjectIds.Count ?? 0`,
    `SolutionPath` = `kernel.SolutionPath`).
  - `internal sealed class SolutionCandidateSource : ISolutionCandidateSource`, constructed with `SolutionLoader` and
    `Func<string?>` for `BaseRepoDirectory`; body as PWM's `GetSolutionCandidates`.
  - PWM: fields `_status`, `_candidates` (after `_loader`), properties `Status` and `Candidates`, forwarders through
    the fields.
  - `IWorkspaceManager`: `IWorkspaceStatusReporter Status`, `ISolutionCandidateSource Candidates`.
  - Fake: implement `IWorkspaceStatusReporter`, `Status => this`; `Candidates` returns a private nested source
    answering `new SolutionCandidates(null, [])` (never null: DI registers the accessor value eagerly).
- Done when: `Build` 0 errors; `WorkspaceReloadFailureStatusTests`, `SolutionCandidateFinderTests`,
  `WorkspaceWatcherFoldTests`, `PersistentWorkspaceManagerApiSnapshotTests` pass.
- Defaults: no behaviour change.
- Effort: M
- Done: c62c42417

### Step 5 - DI and role fixtures
- Files: `Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`, `RoleHolder`, `RoleInjectionTests.cs`,
  `RoleInjectionAdvancedTests.cs`, `ServerStatusRoleInjectionTests.cs`, `PersistentWorkspaceRegistrationTests.cs`
- Depends on: 4
- Effect: text-neutral
- Change: add `IWorkspaceDrift` and `IWorkspaceStatusReporter` to `AccessorRoleTypes`; update the accessor-role lists
  in the two `AddWorkspaceRoles` doc comments; extend `RoleHolder` and the three `RoleTypes` lists; add T3 (drift and
  status). `ISolutionCandidateSource` stays in `WorkspaceRoleTypes` until step 8: PWM still implements it here, and
  `EveryRoleInterface_ResolvesToManagerSingleton` requires such an interface to resolve to the manager.
- Done when: `Build` 0 errors; the four fixtures pass.
- Defaults: none beyond the general ones.
- Effort: S
- Done: c34719103

### Step 6 - Production consumers
- Files: `ExternalFileDriftService.cs`, `ExternalFileDriftServiceTests.cs`, `WorkspaceHealthMiscService.cs`,
  `WorkspaceBuildTestService.cs`, `ProjectSetupEngine.cs`, `Server.Advanced/Response/OutcomeStages.cs`
- Depends on: 5
- Effect: text-neutral
- Change: `AcknowledgeDrift` takes `IWorkspaceDrift` and its caller passes `_workspaceManager.Drift`; `StubHealth`
  implements `IWorkspaceDrift` (rename `StubDrift`, drop the status members); other calls in `ExternalFileDriftService`,
  `WorkspaceBuildTestService` and `ProjectSetupEngine` go through `.Drift`; `WorkspaceHealthMiscService` through
  `.Status`; `OutcomeStages` asks for `IWorkspaceDrift`.
- Done when: `Build` 0 errors; `Search(mode: references)` on the eight moved PWM members lists no production caller
  outside PWM; `ExternalFileDriftServiceTests`, `ExternalFileDriftMissTests` pass.
- Defaults: a consumer not listed here that the search finds is included in this step.
- Effort: M
- Done: 552e5e259

### Step 7 - Test call sites
- Files: the test files the dry run lists, `PersistentWorkspaceManager.cs` (the tool marks kept forwarders
  `[Obsolete]`)
- Depends on: 6
- Effect: text-neutral
- Change: enable the tool (`McpToolsetControl(names: ["RetargetForwarderCallers"])`). For the drift members, then the
  status members: run it on `PersistentWorkspaceManager` with `memberNames` and `dryRun: true`; build
  `callSiteFixups` from the unresolved list, value `<receiver>.Drift` or `<receiver>.Status` (`"<file>:*"`, or
  `"<file>:<line>"` where a file has two receiver names); apply with `removeForwarders: false`. Calls on
  `FakeWorkspaceManager` or `StubDrift`-typed receivers may stay. Hand-edit T2 to `manager.Candidates`. Disable the
  tool afterwards.
- Done when: `Build` 0 errors; a final dry run lists no unresolved site in a test project except fakes and stubs;
  the test projects holding rewritten files pass their rewritten fixtures.
- Defaults: a site the tool cannot rewrite is edited with `ReplaceSnippet`. Expected: the two sites in
  `UndoChangeConcurrentEditTests` whose receiver is a cast, `((PersistentWorkspaceManager)_workspaceManager)`.
- Effort: M
- Done: fa81e2289. Done-when deviation: the final dry run still lists already-rewritten sites as unresolved (tool defect, fixed in 96aa381a7: the same dry run on fa81e2289 now lists 0 unresolved; [blocker](../../blockers/closed/blocking_error_retargetforwardercallers_reports_retargeted_calls_as_unresolved.md)); a text search of the test projects found no direct call left

### Step 8 - Remove the old surface
- Files: `IWorkspaceHealthReporter.cs` (delete), `IWorkspaceManager.cs`, `PersistentWorkspaceManager.cs`,
  `EngineServiceCollectionExtensionsBasic.cs`, `FakeWorkspaceManager.cs`,
  `PersistentWorkspaceManagerApiSnapshotTests.cs`, `SolutionNotLoadedHintRendererTests.cs`,
  `Tests.Ratchets/WorkspaceViewRatchetTests.cs` (new), `RoleHolder`, `RoleInjectionTests.cs`,
  `RoleInjectionAdvancedTests.cs`, `ServerStatusRoleInjectionTests.cs`, `PersistentWorkspaceRegistrationTests.cs`,
  `reference_architecture_map.md`, `reference_removed_code.md`
- Depends on: 7
- Effect: `GetDiagnostics` and `IWorkspaceHealthReporter` no longer exist; for a fake manager the candidate source
  resolves to its empty source, not null
- Change:
  - Remove the health interface from `IWorkspaceManager` (and "health reporting" from its doc comment), PWM's base
    list, `WorkspaceRoleTypes` and the fake; delete PWM's forwarders (all moved members, `GetDiagnostics`,
    `GetSolutionCandidates`) and `FakeWorkspaceManager.GetDiagnostics`; delete the interface file with `DeleteFile` and
    log it in `reference_removed_code.md`.
  - Remove `ISolutionCandidateSource` from PWM's base list and from `WorkspaceRoleTypes`, add it to
    `AccessorRoleTypes` (and the doc-comment lists), `RoleHolder`, the three `RoleTypes` lists and T3.
  - In `SolutionNotLoadedHintRendererTests.WorkspaceManager_IsRegisteredAsTheCandidateSource` keep
    `FakeWorkspaceManager` (a real manager trips the ratchet) and assert the resolved source is its `Candidates`, not
    the manager itself.
  - Re-key the snapshot (interface count 6). Add T4. Add the three objects to the architecture map's workspace manager
    section.
- Done when: `Build` 0 errors, no warning naming a retargeted member; `PersistentWorkspaceManagerApiSnapshotTests`,
  `PersistentWorkspaceRegistrationTests`, the three role-injection fixtures, `SolutionNotLoadedHintRendererTests`,
  Tests.Server `*HintRenderingTests`, `WorkspaceViewRatchetTests`, `RealWorkspaceManagerRatchetTests`,
  `WorkspaceWatcherFoldTests` pass; record PWM's line count here.
- Defaults: line count is reported, not a gate. A hint test that changes text because of the fake's empty source is a
  RESCOPE.
- Effort: M
- Done: b63786f16. PersistentWorkspaceManager is 525 lines.

## Out of scope

See "Original intent", Non-goals.

## Risks and open decisions

None open.

Implementer default: delete `QueueExternalChangeNoArm` (unused duplicate of `QueueExternalChange`). The watcher
accept logic goes inside the drift object.

Not probed: the retarget tool's apply path (only dry runs). Step 7 applies with `removeForwarders: false`, so no
member an interface requires is removed. Fallback: `ReplaceSnippet` batches.

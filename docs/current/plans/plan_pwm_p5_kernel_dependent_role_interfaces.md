# Plan: Move the five kernel-dependent role interfaces off PersistentWorkspaceManager (PWM P5)

**Status:** IN PROGRESS 2026-12-22. Steps 1-11 done (b1003b919, 46922bcf9, 383790cec, 71a38d48e, 8ff61e2af, 37d751247, e2f48878f, 1517754a4, 2c06ba7ed, 532765d63, 6610adb87, d51d2550c). Thirteen steps move the five role interfaces off PWM onto `LoadTracking` and `EditAttribution`; run with `/implement-plan`.

**Part of:** [PWM composition facade proposal](../proposals/proposal_pwm_composition_facade.md), P5 (kernel-dependent role interfaces).

## Problem
`PersistentWorkspaceManager` still implements `IWorkspaceReloadFailureProvider`, `IBackgroundReloadSource`,
`IEdgeGateLeaseSource`, `IEditAttributionLedgerProvider` and `IEditEffectIndexProvider` next to its four core
interfaces. The proposal's target shape has PWM implement only the workspace API proper and expose every other role
as a named property (`LoadTracking`, `EditAttribution`). Source: proposal P5 paragraph; P2 and P4 are done.

## Original intent
Owner-confirmed 2026-12-21.
- **Goal:** the three reload-state interfaces move to `LoadTracking` (`WorkspaceLoadTracker`, built in P4) and the
  two edit-attribution interfaces move to `EditAttribution`. PWM then implements only `IWorkspaceManager`,
  `ISolutionProvider`, `IWorkspaceReader`, `IWorkspaceMutator`, `IDisposable` and, by the owner's Q3 answer of
  2026-12-21, `IWorkspaceHealthReporter` and `ISolutionCandidateSource` (left for a later phase). Consumers inject the narrow
  interface; `AddPersistentWorkspace()` registers each as a forward to the hub property, as P2 did.
- **Non-goals:** watcher, reload coordinator and loader (P6); write-chokepoint pipeline (P7); lock-free reads
  (parked); retiring `_internalChanges`.
- **Hard requirements:** PWM no longer implements the five interfaces; no consumer casts the PWM instance to them;
  Build 0 errors and the touched test fixtures green; the public-API removal is an owner exception (already adopted
  in the proposal).
- **Aims:** `FakeWorkspaceManager` uses the real role objects where cheap and fakes only disk, timers and OS locks.
- **Parent target state:** PWM is a facade that composes named roles and implements 4 interfaces
  ([proposal](../proposals/proposal_pwm_composition_facade.md), "Target shape").

## Decision
- 2026-12-21 Q1 (owner): option A, two small Common interfaces (`IWorkspaceLoadTracking` extends the three load
  interfaces; `IEditAttributionState` extends the two edit interfaces); `IWorkspaceManager` gains accessors
  `LoadTracking` and `EditAttribution` typed as those; DI forwards each narrow interface to the accessor (the P2
  pattern, `AccessorRoleTypes`); the fake gets all five roles. Why: follows P2 and the end-state test-double model.
- 2026-12-21 Q2 (owner): explicit public-API exception granted: the five interfaces leave `PersistentWorkspaceManager`'s
  type surface. Consumers inject the narrow interface or use `pwm.LoadTracking` / `pwm.EditAttribution`.
- 2026-12-21 Q3 (owner): PWM keeps `IWorkspaceHealthReporter` and `ISolutionCandidateSource` in P5 (outside its
  scope; no grounding done on them). The "4 core interfaces" wording is wrong; after P5 PWM implements the four core
  interfaces, those two, and `IDisposable`. The proposal text is corrected in the finalize step. The owner's confirmed
  Original-intent bullet "implements only the four core interfaces and `IDisposable`" is amended by this answer.
- 2026-12-21 Q11 (owner): option A: a playbook or sweep slice rewrites the ~124 test sites that read PWM role properties
  (`Manager.ReloadFailure` becomes `Manager.LoadTracking.ReloadFailure`, and so on); no property shims stay on PWM.
  Why: bounded cost, matches the target state. (The TOOL-GAP part of this answer is superseded by Q16.)
- 2026-12-21 Q16 (reopens the route of Q11, not its goal): the owner's session "RetargetForwarderCallers property tool gap"
  closed the gap the same day (commits ae45c3b347 refusals name their cause, 608810220c property mode, 9ea1b5c628
  description, goldens and tool tests; servers restarted). `RetargetForwarderCallers` now takes `propertyAccessors`
  (property name to a public accessor path on the old class). Step 9 uses it for the property sites (`ReloadFailure`,
  `Lease`, `EditEffects`, `EditAttributions`, about 120 sites) and keeps hand edits only for `HasUnfoldedFiles` (the accessor
  `LoadTrackerForTest` is internal, the tool needs a public one), casts, type tests and the tool's `Unresolved` rows. The
  TOOL-GAP TODO entry and the "property-aware mode" out-of-scope line are dropped. Why: the same target state with a
  compiler-aware route and one dryRun instead of hand-edited batches; the owner's other session built the tool for this purpose.
  Probe record 3 (2026-12-21, live server after restart): `RetargetForwarderCallers` dryRun on
  `PersistentWorkspaceManager`, `memberNames: ["ReloadFailure","HasUnfoldedFiles","Lease","EditEffects","EditAttributions"]`
  with `propertyAccessors` `LoadTracking` / `LoadTrackerForTest` / `LoadTracking` / `EditAttribution` / `EditAttribution`:
  the tool planned the intended rewrites (`Manager.LoadTracking.ReloadFailure`, ...) across Tests, Tests.Server and
  others and refused to apply only because compile validation found CS1061 (57 sites, `LoadTracking` does not exist on
  `PersistentWorkspaceManager` yet). The tool treats a property as a forwarder only when it has no initializer and its body
  is `_field.SameName` (read from `ForwarderShapeReader`), so at HEAD this probe exercised only `ReloadFailure` (and
  `HasUnfoldedFiles`); `Lease`, `EditEffects` and `EditAttributions` still have initializers and become forwarders in
  Step 4. So the route works for `ReloadFailure` once Step 4 adds the accessors, and the first Step 9a dryRun is the real
  check for the other three; this is the first live use of the new mode, and Step 9 reports any defect to that session. The `LoadTrackerForTest` mapping was not evaluated by the dryRun
  (output truncated), so `HasUnfoldedFiles` stays a hand edit.
- 2026-12-21 Q6-Q10 (implementer defaults, owner raised no objection): Q6 the tracker owns the lease and implements the
  three load interfaces; Q7 `EditAttribution` is a state holder named `EditAttributionState` (the proposal's
  `EditAttributionGuard` name is dropped: it holds no guard logic until P7), the four guard methods stay in PWM with
  `// TODO: P7`; Q8 PWM forwarders are removed, new members land beside the old ones first, and
  `SetTestEditAttributionLedger` stays on PWM and forwards; Q9 `FakeWorkspaceManager` builds a real tracker and state
  object and keeps a convenience `ReloadFailure { get; set; }` that writes through (the 11 fake-set uses stay as they
  are); Q10 `EditEffects.Clear()` in `LoadSolutionAsync` and `SeedEditEffectsInBackground` stay in PWM and call through
  `EditAttribution`, with `// TODO: P6`.
- 2026-12-21 Q4 (investigation, explore-tier1): `WorkspaceLoadTracker` stays `internal sealed`. Making it public needs the
  `WorkspaceKernel` ctor parameter hidden and every interface member public, and a public PWM property breaks
  `PersistentWorkspaceManagerApiSnapshotTests` (`ExpectedSurface`, `ExpectedInterfaceCount = 13`). With Q1 = A the PWM
  property is typed by a Common interface (like `IScopedOperationLedger OperationLedger`), and tests use an internal
  concrete accessor (friends: Tests, Tests.Engines.Basic, Tests.Tools.Basic, Tests.Services.Basic, Tests.Common,
  Tests.Server; Engines.Basic is not a friend). Depends on Q1 = A.
- 2026-12-21 Q5 (tool probe, `RetargetForwarderCallers` dryRun on `PersistentWorkspaceManager`, members
  `RecordReloadFailure`, `ClearReloadFailure`, `ReloadFailure`, `HasUnfoldedFiles`): the tool resolves the forwarder target
  (`WorkspaceLoadTracker`) and handles METHOD forwarders, but lists the 4 test sites per receiver as
  `NoCandidateIntroducible` until `callSiteFixups` supplies the receiver text (key `FilePath:*`, value e.g.
  `Manager.LoadTracker`); the 13 in-class sites are `InsideOldClass` (hand edit). PROPERTY forwarders (`ReloadFailure`,
  `HasUnfoldedFiles`) are refused outright. `SemanticFindReplace` is static-factory only. So the ~124 property sites
  (57 + 38 + 14 + 15) had no tool at that time (superseded by Q16). The tool is not on by default; enable with `McpToolsetControl`.

- 2026-12-21 Probe record 2 (`RetargetForwarderCallers` dryRun with `callSiteFixups`, members `RecordReloadFailure`,
  `ClearReloadFailure`, fixups `RoslynSentinel.Tests/WorkspaceReloadFailureTests.cs:*` and
  `RoslynSentinel.Tests/WorkspaceStaleRefusalTests.cs:*` = `Manager.LoadTrackerForTest`): 13 test sites retargeted
  (`Manager` becomes `Manager.LoadTrackerForTest`), validated, no new errors. A fixup keyed
  `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs:*` = `_loadTracker` did NOT apply: the 13
  in-class sites stay `InsideOldClass` (hand edit, Step 8). The tool adds `[Obsolete]` to a forwarder that keeps callers,
  so Step 8 (in-class sites) runs before the Step 9 retarget call.
- 2026-12-21 Q9 refinement: the 11 fake-set `ReloadFailure` assignments hand the tracker an exact
  `WorkspaceReloadFailure` value (goldens), which `RecordReloadFailure` cannot reproduce (it builds the value from a kind,
  a message and an exception). The tracker therefore gets `internal void SetReloadFailureForTest(WorkspaceReloadFailure?)`
  and the fake's `ReloadFailure { get; set; }` writes through it.
- 2026-12-21 Q12 (implementer default): the five role types resolve through `AccessorRoleTypes` (`m.LoadTracking`,
  `m.EditAttribution`) and leave `WorkspaceRoleTypes`; tests that need `RecordReloadFailure`, `ClearReloadFailure` or
  `HasUnfoldedFiles` (not on the narrow interfaces) use the existing internal `PersistentWorkspaceManager.LoadTrackerForTest`.
- 2026-12-21 Q13 (implementer default): no `[Obsolete]` is added by hand; the old PWM members keep forwarding (to the new
  objects) from Step 4 until Step 11 removes them. The sweep runs in three per-project slices, each within sweep tier S2.
- 2026-12-21 Q14 (review finding, implementer default): tests and the fake pass a manager straight to parameters typed as
  one of the five interfaces (`reloadFailureProvider: _manager`, `editEffectIndexProvider: _workspaceManager`, about 26
  sites in about 16 files, among them six `McpServerStatus*Tests`). No `Search` pattern lists them; the compiler does.
  So the interface declarations leave PWM and the fake in one step (Step 10) that builds, lists every implicit
  conversion error (CS1503, CS1929, CS0266) and fixes each by adding `.LoadTracking` or `.EditAttribution`. The fake keeps
  `IWorkspaceReloadFailureProvider` until then.
- 2026-12-21 Q15 (review finding, accepted): fake-based containers (for example `TestEngines.CreateProvider`) used to
  resolve four of the five roles to null and now resolve real roles. That is the intended end state (a double holds
  real roles). The Step 5/6 gate adds the fake-container suites that exercise the changed consumers.
- 2026-12-21 Readiness (plan-design): independent review clean at c389c9bcb (three rounds: round 1 two blocking findings,
  round 2 five should-fix findings, round 3 "Reviewer: clean"; the anchors script passes, 27 MATCH, 2 SKIP probe rows covered
  by probe records in this log). Final direction check: no drift from the original intent; two accepted differences from the
  parent proposal are recorded above (Q3: PWM keeps two more interfaces than "4 core"; Q7: `EditAttributionState` instead of
  `EditAttributionGuard`), and the proposal is updated in Step 13.
- 2026-12-21 Readiness (plan-design), re-check after Q16: independent delta review of the Step 9 rewrite clean at 9ea1b5c62
  (two JUDGE findings fixed: `Unresolved` handling per reason, probe record 3 scope; nits fixed).
- 2026-12-21 Tests: see the test table. No eval, no baseline run: the change is a move, the regression suites are the
  baseline (green at HEAD before Step 1, per the run conventions).

## Anchors
| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Common.WorkspaceManagement.IWorkspaceReloadFailureProvider` | exists |
| type | `RoslynSentinel.Common.WorkspaceManagement.IBackgroundReloadSource` | exists |
| type | `RoslynSentinel.Common.WorkspaceManagement.IEdgeGateLeaseSource` | exists |
| type | `RoslynSentinel.Common.OperationLedger.IEditAttributionLedgerProvider` | exists |
| type | `RoslynSentinel.Common.OperationLedger.IEditEffectIndexProvider` | exists |
| type | `RoslynSentinel.Common.WorkspaceManagement.IWorkspaceManager` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceLoadTracker` | exists; internal |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceKernel` | exists; internal |
| type | `RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager` | exists |
| type | `RoslynSentinel.Tests.Fakes.FakeWorkspaceManager` | exists |
| path | `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceLoadTracking.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Common/OperationLedger/IEditAttributionState.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/EditAttributionState.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/EditAttributionStateTests.cs` | absent (new); not git-ignored |
| symbol | `P:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.BackgroundReloadInProgress` | exists; public |
| tool | `RetargetForwarderCallers.callSiteFixups` | parameter exists; not on the default toolset (enable with McpToolsetControl) |
| tool | `RetargetForwarderCallers.dryRun` | parameter exists |
| probe | `RetargetForwarderCallers` on method forwarders with `callSiteFixups` | probe record 2: Decision 2026-12-21 |
| probe | `RetargetForwarderCallers` on property forwarders with `propertyAccessors` | probe record 3: Decision 2026-12-21 Q16 |
| tool | `RetargetForwarderCallers.propertyAccessors` | parameter exists; not on the default toolset |
| refs | `P:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.BackgroundReloadInProgress` | 0 |
| number | `(Get-Content RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs).Count` | <= 3200 |
| slice | Step 1: 2 files, 2 edits | within tier D1 |
| slice | Step 2: 2 files, 6 edits | within tier D1 |
| slice | Step 3: 2 files, 6 edits | within tier D1 |
| slice | Step 5: 3 files, 10 edits | within tier D1 |
| slice | Step 7: 2 files, 2 edits | within tier D1 |
| slice | Step 9a: 20 files, 133 call sites, 5 projects, 2 operations | within tier S3 |
| slice | Step 9b: 8 files, 14 call sites, 3 projects, 1 operations | within tier S2 |
| slice | Step 9c: 4 files, 30 call sites, 1 projects, 1 operations | within tier S1 |

## Execution rules
Run mode: Batched. Thirteen steps (three sweep slices and four implementer-senior slices) across about 60 files in six
projects; an orchestrator per batch keeps the tracker compaction-proof.

- Build gate: `Build` 0 errors after every step; compare warnings with `docs/known-build-warnings.*.txt` (the
  `[Obsolete]` the retarget tool adds in Step 9 is removed with the forwarder in Step 11, so no CS0618 may remain after it).
- One `Build` or `RunTest` at a time. Tests run per the filters named in each step; no solution-wide run.
- Overlap: the "PWM composition facade proposal" peer session holds the proposal's uncommitted edit; Step 13 edits that
  file and first asks that peer to `COMMIT` or `RELEASE` it. No `.cs` file is dirty and no plan IN PROGRESS touches PWM or
  these interfaces (checked 2026-12-21). Baseline pin: HEAD `a286ef2e9` or later, tree clean for `.cs`.
- Steps 5 and 6 are one commit: the DI switch makes the injection tests of Step 6 fail until they are updated.
- Property and method call sites are rewritten by `RetargetForwarderCallers` (property mode with `propertyAccessors`,
  probe record 3 and Decision Q16; method mode with `callSiteFixups`, probe record 2); `HasUnfoldedFiles`, casts, type tests
  and the tool's `Unresolved` rows are exact-match `ReplaceSnippet` batches. Inventories are generated at run time with
  `Search(mode: references)`; the site counts in this plan are from 2026-12-21 and are sizing, not truth.

Sizing (`.claude/implementer-tiers.json`: depth tier D1 = 3 files, 15 edits; sweep tier up to S3):

| Step | Files | Edits or call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 2 (new) | 2 | 1 | D1 | implementer |
| 2 | 2 (1 new) | 6 | 1 | D1 | implementer |
| 3 | 2 (1 new) | 6 | 1 | D1 | test-writer |
| 4 | 4 | about 20 | 4 | over D1 | implementer-senior |
| 5 | 3 | 10 | 3 | D1 | implementer |
| 6 | 3 or 4 (shared helper) | 7 | 3 to 4 | D1 or over | test-writer; implementer-senior if the shared helper makes 4 files |
| 7 | 2 | 2 | 2 | D1 | implementer |
| 8 | 1 | about 25 | 1 | over D1 | implementer-senior |
| 9a | about 20 (tool) | 133 | 5 | S3 | implementer-sweep (two `RetargetForwarderCallers` operations) |
| 9b | 8 | 14 | 3 | S2 | implementer-sweep |
| 9c | 4 | 30 | 1 | S1 | implementer-sweep |
| 10 | 3 plus about 16 compiler-listed test files | about 26 sites plus 6 declaration edits | 5 | over D1 | implementer-senior |
| 11 | 2 | about 15 | 2 | D1 | implementer |
| 12 | 0 | gates | n/a | n/a | dispatcher |
| 13 | docs, 2 `.cs` comments | 6 | n/a | direct | main session |

## Test table

| Test (class.method) | Layer | Behaviour | Fixture | Asserts / pass criterion |
| --- | --- | --- | --- | --- |
| `WorkspaceLoadTrackerTests.Tracker_AsLoadTrackingInterface_ExposesLeaseReloadFailureAndBackgroundReload` (Tests.Common, new) | engine | The tracker implements the three load interfaces | `NewKernel()`, no PWM | `Lease` is non-null and the same instance on two reads; `ReloadFailure` null, then equal to the recorded failure's `Kind`; `BackgroundReloadInProgress` true inside `RunTrackedBackgroundReload` body (a `TaskCompletionSource` holds it), false after |
| `WorkspaceLoadTrackerTests.SetReloadFailureForTest_RoundTripsAndNullClears` (Tests.Common, new) | engine | The Q9 seam stores an exact value | `NewKernel()` | `ReloadFailure` is the same instance after set; null clears it |
| `EditAttributionStateTests.SetLedger_ReplacesLedgerSeenThroughInterface` (Tests.Common, new) | engine | The state holder swaps the ledger and keeps one index | none | `((IEditAttributionLedgerProvider)state).EditAttributions` is the new ledger after `SetLedger`; `EditEffects` is the same instance before and after |
| `PersistentWorkspaceRegistrationTests.LoadAndEditRoles_ResolveToLoadTrackingAndEditAttribution` (Tests.Server, new; the existing `FiveRoles_ResolveToTheManagersAccessorObjects` is the P2 five and stays) | server (DI) | Each of the five roles resolves to the hub property, not to PWM | `AddWorkspaceRoles` container over a PWM | the three load roles `SameAs(manager.LoadTracking)`; the two edit roles `SameAs(manager.EditAttribution)` |
| `PersistentWorkspaceRegistrationTests.LoadAndEditRoles_ResolveNonNullForFake` (Tests.Server, replaces the two `RolesTheFakeLacks` tests) | server (DI) | The fake now carries all five roles | `FakeWorkspaceManager` | each of the five resolves non-null and `SameAs(fake.LoadTracking)` or `SameAs(fake.EditAttribution)` |
| `PersistentWorkspaceManagerApiSnapshotTests.PublicSurface_MatchesBaseline` and `.InterfaceMaps_MatchBaseline` (existing, edited in Steps 4, 10 and 11) | engine (surface) | Step 4 adds the `LoadTracking` and `EditAttribution` rows; Step 10 takes 13 interfaces to 8 and removes the five interface maps; Step 11 removes the five property rows | reflection | the expected baseline arrays; `ExpectedInterfaceCount = 8` after Step 10 |
| `ServerStatusRoleInjectionTests`, `RoleInjectionTests`, `RoleInjectionAdvancedTests` (existing, edited) | server / tool | Role fields of consumers hold the accessor objects | production container | `SameAs(manager.LoadTracking)` or `SameAs(manager.EditAttribution)` for the five role types (the `RoleTypes` lists hold only these five) |
| Existing suites, receivers rewritten only: `WorkspaceReloadFailureTests`, `WorkspaceDebounceReloadTests`, `EdgeGateLeaseTests`, `EditEffect*Tests`, `EditAttribution*Tests`, `UndoChangeConcurrentEditTests` and the 11 fake-set `ReloadFailure` tests | various | Behaviour unchanged | as today | unchanged assertions pass |
| Cast guard (Steps 10 and 12, a `Search` regex, not a test) | n/a | No `as`, `is`, `is not`, explicit cast, `IsInstanceOfType` or `typeof(I...)` use of the five interfaces remains unexplained | n/a | 0 unexplained matches (`GetService<I...>`, the role tables and test doubles that declare the interface are listed as legitimate) |

Justification for the heavy fixtures: none are added. `AddWorkspaceRoles` over a PWM is the existing P2 registration
fixture. Item 11: no text asserts; every row asserts an instance, a count or an enum.

## Steps

Contract note: Step 1 lands the two interfaces; Steps 2 and 4 are small real bodies, so no `NotImplementedException`
stubs are used and Step 12 only confirms none exist.

### Step 1 - The two role-group interfaces (Common)
- Files: `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceLoadTracking.cs` (new), `RoslynSentinel.Common/OperationLedger/IEditAttributionState.cs` (new)
- Depends on: none
- Effect: text-neutral (two interfaces with no members of their own and no users yet)
- Change: `public interface IWorkspaceLoadTracking : IWorkspaceReloadFailureProvider, IBackgroundReloadSource, IEdgeGateLeaseSource { }` in namespace `RoslynSentinel.Common.WorkspaceManagement`, and `public interface IEditAttributionState : IEditAttributionLedgerProvider, IEditEffectIndexProvider { }` in namespace `RoslynSentinel.Common.OperationLedger`. Each carries a summary naming the object that implements it (`WorkspaceLoadTracker`, `EditAttributionState`) and that the hub property is the single route. Create both with `CreateFile`. Placement (checklist item 4): `Common` is the only project every consumer and `IWorkspaceManager` can see; the files sit beside the five interfaces they combine, in the namespaces they already use, and the five are marked HUB-deferred in `reference_common_family_map.md`, so no rehome is implied.
- Done when: `Build` 0 errors.
- Defaults: namespaces match the five existing interfaces (verified); no new members; a doubt about the namespace is a RESCOPE.
- Effort: S. Lane: implementer.
- Done: b1003b919

### Step 2 - Tracker and state holder implement the interfaces
- Files: `RoslynSentinel.Engines.Core.Workspace/WorkspaceLoadTracker.cs`, `RoslynSentinel.Engines.Core.Workspace/EditAttributionState.cs` (new)
- Depends on: Step 1
- Effect: text-neutral (new members; the old PWM members still own their state until Step 4)
- Change: (a) `WorkspaceLoadTracker` declares `: IWorkspaceLoadTracking`; its `ReloadFailure` and `BackgroundReloadInProgress` properties become `public` (the class stays `internal sealed`, no surface change); add `public EdgeGateLease Lease { get; } = new();` and `internal void SetReloadFailureForTest(WorkspaceReloadFailure? failure)` that stores the value under the tracker's existing reload-failure lock. (b) New `internal sealed class EditAttributionState : IEditAttributionState` with `public EditAttributionLedger EditAttributions { get; private set; } = new();`, `public EditEffectIndex EditEffects { get; } = new();` and `internal void SetLedger(EditAttributionLedger ledger)` (the body assigns the property; mirrors `SetTestEditAttributionLedger`). `EditAttributionState` holds no guard logic; its summary says the guard methods stay in PWM until P7.
- Done when: `Build` 0 errors; `Search(mode: references)` on `EditAttributionState` finds the declaration only (no users yet).
- Defaults: members public on the internal types, explicit interface implementation is not used; `SetReloadFailureForTest` takes the same lock `RecordReloadFailure` uses (read the tracker first; a design doubt is a RESCOPE).
- Effort: S. Lane: implementer.
- Done: 46922bcf9

### Step 3 - Tests for the tracker interface and the state holder
- Files: `RoslynSentinel.Tests.Common/WorkspaceLoadTrackerTests.cs`, `RoslynSentinel.Tests.Common/EditAttributionStateTests.cs` (new)
- Depends on: Step 2. Pairs with: Step 4 (disjoint files; the dispatcher builds once).
- Effect: text-neutral
- Change: the three tests in the first three test-table rows (NUnit 5; await async asserts; the tracker through `((IWorkspaceLoadTracking)tracker)`; kernel through the existing `NewKernel()` helper).
- Done when: `Build` 0 errors; `RunTest` filter `FullyQualifiedName~WorkspaceLoadTrackerTests|FullyQualifiedName~EditAttributionStateTests` passes.
- Defaults: assert structured values (instances, a bool, the failure's `Kind`), never text.
- Effort: S. Lane: test-writer.
- Done: 383790cec (plan-vs-code note: `WorkspaceReloadFailure` has no `Kind`; the test asserts `Trigger`, a `WorkspaceReloadTriggerKind`)

### Step 4 - Accessors on `IWorkspaceManager`, PWM and the fake
- Files: `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceManager.cs`, `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`, `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`, `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`
- Depends on: Steps 1 and 2. Pairs with: Step 3.
- Effect: text-neutral (the accessors are new; every old member keeps working)
- Change: (a) `IWorkspaceManager` gains `IWorkspaceLoadTracking LoadTracking { get; }` and `IEditAttributionState EditAttribution { get; }` beside the P2 accessors, with summaries. (b) PWM adds `private readonly EditAttributionState _editAttribution = new();`, `public IWorkspaceLoadTracking LoadTracking => _loadTracker;`, `public IEditAttributionState EditAttribution => _editAttribution;`; its old members now forward to the new objects and keep their types: `Lease => _loadTracker.Lease;` (replace the `{ get; } = new()`), `EditAttributions => _editAttribution.EditAttributions;` (drop the private setter), `EditEffects => _editAttribution.EditEffects;`, `SetTestEditAttributionLedger` calls `_editAttribution.SetLedger(ledger)`. The `ReloadFailure` and `BackgroundReloadInProgress` forwarders already read the tracker and stay. (c) The fake adds a private `WorkspaceLoadTracker` over `new WorkspaceKernel(NullLogger<WorkspaceKernel>.Instance)` and an `EditAttributionState`, implements the two accessors (`LoadTracking => _loadTracker`, `EditAttribution => _editAttribution`), disposes the kernel in its existing `Dispose`, and changes `ReloadFailure { get; set; }` to `get => _loadTracker.ReloadFailure; set => _loadTracker.SetReloadFailureForTest(value);`. The fake still declares `IWorkspaceReloadFailureProvider` until Step 10. (d) `PersistentWorkspaceManagerApiSnapshotTests`: add the property rows `LoadTracking` and `EditAttribution` to `ExpectedSurface` and the `IWorkspaceManager` accessor rows to `ExpectedInterfaceMaps`, copying how `Breakers` and `OperationLedger` are listed, so the surface test stays green from this step on.
- Done when: `Build` 0 errors (all three projects and every test project compile); `Search(mode: references)` on `IWorkspaceManager` implementers shows exactly PWM and the fake; `RunTest` filter `FullyQualifiedName~PersistentWorkspaceManagerApiSnapshotTests` passes.
- Defaults: the PWM property forwarders `ReloadFailure`, `Lease`, `EditEffects` and `EditAttributions` stay plain single-expression forwards of the form `=> _field.SameName` (no logic, same member name): Step 9's `RetargetForwarderCallers` property mode refuses anything else; the fake follows the pattern of `Breakers` and `OperationLedger`; if the fake has no `Dispose`, make it `IDisposable`-safe by disposing the kernel in the existing one or a RESCOPE if none exists (it implements `IDisposable` today).
- Effort: M. Lane: implementer-senior (about 20 edits in 4 files, over D1).
- Done: 71a38d48e

### Step 5 - DI resolves the five roles through the accessors
- Files: `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`, `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`, `RoslynSentinel.Tests.Server/PersistentWorkspaceRegistrationTests.cs`
- Depends on: Step 4. Commit together with Step 6.
- Effect: behaviour-changing for resolution only: the five role types now resolve to `manager.LoadTracking` or `manager.EditAttribution`, not to the manager (production data is the same objects the manager forwards to).
- Change: (a) In `EngineServiceCollectionExtensionsBasic`, remove the five role types from `WorkspaceRoleTypes` and add to `AccessorRoleTypes`: `(typeof(IWorkspaceReloadFailureProvider), m => m.LoadTracking)`, `(typeof(IBackgroundReloadSource), m => m.LoadTracking)`, `(typeof(IEdgeGateLeaseSource), m => m.LoadTracking)`, `(typeof(IEditAttributionLedgerProvider), m => m.EditAttribution)`, `(typeof(IEditEffectIndexProvider), m => m.EditAttribution)`. (b) The fake keeps `IWorkspaceReloadFailureProvider` (it leaves in Step 10, after the implicit-conversion sites are fixed). (c) `PersistentWorkspaceRegistrationTests`: add `LoadAndEditRoles_ResolveToLoadTrackingAndEditAttribution` and `LoadAndEditRoles_ResolveNonNullForFake`; delete `RolesTheFakeLacks`, its helper `AssertFakeLacksRolesResolveNull` and the two tests that use them (`FakeContainer_RolesTheFakeLacks_ResolveNull`, `FakeBuilderContainer_RolesTheFakeLacks_ResolveNull`); in `EveryRoleInterface_ResolvesToManagerSingleton` skip the five (a local exclusion list with a `// TODO: delete with Step 10` comment, since PWM stops implementing them then).
- Done when: `Build` 0 errors; `RunTest` filter `FullyQualifiedName~PersistentWorkspaceRegistrationTests` passes (run after Step 6 as one gate).
- Defaults: if `PersistentWorkspaceRegistrationTests` has a second helper listing the five, update it the same way; anything else red is a RESCOPE.
- Effort: M. Lane: implementer.
- Done: 8ff61e2af (with Step 6; `FakeWorkspaceManager` needed no edit; the `AddWorkspaceRoles` summaries still say "seven accessor roles", now twelve)

### Step 6 - Role-injection tests expect the accessor objects
- Files: `RoslynSentinel.Tests.Server/ServerStatusRoleInjectionTests.cs`, `RoslynSentinel.Tests.Tools.Basic/RoleInjectionTests.cs`, `RoslynSentinel.Tests.Tools.Advanced/RoleInjectionAdvancedTests.cs`
- Depends on: Step 5; one commit with Step 5.
- Effect: text-neutral
- Change: the three files each hold a `RoleTypes` list of exactly the five roles and assert `SameAs(manager)` or `ReferenceEquals(value, manager)`. The expected object becomes `manager.LoadTracking` for `IWorkspaceReloadFailureProvider`, `IBackgroundReloadSource` and `IEdgeGateLeaseSource`, and `manager.EditAttribution` for `IEditAttributionLedgerProvider` and `IEditEffectIndexProvider`. The mapping lives in one helper `RoleHolder(Type role, IWorkspaceManager manager)` placed in `RoslynSentinel.Tests.Support.Basic` if all three test projects reference it (check the `ProjectReference`s first), otherwise one copy per test project with a comment naming the others. `AccessorRoleTypes` is private and stays private.
- Done when: `Build` 0 errors; `RunTest` filter `FullyQualifiedName~PersistentWorkspaceRegistrationTests|FullyQualifiedName~ServerStatusRoleInjectionTests|FullyQualifiedName~RoleInjectionTests|FullyQualifiedName~RoleInjectionAdvancedTests` passes; then, as the fake-container smoke gate for Q15, `RunTest` filter `FullyQualifiedName~WholeFileWrite|FullyQualifiedName~UndoChange|FullyQualifiedName~HaltStampFilterTests|FullyQualifiedName~WorkspaceStaleStampFilterTests|FullyQualifiedName~EditEffectEmitterTests` passes.
- Defaults: the helper goes in `Tests.Support.Basic` when all three test projects reference it (4 files); else one copy per test project (3 files). A consumer with no field of any of the five types keeps its current assertion; nothing is deleted without being named in the report; a red smoke test caused by a fake that now has a real role is reported, not edited away.
- Effort: S. Lane: test-writer (implementer-senior if the shared helper makes 4 files).
- Done: 8ff61e2af (plan-vs-code note: all three test projects reference `Tests.Support.Basic`, so the helper is `RoleHolder.For(Type, IWorkspaceManager)` in `RoslynSentinel.Tests.Support.Basic/RoleHolder.cs`; a null field now fails instead of passing; both gate filters green, 11 and 122 tests)

### Step 7 - The remaining production and support cast sites
- Files: `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs`, `RoslynSentinel.Tests.Support.Basic/TestEngines.cs`
- Depends on: Step 4. Pairs with: Step 8 (disjoint files).
- Effect: text-neutral
- Change: `WorkspaceFileEditService`: replace `(_workspaceManager as IWorkspaceReloadFailureProvider)?.ReloadFailure` with `_workspaceManager.LoadTracking.ReloadFailure` (the field is an `IWorkspaceManager`, verified). `TestEngines`: replace `workspaceManager as IEditAttributionLedgerProvider` by `workspaceManager.EditAttribution` (the variable in `ValidateAndApplyService` is an `IWorkspaceManager`, verified). Production `GetService<I...>` sites (`RecordStages`, `StampStages`, `EngineServiceCollectionExtensionsBasic:95`) resolve through DI and need no change.
- Done when: `Build` 0 errors; `Search(mode: text, query: "as IWorkspaceReloadFailureProvider")` and the same for `as IEditAttributionLedgerProvider` return 0 matches in non-test projects.
- Defaults: behaviour for a manager that is not PWM stays null-safe where the code was null-safe.
- Effort: S. Lane: implementer.
- Done: 37d751247

### Step 8 - PWM-internal call sites go to the new objects
- Files: `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`
- Depends on: Step 4. Pairs with: Step 7.
- Effect: text-neutral
- Change: in PWM, `RecordReloadFailure(` (11 sites) and `ClearReloadFailure(` (2) calls become `_loadTracker.RecordReloadFailure(` and `_loadTracker.ClearReloadFailure(`; `HasUnfoldedFiles` (1) becomes `_loadTracker.HasUnfoldedFiles`; `Lease` (1, the debounce) becomes `_loadTracker.Lease`; `EditAttributions` (4 reads) becomes `_editAttribution.EditAttributions`; `EditEffects` (3) becomes `_editAttribution.EditEffects`. Add `// TODO: P6` beside the `EditEffects.Clear()` call in `LoadSolutionAsync` and on `SeedEditEffectsInBackground`, and `// TODO: P7` on `CheckConcurrentEditConflict`, `RevalidateAfterForeignWriteAsync`, `CommitEditEffects` and `RecordEditAttributions` (their state is on `EditAttributionState`; the guard logic needs `Refuse` and `RereadFacts`). Use one `ReplaceSnippet` batch with exact-match snippets taken from `Search(mode: references)` positions; the retarget tool cannot do in-class sites (probe record 2). Several sites read identically (the two `RecordReloadFailure(emptyPathTrigger, emptyPathFile, new InvalidOperationException("The loaded solution has no file path...` calls, the two `RecordReloadFailure(WorkspaceReloadTriggerKind.PostWriteReload, null, ex, oldWorkspaceKept: true);` calls, the two `ClearReloadFailure();` calls): when a snippet is not unique, extend it with the neighbouring line until it matches once.
- Done when: `Build` 0 errors; `Search(mode: references)` on the PWM members `RecordReloadFailure`, `ClearReloadFailure`, `HasUnfoldedFiles`, `Lease`, `EditAttributions` and `EditEffects` shows no reference whose receiver is the implicit `this` inside PWM.
- Defaults: a site whose receiver text does not match one of the listed forms is reported, not guessed.
- Effort: M. Lane: implementer-senior.
- Done: e2f48878f (counts matched the plan: 11 + 2 + 1 + 1 + 4 + 3 sites; P6 and P7 TODO markers added)

### Step 9 - Test call-site sweep (one tool slice, two hand slices)
- Depends on: Steps 4 and 8 (the public accessors `LoadTracking` and `EditAttribution` must exist, or the tool's compile validation fails: probe record 3). 9a needs the tool enabled: `McpToolsetControl(names: ["RetargetForwarderCallers"], enabled: true)`. Order: 9a first, then 9b paired with 9c (disjoint files; 9a edits many of the same files, so it must not overlap them).
- Effect: text-neutral (receivers only; no assertion changes)
- Route (Decision Q16, probe record 3): `RetargetForwarderCallers` property mode (committed ae45c3b347, 608810220c, 9ea1b5c628) rewrites property sites with a per-member accessor; the property forwarders must be plain forwards (`=> _loadTracker.ReloadFailure` and so on, which Step 4 leaves in place). It never marks a property `[Obsolete]` and never removes it (Step 11 does by hand). Sites whose receiver is an interface type, object initializers and `nameof` come back `Unresolved` and are hand sites.
- **9a - tool slice (all test projects at once, about 133 sites in about 20 files).** Two operations, each `dryRun: true` first, then apply:
  1. `RetargetForwarderCallers(filePath: "RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs", className: "PersistentWorkspaceManager", memberNames: ["ReloadFailure", "Lease", "EditEffects", "EditAttributions"], propertyAccessors: {"ReloadFailure": "LoadTracking", "Lease": "LoadTracking", "EditEffects": "EditAttribution", "EditAttributions": "EditAttribution"})`. Result: `m.ReloadFailure` becomes `m.LoadTracking.ReloadFailure`, `m.EditEffects` becomes `m.EditAttribution.EditEffects`, and so on (about 120 sites).
  2. `RetargetForwarderCallers(reason: <why>, filePath: "RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs", className: "PersistentWorkspaceManager", memberNames: ["RecordReloadFailure", "ClearReloadFailure"], callSiteFixups: {"RoslynSentinel.Tests/WorkspaceReloadFailureTests.cs:*": "Manager.LoadTrackerForTest", "RoslynSentinel.Tests/WorkspaceStaleRefusalTests.cs:*": "Manager.LoadTrackerForTest"})` (13 test sites; probe record 2).
  The 13 PWM-internal sites were done in Step 8 and stay `InsideOldClass`. `BackgroundReloadInProgress` has no direct PWM reference (0). Every `Unresolved` row is listed in the report, then handled by its reason: `ReceiverNotOldClass` (an interface-typed receiver, usually a cast) becomes a hand site for 9b or 9c if one of the hand patterns below matches it, otherwise it is only reported; `InsideOldClass` should not occur after Step 8 (a row that does is reported as a missed Step 8 site); `NameOfUse`, object-initializer rows and every other reason (`MissingAccessor`, `NoCandidateIntroducible`) are reported with file, line and reason and not rewritten. A `NoForwardersFound` or refused-member result for `Lease`, `EditEffects` or `EditAttributions` means Step 4's forwarder bodies are not plain `=> _field.SameName` forwards: stop and report it (probe record 3 could not exercise these three, because at HEAD they still have initializers).
- **Hand sites (9b and 9c).** At run time list the remaining sites with `Search(mode: references)` on `HasUnfoldedFiles` and with `Search(mode: text)` for casts and type tests of the five interfaces, plus the 9a `Unresolved` rows. Rewrite with these exact patterns (the receiver variable is kept):
  - `X.HasUnfoldedFiles` -> `X.LoadTrackerForTest.HasUnfoldedFiles` (the tool needs a public accessor, and `LoadTrackerForTest` is internal; 5 sites);
  - `((IEditEffectIndexProvider)X).EditEffects` and `((IEditAttributionLedgerProvider)X).EditAttributions` -> `X.EditAttribution.EditEffects` / `.EditAttributions`; a cast used as an argument, `(IEditEffectIndexProvider)X`, `(IEditAttributionLedgerProvider)X` -> `X.EditAttribution`, and `(IWorkspaceReloadFailureProvider)X` -> `X.LoadTracking`; `((IWorkspaceManager)fake) as IBackgroundReloadSource` -> `fake.LoadTracking`;
  - an `Is.InstanceOf<IEditAttributionLedgerProvider>()` or `Is.InstanceOf<IEditEffectIndexProvider>()` assertion on a manager becomes trivially true once the manager is not the role: delete it (`EditAttributionRecordingTests`, `EditEffectChokepointTests`) and say so in the report; if the deleted line was the test's only assertion, assert `manager.EditAttribution` is not null instead; a test whose name or body claims the fake "lacks" the background-reload role (`SolutionNotLoadedMessageTests.LoadWaitTimedOutFor_FakeWithoutReloadRole_...`) passes `null` for the source parameter instead and is renamed to say so;
  - implicit conversions (a manager passed straight to a parameter typed as one of the five interfaces, for example `reloadFailureProvider: _manager`) are NOT handled in Step 9; the compiler lists them in Step 10;
  - the fake's own `fake.ReloadFailure = ...` assignments stay as they are (the fake keeps the property); sites whose receiver is `FakeWorkspaceManager` are not rewritten.
- **9b - hand sites in Tests, Tests.Common and Tests.Server (about 7 files, 14 sites):** `SolutionNotLoadedMessageTests`, `WorkspaceBuildConfigAndFoldTests` (`HasUnfoldedFiles`), `EditAttributionRevalidationTests`, `EditAttributionRecordingTests`, `EditEffectChokepointTests`, `LoopLatchTests`, `ToolTelemetryTests`, `WorkspaceReloadFailureStatusTests`.
- **9c - hand sites in Tests.Services.Basic (4 files, about 30 sites):** `UndoChangeConcurrentEditTests` (17 casts), `EditEffectEmitterTests`, `MemberAddManyUndoTests`, `SemanticFindReplaceConstructionTests`.
- A file the inventory finds that is not listed goes to the slice of its project and is reported.
- Done when (each slice): `Build` 0 errors; the slice's inventory shows 0 remaining sites with the old patterns in its projects (9a: `Search(mode: references)` on the four property members and two methods shows no site outside PWM except the interface-typed or `Unresolved` rows already reported); `RunTest` with the slice's filter passes (9a and the union at the end: `WorkspaceReloadFailureTests|WorkspaceDebounceReloadTests|WorkspaceBuildConfigAndFoldTests|WorkspaceStaleRefusalTests|WorkspaceReloadTrackingTests|DebounceFoldWriteLockTests|EditEffectSolutionSwitchTests|SolutionNotLoadedMessageTests|EditEffectChokepointTests|EditAttribution|EdgeGateLeaseTests|WorkspaceBrokenProjectReloadTests|WorkspaceReloadFailureStatusTests|LoopLatchTests|ToolTelemetryTests|EditEffectSliceFourTests|RenameSymbolRenamesFileTests|MoveFileProjectEdgeTests|ReplaceSnippetNonProjectFileTests|EditEffectEmitterTests|MemberAddManyUndoTests|SemanticFindReplaceConstructionTests|UndoChangeConcurrentEditTests|MoveFileSetTests`, each as `FullyQualifiedName~` terms joined by `|`, run once after 9a and once after 9c).
- Defaults: a site that does not fit a listed pattern, or a tool refusal that names a cause, is reported with file and line and the cause, not rewritten by guess; if the 9a dryRun reports a defect in the tool itself (wrong site, text that does not name a retry), stop and report it to the tool's owner session instead of editing around it; the receiver text is never changed beyond adding the member hop.
- Effort: M in total. Lane: 9a implementer-sweep (sweep tier S3, 2 operations, about 25 tool calls); 9b and 9c implementer-sweep (S2 and S1, repeated `ReplaceSnippet` batch pattern, up to about 10 sites per call).
- Done: 1517754a4 (9a: 117 property + 13 method sites; tool added [Obsolete] to RecordReloadFailure and ClearReloadFailure, 0 callers, removed in Step 11), 2c06ba7ed (9b, plus the NUnit2009 fix), 532765d63 (9c, plus LoadSolutionWaitTests.CreateService casts to LoadTracking/EditAttribution)

### Step 10 - Drop the five interface declarations from PWM and the fake; fix the implicit conversions the compiler lists
- Files: `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`, `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`, `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`, plus every test file the build errors name (about 16 files in Tests, Tests.Server, Tests.Services.Basic; among them the six `McpServerStatus*Tests`, `ServerStatusCompilationWarmupTests`, `ServerStatusSettingsTests`, `WorkspaceBrokenProjectReloadTests`, `LoadSolutionWaitTests`, `ReplaceRangeTests`, `StaleReadEngineToolsTests`)
- Depends on: Steps 5 to 9
- Effect: behaviour-changing (public API): PWM no longer implements the five interfaces; owner exception granted 2026-12-21 (Decision Q2).
- Change: (a) PWM's class declaration drops `IWorkspaceReloadFailureProvider`, `IBackgroundReloadSource`, `IEdgeGateLeaseSource`, `IEditAttributionLedgerProvider`, `IEditEffectIndexProvider`; the fake drops `IWorkspaceReloadFailureProvider` (it keeps its `ReloadFailure` property). The forwarding members stay until Step 11. (b) `Build`: every CS error whose text names one of the five interfaces (CS1503, CS1929, CS0266, CS0029, CS0030, CS0039, CS1662 on arguments, assignments, returns and lambda bodies) is the inventory of implicit conversions. Fix each by adding the member hop: `param: X` becomes `param: X.LoadTracking` for the three load interfaces and `param: X.EditAttribution` for the two edit interfaces (`X` a PWM or the fake). Rebuild until 0 errors; an error that names none of the five interfaces is reported, not touched. The compiler does NOT list conversions that stay legal (PWM is not sealed, so `x as I`, `x is I`, `(I)x` on a PWM-typed value compile and then give null, false or an `InvalidCastException`), nor `AddSingleton(typeof(I...), manager)`, `IsInstanceOfType`, `GetInterfaces()` assertions or `ActivatorUtilities.CreateInstance(provider, manager)` ctor matching: item (e) covers them. (c) `PersistentWorkspaceManagerApiSnapshotTests`: `ExpectedInterfaceCount` 13 to 8 and remove the five interface-map rows (`IBackgroundReloadSource`, `IEdgeGateLeaseSource`, `IEditAttributionLedgerProvider`, `IEditEffectIndexProvider`, `IWorkspaceReloadFailureProvider`). (d) In `PersistentWorkspaceRegistrationTests.EveryRoleInterface_ResolvesToManagerSingleton` delete the exclusion list added in Step 5. (e) Cast guard, run by the implementer after (b): `Search(mode: text)` with regex `\b(as|is|is not)\s+I(WorkspaceReloadFailureProvider|BackgroundReloadSource|EdgeGateLeaseSource|EditAttributionLedgerProvider|EditEffectIndexProvider)\b|\(\s*I(WorkspaceReloadFailureProvider|BackgroundReloadSource|EdgeGateLeaseSource|EditAttributionLedgerProvider|EditEffectIndexProvider)\s*\)\s*\w|IsInstanceOfType|typeof\(\s*I(WorkspaceReloadFailureProvider|BackgroundReloadSource|EdgeGateLeaseSource|EditAttributionLedgerProvider|EditEffectIndexProvider)\s*\)` over all `.cs`; every match is either fixed or listed in the report as legitimate (the `AccessorRoleTypes` and `WorkspaceRoleTypes` tables, test doubles that declare the interface, `GetService<I...>`, the Step 5 tests). The cast guard in Step 12 re-runs it.
- Done when: `Build` 0 errors; the cast guard of (e) is clean or every match is explained; `RunTest` filter `FullyQualifiedName~PersistentWorkspaceManagerApiSnapshotTests|FullyQualifiedName~PersistentWorkspaceRegistrationTests|FullyQualifiedName~McpServerStatus|FullyQualifiedName~ServerStatus|FullyQualifiedName~LoadSolutionWaitTests|FullyQualifiedName~ReplaceRangeTests|FullyQualifiedName~StaleReadEngineToolsTests|FullyQualifiedName~LoadSolutionForceReloadRestore|FullyQualifiedName~LoadSolutionHandWrittenCsprojRestore` passes.
- Defaults: PWM keeps its other interfaces (Decision Q3); `IDisposable` unchanged; a build error of another kind is a RESCOPE.
- Effort: M. Lane: implementer-senior.
- Done: 6610adb87 (26 compiler-listed hop fixes plus 1 inside PWM, `LoadWaitTimedOutFor(this, ...)`; cast guard 28 matches, all legitimate: doc comments, role tables, `RoleHolder`, `AccessorRoleTypes`; also tidied `SolutionNotLoadedMessageTests` null-source test; 151 tests green)

### Step 11 - Delete the forwarding members from PWM
- Files: `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`, `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`
- Depends on: Step 10
- Effect: text-neutral (no caller is left; the build proves it)
- Change: delete the PWM members `ReloadFailure`, `RecordReloadFailure`, `ClearReloadFailure`, `HasUnfoldedFiles`, `BackgroundReloadInProgress`, `Lease`, `EditAttributions`, `EditEffects` (the retarget tool's `[Obsolete]` goes with them); keep `LoadTrackerForTest`, `SetTestEditAttributionLedger`, `LoadTracking`, `EditAttribution`. Delete the comment lines that describe the removed forwarders. In the snapshot test remove the property rows `BackgroundReloadInProgress`, `EditAttributions`, `EditEffects`, `Lease`, `ReloadFailure` from `ExpectedSurface`; keep the `SetTestEditAttributionLedger` row. If `Search(mode: references)` shows a remaining use of a member, restore nothing: report it and stop.
- Done when: `Build` 0 errors with no CS0618; `RunTest` filter `FullyQualifiedName~PersistentWorkspaceManagerApiSnapshotTests` passes.
- Defaults: none beyond the change; PWM line count is reported.
- Effort: S. Lane: implementer.
- Done: d51d2550c (PWM 3170 lines; 0 references remained; snapshot test green)

### Step 12 - Verification gates
- Files: none (reads and test runs)
- Depends on: Step 11. Pairs with: Step 13.
- Effect: text-neutral
- Change: (a) cast guard: re-run the Step 10 (e) regex (`as`, `is`, `is not`, explicit cast, `IsInstanceOfType`, `typeof(I...)`) over all `.cs` files: expect 0 matches outside the explained list from Step 10 (test doubles that declare the interface such as `StubEditAttributionLedgerProvider` and `ReloadSourceStub`, the role tables, `GetService<I...>`). (b) stub guard: `Search(mode: text, query: "NotImplementedException")` over the files this plan touched: 0 new matches. (c) tests: one `RunTest` at a time with the filters `FullyQualifiedName~WorkspaceLoadTrackerTests|FullyQualifiedName~EditAttributionStateTests`, `FullyQualifiedName~PersistentWorkspace`, `FullyQualifiedName~RoleInjection`, `FullyQualifiedName~ServerStatusRoleInjection`, and the union of the Step 9 filters. (d) `Build` warnings compared with `docs/known-build-warnings.*.txt`.
- Done when: all four gates pass; the cast guard's remaining matches are listed in the report.
- Defaults: a failing test is reported as new (baseline is 0), never retried away.
- Effort: S. Lane: dispatcher (plain `Search`, `RunTest`, `Build` calls).

### Step 13 - Docs and parent bookkeeping
- Files: `docs/current/proposals/proposal_pwm_composition_facade.md`, `docs/current/references/reference_common_family_map.md`, `docs/current/references/reference_architecture_map.md`, `docs/current/TODO.md`, `RoslynSentinel.Common/WorkspaceManagement/EdgeGateLease.cs` (comment), `RoslynSentinel.Common/WorkspaceManagement/IBackgroundReloadSource.cs` (comment)
- Depends on: Step 11. Pairs with: Step 12.
- Effect: text-neutral
- Change: (a) the two Common doc comments that say "Implemented by PersistentWorkspaceManager only" now name `WorkspaceLoadTracker`. (b) `reference_common_family_map.md` (the five interfaces, the two new ones and the `IWorkspaceManager` accessor row) and `reference_architecture_map.md` (tracker section: lease, background reload, reload failure now on `LoadTracking`; `EditAttribution` state holder). (c) Proposal: P5 progress row done with the commits, the target-shape block (`WorkspaceLoadTracker LoadTracking` becomes `IWorkspaceLoadTracking LoadTracking`; `EditAttributionGuard EditAttribution` becomes `IEditAttributionState EditAttribution`, type `EditAttributionState`), the "4 core interfaces" wording (PWM keeps `IWorkspaceHealthReporter` and `ISolutionCandidateSource` until a later phase), open questions 1 and 2 answered, and the Cost/risk line "P2 and P5 remove 13 interfaces" (P5 removes five, PWM keeps eight interface entries). Ask the "PWM composition facade proposal" peer to `COMMIT` or `RELEASE` its edit of the proposal before editing. (d) TODO.md: the PWM P5 entry marked done (no TOOL-GAP line: the gap is closed, Decision Q16).
- Done when: `Search(mode: text)` finds no remaining "Implemented by PersistentWorkspaceManager only" in the two Common files; `Build` 0 errors.
- Defaults: wording follows the surrounding style; ASCII only.
- Effort: S. Lane: main session (docs; two one-line `.cs` comment edits via `ReplaceSnippet`).

## Out of scope
- P6 helpers (watcher, reload coordinator, loader), P7 pipeline, lock-free reads, retiring `_internalChanges`.
- Moving `IWorkspaceHealthReporter` and `ISolutionCandidateSource` off PWM (Decision Q3).
- The four guard methods (`CheckConcurrentEditConflict`, `RevalidateAfterForeignWriteAsync`, `CommitEditEffects`, `RecordEditAttributions`): stay in PWM, `// TODO: P7`.
- The roles-record constructor for tests (not part of P5).

## Grounding (2026-12-21)
- PWM is 3,187 lines and implements 12 declared interfaces: the 4 core, the 5 P5 roles, plus `IWorkspaceHealthReporter`
  and `ISolutionCandidateSource` (the proposal's "4 core interfaces" omits these two).
- The five interfaces live in `Common` (marked HUB-deferred in `reference_common_family_map.md`); they stay there.
- State: reload failure, background reload already in `WorkspaceLoadTracker` (P4); the edge gate lease is a plain
  `Lease { get; } = new()` on PWM; the attribution ledger and effect index are plain properties on PWM. None is
  entangled with P6 code. The four guard methods (`CheckConcurrentEditConflict`, `RevalidateAfterForeignWriteAsync`,
  `CommitEditEffects`, `RecordEditAttributions`) call PWM private `Refuse`/`RereadFacts`: P7 work, they stay.
- No `EditAttributionGuard` type exists. `WorkspaceLoadTracker` is `internal sealed`.
- At grounding time `FakeWorkspaceManager` implemented only `IWorkspaceReloadFailureProvider` (settable property, 11 test
  uses) and `PersistentWorkspaceRegistrationTests.RolesTheFakeLacks` pinned the other four as null; Steps 4 and 5 change both.
- Blast radius of PWM members that move (test sites): `.ReloadFailure` 57 (9 files), `.EditEffects` 38 (6),
  `.EditAttributions` ~14 (2), `.Lease` 15 (2), `RecordReloadFailure`/`ClearReloadFailure` 13 PWM test sites (the other
  4 hits are tracker tests); plus about 35 explicit-cast and about 26 implicit-conversion sites (review of 2026-12-21).
- Overlap: no `.cs` dirty; peers idle. `PWM composition facade proposal` session owns the proposal's dirty edit;
  coordinate before the finalize commit.

## Risks and open decisions
No open owner questions (Q1-Q15 settled above).
- Site counts are from 2026-12-21 (explorer, `Search(mode: references)`); the sweep slices regenerate them at run time.
- The `SameAs(manager)` role-injection tests (Step 6) are the likeliest red after Step 5; they are in the same commit.
- `FakeWorkspaceManager` now builds a real `WorkspaceKernel`; if `Tests` cannot see the internal types the build fails in
  Step 4 (the friend list was verified for Tests, Tests.Common and Tests.Server; confirm for `Tests` at run time).
- Step 9a is the first live use of the new `RetargetForwarderCallers` property mode (committed 2026-12-21, not yet run on
  a real apply); a tool defect is reported to the session "RetargetForwarderCallers property tool gap" and the affected
  sites become hand edits in 9b or 9c (the plan's hand patterns cover them).
- Step 6's shared `RoleHolder` helper depends on the test projects referencing `Tests.Support.Basic` (the step names the
  fallback of one copy per project).

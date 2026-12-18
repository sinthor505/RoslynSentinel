# Plan: Remove five role interfaces from PersistentWorkspaceManager and IWorkspaceManager (P2)

**Status:** IMPLEMENTED 2026-12-18. Steps 1-14 done (2acbcc4d, 2c552f3f, 50e76c54, 11242909, 8e7e7cdd, 17a92cc9, 314e4aad, 2d3178da, 96fa40bc, 04494279, 06a21b73, 9f60c912, 10008bab, final verification Step 14 in the close commit). Five role interfaces left PWM and `IWorkspaceManager`; callers use the `Breakers`, `RateLimiter` and `ObservedContent` accessors; 17 questions settled. Baseline pin: e6f241a19 (parent of Step 1, 2acbcc4d). Follow-up: `IScopedOperationLedger` and `ISymbolResolver` (INBOX, 2026-12-18).

**Part of:** [proposal_pwm_composition_facade.md](../../proposals/proposal_pwm_composition_facade.md), phase P2 (cut to its small-to-medium moves; the scoped ledger and the symbol resolver are a follow-up plan).

## Problem
`PersistentWorkspaceManager` (PWM, `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`, 3,594 lines) still
implements the interfaces of roles that already have their own object. `IWorkspaceManager` inherits six of them, so consumers
reach every role through the manager interface and PWM carries one-line forwarders. Five roles are in this plan:
the three breakers (`IManualCircuitBreaker`, `IAutomaticCircuitBreaker`, `IUnrecoverableBreaker`), `IRateLimiter` and
`IObservedContentLedger`. Roles reached by cast or by "the manager happens to implement it" fail silently when they move
(`AddWorkspaceRoles` registers null when `IsInstanceOfType` fails, and `StampStages`, `BreakerFilters` and `GuardStages` then switch
their feature off without an error). Source: the proposal's P2 text, corrected by grounding on 2026-12-17 (see Decision).

## Original intent
- **Goal:** PWM and `IWorkspaceManager` no longer implement/inherit five of the seven role interfaces (the three breakers,
  `IRateLimiter`, `IObservedContentLedger`); each role is reached through an accessor property on the hub, backed by its own
  object; DI resolves each role from the accessor, never by a type test. Breaker cleanup last (drop the `new` redeclarations,
  PWM's throwing `ICircuitBreaker` members, `AmbiguousBreakerView`, disambiguation casts). `IScopedOperationLedger` and
  `ISymbolResolver` are a follow-up plan (owner cut, 2026-12-17: each needs a design decision first).
- **Non-goals:** kernel and lock-free reads (P3), state helpers (P4), kernel-dependent roles (P5), watcher and chokepoint
  (P6/P7), the READCHOKEPOINT-CAST sites (`IWorkspaceReader`, not part of P2), shrinking `FakeWorkspaceManager` or its parity tests
  beyond what compiles (owner, 2026-12-17).
- **Hard requirements:** one object to construct and discover from; each step ends green (`Build` 0 errors, test baseline 0
  new failures); each public-API removal is an owner-approved exception (Q6, Q16, Q17); no feature silently switches off
  because a role resolves to null.
- **Aims:** consumers inject the narrow role where cheap (later); fewer role interfaces on PWM (the proposal's count, IDisposable excluded: this plan 17 -> 12;
  `GetInterfaces()` in the snapshot test goes 20 -> 14).
- **Why:** PWM is too big to split; roles reached by cast fail silently when they move.
- **Parent target state:** [proposal](../../proposals/proposal_pwm_composition_facade.md): PWM is a facade that composes named roles
  and implements 4 interfaces. P2 is interim: the roles are still built inside PWM, and `IWorkspaceManager` carries the accessors
  until a later phase moves consumers to the narrow role.

## Decision
- 2026-12-17 Intake confirmed by the owner; shrinking the fake is out of P2.
- 2026-12-17 Q1: add accessor properties for the roles (for example `.Breakers.Unrecoverable`) to `IWorkspaceManager`
  and PWM, then mechanically rewrite callers to use them, so the interfaces can be removed without PWM behaviour changes.
  Owner suggestion; it reverses the proposal's open question 2 recommendation ("no hub properties on the interface").
  Why: many production and test call sites hold `IWorkspaceManager` (explore-tier2 inventory 2026-12-17: about 100 production
  sites and about 150 test sites across the five roles), so injection would touch many constructors.
- 2026-12-17 Q8 (probe, settled): no single tool does `wm.Trip(x)` -> `wm.Breakers.Unrecoverable.Trip(x)`.
  `SemanticFindReplace` (invertBoolean, replaceConstruction, replaceInvocation of static methods, removeNullForgiving) does not fit;
  `ChangeSignature` cannot change a parameter type. `RetargetForwarderCallers` fits (retargets only the receiver expression;
  `dryRun` validates against compile errors; it is in no shipped toolset, enable it with
  `McpToolsetControl(names: ["RetargetForwarderCallers"], enabled: true)`). Dry runs on PWM (2026-12-17): `CheckRateLimit`,
  `RecordSearchOutcome`, `Trip` -> 10 sites resolved (no-op receivers), 50 unresolved; `RecordObserved`, `TryGetObservedHash` -> 0 resolved,
  76 unresolved. Callers that hold `IWorkspaceManager` come back as `NoCandidateIntroducible` (no engine-typed field to retarget to) and casts
  as `NonSimpleReceiver`; both are filled by `callSiteFixups` (keys `File:Line`, `File:*`, `*`; value = receiver text). A fixup was accepted for a
  `NoCandidateIntroducible` site and the dry run compile-checked it (it refused a deliberately wrong namespace with CS0234). Sites already typed as
  the role (`breaker.Trip` on an `IUnrecoverableBreaker`) are listed too and need no change. Without `removeForwarders` the tool adds `[Obsolete]`
  to a forwarder that keeps callers. It does not rewrite extension-method calls (`ThrowIfOpen`), arguments passed as an implicit upcast
  (`WriteBatchBlobOrTripAsync(IUnrecoverableBreaker, ...)`), role-typed locals (`IManualCircuitBreaker x = _workspaceManager;`) or casts used as
  values; those are `ReplaceSnippet` batches.
- 2026-12-17 Tool probes (plan-design phase 4), all on the live repo with nothing written:
  - `ReplaceSnippet(action: validate, batchEdits)` with two upcast-argument edits (`AsyncifyService.cs`, `CommentingService.cs`): both matched with a unique
    `oldContent` (no `matchLine` needed: the tool-name string literal is unique per site) and the compile check ran; it failed only with CS1061 because
    `Breakers` does not exist yet, which is the expected state before Step 3. The same call is the route for Steps 8 to 10.
  - `Member(operation: remove, dryRun: true)` on PWM `CheckRateLimit`: refused with 11 callers listed (it counts every implementation of the interface member,
    including the fake and the tests). So the order inside a role step is: rewrite callers, remove the role from the base lists, then `Member(remove)` the forwarder.
  - `RetargetForwarderCallers` dry run for Step 9 (`CheckBreaker`, `RecordBatchOutcome`, `GetBreakerStatus`): 4 no-op sites resolved, 48 unresolved. They are `_workspaceManager.*` in
    `AsyncifyService` and `CommentingService` and `_workspaceManager.RecordBatchOutcome` in the two tests (fixable with fixups), the fake-typed `manager.RecordBatchOutcome` / `fake.RecordBatchOutcome`
    (`HaltStampFilterTests:168`, `WireGoldenTests:403`), `manager.GetBreakerStatus` (`UnrecoverableBreakerTests:204`), and sites already typed as the role that need no change
    (`ICircuitBreaker.cs:58 breaker.CheckBreaker`; `OrientationBreakerTests` 115-155 `manualBreaker.*`, which only needs its local assigned from `.Breakers.Manual` at 110 and 132).
  - `Member(operation: addMember, dryRun: true)` of a property on PWM: validated, diff previewed (Step 2 route).
  - `RetargetForwarderCallers` apply: not probed (needs the accessor). Step 6 is the first apply; if the tool refuses there, the fallback is `ReplaceSnippet`
    batches of the same receiver edits (RESCOPE, not a design change).
  - `CreateFile` for the new record: standard route, not probed.
- 2026-12-17 Q13: P2 is cut to the S-M moves in one plan, one slice per role: accessors and DI, rate limiter, automatic and
  unrecoverable breakers, manual breaker, observed ledger, breaker cleanup. Scoped ledger (Q4) and symbol resolver (Q5) leave
  P2 for a follow-up plan, so Q4 and Q5 are not asked here. Why: owner, they need design first.
- 2026-12-17 Q3 (settled by evidence, reported not asked): `ObservedContent` is typed `IObservedContentLedger` (only
  `RecordObserved`). `TryGetObservedHash` is `internal` on PWM and `ObservedHashLedger`; `RefreshObservedForWriter` is private on PWM and internal on
  `ObservedHashLedger` (`Search`, 51 hits for the three names in 10 files): production calls them only inside PWM; the rest are tests reaching PWM or the
  fake through `InternalsVisibleTo`. They stay internal test seams and need no rewrite.
- 2026-12-17 Q2: accessors are `Breakers` (a named `public sealed record WorkspaceBreakers(IManualCircuitBreaker Manual,
  IAutomaticCircuitBreaker Orientation, IUnrecoverableBreaker Unrecoverable)` in `RoslynSentinel.Common.CallGuards`, beside the breaker
  interfaces), `RateLimiter` (`IRateLimiter`) and `ObservedContent` (`IObservedContentLedger`), on `IWorkspaceManager` and PWM.
  Why: it is the proposal's target shape, so P3 to P5 do not re-sweep these call sites; owner chose A over flat per-breaker properties.
  Two small differences from the proposal's sketch, both in the question text the owner answered: the member is named `Manual` (it holds an
  `IManualCircuitBreaker`; the proposal wrote `.Mutation`) and the record is public in `Common.CallGuards` (the proposal sketched an `internal` helper in
  `Common/Workspace/`; it is public because `IWorkspaceManager` exposes it). Existing grouping: none (`HaltInfo.From` takes the three breakers as three
  parameters), so this is not a duplicate of an existing type; it is a holder of existing role types and carries no wire data.
- 2026-12-17 Direction check: accepted by the owner with Q2 - accessors on `IWorkspaceManager` (reverses the proposal's open
  question 2) and P2 covering 5 of 7 interfaces (PWM 17 -> 12). The proposal's P2 text is updated in Step 13. Step order keeps "breaker cleanup last":
  the observed ledger (Step 10) comes before the cleanup (Step 11). One forced move inside the cleanup: PWM's throwing `ICircuitBreaker` members and `AmbiguousBreakerView` are deleted in Step 9,
  not Step 11 (CS0540 once `IManualCircuitBreaker` leaves PWM's base list); Step 11 removes the `new` redeclarations and the disambiguation leftovers. The disambiguation casts in `ServerStatusTools`
  and `AsyncifyService` go in Steps 8 and 9 with their roles. Same goal, different step; no change of intent.
- 2026-12-17 Q6 (owner exception): the three breaker interfaces (`IManualCircuitBreaker`, `IAutomaticCircuitBreaker`,
  `IUnrecoverableBreaker`), PWM's throwing `ICircuitBreaker` members and `AmbiguousBreakerView` leave PWM and `IWorkspaceManager`.
  Why: the roles already have their own objects; callers use `Breakers.*`. The `PersistentWorkspaceManagerApiSnapshotTests` baseline is edited in the same commit.
- 2026-12-17 Q16 (owner exception): `IRateLimiter` leaves PWM and `IWorkspaceManager`; callers use `RateLimiter`. Snapshot baseline edited in the same commit.
- 2026-12-17 Q17 (owner exception): `IObservedContentLedger` leaves PWM and `IWorkspaceManager` (reverses `plan_read_ledger_stale_read_guard`'s
  decision to compose it into the manager interface); callers use `ObservedContent`. Snapshot baseline edited in the same commit.
- 2026-12-17 Q9: P2 runs first, on master, before `plan_tool_migration` and `plan_tool_boundary_design`; the tool plans rebase over the
  small receiver changes. Why: mechanical rewrite on a clean tree; both tool plans are APPROVED and not started.
- 2026-12-17 Readiness (plan-design): independent review clean at 5531d4133 (round 3 marked all 13 round-2 findings fixed; its four minor findings - Step 10 file count and
  test-method range, Step 6 effort tag, stale Status line - were fixed in this commit; the `ThrowIfOpen` `matchLine` batch is the only unprobed route, low risk, same tool as the probed upcast batch).
- 2026-12-17 Final direction check: no change of direction beyond the entries above (accessors on `IWorkspaceManager`, five of seven interfaces, `Manual` member name, forced Step 9 placement of the
  `ICircuitBreaker` throwers), all recorded.
- 2026-12-17 Item 7 (simplest alternative): add only the accessors and keep the interfaces. It leaves the silent-null hazard in `AddWorkspaceRoles` and
  does not meet the goal. Flat per-breaker properties are simpler but need a second sweep at P3 to P5 (owner chose the record, Q2). Consumers
  injecting the narrow role would remove the accessors but is a much larger sweep (many constructors); the accessors are the enabling step for it.
- 2026-12-17 Implementer defaults (reported, not asked; each is repeated in its step):
  - Q7: `AddWorkspaceRoles` resolves the five roles from the accessors (`IWorkspaceManager.Breakers.Manual` and so on) in both
    modes, never by `IsInstanceOfType`; the other roles keep the type test.
  - Q10: `FakeWorkspaceManager` gets the accessors: `Breakers` built from its existing real breaker objects, so the fake stops
    implementing the three breaker interfaces (required: the breaker cleanup needs no class with more than one breaker interface);
    `RateLimiter` and `ObservedContent` return the fake itself (it keeps `IRateLimiter` with its `EnforceRateLimits` gate and
    `IObservedContentLedger` with its hand-copied dictionary; the shrink stays out of scope).
  - `ObservedHashLedger` (internal sealed) implements `IObservedContentLedger`; PWM exposes it typed as the interface.
  - Q11: breaker cleanup as the proposal says. The `[Obsolete]` `GetBreakerSeverity` / `GetBreakerDirective` members stay on `IManualCircuitBreaker`.
  - Q12: `PersistentWorkspaceManagerApiSnapshotTests` and `PersistentWorkspaceRegistrationTests` are edited in the step that changes the surface.
  - Q14: docs list is Steps 12 and 13. Q15: the dead `ScopedOperationLedgerEngine` registration (`EngineServiceCollectionExtensionsAdvanced.cs:59`) is left alone (follow-up plan).
  - Checklist item 15: the snapshot test's rows and `ExpectedInterfaceCount` are hand-edited because that test pins the surface on purpose and prints the diff
    when it moves; the expected counts in the steps (20 -> 19 -> 17 -> 15 -> 14) are confirmed by running it, not trusted.

## Execution rules
Run mode: Batched. Fourteen steps, four `implementer-senior` slices (Steps 6, 8, 9, 10: more than the sweep lane's 2 operations each), and every step shares `IWorkspaceManager.cs`, PWM or the snapshot test
with its neighbours, so one orchestrator runs them in order; the only pairs are Step 5 with Step 6, Step 7 with Step 8, and Step 12 with Step 13.

- **Baseline pin:** the commit `master` is at when the run starts (record `Git(log)` HEAD in the tracker). The SessionStart hook on 2026-12-17 reported the
  nightly full run at 1c5bbf033 with 9 failing tests, all cref-retarget tests unrelated to this plan; the full list is in the results folder
  `C:\tmp\rs-testtrees\_results\1c5bbf03-20261217-060002-15116`. CLAUDE.md's baseline is 0 failures, so report any failure outside that list as new, and any in it as pre-existing.
- **Overlap:** no plan IN PROGRESS touches these files; peer sessions were idle on 2026-12-17 (`ListAgents`). Check `Git(status)` at run start and commit only this run's files
  (`Git` scope `listed`); unrelated untracked plan docs belong to other sessions. `plan_tool_migration` and `plan_tool_boundary_design` (APPROVED, not started) rewrite tool classes
  P2 touches (`ServerStatusTools`); they rebase over P2 (Q9). `plan_prebuild_and_idle_stale_server_restart` (IN PROGRESS) touches `IdleRestartMonitor`, which P2 does not edit.
- **Tooling:** `RetargetForwarderCallers` is off by default: the implementer runs `McpToolsetControl(names: ["RetargetForwarderCallers"], enabled: true)` first.
  Base-list entries are removed with `ReplaceSnippet` on the declaration line; forwarders with `Member(operation: remove)`. Dry-run output and map files go under
  `ROSLYNSENTINEL_SCRATCH_ROOT\plan_pwm_p2\`, never in the repo.
- **Fixups rule (Steps 6, 8, 9, 10):** `callSiteFixups` value = the original receiver text plus the accessor path (a cast such as `((IUnrecoverableBreaker)manager)`
  becomes `manager`). Production files use one receiver name each, so `File:*` keys are enough there. In a test file use `File:*` only when every listed site has the same
  manager receiver; otherwise `File:Line` keys. Never `File:*` in a file that also has sites typed as the role (`OrientationBreakerTests`, `UnrecoverableBreakerTests`): it would
  swap their receiver and still compile. Omit sites already typed as the role. Always `dryRun` first; a CS#### from the dry run fixes the map, not the tool call.
- **Compile-error-driven rule (every role step):** after the callers are rewritten and the role is removed from `IWorkspaceManager`, PWM and the fake, `Build` lists what is left
  (explicit casts, implicit upcasts, role-typed locals, calls on fake-typed receivers). Each such error is fixed the same way (receiver + accessor path) with a `ReplaceSnippet`
  batch and listed in the report. Casts compile but throw `InvalidCastException`, so the Done-when also runs a cast search (regex in each step).
- **Change ids and undo:** every apply (retarget, `ReplaceSnippet` batch, `Member` removal) gets its own change id with no grouping, and `UndoChange` only works newest first
  (otherwise `PreconditionNotMet`; probe 2026-12-18 in `plan_movemember_unresolved_call_sites.md`). The implementer records each change id in apply order in its report.
  The tool's unresolved text offers no retry call, so the fixups route is stated in each step, not expected from the tool.
- **Related plan:** `plan_movemember_unresolved_call_sites.md` (IMPLEMENTED 2026-12-18 before this plan ran) changed `ForwarderRetargetEngine.RetargetAsync` and the service-level retarget tool additively
  (`deriveInitializers` defaults to false, the standalone tool schema is unchanged). No P2 step depends on it, in either order; files are disjoint. If it lands first and its
  `MoveMember` composition code calls one of the five roles through `IWorkspaceManager`, the compile-error-driven rule in the role steps catches it at `Build`.
- **Read-only seams that must not change:** `TryGetObservedHash`, `RefreshObservedForWriter`, `RemoveObservedForAllAgents` (internal or private, PWM and `ObservedHashLedger`).
- **Common placement (checklist item 4):** `WorkspaceBreakers` is in `RoslynSentinel.Common.CallGuards` because `IWorkspaceManager` (Common) exposes it
  and it sits beside the breaker interfaces it holds; it moves with them when `Common` is split. PWM (3,594 lines), `AsyncifyService` (3,612), `WorkspaceFileEditService` (2,378)
  and `WorkspaceReadNavigationService` (1,708) are over 1,500 lines: P2 only removes lines from PWM (about 150 net) and changes receiver text in the others. No split plan
  is in progress for them.
- **Hot path (checklist item 5):** the accessors return cached fields (`Breakers` is built once in the PWM constructor); no per-call allocation.

Sizing (implementer-tiers.json: depth lane `implementer` cap tier 1 = 3 files / 15 edits; sweep lane `implementer-sweep` cap tier 3 = 2 operations / 200 files / 500 call sites / 14 projects, 30 tool calls):

| Step | Files | Edits / sites | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 | 2 | 3 edits | 2 | implementer |
| 2 | 3 | 8 edits | 2 | implementer |
| 3 | 2 | 5 edits | 2 | implementer |
| 4 | 2 | 6 edits | 2 | implementer |
| 5 | 1 | 1 test | 1 | test-writer |
| 6 | 8 (7 edited) | 3 prod + 5 test sites, 4 deletions; 4 operations (retarget, base lists, forwarder removal, snapshot) | 6 | implementer-senior |
| 7 | 1 | 1 test | 1 | test-writer |
| 8 | about 16 | about 55 sites (4 prod calls, 10 upcast arguments, 2 locals, about 30 test casts and upcasts, fake) | 9 | implementer-senior |
| 9 | about 14 | about 45 calls + 19 `ThrowIfOpen` + 1 local + about 10 test sites | about 10 | implementer-senior |
| 10 | about 18 | 9 prod + about 55 test sites, 4 operations, one test rewritten | 8 | implementer-senior |
| 11 | 3 | 8 edits | 2 | implementer |
| 12 | 2 | doc edits | 0 | implementer |
| 13 | 2 | doc edits | 0 | implementer |
| 14 | 0 | none | 0 | dispatcher |

## Steps

### Step 1 - Types: `WorkspaceBreakers` and the ledger interface
- Files: `RoslynSentinel.Common/CallGuards/WorkspaceBreakers.cs` (new); `RoslynSentinel.Engines.Core.Workspace/ObservedHashLedger.cs`.
- Depends on: none
- Effect: text-neutral (a new type with no users; `ObservedHashLedger` gains an interface it already satisfies).
- Change: `CreateFile` for `public sealed record WorkspaceBreakers(IManualCircuitBreaker Manual, IAutomaticCircuitBreaker Orientation, IUnrecoverableBreaker Unrecoverable);`
  in namespace `RoslynSentinel.Common.CallGuards` (XML doc: the three breaker roles of one workspace manager; holder of existing role types, no wire data).
  `ObservedHashLedger : IObservedContentLedger` (its public `RecordObserved(FilePathWrapper, string)` already matches).
- Done when: `Build` 0 errors.
- Defaults: the record is `public sealed` with positional parameters in the order Manual, Orientation, Unrecoverable; any other member is a RESCOPE.
- Effort: S
- Done: 2acbcc4d

### Step 2 - Accessors on PWM and the fake, snapshot surface rows
- Files: `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`; `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`;
  `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`.
- Depends on: Step 1
- Effect: text-neutral (new public members; nothing uses them yet).
- Change: PWM: `public WorkspaceBreakers Breakers { get; }` assigned once in the constructor right after the three breakers are built (lines 386-388,
  `new WorkspaceBreakers(_mutationBreaker, _orientationBreaker, _unrecoverableBreaker)`); `public IRateLimiter RateLimiter => _rateLimiter;`;
  `public IObservedContentLedger ObservedContent => _observedLedger;` (`Member(operation: addMember)`). Fake: `Breakers` from its existing `_mutationBreaker`, `_orientationBreaker`,
  `_unrecoverableBreaker` fields; `RateLimiter => this;`; `ObservedContent => this;` (it still implements both). Snapshot test: add the three property rows to `ExpectedSurface`.
- Done when: `Build` 0 errors; `RunTest` `PersistentWorkspaceManagerApiSnapshotTests` passes.
- Defaults: if the fake's breaker fields are not assigned before use (the orientation breaker is built in its constructor, line 53), assign `Breakers` at the end of the constructor.
- Effort: S
- Done: 2c552f3f

### Step 3 - Accessors on `IWorkspaceManager`, snapshot interface-map rows
- Files: `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceManager.cs`; `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`.
- Depends on: Step 2
- Effect: text-neutral.
- Change: add `WorkspaceBreakers Breakers { get; }`, `IRateLimiter RateLimiter { get; }`, `IObservedContentLedger ObservedContent { get; }` to `IWorkspaceManager`
  (it still inherits the five role interfaces until Steps 6 to 10; `using ...CallGuards` and `...OperationLedger` are already there). The snapshot test's `CollectInterfaceMaps` (line 231)
  gains three `IWorkspaceManager.get_*` rows: add them to `ExpectedInterfaceMaps`. The `DispatchProxy` manager in `ValidateAndApplyServiceTests` needs no change.
- Done when: `Build` 0 errors; `RunTest` `PersistentWorkspaceManagerApiSnapshotTests` passes.
- Defaults: row text copies the format of the existing rows; run the test and take the diff it prints.
- Effort: S
- Done: 50e76c54

### Step 4 - DI resolves the five roles from the accessors
- Files: `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`; `RoslynSentinel.Tests.Server/PersistentWorkspaceRegistrationTests.cs`.
- Depends on: Step 3
- Effect: text-neutral for tools (same objects); DI now returns the role object instead of the manager for these five types.
- Change: `AddWorkspaceRoles`: remove the five role types from `WorkspaceRoleTypes` (array at lines 113-131, elements 115-130) and add one list that maps each of them to its selector on `IWorkspaceManager`
  (`Breakers.Manual`, `Breakers.Orientation`, `Breakers.Unrecoverable`, `RateLimiter`, `ObservedContent`); register `sp => <IWorkspaceManager>.<selector>` in both the factory overload
  (the source returns the PWM singleton) and the instance overload (`FakeWorkspaceManager` and any other `IWorkspaceManager`). The other roles keep the `IsInstanceOfType` path.
  `PersistentWorkspaceRegistrationTests.EveryRoleInterface_ResolvesToManagerSingleton`: exclude the five roles (they now resolve to the accessor objects).
- Done when: `Build` 0 errors; `RunTest` `PersistentWorkspaceRegistrationTests`, `PersistentWorkspaceManagerApiSnapshotTests` pass.
- Defaults: keep the two public `AddWorkspaceRoles` signatures; one selector list (single definition, checklist item 2).
- Effort: S
- Done: 11242909 (`AccessorRoleTypes` tuple list in `EngineServiceCollectionExtensionsBasic`; the five role types added to the test's `ExcludedFromRoleForwarding`; Step 11 drops them again)

### Step 5 - Registration test T1
- Files: `RoslynSentinel.Tests.Server/PersistentWorkspaceRegistrationTests.cs`
- Depends on: Step 4
- Pairs with: Step 6 (disjoint files; one `Build`/`RunTest` at a time, the dispatcher runs it)
- Effect: text-neutral (tests only).
- Change: add test T1 of the test table, with the fixtures the class already uses (`TestServiceProviderBuilder.BuildWithRealWorkspace()` for PWM and `FakeWorkspaceManager.ReadOnly()` for the fake).
- Done when: `RunTest` `PersistentWorkspaceRegistrationTests` passes.
- Defaults: if the class's fixtures cannot resolve the five roles, use the helper the class's existing tests use for the same purpose; do not widen `InternalsVisibleTo`.
- Effort: S
- Done: 8e7e7cdd

### Step 6 - Rate limiter: callers, interface, forwarder
- Files: `RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs` (355, 420); `RoslynSentinel.Services.Basic/Docs/DocumentationService.cs` (351);
  `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/RunTestTests.cs` (436); `RoslynSentinel.Tests.Tools.Basic/DocumentationToolsTests.cs` (473);
  `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceManager.cs`; `PersistentWorkspaceManager.cs`; `FakeWorkspaceManager.cs` (no change expected: it keeps `IRateLimiter`);
  `PersistentWorkspaceManagerApiSnapshotTests.cs`.
- Depends on: Step 4
- Effect: text-neutral (same limiter object; PWM and `IWorkspaceManager` no longer are an `IRateLimiter`: owner exception Q16).
- Change: (1) enable `RetargetForwarderCallers`; `dryRun` on `PersistentWorkspaceManager`, `memberNames: ["CheckRateLimit"]`; fixups per the Fixups rule (`WorkspaceBuildTestService.cs:*` and
  `DocumentationService.cs:*` -> `_workspaceManager.RateLimiter`; the two test sites by `File:Line`); apply. The four calls in `FakeWorkspaceManagerRateLimitTests` use the fake's own public
  `CheckRateLimit` and stay. (2) `ReplaceSnippet`: remove `IRateLimiter` from `IWorkspaceManager`'s and PWM's base lists (`IWorkspaceManager.cs:21-22`, `PersistentWorkspaceManager.cs:47`).
  (3) `Member(operation: remove, memberName: CheckRateLimit)` on PWM (line 1774). (4) Snapshot test: remove the `CheckRateLimit` surface row and the `IRateLimiter` interface-map row;
  `ExpectedInterfaceCount` 20 -> 19.
- Done when: `Build` 0 errors; `RunTest` `PersistentWorkspaceManagerApiSnapshotTests`, `FakeWorkspaceManagerRateLimitTests`, `PersistentWorkspaceRegistrationTests`, `RunTestTests`, `DocumentationToolsTests` pass;
  `Search(mode: text, query: "_workspaceManager\.CheckRateLimit|workspaceManager\.CheckRateLimit")` has no hit.
- Defaults: if `RetargetForwarderCallers` refuses a site for a reason the map cannot fix, edit that site with `ReplaceSnippet` and say so; if it refuses the whole route, report `TOOL-GAP:` and use `ReplaceSnippet` batches (RESCOPE).
- Effort: M
- Done: 17a92cc9 (first live apply of `RetargetForwarderCallers` with `callSiteFixups`: 5 sites retargeted, 3 production and 2 test; the dry run matched the apply; the tool also listed a no-op `FakeWorkspaceManager.cs:398`; both test receivers are `FakeWorkspaceManager`, retargeted to `.RateLimiter` anyway so the Done-when search is clean; the apply marked the forwarder `[Obsolete]`, then `Member(remove)` deleted it)

### Step 7 - Rate limiter accessor test T3
- Files: `RoslynSentinel.Tests/FakeWorkspaceManagerRateLimitTests.cs`
- Depends on: Step 6
- Pairs with: Step 8 (disjoint files)
- Effect: text-neutral (tests only).
- Change: add test T3.
- Done when: `RunTest` `FakeWorkspaceManagerRateLimitTests` passes.
- Defaults: the existing fixture of that class.
- Effort: S
- Done: 314e4aad

### Step 8 - Automatic and unrecoverable breakers: callers, interfaces, forwarders
- Files (production): `WorkspaceReadNavigationService.cs` (1414, 1434); `OperationBlobHelper.cs` (48, and the comment at 46 that says the call compiles only while `IWorkspaceManager` carries the role);
  `ValidateAndApplyService.cs` (262, and the comment at 257-258); `AsyncifyService.cs` and `CommentingService.cs` (10 `WriteBatchBlobOrTripAsync` upcast arguments: Asyncify 371, 909, 1156, 1338, 1532, 1931,
  3075, 3317, 3551; Commenting 326); `ServerStatusTools.cs` (120-121: the automatic and unrecoverable locals; 119 is the manual one, Step 9); `IWorkspaceManager.cs`; `PersistentWorkspaceManager.cs`
  (forwarders at 3392-3397 and 3420-3432); `FakeWorkspaceManager.cs` (459-467).
  Files (tests): `OrientationBreakerTests.cs`, `UnrecoverableBreakerTests.cs`, `HaltStampFilterTests.cs`, `WireGoldenTests.cs`, `StaleReadGuardTests.cs`, `PersistentWorkspaceManagerApiSnapshotTests.cs`.
  (The two test callers of `WriteBatchBlobOrTripAsync` in `OperationBlobWriterTests.cs` already pass a `RecordingBreaker`, which is role-typed: no edit.)
- Depends on: Step 6 (shared PWM, interface and snapshot files)
- Effect: text-neutral (same breaker objects; owner exception Q6 for these two interfaces).
- Change: (1) `RetargetForwarderCallers` `dryRun` with `memberNames: ["Trip", "RecordSearchOutcome"]`; fixups -> `<receiver>.Breakers.Unrecoverable` for `Trip`, `<receiver>.Breakers.Orientation` for
  `RecordSearchOutcome`; apply. (2) `ReplaceSnippet` batch (max 20 edits per call; `oldContent` = `_workspaceManager, "<tool name>"` is unique per site, no `matchLine` needed) for the 10 upcast arguments:
  `_workspaceManager` -> `_workspaceManager.Breakers.Unrecoverable`. (3) `ServerStatusTools.cs:120-121`: read the two locals from `_workspaceManager.Breakers`; the comment at 117 and the manual
  local (119) are Step 9. (4) Remove `IAutomaticCircuitBreaker` and `IUnrecoverableBreaker` from `IWorkspaceManager`'s, PWM's and the fake's base lists (`ReplaceSnippet`); `Member(remove)` PWM's two forwarder blocks
  and the fake's explicit `IAutomaticCircuitBreaker` / `IUnrecoverableBreaker` implementations (its `Breakers` returns the real objects). (5) Apply the Compile-error-driven rule to the test files: about 18 explicit casts
  (`OrientationBreakerTests` 44, 57, 71, 86, 133; `UnrecoverableBreakerTests` 118, 188; `HaltStampFilterTests` 192, 201, 213, 214, 236, 284, 288; `WireGoldenTests` 286, 355, 396; `StaleReadGuardTests` 222) and the implicit
  upcasts `IUnrecoverableBreaker x = manager;` (`UnrecoverableBreakerTests` 47, 163, 181, 198) become `manager.Breakers.Unrecoverable` / `.Orientation`. (6) Snapshot test: remove the `RecordSearchOutcome` surface row and the
  interface-map rows of the two interfaces; `ExpectedInterfaceCount` 19 -> 17.
- Done when: `Build` 0 errors; `RunTest` `OrientationBreakerTests`, `UnrecoverableBreakerTests`, `HaltStampFilterTests`, `WireGoldenTests`, `StaleReadGuardTests`, `PersistentWorkspaceManagerApiSnapshotTests`,
  `PersistentWorkspaceRegistrationTests` pass; `Search(mode: text, query: "\((IUnrecoverableBreaker|IAutomaticCircuitBreaker)\)", includeTests: true)` has no hit.
- Defaults: sites that cast the fake, not PWM, use the same `.Breakers` path; a site this list does not name is fixed the same way and listed in the report; PWM's throwing `ICircuitBreaker` members and
  `AmbiguousBreakerView` stay until Step 9 (the manual breaker is the last one that needs them); the comments at `OperationBlobHelper.cs:46` and `ValidateAndApplyService.cs:257-258` are reworded to say the call goes through
  `Breakers.Unrecoverable`.
- Effort: M
- Done: 2d3178da (`RetargetForwarderCallers` retargeted 4 real production sites plus 9 no-ops; it refuses cast receivers as `NonSimpleReceiver` and ignores fixups for them, so the 18 test casts and upcasts were `ReplaceSnippet` batches; the `typeof(IUnrecoverableBreaker)` / `typeof(IAutomaticCircuitBreaker)` hits in `PersistentWorkspaceRegistrationTests`, `EngineServiceCollectionExtensionsBasic` and `UnrecoverableBreakerTests:217` are not casts; `ExcludedFromRoleForwarding` entries stay for Step 11)

### Step 9 - Manual breaker: callers, interface, forwarders, ambiguity members
- Files (production): `AsyncifyService.cs` (CheckBreaker 8, RecordBatchOutcome 9, GetBreakerStatus 9, `ThrowIfOpen` 9, line 3601), `AsyncifyTools.cs` (`ThrowIfOpen` 9), `CommentingService.cs`
  (RecordBatchOutcome 1, GetBreakerStatus 2, `ThrowIfOpen` 1); `ServerStatusTools.cs` (119 and the comment at 117); `IWorkspaceManager.cs`; `PersistentWorkspaceManager.cs` (the remaining breaker block 3352-3432,
  `AmbiguousBreakerView`); `FakeWorkspaceManager.cs` (manual members `CheckBreaker`, `GetBreakerDirective`, `GetBreakerSeverity`, `GetBreakerStatus`, `RecordBatchOutcome`, the explicit `Reset` / `IsTripped` / `StateMessage`,
  and the `ICircuitBreaker` throwers; lines 380, 403-405, 452, 454-458).
  Files (tests): `OrientationBreakerTests.cs` (110, 132: `IManualCircuitBreaker manualBreaker = workspaceManager;`), `UnrecoverableBreakerTests.cs` (169, 204), `HaltStampFilterTests.cs` (168, 171), `WireGoldenTests.cs` (403),
  `StaleReadCommentingTests.cs` (164), `SentinelAsyncifyToolsTests.cs` (331), snapshot test.
- Depends on: Step 8
- Effect: text-neutral (owner exception Q6 for `IManualCircuitBreaker`).
- Change: (1) `RetargetForwarderCallers` `dryRun`, `memberNames: ["CheckBreaker", "RecordBatchOutcome", "GetBreakerStatus"]`; fixups `<receiver>.Breakers.Manual`; apply. Fake-typed receivers
  (`HaltStampFilterTests:168`, `WireGoldenTests:403`) are not listed by the PWM dry run: the Compile-error-driven rule fixes them. (2) The 19 `_workspaceManager.ThrowIfOpen()` calls (extension on `IManualCircuitBreaker`;
  sites from `Search(mode: references)` on `ManualCircuitBreakerExtensions.ThrowIfOpen`): `ReplaceSnippet` batches with `matchLine`, `_workspaceManager.ThrowIfOpen` -> `_workspaceManager.Breakers.Manual.ThrowIfOpen`.
  (3) `AsyncifyService.cs:3601-3602` and `ServerStatusTools.cs:117-119`: read from `_workspaceManager.Breakers.Manual` (drop the local and its "compiles only while" comment). (4) Remove `IManualCircuitBreaker` from
  `IWorkspaceManager`'s, PWM's and the fake's base lists; `Member(remove)` PWM's remaining breaker members (manual forwarders, `AmbiguousBreakerView`, the explicit `ICircuitBreaker.IsTripped` / `StateMessage`
  throwers) and the fake's manual members and `ICircuitBreaker` throwers listed above, keeping its `EnforceRateLimits` and ledger members. (5) Snapshot test: remove the five manual surface rows (`CheckBreaker`, `GetBreakerDirective`, `GetBreakerSeverity`, `GetBreakerStatus`, `RecordBatchOutcome`)
  and the `IManualCircuitBreaker` and `ICircuitBreaker` interface-map rows; `ExpectedInterfaceCount` 17 -> 15.
- Done when: `Build` 0 errors; `RunTest` `SentinelAsyncifyToolsTests`, `StaleReadCommentingTests`, `OrientationBreakerTests`, `UnrecoverableBreakerTests`, `HaltStampFilterTests`, `WireGoldenTests`,
  `PersistentWorkspaceManagerApiSnapshotTests`, `PersistentWorkspaceRegistrationTests` pass; `Search(mode: text, query: "AmbiguousBreakerView")` has no hit;
  `Search(mode: text, query: "\(IManualCircuitBreaker\)|IManualCircuitBreaker \w+ = ", includeTests: true)` has no hit.
- Defaults: `GetBreakerSeverity` / `GetBreakerDirective` (`[Obsolete]`, no production callers) stay on the interface and the concrete breaker; any other site is fixed the same way and listed in the report.
- Effort: M
- Done: 96fa40bc (`RetargetForwarderCallers` 35 real sites in one apply: 27 + 3 services, 5 tests; the 19 `ThrowIfOpen` `matchLine` batch validated and applied first try; PWM's `GetBreakerSeverity` / `GetBreakerDirective` forwarders were deleted too; the `IManualCircuitBreaker` locals in `OrientationBreakerTests` 110 and 132 stay by design, now assigned from `Breakers.Manual`)

### Step 10 - Observed ledger: callers, interface, forwarder, parity test
- Files (production): `WorkspaceFileEditService.cs` (739, 751, 872, 888); `WorkspaceReadNavigationService.cs` (472, 533, 620, 1322); `ObservedContentExtensions.cs` (32);
  `IWorkspaceManager.cs`; `PersistentWorkspaceManager.cs` (`RecordObserved`, 524); snapshot test.
  Files (tests): the 12 files with `RecordObserved` sites: `StaleReadGuardTests` 14, `StaleReadEngineToolsTests` 12, `StaleReadWriteToolsTests` 10, `StaleReadLedgerRefreshTests` 7, `FoldPendingGuardTests`,
  `CreateFileDeleteFileTests`, `RenameSymbolRenamesFileTests`, `ReplaceRangeTests`, `ObservedContentLedgerFakeParityTests`, and the 4 cast sites `StaleReadCommentingTests` 90 and 135,
  `StaleReadAsyncifyTests` 154, `StaleReadBatchEngineTests` 114.
- Depends on: Step 9 (shared files)
- Effect: text-neutral (same ledger object; owner exception Q17).
- Change: (1) `RetargetForwarderCallers` `dryRun`, `memberNames: ["RecordObserved"]` only (`TryGetObservedHash` stays internal and unchanged); fixups `<receiver>.ObservedContent` (production `File:*` ->
  `_workspaceManager.ObservedContent`, and `workspaceManager.ObservedContent` in `ObservedContentExtensions.cs`); apply. (2) Remove `IObservedContentLedger` from `IWorkspaceManager`'s and PWM's base lists; `Member(remove)` PWM's
  public `RecordObserved` (the `TryGetObservedHash` and `RemoveObservedForAllAgents` forwarders and the private `RefreshObservedForWriter` stay). The fake keeps `IObservedContentLedger`. (3) `ObservedContentLedgerFakeParityTests`:
  line 44 `persistent.RecordObserved` goes through `persistent.ObservedContent`; delete the whole method `IWorkspaceManager_FakeAndPersistent_ComposeIObservedContentLedger` (lines 84-95, which asserts the opposite of this plan); the retargeted
  `RecordObserved_FakeAndPersistent_YieldEqualHashForSameText` now covers the accessor on both managers (this replaces the earlier T4); update the class header comment (line 2). (4) Snapshot test: remove the `RecordObserved` surface row and the interface-map row; `ExpectedInterfaceCount` 15 -> 14.
- Done when: `Build` 0 errors; `RunTest` `StaleReadGuardTests`, `StaleReadEngineToolsTests`, `StaleReadWriteToolsTests`, `StaleReadLedgerRefreshTests`, `ObservedContentLedgerStoreTests`, `ObservedContentLedgerFakeParityTests`,
  `StaleReadCommentingTests`, `StaleReadAsyncifyTests`, `StaleReadBatchEngineTests`, `PersistentWorkspaceManagerApiSnapshotTests`, `PersistentWorkspaceRegistrationTests` pass;
  `Search(mode: text, query: "\(IObservedContentLedger\)", includeTests: true)` has no hit.
- Defaults: `RecordWholeFileObservedAsync` (extension on `IWorkspaceManager`, 2 callers) is unchanged; any other site is fixed the same way and listed in the report.
- Effort: M
- Done: 04494279 (`RetargetForwarderCallers` retargeted 65 real sites, 9 production and 56 test, in one apply with `File:*` fixups; the first dry run failed CS0103 because `File:*` swapped the fake receiver at `StaleReadGuardTests:710`, fixed with a `File:Line` key; the 4 cast sites were refused as `NonSimpleReceiver` and fixed with a `ReplaceSnippet` batch; the 3 `fake.RecordObserved` sites in the parity test lines 63-78 stay on the fake's own method (per-agent isolation test); `ObservedContentLedgerStoreTests` needed no change, it is typed as the ledger; `IWorkspaceManager_FakeAndPersistent_ComposeIObservedContentLedger` deleted as the plan says; `ExpectedInterfaceCount` 14 confirmed by running the snapshot test)

### Step 11 - Breaker cleanup and the no-role-interface test T2
- Files: `RoslynSentinel.Common/CallGuards/ICircuitBreaker.cs`; `RoslynSentinel.Tests.Server/PersistentWorkspaceRegistrationTests.cs`; `RoslynSentinel.Tests/OperationBlobWriterTests.cs`.
- Depends on: Steps 9 and 10
- Effect: text-neutral (interface hygiene: the three breaker interfaces inherit `IsTripped` / `StateMessage` from `ICircuitBreaker`).
- Change: delete the `new bool IsTripped()` / `new string? StateMessage()` redeclarations on `IManualCircuitBreaker`, `IAutomaticCircuitBreaker`, `IUnrecoverableBreaker` (`ICircuitBreaker.cs:30-31, 69-70, 107-108`);
  update the `ManualCircuitBreakerExtensions.ThrowIfOpen` comment that says the interface-map snapshot of PWM requires the class to declare every member. `RecordingBreaker` (`OperationBlobWriterTests.cs:415`) has explicit
  `IUnrecoverableBreaker.IsTripped` / `StateMessage` (lines 426-427) that become CS0539, and already has explicit `ICircuitBreaker.IsTripped` / `StateMessage` (lines 428-429): delete lines 426-427. In `PersistentWorkspaceRegistrationTests`: drop the dead
  `ICircuitBreaker` entry in `ExcludedFromRoleForwarding` with its "throws Ambiguous" comment and the five entries Step 4 added; add test T2. `Reset()` stays off `ICircuitBreaker`;
  `IAutomaticCircuitBreaker.StateMessage(Func<string, bool>?)` stays.
- Done when: `Build` 0 errors with no new warning against `docs/known-build-warnings.*.txt`; `RunTest` `UnrecoverableBreakerTests`, `OrientationBreakerTests`, `OperationBlobWriterTests`, `PersistentWorkspaceRegistrationTests` pass.
- Defaults: a class that needs an explicit implementation only because of the removed redeclaration is fixed in place, not with a new interface member.
- Effort: S
- Done: 06a21b73 (the `ICircuitBreaker.cs` batch had to include the `RecordingBreaker` deletion in the same `ReplaceSnippet` call, otherwise the compile gate rejected it with CS0539; `ExpectedInterfaceCount` stays 14, the snapshot test passes; T2 added; the full `Tests.Server` fast suite and `LayeringRatchetTests` pass)

### Step 12 - Reference docs
- Files: `docs/current/references/reference_architecture_map.md` (lines 196-199 and 281-282: PWM no longer implements the roles; the field is `_observedLedger`; also the project-table row near line 26 if it names the roles); `docs/current/references/reference_common_family_map.md`
  (row for `WorkspaceBreakers` near 112-113; `IWorkspaceManager` row near 342).
- Depends on: Step 11
- Pairs with: Step 13 (disjoint files)
- Effect: text-neutral (docs).
- Change: as listed. `docs/known-services-namespace-users.txt` is unchanged unless `Build` or `LayeringRatchetTests` says otherwise (then add it to this step and run `LayeringRatchetTests`).
- Done when: the files are edited and read back consistent with the source (`Search` for each named member).
- Defaults: wording follows the surrounding doc; only the facts above change.
- Effort: S
- Done: 9f60c912 (new `WorkspaceBreakers` row in the family map; the stale "moved to `RoslynSentinel.Engines.Workspace/`" text at `reference_common_family_map.md` line 61 is outside this step and left as is; `known-services-namespace-users.txt` unchanged, layering ratchet green)

### Step 13 - Proposal and follow-up record
- Files: `docs/current/proposals/proposal_pwm_composition_facade.md`; `docs/current/INBOX.md`.
- Depends on: Step 11
- Pairs with: Step 12 (disjoint files)
- Effect: text-neutral (docs).
- Change: proposal P2: mark done in part with the plan link; correct the text (`ResolveFromWire` is an `ISolutionProvider` member and `CountLines` is a private chokepoint helper, neither belongs to `ISymbolResolver`; PWM is in
  `RoslynSentinel.Engines.Core.Workspace`; open question 2 answered the other way; `WorkspaceBreakers` members are `Manual`, `Orientation`, `Unrecoverable`); record the follow-up for `IScopedOperationLedger` (opener logic into its own
  object) and `ISymbolResolver` (`ResolveFromWireAsync` needs the active tool surface and a solution source). INBOX: one line for that follow-up (format per its header).
- Done when: the files are edited.
- Defaults: wording follows the surrounding doc.
- Effort: S
- Done: 10008bab (proposal Status line, Progress table, P2 phase text, code-sketch comment and open question 2; INBOX line for the follow-up)

### Step 14 - Final verification (dispatcher, plain calls)
- Files: none
- Depends on: Steps 1 to 13
- Effect: none.
- Change: `Build` (0 errors, warnings against `docs/known-build-warnings.*.txt`), then one filtered `RunTest` per project that contains an edited test file (`Tests`, `Tests.Server`, `Tests.Common`,
  `Tests.Tools.Basic`, `Tests.Tools.Basic.BuildRunTest`, `Tests.Battery.Basic`, `Tests.Asyncify`, `Tests.Engines.Advanced`), filtered to the test classes named in the steps; no solution-wide run (the nightly covers it).
  T2 and the snapshot test already pin that the base lists carry none of the five role interfaces.
- Done when: all the above pass; failures are reported against the baseline pin.
- Defaults: a failure outside the named classes and the nightly list is reported as new.
- Effort: S
- Done: close commit (Build 0 errors, 75 warnings = baseline; filtered runs: Tests 59, Tests.Common 58, Tests.Tools.Basic 158, Tests.Tools.Basic.BuildRunTest 25 (suite full), Tests.Engines.Advanced 6, Tests.Battery.Basic 15, Tests.Asyncify project 160, Tests.Server fast 1498 passed / 34 skipped, Tests.Ratchets fast 125 passed / 1 skipped; 0 failures. Remaining hits of the "no hit" searches are `typeof(...)` in registration tests and `AccessorRoleTypes`, plus the `IManualCircuitBreaker` locals in `OrientationBreakerTests` assigned from `Breakers.Manual`; no cast, no `AmbiguousBreakerView`, no `CheckRateLimit` forwarder call)

## Tests (checklist items 8-11)

| ID | Name (class.method) | Layer | Behaviour covered | Fixture | Asserts | Pass criterion | Heavy fixture justification |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T1 | `PersistentWorkspaceRegistrationTests.FiveRoles_ResolveToTheManagersAccessorObjects` | engine | Q7: each of the five role types resolves from DI to the accessor object, for PWM and for the fake; never null | the class's fixtures: `TestServiceProviderBuilder.BuildWithRealWorkspace()` and `FakeWorkspaceManager.ReadOnly()` | `Is.Not.Null`; `Is.SameAs(manager.Breakers.Manual)` (and `.Orientation`, `.Unrecoverable`, `RateLimiter`, `ObservedContent`) | all ten resolutions non-null and the same instance | real PWM is the registration under test (the class already uses it) |
| T2 | `PersistentWorkspaceRegistrationTests.IWorkspaceManager_InheritsNoneOfTheFiveRoleInterfaces` | engine | Q6, Q16, Q17: no role is reachable by cast any more (added in Step 11, after the last removal) | none (reflection) | `typeof(IWorkspaceManager).GetInterfaces()` and `typeof(PersistentWorkspaceManager).GetInterfaces()` contain none of the five | empty intersection | none |
| T3 | `FakeWorkspaceManagerRateLimitTests.RateLimiterAccessor_HonoursEnforceRateLimits` | engine | the fake's `RateLimiter` keeps its `EnforceRateLimits` gate | `FakeWorkspaceManager.ReadWrite()` | `fake.RateLimiter.CheckRateLimit(...)` is null when the flag is off and non-null past the limit when on | both cases hold | none |
| existing | `ObservedContentLedgerFakeParityTests.RecordObserved_FakeAndPersistent_YieldEqualHashForSameText` (retargeted to `ObservedContent` in Step 10) | engine | Q17: `ObservedContent.RecordObserved` reaches the ledger on both managers | the class fixture (real PWM and fake) | `TryGetObservedHash` true on both, hashes equal | equal | existing class fixture |
| existing | `PersistentWorkspaceManagerApiSnapshotTests` (surface, interface maps, `ExpectedInterfaceCount`) | engine | Q6/Q16/Q17 exceptions reflected in the baseline | existing | existing asserts, rows edited per step | green after every step | existing |
| existing | `OrientationBreakerTests`, `UnrecoverableBreakerTests`, `HaltStampFilterTests`, `WireGoldenTests`, `StaleReadGuardTests`, `StaleRead*` | engine/server | behaviour unchanged through the accessors | existing | existing | green after Steps 8 to 10 | existing |

Every Decision-log behaviour maps to a test: Q7 -> T1; Q6/Q16/Q17 -> T2 and the snapshot test; Q2 (accessor shape) -> T1; Q17 -> the retargeted parity test; Q10 (fake gate) -> T3; Q3 -> existing `ObservedContentLedgerStoreTests`.
No text asserts; no out-of-process work; no eval or measurement; no schema, description or response-size change (no tool surface edit), so no budget delta. Test paths: `Tests.Server` holds
`PersistentWorkspaceRegistrationTests`; `Tests` holds the snapshot, parity, rate-limit and `OperationBlobWriterTests`.

## Out of scope
`IScopedOperationLedger` (opener logic moves into its own object) and `ISymbolResolver` (`ResolveFromWireAsync` needs the active tool surface and a solution source) - follow-up plan, recorded in Step 13.
`ResolveFromWire(string?)` (an `ISolutionProvider` member) and `CountLines` (private, chokepoint only) stay on PWM. The dead `ScopedOperationLedgerEngine` DI registration. Consumers taking the narrow role instead of
`IWorkspaceManager` (later, by slices). The rest of the fake shrink and its parity tests. P3 to P7.

## Risks and open decisions
Open: none (Q2, Q3, Q6, Q8, Q9, Q13, Q16, Q17 settled; implementer defaults in Decision).
- Step 6 is the first apply of `RetargetForwarderCallers` with fixups (probe was dry-run only): a refusal there is a RESCOPE to `ReplaceSnippet` batches for that role.
- The `ExpectedInterfaceCount` values after each step (19, 17, 15, 14) come from counting the interfaces, not from a run; the steps say to confirm by running the test.
- Deferred to the follow-up plan: Q4, Q5 and their public-API exceptions.

# Plan: move IScopedOperationLedger and ISymbolResolver off PersistentWorkspaceManager and IWorkspaceManager

**Status:** IMPLEMENTED 2026-12-18. 02b3a732d, 2ced38894, b2936f25e, 88b5906f9, 51bf8294f, 5ef1c070b, 365a82194, 4efdb989d, 6b16b86ad; `IScopedOperationLedger` and `ISymbolResolver` are off PWM and `IWorkspaceManager`, reached through `OperationLedger` and `Symbols`.

**Part of:** [proposal_pwm_composition_facade.md](../../proposals/proposal_pwm_composition_facade.md), phase P2 follow-up (the two roles the closed plan [plan_pwm_p2_role_interface_removal.md](plan_pwm_p2_role_interface_removal.md) cut).

## Problem
PWM (`RoslynSentinel.Engines.Core.Workspace`, 3,515 lines) still implements `IScopedOperationLedger` and `ISymbolResolver`;
`IWorkspaceManager` inherits `ISymbolResolver` but never inherited the ledger interface (consumers reach the ledger by cast or `as`
on the instance: 2 casts and 2 `as` in production, 15 test sites in 9 files). The closed P2 plan moved the breakers, `IRateLimiter` and
`IObservedContentLedger` behind accessors (`Breakers`, `RateLimiter`, `ObservedContent`). These two were cut: the ledger's opener
logic (`_ledgerOpener*` fields, `ScopedLedgerOpenerConflict`, the `TryOpen` decorator) must live in its own object, and
`ResolveFromWireAsync` is a method on PWM that needs only a committed-solution delegate and an optional `ActiveToolSurface.IsCallable`
predicate. Source: the proposal's P2 follow-up row, INBOX line 63 (2026-12-18). The two `as` sites (`AdminTools`, `IdleRestartMonitor`) turn
silently null the moment PWM drops the interface, so they move in the same step as the removal.

## Original intent
- **Goal:** PWM and `IWorkspaceManager` stop implementing/inheriting `IScopedOperationLedger` and `ISymbolResolver`; each role is reached
  through an accessor (`OperationLedger`, `Symbols`) on the hub, backed by its own object, and DI resolves it from the accessor, never by a
  type test (the closed P2 plan's pattern).
- **Non-goals:** kernel and lock-free reads (P3), state helpers (P4), kernel-dependent roles (P5), watcher and chokepoint (P6/P7),
  shrinking `FakeWorkspaceManager` beyond what compiles, `ResolveFromWire(string?)` (an `ISolutionProvider` member), `CountLines`,
  the three `[Obsolete]` `IWorkspaceManager` members (`ResolveByDocCommentIdAsync`, `ResolveSymbolAsync`, `TrackSymbol`).
- **Hard requirements:** each step leaves a green build; ledger and resolver behaviour unchanged; the two `as` sites never silently turn
  null on the real PWM; the public-API removals are owner-approved (Q1).
- **Aims:** consumers inject the narrow role instead of reaching through `IWorkspaceManager` (later, by slices).
- **Why:** composition facade target state: PWM is one object to construct and discover from, roles are named properties.
- **Parent target state:** PWM implements only the 4 core interfaces and exposes every other role as a named property
  ([proposal](../../proposals/proposal_pwm_composition_facade.md), "Target shape"). This plan is interim: the roles are still built inside PWM
  and `IWorkspaceManager` carries the accessors until a later phase moves consumers to the narrow role.

## Decision
- 2026-12-18 Scope: this plan covers the P2 follow-up, both roles (owner, dialog).
- 2026-12-18 Q1 (owner exception, dialog): PWM drops `IScopedOperationLedger` and `ISymbolResolver` and the optional `ledger` constructor
  parameter; `IWorkspaceManager` drops `ISymbolResolver` and gains the accessors `OperationLedger` and `Symbols`. The
  `PersistentWorkspaceManagerApiSnapshotTests` baseline is edited in the same commits. Why: same exception as the closed P2 plan; nobody
  passes the parameter (grounding 2026-12-18: no `ledger:` argument and no second positional argument anywhere).
- 2026-12-18 Q2 (owner, dialog): one plan for both roles. Why: they share PWM, `IWorkspaceManager`, DI and the snapshot test and neither
  depends on the other's outcome.
- 2026-12-18 Q3 (settled by the closed P1 plan's D7 "ledger moves in P2", reported not asked): `IScopedOperationLedger` is registered in
  `AddPersistentWorkspace` as an accessor forward once it leaves PWM. The `ledger` constructor parameter goes first (Step 1), else the
  registration is a DI cycle (hypothesis from the D7 comments at `EngineServiceCollectionExtensionsBasic.cs:111` and
  `PersistentWorkspaceRegistrationTests.cs:19`; Step 1 removes the cause either way). `ScopedOperationLedger_IsNotRegistered` flips in Step 5.
- 2026-12-18 Implementer defaults (reported, not asked; each is repeated in its step):
  - Q4 ledger object: a new `internal sealed class OpenerTrackingLedger : IScopedOperationLedger` in `Engines.Core.Workspace`, built in the PWM
    constructor around a `ScopedOperationLedgerEngine` and the PWM logger. It owns the three opener fields, `TryOpen` (MultiAgent refusal and
    opener recording) and `OpenerConflict()` (the former `ScopedLedgerOpenerConflict`). PWM keeps the concrete type privately for the chokepoint
    (`OpenerConflict()` at the opener check, `IsBlocked` at the blocked-target check) and exposes it typed as the interface, as `ObservedHashLedger`.
  - Q5 resolver object: the existing public `SymbolResolver` (Engines.Core.Workspace, 38 lines) implements `ISymbolResolver`. Its constructor changes
    from `IWorkspaceManager` to `Func<CancellationToken, Task<Solution>> getCommittedSolution, Func<string, bool>? isCallable = null`;
    `ResolveFromWireAsync` moves into it (a call to `SymbolWireResolver.ResolveAsync` with its own `ResolveSymbolAsync`). PWM builds it with
    `ct => GetSolutionAsync(ReadSource.Committed, ct)` and `_activeToolSurface is null ? null : _activeToolSurface.IsCallable`; no DI change
    (`ActiveToolSurface` is already a PWM constructor parameter). PWM keeps `_symbolResolver` for the three obsolete members.
  - Q6 consumers reach the roles through the `IWorkspaceManager` accessors now, not by injecting the narrow role (same as the closed P2 plan's
    open question 2; the sweep to injection is later).
  - Q7 fake: `FakeWorkspaceManager` stops implementing `IScopedOperationLedger` and `ISymbolResolver`. `OperationLedger` returns its existing bare
    `ScopedOperationLedgerEngine` (no opener check: fake shrink is a non-goal; a MultiAgent-mode difference could only show in fake-backed tests
    and none tests the opener); `Symbols` returns a production `SymbolResolver` over the fake's solution (matches the proposal's test-double
    table: production object over an in-memory solution). The fake's hand-copied `ResolveFromWireAsync` is deleted.
  - Q8 the dead `ScopedOperationLedgerEngine` DI registration (`EngineServiceCollectionExtensionsAdvanced.cs:59`) stays (closed P2 plan Q15).
  - Q10 placement (checklist item 14): the proposal's "Placement" bullet says `Common/Workspace/`, internal; the new object goes in `Engines.Core.Workspace` (beside `ObservedHashLedger`, where PWM lives) per CLAUDE.md ("other new code goes to its area's project"). Removing the `ledger` constructor parameter replaces the proposal's roles-record overload as the swap seam for now; nobody uses the seam today and P3+ can add the record overload.
  - Q11 no direct `OpenerTrackingLedger` unit test: its behaviour is code moved verbatim and is pinned end to end by `ScopedLedgerOperatingModeTests` (6) and the blocking and refusal tests through the real PWM; a direct test would need the same static `AgentOperatingModeOptions` setup.
  - Q9 `PersistentWorkspaceManagerApiSnapshotTests` and `PersistentWorkspaceRegistrationTests` are edited in the step that changes the surface;
    `ExpectedInterfaceCount` (14 today) is confirmed by running the test (expected 13 after Step 6, 12 after Step 7), not trusted.
  - Checklist item 15: the snapshot rows are hand-edited because the test pins the surface on purpose and prints the diff when it moves.
- 2026-12-18 Tool probe (plan-design phase 4): `ReplaceSnippet(action: validate, batchEdits)` with the three production cast/`as` sites
  (`AdminTools.cs`, `CoreRefactoringService.cs`, `WorkspaceFileEditService.cs`; `oldContent` unique per site, no `matchLine`): all three edits matched
  and the compile check ran; it failed only with CS1061 (`OperationLedger` missing on `IWorkspaceManager`), the expected state before Step 4. That is
  the route for every cast, `as`, and `ResolveFromWireAsync` receiver edit (sites are casts, which `RetargetForwarderCallers` refuses as
  `NonSimpleReceiver`, and a handful of calls). `Member(operation: remove)` on a forwarder is used after callers are rewritten and the interface is out
  of the base lists (the closed P2 plan's probe: it refuses while callers exist). A second probe (same date, `validate`) removed the fake's base-list entry and its six explicit ledger members in one batch: no CS0540/CS0535, only the caller errors Step 6 rewrites first.
- 2026-12-18 Item 7 (simplest alternative): put the opener logic into `ScopedOperationLedgerEngine` (Common) itself, one type fewer. Rejected: it
  needs a logger and the call context inside `Common`, adds new logic to Common (checklist item 4), and changes bare-engine behaviour in
  `AdminToolsLedgerTests` / `ExternalFileDriftMissTests` under MultiAgent. Simplest accepted: accessors plus the two small objects; no new Common type.
- 2026-12-18 Direction check: no change of direction (accessors on `IWorkspaceManager`, same shape as the closed P2 plan). One growth item listed, not
  asked: the fake stops implementing the two interfaces and its hand-copied resolver path is deleted (consequence of the proposal's test-double table).

- 2026-12-18 Readiness (plan-design): independent review clean at 26c562efe (round 1: 3 blocking and 11 non-blocking findings, all fixed; round 2 by the same reviewer: all fixed, no blocking; its two non-blocking items, the Step 6 Done-when regex and the missing TODO.md entry, were fixed in this commit).
- 2026-12-18 Final direction check: no change of direction beyond the entries above (accessors on `IWorkspaceManager`, the placement and constructor-seam choices Q10, the fake no longer implementing the two interfaces); the parent proposal's Progress table row is updated in this commit.

## Execution rules
Run mode: Batched. Ten steps; Steps 6 and 7 are `implementer-senior` (more than the depth lane's 3-file cap) and every step shares `IWorkspaceManager.cs`,
PWM, `FakeWorkspaceManager` or the snapshot test with its neighbours, so one orchestrator runs them in order; the only pairs are Step 3 with Step 4 and
Step 8 with Step 9.

- **Baseline pin:** the commit `master` is at when the run starts (record `Git(log)` HEAD in the tracker; at design time it was `edb13daf3`). The SessionStart hook on 2026-12-18 reported the nightly
  full run at f48bdb1b with 1 failing test, `Test_Literals_AreDeclared` (results `C:\tmp\rs-testtrees\_results\f48bdb1b-20261218-060002-36520`). CLAUDE.md's
  baseline is 0 failures, so report any failure outside that one as new and that one as pre-existing.
- **Overlap:** no plan touches PWM, the ledger or the resolver. `plan_tool_migration` is IN PROGRESS (its steps 1, 2 and 3.1 landed 2026-12-18, session `a1e51173b6b207ee1`'s trailer) and its later slices rewrite tool classes including `AdminTools`
  (S-B slice); it also edited `reference_architecture_map.md` (Step 9 edits the same file). Rule: at run start `Git(status)` and `Git(log, paths: AdminTools.cs, reference_architecture_map.md)`; if either file is dirty or a
  slice is mid-flight, ask the owning session through `peer-coordination` (`OWNS`/`HOLD`) before Step 6 (AdminTools line 98) or Step 9; otherwise edit and commit only this run's files (`Git` scope `listed`).
  `plan_tool_boundary_design` (APPROVED, not started) rebases over these one-line changes. `plan_prebuild_and_idle_stale_server_restart` (IN PROGRESS, one open observation item) owns `IdleRestartMonitor`; Step 6 changes one line there.
  Peers on 2026-12-18 (`ListAgents`): `roslynsentinel-53` and `Code metrics split candidates` idle; an uncommitted peer edit in `Tests.Server/ToolReturnShapeRatchetTests.cs` was committed by `7e27694ac` before the final check.
- **Tooling:** every caller rewrite is a `ReplaceSnippet` batch (max 20 edits per call; probe above). Base-list entries are removed with `ReplaceSnippet` on the
  declaration line; forwarders with `Member(operation: remove)` after callers are gone. No `RetargetForwarderCallers`.
- **Compile-error-driven rule (Steps 6 and 7):** after the callers named in the step are rewritten and the interface is removed from `IWorkspaceManager`, PWM and the
  fake, `Build` lists what is left (casts and implicit conversions in sites the step did not name, calls on fake-typed receivers). Fix each the same way
  (receiver + accessor path) and list it in the report. Casts and `as` compile but fail or yield null at run time, so each Done-when also runs a text search.
- **Change ids and undo:** every apply gets its own change id; `UndoChange` only works newest first. The implementer records each id in apply order.
- **No contract skeleton:** the new `OpenerTrackingLedger` is referenced only by PWM and is written in full in Step 1; `SymbolResolver` is an edit of an existing
  class. The last step still searches for `NotImplementedException` over the touched files.
- **Common placement (checklist item 4):** no new type goes into `Common`; the two accessors are members of `IWorkspaceManager` (Common, 56 lines).
  PWM (3,515 lines) and `WorkspaceFileEditService` (2,377 lines) are over 1,500: PWM only shrinks (about 70 ledger and 15 resolver lines out, 30 in), the service gets a one-line edit. No split plan is in progress for either.
- **Hot path (item 5):** accessors return cached fields; the chokepoint's `IsBlocked` goes through one extra forwarder call and `OpenerConflict()` is the same code moved; no allocation added.
- **Read-only seams that must not change:** `ScopedOperationLedgerEngine` (Common, 184 lines), `SymbolWireResolver`, `ResolveFromWire(string?)`, `CountLines`, the three obsolete resolver members' signatures.

Sizing (`.claude/implementer-tiers.json` 2026-12-18; `"tier": 1` = depth D1: 3 files / 15 edits / 1 acceptance / 35 tool calls; `"tier": 3` = sweep S3: 2 operations / 200 files / 500 call sites / 14 projects / 30 tool calls; the file cap counts `.cs` files):

| Step | Files | Edits / sites | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 | 3 (1 new) | new class, 9 PWM edits, 1 snapshot row | 2 | implementer |
| 2 | 3 | 7 edits (SymbolResolver, PWM resolver wiring, fake resolver and the two fake accessors) | 2 | implementer |
| 3 | 1 (new) | 3 tests | 1 | test-writer |
| 4 | 3 | 5 edits | 3 | implementer |
| 5 | 3 | 7 edits, 2 tests | 3 | implementer |
| 6 | about 19 | 4 prod + 15 test sites in 9 test files, 1 base list each in PWM and the fake, 9 PWM members, 6 explicit + 3 public fake members, snapshot rows, 1 registration entry | 10 | implementer-senior |
| 7 | about 10 | 3 prod + 2 test sites, 3 base lists, 2 member blocks, snapshot rows, 1 registration entry | 7 | implementer-senior |
| 8 | 1 | 1 test | 1 | test-writer |
| 9 | 5 (docs, no `.cs`) | doc edits | 0 | implementer |
| 10 | 0 | none | 0 | dispatcher |

## Steps

### Step 1 - Ledger object `OpenerTrackingLedger`; drop PWM's `ledger` constructor parameter
- Files: `RoslynSentinel.Engines.Core.Workspace/OpenerTrackingLedger.cs` (new); `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`; `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`.
- Depends on: none
- Effect: text-neutral (same refusal texts; behaviour moved into a decorator). Public-API: PWM's constructor loses `IScopedOperationLedger? ledger = null` (owner exception Q1).
- Change: `CreateFile` for `internal sealed class OpenerTrackingLedger : IScopedOperationLedger` (namespace `RoslynSentinel.Engines.Core.Workspace`), constructor `(IScopedOperationLedger inner, ILogger logger)`.
  Move into it from PWM (HEAD 6eb23e2fe line numbers): the fields `_ledgerOpenerAgentId`, `_ledgerOpenerAgentType`, `_ledgerOpenerTool` (3435-3437), `ScopedLedgerOpenerConflict()` (3439-3473) as
  `public string? OpenerConflict()` (it reads `inner.OpenOperationName` and logs a warning through the constructor logger), and `TryOpen` (3475-3495: MultiAgent refusal, `inner.TryOpen`, record opener from
  `ToolCallContext.Current`); the eight members `IsBlocked`, `RecordFix`, `RecordUndo`, `TryRelease`, `GetOpenEntries`, `OpenOperationName`, `OpeningChangeId`, `ForceRelease` forward to `inner` (copy the
  one-liners from PWM 3496-3503). Text of both refusal strings is copied unchanged. In PWM: field `_ledger` (3433) becomes `private readonly OpenerTrackingLedger _ledger;` assigned in the
  constructor as `new OpenerTrackingLedger(new ScopedOperationLedgerEngine(), logger)`; remove the `ledger` parameter (389) and its assignment (393); the chokepoint opener check (2103) calls
  `_ledger.OpenerConflict()`; the chokepoint `_ledger.IsBlocked` (2118) is unchanged; PWM's own `TryOpen` and the eight forwarders stay as one-line forwards to `_ledger` (PWM still implements the interface until Step 6);
  delete the three opener fields and `ScopedLedgerOpenerConflict` from PWM; reword the comment at 2102 (it names `ScopedLedgerOpenerConflict`). Snapshot test: the constructor row (line 24) loses `RoslynSentinel.Common.OperationLedger.IScopedOperationLedger, `.
- Done when: `Build` 0 errors; `RunTest` `PersistentWorkspaceManagerApiSnapshotTests`, `ScopedLedgerOperatingModeTests`, `ScopedOperationLedgerBlockingTests`, `ScopedOperationLedgerRefusalTests` pass.
- Defaults: the logger parameter is `ILogger` (PWM passes its `ILogger<IWorkspaceManager>`); any behaviour not copied verbatim is a RESCOPE; `ScopedOperationLedgerEngine` is not edited. `CreateFile` for the new class is the standard route (path not git-ignored, not present: checked 2026-12-18); the edit of `ApplyProposedChangesCoreAsync` must not add a raw formatter (`WhitespaceRatchetTests` is keyed on that member).
- Effort: M; lane: implementer
- Done: 02b3a732d

### Step 2 - Resolver object: `SymbolResolver` implements `ISymbolResolver`
- Files: `RoslynSentinel.Engines.Core.Workspace/SymbolResolver.cs`; `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`; `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`.
- Depends on: Step 1 (shared PWM file)
- Effect: text-neutral (same resolution path; PWM still implements `ISymbolResolver` until Step 7).
- Change: `SymbolResolver : ISymbolResolver`, constructor `(Func<CancellationToken, Task<Solution>> getCommittedSolution, Func<string, bool>? isCallable = null)` replacing the `IWorkspaceManager` parameter; its two
  existing methods call `getCommittedSolution(cancellationToken)` instead of `_workspaceManager.GetSolutionAsync(ReadSource.Committed, ...)`; new
  `public Task<SymbolResolution> ResolveFromWireAsync(string projectName, string docCommentId, CancellationToken cancellationToken, Func<string, string?>? retryCall = null)` =>
  `SymbolWireResolver.ResolveAsync(ResolveSymbolAsync, getCommittedSolution, projectName, docCommentId, cancellationToken, retryCall, isCallable)` (copy the comments at PWM 3404 and 3410). PWM: `_symbolResolver = new SymbolResolver(ct => GetSolutionAsync(ReadSource.Committed, ct), _activeToolSurface is null ? null : _activeToolSurface.IsCallable);`
  at the constructor site (402; `_activeToolSurface` is assigned at 394, before it); PWM's `ResolveFromWireAsync` (3404-3418) becomes `=> _symbolResolver.ResolveFromWireAsync(projectName, docCommentId, cancellationToken, retryCall)` (same signature);
  the two obsolete forwarders (3401-3402) are unchanged. Fake: add `private readonly SymbolResolver _symbols;` built in the constructor as `new SymbolResolver(ct => GetSolutionAsync(ReadSource.Committed, ct))` (no `isCallable`, as today);
  the fake's `ResolveFromWireAsync` (464-472) becomes `=> _symbols.ResolveFromWireAsync(projectName, docCommentId, cancellationToken, retryCall)`; the fake's `new SymbolResolver(this)` use goes away with that body. The fake also gains its two accessors here (they compile without the interface; Step 4 adds the interface members last): `public IScopedOperationLedger OperationLedger => _ledger;` (its bare engine, field at 36) and `public ISymbolResolver Symbols => _symbols;`, beside `Breakers`/`RateLimiter`/`ObservedContent` (185-195).
- Done when: `Build` 0 errors; `RunTest` `SurfaceAwareHintsSymbolResolverTests`, `DocCommentIdNotFoundCandidateTests`, `EditImpactAnalyzerTests`, `PersistentWorkspaceManagerApiSnapshotTests` pass.
- Defaults: if the fake constructor cannot reach `GetSolutionAsync` before `CurrentSolution` is set, the delegate is lazy (it is a lambda, so it is); a `SymbolResolver` caller outside the two named sites is fixed the same way and listed.
- Effort: S; lane: implementer
- Done: 2ced38894

### Step 3 - Resolver tests T4
- Files: `RoslynSentinel.Tests/SymbolResolverTests.cs` (new)
- Depends on: Step 2
- Pairs with: Step 4 (disjoint files; the dispatcher builds once)
- Effect: text-neutral (tests only).
- Change: `[TestFixture]` class `SymbolResolverTests` in namespace `RoslynSentinel.Tests` with `[Category("WorkspaceTools")]` and the same "not parallel" comment as `SurfaceAwareHintsSymbolResolverTests` (the not-found renderer reads the process-wide `ToolCallHint` catalog, so the class fails only on full or parallel runs without it); build the solution as `SurfaceAwareHintsSymbolResolverTests` does (`TestSolutionBuilder.CreateSolutionWithProject(ProjectName, new[] { (OrderPricingFixture.FileName, OrderPricingFixture.Source) })`) and
  construct `new SymbolResolver(ct => Task.FromResult(solution))`. Three tests per the test table (T4a, T4b, T4c).
- Done when: `RunTest` `SymbolResolverTests` passes.
- Defaults: the known doc-comment id comes from a type declared in `OrderPricingFixture.Source` (read the fixture); if no id in the fixture makes `isCallable` run (T4c), drop T4c and say so in the report (the pass-through is one line, covered by reading).
- Effort: S; lane: test-writer
- Done: b2936f25e

### Step 4 - Accessors `OperationLedger` and `Symbols`
- Files: `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`; `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceManager.cs`; `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`. (The fake's accessors landed in Step 2.)
- Depends on: Step 2
- Pairs with: Step 3
- Effect: text-neutral (new members; nothing uses them yet).
- Change: in this order, because the server rejects an interface member the implementers lack (CS0535): (1) PWM: `public IScopedOperationLedger OperationLedger => _ledger;` and `public ISymbolResolver Symbols => _symbolResolver;` beside `Breakers`/`RateLimiter`/`ObservedContent` (347-357; `Member(operation: addMember)`, probed in the closed P2 plan).
  (2) `IWorkspaceManager`: `IScopedOperationLedger OperationLedger { get; }` and `ISymbolResolver Symbols { get; }` after `ObservedContent` (same `{`/`get;`/`}` layout and a `<summary>` each; the `...OperationLedger` and `...Lookup` usings are present). (3) Snapshot test: two `Property` rows in `ExpectedSurface` next to `Breakers`
  (`OperationLedger` of `RoslynSentinel.Common.OperationLedger.IScopedOperationLedger`, `Symbols` of `RoslynSentinel.Common.Lookup.ISymbolResolver`) and two `get_` rows in `ExpectedInterfaceMaps` for `RoslynSentinel.Common.WorkspaceManagement.IWorkspaceManager` (copy rows 137-139).
- Done when: `Build` 0 errors; `RunTest` `PersistentWorkspaceManagerApiSnapshotTests` passes.
- Defaults: run the snapshot test and take the diff it prints for row text; another `IWorkspaceManager` implementer that fails to compile (the `DispatchProxy` manager in `ValidateAndApplyServiceTests` is never passed where the interface members are called; only PWM and the fake implement it, checked 2026-12-18) is fixed minimally and listed.
- Effort: S; lane: implementer
- Done: 88b5906f9

### Step 5 - DI resolves both roles from the accessors; registration tests T1, T2
- Files: `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`; `RoslynSentinel.Tests.Server/PersistentWorkspaceRegistrationTests.cs`; `RoslynSentinel.Tests.Server/TestServiceProviderBuilder.cs`.
- Depends on: Steps 1 and 4
- Effect: text-neutral for tools (same objects); DI now returns the ledger and resolver role objects instead of PWM (resolver) and nothing (ledger).
- Change: add `(typeof(IScopedOperationLedger), m => m.OperationLedger)` and `(typeof(ISymbolResolver), m => m.Symbols)` to `AccessorRoleTypes` (134-141) and remove `typeof(ISymbolResolver)` from `WorkspaceRoleTypes` (121); rewrite the `WorkspaceRoleTypes` doc comment (lines 109-113: the ledger is no longer absent) and the "five accessor roles" doc comments on both `AddWorkspaceRoles` overloads (about 146-147 and 160-163; `Search` for `five accessor`); drop `using RoslynSentinel.Common.OperationLedger;` in `TestServiceProviderBuilder.cs` if `Build` then warns it is unused. `TestServiceProviderBuilder.cs:36` (`services.AddSingleton<IScopedOperationLedger>(fake);`) is deleted: `AddWorkspaceRoles(fake)` now registers the role.
  `PersistentWorkspaceRegistrationTests`: add `typeof(ISymbolResolver)` to `ExcludedFromRoleForwarding` (PWM still implements it until Step 7) with a comment; replace `ScopedOperationLedger_IsNotRegistered` by T1 and add T2 (test table).
- Done when: `Build` 0 errors; `RunTest` `PersistentWorkspaceRegistrationTests`, `PersistentWorkspaceManagerApiSnapshotTests`, `ScopedLedgerOperatingModeTests` pass.
- Defaults: keep the two public `AddWorkspaceRoles` signatures; one selector list (single definition, item 2); T1 and T2 use the fixtures the class already uses (`TestServiceProviderBuilder.BuildWithRealWorkspace()` and `FakeWorkspaceManager.ReadOnly()`), no `InternalsVisibleTo` change.
- Effort: S; lane: implementer
- Done: 51bf8294f

### Step 6 - Scoped operation ledger: callers, interface, forwarders
- Files (production): `RoslynSentinel.Tools.Basic/AdminTools.cs` (98; the comment at 97); `RoslynSentinel.Server.Advanced/IdleRestartMonitor.cs` (85); `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs` (715);
  `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs` (507); `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceManager.cs` (no edit: the ledger was never in its base list); `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs` (base list 47; `TryOpen` and the eight forwarders 3475-3503 at HEAD, shifted by Step 1); `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs` (base list 33; explicit ledger members 498-524).
  Files (tests): `Tests.Asyncify/SentinelAsyncifyToolsTests.cs` (902, 969, 1034); `Tests.Battery.Basic/PreviewInstanceMoveCallSitesTests.cs` (776); `Tests.Battery.Basic/ScopedLedgerOperatingModeTests.cs` (43); `Tests.Battery.Basic/ScopedOperationLedgerBlockingTests.cs` (37, 175, 231);
  `Tests.Battery.Basic/ScopedOperationLedgerRefusalTests.cs` (36); `Tests.Server/WireGoldens/WireGoldenTests.cs` (269); `Tests.Services.Basic/UndoChangeConcurrentEditTests.cs` (249); `Tests.Tools.Basic/MoveMemberToolCollateralRefusalTests.cs` (322, 340, 347);
  `Tests.Tools.Basic/WriteFailureToolTests.cs` (85); `Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`; `Tests.Server/PersistentWorkspaceRegistrationTests.cs`. (Line numbers at HEAD 6eb23e2fe from the grounding inventory; `Search` for `IScopedOperationLedger` gives the live list.)
- Depends on: Steps 5 (shared files, accessors and DI in place)
- Effect: text-neutral (same ledger object; PWM and the fake no longer are an `IScopedOperationLedger`: owner exception Q1).
- Change: (1) `ReplaceSnippet` batches (route probed 2026-12-18): `_workspaceManager as IScopedOperationLedger` -> `_workspaceManager.OperationLedger` (AdminTools; reword the comment at 97, which says the DI engine "is a different object"); IdleRestartMonitor `(workspace as IScopedOperationLedger)?.OpenOperationName` ->
  `workspace?.OperationLedger.OpenOperationName` (`workspace` is the `IWorkspaceManager?` from `GetService`); `((IScopedOperationLedger)_workspaceManager).X` -> `_workspaceManager.OperationLedger.X` in the two services and the tests whose receiver is `IWorkspaceManager`, `FakeWorkspaceManager` or `PersistentWorkspaceManager` (the receiver text is kept, `.OperationLedger` added);
  `var ledger = (IScopedOperationLedger)x;` -> `var ledger = x.OperationLedger;`; `IScopedOperationLedger ledger = fake;` -> `IScopedOperationLedger ledger = fake.OperationLedger;`; the property `private IScopedOperationLedger Ledger => _workspaceManager;` -> `... => _workspaceManager.OperationLedger;`.
  (2) PWM: remove `IScopedOperationLedger` from the base list (`ReplaceSnippet`), then `Member(operation: remove)` PWM's public `TryOpen` and eight forwarders (public, so no ordering trap). Fake: the base-list entry (line 33) and the six explicit members `IScopedOperationLedger.TryOpen`, `IsBlocked`, `RecordFix`, `RecordUndo`, `TryRelease`, `GetOpenEntries` (498-518, with their comment) go in
  ONE `ReplaceSnippet` `batchEdits` call (probe 2026-12-18, `validate`: removing the base-list entry and the six explicit members together raised no CS0540/CS0535; the only new errors were the caller sites this step rewrites in (1), including `TestServiceProviderBuilder.cs:36` which Step 5 deletes), after (1) is applied. Then `Member(remove)` the fake's three public members (`OpenOperationName`, `OpeningChangeId`, `ForceRelease`; the fake's `_ledger` field and its chokepoint `IsBlocked` use stay).
  (3) Snapshot test: remove the nine ledger rows from `ExpectedSurface` (`ForceRelease`, `GetOpenEntries`, `IsBlocked`, `RecordFix`, `RecordUndo`, `TryOpen`, `TryRelease`, `OpenOperationName`, `OpeningChangeId`) and the nine `IScopedOperationLedger` rows from `ExpectedInterfaceMaps`; `ExpectedInterfaceCount` 14 -> 13 (confirm by running).
  (4) `PersistentWorkspaceRegistrationTests`: delete the `typeof(IScopedOperationLedger)` entry and its D7 comment from `ExcludedFromRoleForwarding`. (5) Compile-error-driven rule for anything left.
- Done when: `Build` 0 errors; `RunTest` `ScopedLedgerOperatingModeTests`, `ScopedOperationLedgerBlockingTests`, `ScopedOperationLedgerRefusalTests`, `SentinelAsyncifyToolsTests`, `PreviewInstanceMoveCallSitesTests`, `WireGoldenTests`, `UndoChangeConcurrentEditTests`, `MoveMemberToolCollateralRefusalTests`, `WriteFailureToolTests`, `AdminToolsLedgerTests`,
  `PersistentWorkspaceManagerApiSnapshotTests`, `PersistentWorkspaceRegistrationTests` pass; `Search(mode: text, query: "\(IScopedOperationLedger\)|as IScopedOperationLedger|IScopedOperationLedger \w+ = \w+;", includeTests: true)` has no hit (a hit that is a parameter or field type, not a cast, is listed in the report; the retained locals `IScopedOperationLedger ledger = fake.OperationLedger;` do not match).
- Defaults: `AdminTools.LedgerResult(IScopedOperationLedger?, ...)` keeps its nullable parameter (tests pass bare engines); the fake keeps its bare `ScopedOperationLedgerEngine` (Q7); a site this list does not name is fixed the same way and listed.
- Effort: L; lane: implementer-senior (more than the depth lane's 3-file cap; two operations kinds: caller batches and member removals)
- Done: 5ef1c070b

### Step 7 - Symbol resolver: callers, interface, member
- Files (production): `RoslynSentinel.Engines.Basic/Queries/DiscoveryEngine.cs` (557); `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs` (925); `RoslynSentinel.Services.Basic/Refactoring/RefactoringSignatureService.cs` (158); `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceManager.cs` (base list line 22);
  `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs` (base list; `ResolveFromWireAsync`); `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs` (base list; `ResolveFromWireAsync` 464-472).
  Files (tests): `Tests.Engines.Advanced/RefactoringTests.cs` (88); `Tests/EditImpactAnalyzerTests.cs` (248); `Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`; `Tests.Server/PersistentWorkspaceRegistrationTests.cs`.
- Depends on: Step 6 (shared files)
- Effect: text-neutral (same resolver object; PWM, the fake and `IWorkspaceManager` no longer are an `ISymbolResolver`: owner exception Q1).
- Change: (1) `ReplaceSnippet` batch: `_workspaceManager.ResolveFromWireAsync(` -> `_workspaceManager.Symbols.ResolveFromWireAsync(` at the three production sites and `RefactoringTests:88`; `workspaceManager.ResolveFromWireAsync(` -> `workspaceManager.Symbols.ResolveFromWireAsync(` at `EditImpactAnalyzerTests:248` (a fake receiver).
  (2) Remove `ISymbolResolver` from `IWorkspaceManager`'s base list (22), PWM's and the fake's; `Member(operation: remove)` PWM's `ResolveFromWireAsync` and the fake's `ResolveFromWireAsync`. The three `[Obsolete]` members stay on `IWorkspaceManager`, PWM and the fake.
  (3) Snapshot test: remove surface row `ResolveFromWireAsync` and the `ISymbolResolver` map row (120); `ExpectedInterfaceCount` 13 -> 12 (confirm by running). (4) `PersistentWorkspaceRegistrationTests`: delete the `typeof(ISymbolResolver)` entry Step 5 added. (5) Compile-error-driven rule.
- Done when: `Build` 0 errors; `RunTest` `RefactoringTests`, `EditImpactAnalyzerTests`, `DocCommentIdNotFoundCandidateTests`, `SymbolResolverTests`, `PersistentWorkspaceManagerApiSnapshotTests`, `PersistentWorkspaceRegistrationTests` pass;
  `Search(mode: text, query: "(_workspaceManager|workspaceManager|fake|manager)\.ResolveFromWireAsync\(", includeTests: true)` has no hit (the remaining `ResolveFromWireAsync` hits are `.Symbols.`, `SymbolResolver`, `SymbolResolverTests` and the interface declaration).
- Defaults: `ISolutionProvider.ResolveFromWire(string?)` is a different member and is not touched; a site this list does not name is fixed the same way and listed. The stale header comment of `FakeWorkspaceManager` (lines 28-31, about `ResolveFromWireAsync`) is reworded or deleted.
- Effort: M; lane: implementer-senior
- Done: 365a82194

### Step 8 - No-role-interface test T3
- Files: `RoslynSentinel.Tests.Server/PersistentWorkspaceRegistrationTests.cs`
- Depends on: Step 7
- Pairs with: Step 9 (disjoint files)
- Effect: text-neutral (tests only).
- Change: add T3 of the test table next to `IWorkspaceManager_InheritsNoneOfTheFiveRoleInterfaces`.
- Done when: `RunTest` `PersistentWorkspaceRegistrationTests` passes.
- Defaults: reflection only, no fixture.
- Effort: S; lane: test-writer
- Done: 4efdb989d

### Step 9 - Reference docs, proposal and INBOX
- Files: `docs/current/references/reference_architecture_map.md` (line 199 and the role-accessor sentences at 200-205: the scoped operation ledger is held by `OpenerTrackingLedger`, reached through `OperationLedger`; `Symbols` for the resolver); `docs/current/references/reference_common_family_map.md` (the `IWorkspaceManager` row near 343: add `OperationLedger`, `Symbols`);
  `docs/current/proposals/proposal_pwm_composition_facade.md`; `docs/current/INBOX.md` (line 63); `docs/current/issues/issue_movemember_open_followups.md` (line 35 quotes the removed cast).
- Depends on: Step 7
- Pairs with: Step 8 (disjoint files)
- Effect: text-neutral (docs).
- Change: proposal: Status line and Progress table (P2 follow-up done with this plan's link), the P2 phase text, the sketch comment, and the stale claims found in grounding (ledger cast lines `IdleRestartMonitor.cs:82` etc. and "three casts" -> accessor; "3,984 lines, 17 interfaces" and the `ServiceRegistrationExtensionsBasic.cs` / `HaltInfo` cast claims are outdated: correct or drop them);
  INBOX: remove or close line 63 per the INBOX header's format; the issue doc line 35 quotes `OperationLedger`. `reference_common_family_map.md` line 61 (stale `SymbolResolver` path) is left, as in the closed P2 plan.
- Done when: the files are edited and read back consistent with the source (`Search` for each named member).
- Defaults: wording follows the surrounding doc; only the facts above change. If `reference_architecture_map.md` is dirty in a peer session (see Overlap), do this file last.
- Effort: S; lane: implementer (docs only, no `.cs`)
- Done: 6b16b86ad

### Step 10 - Final verification (dispatcher, plain calls)
- Files: none
- Depends on: Steps 1 to 9
- Effect: none.
- Change: `Build` (0 errors, warnings against `docs/known-build-warnings.*.txt`), `Search(mode: text, query: "NotImplementedException")` over the touched files has no new hit, then one filtered `RunTest` per project that contains an edited test file
  (`Tests`, `Tests.Server`, `Tests.Battery.Basic`, `Tests.Asyncify`, `Tests.Services.Basic`, `Tests.Tools.Basic`, `Tests.Engines.Advanced`), filtered to the test classes named in the steps; no solution-wide run (the nightly covers it).
- Done when: all the above pass; failures are reported against the baseline pin.
- Defaults: a failure outside the named classes and `Test_Literals_AreDeclared` is reported as new.
- Effort: S
- Done: final commit of this plan (Build 0 errors, 75 warnings as at Batch A; filtered runs green in Tests 39, Tests.Server 68 passed/32 skipped, Battery.Basic 44, Asyncify 45, Services.Basic 10, Tools.Basic 43, Engines.Advanced 26; the one `NotImplementedException` hit is an existing doc comment in PWM line 42)

## Tests (checklist items 8-11)

| ID | Name (class.method) | Layer | Behaviour covered | Fixture | Asserts | Pass criterion | Heavy fixture justification |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T1 | `PersistentWorkspaceRegistrationTests.ScopedOperationLedger_ResolvesToTheManagersAccessorObject` | engine | Q3: `IScopedOperationLedger` resolves from DI to `manager.OperationLedger`, for PWM and the fake; never null (replaces `ScopedOperationLedger_IsNotRegistered`) | the class's fixtures: `TestServiceProviderBuilder.BuildWithRealWorkspace()` and `FakeWorkspaceManager.ReadOnly()` | `Is.Not.Null`; `Is.SameAs(manager.OperationLedger)` | non-null and the same instance for both | real PWM is the registration under test (the class already uses it) |
| T2 | `PersistentWorkspaceRegistrationTests.SymbolResolver_ResolvesToTheManagersAccessorObject` | engine | Q5, Q6: `ISymbolResolver` resolves to `manager.Symbols` for PWM and the fake | same | `Is.Not.Null`; `Is.SameAs(manager.Symbols)` | both hold | same |
| T3 | `PersistentWorkspaceRegistrationTests.IWorkspaceManager_AndPwm_InheritNeitherLedgerNorResolverInterface` | engine | Q1: no cast or `is` reaches the roles any more; added after the last removal (Step 8) | none (reflection) | `typeof(IWorkspaceManager).GetInterfaces()`, `typeof(PersistentWorkspaceManager).GetInterfaces()` and `typeof(FakeWorkspaceManager).GetInterfaces()` contain neither `IScopedOperationLedger` nor `ISymbolResolver` | empty intersection | none |
| T4a | `SymbolResolverTests.ResolveFromWireAsync_KnownId_ReturnsSymbol` | engine | Q5: the resolver object resolves a doc-comment id through its solution delegate | `TestSolutionBuilder.CreateSolutionWithProject(...)` with `OrderPricingFixture` | `resolution.Symbol` `Is.Not.Null` | non-null | in-memory solution, no workspace manager |
| T4b | `SymbolResolverTests.ResolveFromWireAsync_UnknownId_ThrowsNotFound` | engine | same path, not-found case | same | `NotFoundException`: `ErrorCode == FailureCode.NotFound`, `MissingTargetKind == MissingTargetKinds.Symbol` | both hold | same |
| T4c | `SymbolResolverTests.ResolveFromWireAsync_NotFound_ConsultsTheIsCallablePredicate` | engine | Q5: the `isCallable` passed at construction reaches `SymbolWireResolver` (the wiring PWM relies on) | same | a counting `Func<string,bool>` is invoked at least once (count `> 0`) | count above zero | same; dropped if the fixture cannot make the predicate run (Step 3 default) |
| existing | `ScopedLedgerOperatingModeTests` (6 tests: MultiAgent refusal, opener recorded, other agent refused, opener itself allowed, null opener id, Auto mode) | engine | Q4: the opener logic behaves the same inside `OpenerTrackingLedger`, reached through `OperationLedger` and the chokepoint | existing real PWM fixture | existing | green after Steps 1, 5, 6 | existing |
| existing | `ScopedOperationLedgerBlockingTests`, `ScopedOperationLedgerRefusalTests`, `AdminToolsLedgerTests`, `WriteFailureToolTests`, `MoveMemberToolCollateralRefusalTests`, `UndoChangeConcurrentEditTests`, `SentinelAsyncifyToolsTests`, `PreviewInstanceMoveCallSitesTests`, `WireGoldenTests` | engine/service/tool/server | ledger behaviour unchanged through the accessor | existing | existing | green after Step 6 | existing |
| existing | `DocCommentIdNotFoundCandidateTests`, `SurfaceAwareHintsSymbolResolverTests`, `RefactoringTests`, `EditImpactAnalyzerTests` | engine/tool | resolver behaviour unchanged through `Symbols` | existing | existing | green after Steps 2 and 7 | existing |
| existing | `PersistentWorkspaceManagerApiSnapshotTests` (surface, interface maps, `ExpectedInterfaceCount`) | engine | Q1 exception reflected in the baseline | existing | existing asserts, rows edited per step | green after every step | existing |

Every Decision-log behaviour maps to a test: Q1 -> T3 and the snapshot test; Q3 -> T1; Q4 -> `ScopedLedgerOperatingModeTests` and the blocking and refusal tests; Q5 -> T2 and T4a-c; Q6 -> T1, T2 (accessor objects) and the retargeted existing tests; Q7 -> T1, T2 (fake side) and
`EditImpactAnalyzerTests`; Q8 and Q9 are not behaviour. Tests live at the engine layer except where the existing tool and service tests already sit. No text asserts (T4c counts calls; T4b asserts codes); no out-of-process work; no eval, measurement or baseline run;
no tool description, schema or response change, so no budget delta. Blast radius (Search plus explorer inventory, 2026-12-18; the reviewer re-counted): `IScopedOperationLedger` acquisition sites: 4 production, 15 test sites in 9 files (`AdminToolsLedgerTests` and `ExternalFileDriftMissTests` hold bare engines and need no edit); `ResolveFromWireAsync` 5 call sites; PWM constructor callers 4, none passing `ledger`.

## Out of scope
P3 to P7; `ResolveFromWire(string?)` and `CountLines`; the three obsolete resolver members; the rest of the fake shrink (its bare ledger engine, the hand-copied `IRateLimiter` and `IObservedContentLedger`);
consumers injecting the narrow role instead of reaching through `IWorkspaceManager`; the dead `ScopedOperationLedgerEngine` DI registration (`EngineServiceCollectionExtensionsAdvanced.cs:59`).

## Risks and open decisions
- No open owner questions. Hypothesis (verified by Step 5's test and Step 1's removal, no further action): registering the ledger while PWM's constructor took it would be a DI cycle.
- Hypothesis: T4c needs a fixture id that makes `SymbolNotFoundDetail` call `isCallable`; Step 3 drops T4c if none does.
- Sites outside the grounding inventory (generic or reflection-based ledger access, mocks of `IWorkspaceManager`) surface at `Build` and are handled by the compile-error-driven rule; `Search` is text-based.
- Rebase risk: `plan_tool_migration` / `plan_tool_boundary_design` will edit `AdminTools`; one line here.

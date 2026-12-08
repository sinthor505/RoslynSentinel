# Plan: Register every PersistentWorkspaceManager role interface in DI and replace cross-interface casts with injection

**Status:** IMPLEMENTED 2026-11-30. All 21 steps (03a7f24f..0065715d; Step 7b sweep fix c697da1e); full suite green at 0065715d (13092 tests, 0 failed).

## Problem

Phase P1 ("DI step zero") of `docs/current/proposals/proposal_pwm_composition_facade.md`.

`PersistentWorkspaceManager` (PWM) implements 17 interfaces (`RoslynSentinel.Common/PersistentWorkspaceManager.cs:26`),
but only `ISolutionProvider`, `IWorkspaceManager` and `IWorkspaceReader` are registered, as forwards to the PWM
singleton (`RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs:43-45`). The other 14 roles are
reached by casting the PWM instance or another of its interfaces: `HaltInfo` from four casts
(`RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs:865-868`), six `(IWorkspaceReader)_workspaceManager`
casts, three casts to `IScopedOperationLedger`, breaker casts in `ServerStatusTools`, `AsyncifyTools`,
`OperationBlobHelper`, `ValidateAndApplyHelper`, and seven `as`/`is` sites that would silently return null if a role
moved to another object (proposal, Motivation item 5, for the site list). Until consumers inject the role they use,
no role can leave PWM (proposal phases P2 and P5).

Goal: one `AddPersistentWorkspace()` extension registers PWM and every role interface as a forward to the singleton;
production code takes roles by constructor injection; no production code casts PWM or one of its interfaces to another
of its interfaces. Non-goals: removing interfaces from PWM, adding role properties to PWM, changing any interface,
behaviour change, editing `PersistentWorkspaceManager.cs`.

"It worked": `Build` 0 errors; test baseline (0 failures) holds; a DI test resolves each of the 17 interfaces and
asserts `ReferenceEquals` with the PWM singleton; production and test hosts (`Tests.Support.Basic/TestEngines.cs:42`,
`Tests.Support.Advanced/TestEnginesAdvanced.cs:42`) register through the same extension; a search for cross-interface
casts in production code returns 0 hits.

## Decision

- 2026-11-30 Q5 (owner, settled): D5 "implement after 46". Design runs now, alongside roslynsentinel-46's run;
  implementation starts only after `plan_split_persistent_workspace_manager.md` closes. The baseline (tests and
  build warnings) is pinned at that plan's closing commit hash. Why: both runs build the full solution on shared
  `bin/`/`obj/` (one `Build`/`RunTest` at a time), 46 commits per step so a concurrent baseline would move under
  every slice, and `FakeWorkspaceManager.cs` is held until then. Rejected: overlap with serialized builds (slower
  per step, little saved).
- 2026-11-30 Q10 (investigation, settled): PWM's `IScopedOperationLedger` is NOT a pure forward. `TryOpen` refuses in
  MultiAgent mode and records the opener's agent id, type and tool (`PersistentWorkspaceManager.cs:~3877-3895`);
  `ScopedLedgerOpenerConflict` (~3838-3874) uses those fields for the SingleAgent opener check. The other seven members
  forward to `_ledger`. Consequence: a consumer that injected the bare `ScopedOperationLedgerEngine` would bypass the
  MultiAgent refusal and the opener record (behaviour change). Q7's "register the engine" option is not
  behaviour-neutral; moving the ledger cleanly needs the opener logic moved into a ledger decorator, which edits PWM.
- 2026-11-30 Q9 (investigation, settled; explore-tier1, references by receiver type): production calls to members of
  the roles proposal P2 removes, made through an `IWorkspaceManager`-typed receiver (none through `ISolutionProvider` or
  PWM): `IManualCircuitBreaker` 30 (`CheckBreaker` 9, `GetBreakerStatus` 11, `RecordBatchOutcome` 10; in `AsyncifyTools`,
  `CommentingTools`), `IAutomaticCircuitBreaker` 2 (`RecordSearchOutcome`, `WorkspaceReadNavigationService`),
  `IRateLimiter` 3 (`WorkspaceBuildTestService`, `DocumentationTools`), `ISymbolResolver` 3
  (`WorkspaceProjectManagementService`, `RefactoringSignatureService`, `DiscoveryEngine`), `IObservedContentLedger` 9
  plus 2 through `ObservedContentExtensions.RecordWholeFileObservedAsync(this IWorkspaceManager, ...)`
  (`WorkspaceReadNavigationService`, `WorkspaceFileEditService`, `SymbolNavigationService`). These fail at compile time
  when an interface leaves `IWorkspaceManager`. `IUnrecoverableBreaker`: 0 such calls, but two paren casts on
  `IWorkspaceManager` parameters (`OperationBlobHelper.cs:44`, `ValidateAndApplyHelper.cs:282`) would still compile and
  throw at runtime after a move. `IsTripped`/`StateMessage`/`Reset` are redeclared by all three breakers, so a call
  through `IWorkspaceManager` would be ambiguous (inferred, not compiled); none exists.
- 2026-11-30 Q6 (owner, settled): D6 "P1 fixes silent and runtime failures only". Built: `AddPersistentWorkspace()`,
  the test-container helper, optional injection of the five fake-lacking roles replacing their `as` casts, retyped
  `object?` helpers, concrete-PWM lookups switched to roles, the two `IUnrecoverableBreaker` runtime casts, the four
  `HaltInfo` casts. Left out: the 94 `READCHOKEPOINT-CAST` sites (kept by `design_read_chokepoint.md:306-310`), the
  ledger (P2), the ~49 compile-caught role calls through `IWorkspaceManager` (each P2 role slice sweeps its own).
  Rejected: B (also migrate the ~49 compile-caught sites now: front-loads work the compiler will list), C (fold into
  P2/P5: silent sites stay longest, every slice waits on PWM edits), D (full sweep: reverses a documented design
  decision). Why: P1's value must not depend on P2 happening.
- 2026-11-30 Q7 (settled by Q6 = A): D7 "ledger moves in P2". `IScopedOperationLedger` gets no registration in P1 (a
  forward to PWM is circular, `PersistentWorkspaceManager.cs:416`; the bare engine bypasses PWM's opener logic, Q10).
  Its four cast sites stay until P2 moves the opener logic into a ledger decorator.
- 2026-11-30 Q8 (owner, settled): D8 "one role-registration helper for test containers". A helper registers every role
  interface the given instance implements; `TestEngines`, `TestEnginesAdvanced` and `TestServiceProviderBuilder` use it,
  so a fake-based container never resolves a second real PWM. Rejected: hand-added registrations per host.
- 2026-11-30 Q11 (owner, settled): D11 "retype the object? helpers". `WriteRefusal.LedgerOf`,
  `EditAttributionFindings.ForCurrentCaller` and `SolutionNotLoadedMessage.LoadWaitTimedOutFor` take the nullable role
  interface; null tolerance stays; tests passing `new object()` pass `null`. Why: a later role move becomes a compile
  error instead of a silent false.
- 2026-11-30 Q4 (owner, settled): D4 "optional injection, fake untouched". The five fake-lacking roles are injected as
  optional trailing ctor parameters (`= null`); a fake-based test gets null as today. `FakeWorkspaceManager.cs` is not
  edited. Rejected: stub implementations on the fake (changes the deliberate "no fake has to implement it" contract).
- 2026-11-30 Q2 (owner, settled): D2 "switch 14 concrete lookups". 14 of the 15 concrete-PWM resolutions resolve the
  role interface instead; `ServiceRegistrationExtensionsBasic.cs:511` stays concrete (Q13).
- 2026-11-30 Q14 (owner, settled; design review item 2): D14 "one role list". `AddPersistentWorkspace()` registers
  PWM, then calls one shared `AddWorkspaceRoles(Func<IServiceProvider, IWorkspaceManager> source)` in Engines.Basic;
  the test helper (D8) calls the same method as `AddWorkspaceRoles(_ => instance)`. Roles outside `IWorkspaceManager`
  are registered from `source(sp) as IRole` (null when the instance lacks them, preserving D4). The helper takes
  `IWorkspaceManager`, not `object` (item 1). Rejected: two hand-maintained lists.
- 2026-11-30 Q15 (owner, settled; item 2): D15 "DI test derives its expectations". The new DI test reads
  `typeof(PersistentWorkspaceManager).GetInterfaces()` (excluding `IDisposable` and `IScopedOperationLedger`) and
  asserts each resolves to the same instance as the PWM singleton, so an interface added later without a registration
  fails. Rejected: a hard-coded list in the test (a third copy).
- 2026-11-30 Tool probes (all dry runs / `validate`, nothing written; HEAD with 46's run in progress):
  | Route | Target | Result |
  | --- | --- | --- |
  | `ChangeSignature` add optional trailing ctor param | `ServerStatusTools` ctor + `IWorkspaceReloadFailureProvider? reloadFailure = null` | `dry_run_ok` but rewrote 11 test files: omitted optionals become positional `null`s, named args become positional. Rejected as a route; INBOX 2026-11-30 17:28 |
  | `ReplaceSnippet` `batchEdits` validate (field + ctor param + assignment) | same | validated, 1 file, no call-site change. Chosen route for adding optional ctor parameters |
  | `Member addMember` dryRun, typed overload beside the `object?` helper | `WriteRefusal.LedgerOf(IEditAttributionLedgerProvider?)` | `dry_run_ok`; existing callers keep binding to the `object?` overload. Chosen route for D11 (migration-first: typed overload, old one `[Obsolete("Use ...")]`, callers moved, old removed); `ChangeSignature` cannot change a parameter type |
  | `ReplaceSnippet` validate, implicit upcast locals | `ServerStatusTools.cs:87-89` `IManualCircuitBreaker manual = _workspaceManager;` (x3) | validated |
  | `ReplaceSnippet` validate, direct call | `OperationBlobHelper.cs:44` `workspaceManager.Trip(` | validated (`Trip` is not ambiguous through `IWorkspaceManager`) |
  Also verified: `PersistentWorkspaceManager` is not sealed (`PersistentWorkspaceManager.cs:26`), so an explicit cast from
  PWM or from an interface to a role interface compiles even after the role leaves PWM or `IWorkspaceManager`, and
  throws at runtime.
- 2026-11-30 Q16 (owner, settled): D16 "cast form, not constructors". The explicit role casts inside `IWorkspaceManager`'s
  closure become implicit upcasts or direct calls: `ServerStatusTools.cs:87-89` (`IManualCircuitBreaker manual =
  _workspaceManager;` x3), `AsyncifyTools.cs:4027` (implicit `IManualCircuitBreaker` local, then `Reset()`),
  `OperationBlobHelper.cs:44` and `ValidateAndApplyHelper.cs:282` (`workspaceManager.Trip(...)`). Same behaviour today;
  a later P2 move becomes a compile error instead of a runtime throw. Rejected: B (inject the breakers: 18 test `new`
  sites, redone by P2), C (leave to P2: keeps the hazard, against D6).
- 2026-11-30 Q17 (owner, settled): D17 "A': one temporary lookup, SubAgent typed". `SubAgentModelRun.AwaitSolutionLoadAsync`
  takes a typed `IBackgroundReloadSource?` passed by its two callers (`SubAgentService.cs:52`, `SubAgentEvalService.cs:25`,
  both primary-ctor classes `new`-ed by `SubAgentTools.cs:14` / `SubAgentEvalTools.cs:14`). `ValidateAndApplyHelper`'s
  three helper calls use one internal lookup `WorkspaceRoles.Of<T>(IWorkspaceManager?)` with a test and a `// TODO`
  naming follow-up F-P1a (turn `ValidateAndApplyHelper` into an injected service, which deletes `WorkspaceRoles`). D4 and
  D11 stand for every other caller. Rejected: D (service conversion inside P1: reshapes the write path for 13 production
  callers, its own plan), B (lookup everywhere), C (widen the static helpers: a missed caller gets null silently), and an
  ambient static `WorkspaceRoles.Current` (hidden global; ~617 tests create their own PWM, some in parallel).
- 2026-11-30 Q18 (owner, settled): D18 "test sweep in the same commit". Steps 7a, 7b, 7d and 7e each carry an
  `implementer-sweep` slice: every test `new <Consumer>(` site that passes a real `PersistentWorkspaceManager` adds the
  role as a named argument (`reloadFailureProvider: <same manager>`); sites passing `FakeWorkspaceManager` stay unchanged.
  One commit per step after both slices. Rejected: B (ctor fallback `?? workspaceManager as T` kept until P2: a silent
  cast in production, against D6) and B' (temporary fallback removed in a later step: each ctor edited twice, and the
  fallback hides a missing registration during the window).
- 2026-11-30 Re-probe after `bf40fac2` (session roslynsentinel-f2's fix; own server restarted, `servedSha` bf40fac2):
  `ChangeSignature` dryRun appending `IWorkspaceReloadFailureProvider? reloadFailure = null` to the `ServerStatusTools` ctor
  touched only the declaration (1 file, +2/-1), call sites untouched. Steps keep the `ReplaceSnippet` batch route
  (field + parameter + assignment in one call); `ChangeSignature` is an accepted alternative for the parameter alone.
- 2026-11-30 Readiness round 1 (independent explore-tier2 sonnet, plan + checklist only): not ready, 3 blockers and 13
  should-fix. Fixed in place: D15 exclusions (inherited `ICircuitBreaker`, `IEolResolver`), Step 7f sweep for the two
  real-PWM `new GitTools(` sites and suite "full" for the `[Category("OutOfProcess")]` tests in 7e/7f, D18 cast rule for
  `IWorkspaceManager`-typed test variables, nonexistent test class names, the 7a sweep split by project, 7b/7c split
  into two slices, single-acceptance Done-when with dispatcher checks, the three vacuous searches, stale PWM anchors
  and Overlap text, `FakeWorkspaceManager.ReadOnly()`, the trivial ledger test, the Risks premise, missing
  `Depends on: 2`, per-step size justifications, Step 8 counts and the Step 9 `contextSnippet`. Raised as Q19-Q21:
  container disposal of caller-supplied managers, the D15 exclusion rule, and a production-injection test.
- 2026-11-30 Q19 (owner, settled; adjusts D8/D14): D19 "one role list, two registration modes". Engines.Basic holds one
  static role list. `AddWorkspaceRoles(Func<IServiceProvider, IWorkspaceManager> source)` registers factories (production,
  via `AddPersistentWorkspace()`); `AddWorkspaceRoles(IWorkspaceManager instance)` registers instances (test containers),
  skipping roles the instance lacks, so `GetService` returns null and the container never disposes the caller's manager.
  Rejected: factories in tests (disposing a test provider would dispose the caller's manager).
- 2026-11-30 Q20 (owner, settled; adjusts D15): D20 "explicit exclusion set". The DI test excludes `IDisposable`,
  `IScopedOperationLedger` (D7), `ICircuitBreaker` (inherited; PWM's implementation throws "Ambiguous") and `IEolResolver`
  (inherited through `IWorkspaceMutator`/`IWorkspaceReader`, not a role), each with a one-line reason. Rejected: excluding
  every inherited interface (drops `ISolutionProvider`, `IWorkspaceReader` and the other inherited roles from the assertion).
- 2026-11-30 Q21 (owner, settled; checklist item 8): D21 "production-injection test".
  Step 8b's two tests build the consumers from a production-shaped container (the `ToolClassRegistrationTests.Setup` /
  `ToolClassRegistrationAdvancedTests.Setup` shape; round 2 showed `BuildWithRealWorkspace()` lacks the tool services and
  `ActiveToolSurface`) and assert, by reflection on private fields selected by field type (one level deep), that each
  role field `Is.SameAs` the PWM. Rejected: relying on per-step behaviour tests (they never go through the production container).
- 2026-11-30 Readiness round 2 (same reviewer): not ready; N1 (instance mode fell through to the production factory),
  N2 (D21 container could not build the consumers), N3 (stale Step 9 check), N4 (text). All fixed: null-factory
  registrations for missing roles plus `FakeBuilderContainer_RolesTheFakeLacks_ResolveNull`; new Step 8b on the
  `ToolClassRegistration*Tests.Setup` container shape; Step 9 expects 0 hits.
- 2026-11-30 Readiness (plan-design): independent review clean at 522e9389+bf40fac2 (round 3: N1-N4 fixed, Step 8b
  verified feasible against source; two text nits fixed after the round).
- 2026-11-30 implementer defaults (not reclassified by the owner): Q1 `AddPersistentWorkspace()` lives in
  `EngineServiceCollectionExtensionsBasic.cs` (Engines.Basic) and replaces lines 43-47; Q3 test-code casts are out of
  scope; Q12 injected roles are optional trailing ctor parameters (`= null`); Q13 `WarmupAndAutoLoadBasic` keeps the
  concrete resolution with a comment naming the 5-argument `LoadSolutionAsync` overload.
- 2026-11-30 Run deviation, Step 5a (orchestrator ruling, owner away): `ISolutionProvider.CurrentSolution` is `[Obsolete]`, so
  resolving `ISolutionProvider` for the `CurrentSolution` lambda in `AddAgentIdentityFilter` added a CS0618. The lambda feeds a
  synchronous `Func`; `GetSolutionAsync` would change behaviour. Wrapped in `#pragma warning disable CS0618` with a `// TODO` and an
  INBOX line. Owner may prefer `GetSolutionAsync` (a separate change to `AgentIdentityCapture.Enter`).
- 2026-11-30 Run deviation, Step 7b (D18 sweep gap): the literal `new WorkspaceFileEditService(` inventory missed three
  target-typed `NewEditService() => new(` test helpers (`EditEffectEmitterTests.cs:332`, `MemberAddManyUndoTests.cs:67`,
  `UndoChangeConcurrentEditTests.cs:324`); their tests got null roles and two failed in the post-batch fast run. Fixed in
  `c697da1e`. Sweep inventories for an optional-role consumer must also search target-typed `=> new(` helpers; no other
  consumer (7a, 7d, 7e, 7f) had such sites.

## Current design

Built (D6): `AddPersistentWorkspace()` in Engines.Basic registering PWM and every role interface except
`IScopedOperationLedger` as forwards (Q1, D7); a test-container helper registering roles from a given instance (D8);
the five fake-lacking roles injected as optional ctor parameters replacing their `as` casts (D4, Q12); the three
`object?` helpers retyped to nullable role interfaces (D11); 14 concrete-PWM lookups resolving roles (D2); the two
`IUnrecoverableBreaker` casts in static helpers and the four `HaltInfo` casts replaced; the other explicit breaker casts
turned into implicit upcasts or direct calls (D16); one role list shared by production and test containers (D14) and a
DI test derived from PWM's interface list (D15); `WorkspaceRoles.Of<T>` only inside `ValidateAndApplyHelper` and a typed
parameter on `SubAgentModelRun.AwaitSolutionLoadAsync` (D17). Left out: the 94 `READCHOKEPOINT-CAST` sites, the ledger
(P2), the ~49 compile-caught role calls (P2), the `ValidateAndApplyHelper` service conversion (F-P1a). Exceptions: none.
Test `new` sites passing a real PWM get the role as a named argument in the same commit (D18). Still open: none.

## Execution rules

Run mode: Batched - 21 steps (21 depth slices, 6 sweep slices, 3 test-writer slices), no `implementer-senior` work; an
orchestrator per batch keeps churn out of the main session.

Overlap: `plan_split_persistent_workspace_manager.md` closed at `522e9389` (session roslynsentinel-46, full suite
green); no session holds the files this plan touches. This plan does not edit `PersistentWorkspaceManager.cs`,
`FakeWorkspaceManager.cs` or any interface. Baseline (tests: 0 failing; build warnings:
`docs/known-build-warnings.Solution.txt`) is pinned at the run's starting HEAD hash, recorded in the run tracker
(D5: after the split plan; never a HOLD message).

Gates per step: `Build` 0 errors (Solution flavor; `Common` feeds every project); the dispatcher runs the step's named
tests; 0 failing against the pinned baseline; warnings compared with the known-warnings file, where CS0618 on the three
`[Obsolete]` helper overloads is expected from Step 6 until Step 9. An implementer's Done-when is one check (`Build` 0
errors); "Dispatcher checks" lines are run by the dispatcher before the commit. Tests marked
`[Category("OutOfProcess")]` (named per step) need `RunTest` suite "full". One commit per step, trailer
`Plan: plan_pwm_di_role_registration`; a step with two slices commits once, after both.

Plan-wide defaults: ties go to the lower-risk option; steps name members (line numbers are from HEAD on 2026-11-30 and
drift); behaviour a step does not specify is a RESCOPE. An optional ctor parameter is added with one `ReplaceSnippet`
`batchEdits` call (field + trailing parameter + assignment; probe 2026-11-30), not `ChangeSignature` (its probe rewrote
call sites; re-probed after session roslynsentinel-f2's fix, see Risks). Injected roles are optional trailing
parameters (`= null`, Q12) named after the role (`reloadFailureProvider`, `editAttributionLedgerProvider`,
`editEffectIndexProvider`, `edgeGateLeaseSource`, `backgroundReloadSource`), stored in `private readonly` fields with
the same name and a leading underscore. A tool class that `new`s the service gains the same optional parameters and
passes them through, so the production path never gets null. Test `new` sites (D18): in Steps 7a, 7b, 7d and 7e an
`implementer-sweep` slice uses one repeated `ReplaceSnippet` `batchEdits` pattern (append `<roleParam>: <the manager
variable>` as a named argument) at every `new <Consumer>(` site in the test projects whose manager argument is a
`PersistentWorkspaceManager`; sites passing `FakeWorkspaceManager` are left as they are; the sweep's inventory is
`Search(mode: text, query: "new <Consumer>(", includeTests: true)`; over 8 files or 2 projects it splits into sweep
batches by project. Where the manager variable is statically `IWorkspaceManager` (for example
`UndoChangeConcurrentEditTests.cs:48`, `SemanticFindReplaceConstructionTests.cs:127`, the helper parameters in
`LoopLatchTests.cs:357` and `ToolTelemetryTests.cs:185`), the argument is `(<Role>)<variable>`: an explicit cast in test
code only (Q3), which fails loudly in that test if the role later moves.

| Step | Files | Edits (batch items) | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 1 | 2 | 0 | 1 | D1 (3/10) | implementer |
| 2 | 3 | 4 | 0 | 3 | D1 | implementer |
| 3 | 1 new | 1 | 0 | 1 | D1 | test-writer |
| 4a | 2 | 2 | 0 | 2 | D1 | implementer |
| 4b | 2 | 2 | 0 | 1 | D1 | implementer |
| 5a | 1 | 7 | 0 | 1 | D1 | implementer |
| 5b | 3 | 3 | 0 | 2 | D1 | implementer |
| 6a | 1 new + 1 | 3 | 0 | 1 | D1 | implementer |
| 6b | 2 | 4 | 0 | 1 | D1 | implementer |
| 7a | 1; sweeps: 5 files (Tools.Basic) + 6 files (Server, Git) | 4; 14 sites | 1 | 1; 1 + 2 | D1; S0 x2 | implementer + implementer-sweep x2 |
| 7b | slice 1: WFES (fields, ctor, 3 cast sites); slice 2: WFES `LedgerOf` x2 + `WorkspaceTools`; sweep 4 files | 7 + 4; 9 sites | 5 | 1 | D1 x2; S0 | implementer x2 + implementer-sweep |
| 7c | slice 1: WFWS (fields, ctor, line 924); slice 2: WFWS `LedgerOf` x5 + `WholeFileWriteTools` | 5 + 7 | 6 | 1 | D1 x2 | implementer x2 |
| 7d | 2; sweep 6 files | 6; 8 sites | 2 | 1 | D1; S0 | implementer + implementer-sweep |
| 7e | 2; sweep 3 files | 5; 4 sites | 2 | 1; 2 | D1; S0 | implementer + implementer-sweep |
| 7f | 2; sweep 1-2 files (`new GitTools(` with a real PWM) | 6; 2 sites | 1 | 1 | D1; S0 | implementer + implementer-sweep |
| 7g | 1 | 3 | 3 | 1 | D1 | implementer |
| 7h | 3 + 2 (two slices) | 6 + 4 | 2 | 1 | D1 each | implementer |
| 8 | 2 + 1 new | 3 + 3 new tests | 3 | 2 | test-writer (no tier file) | test-writer |
| 8b | 2 new | 2 new tests | 0 | 2 | test-writer | test-writer |
| 9 | 3 | 3 | 0 | 1 | D1 | implementer |
| 10 | docs | n/a | n/a | 0 | D1 | implementer |

Pairs (disjoint files, one builder: the dispatcher): 3 with 4a, 4a with 4b, 5a with 5b, 6a with 6b. Steps 7b, 7d and 7e all
edit `WorkspaceTools.cs` and run in that order; 4a precedes 7a (`ServerStatusTools.cs`); 4b precedes 7g
(`ValidateAndApplyHelper.cs`).

## Steps

### Step 1 - `AddWorkspaceRoles` and `AddPersistentWorkspace()` (D14, Q1, D7)
- Files: `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`.
- Depends on: none.
- Effect: text-neutral (the same PWM singleton serves every interface; 13 interfaces become newly resolvable, 3 were
  already forwarded).
- Change: one `batchEdits` call. Add one `private static readonly Type[]` role list (new): `IWorkspaceManager`,
  `ISolutionProvider`, `IWorkspaceReader`, `IWorkspaceMutator`, `IWorkspaceHealthReporter`, `IManualCircuitBreaker`,
  `IAutomaticCircuitBreaker`, `IUnrecoverableBreaker`, `IRateLimiter`, `ISymbolResolver`, `IObservedContentLedger`,
  `IWorkspaceReloadFailureProvider`, `IEditAttributionLedgerProvider`, `IEditEffectIndexProvider`, `IEdgeGateLeaseSource`,
  `IBackgroundReloadSource`. Two methods iterate it (D19): `public static IServiceCollection AddWorkspaceRoles(this
  IServiceCollection services, Func<IServiceProvider, IWorkspaceManager> source)` (new) registers, per type,
  `services.AddSingleton(type, sp => source(sp) is { } m && type.IsInstanceOfType(m) ? m : null!)` (null when the instance
  lacks the role, D4); `public static IServiceCollection AddWorkspaceRoles(this IServiceCollection services,
  IWorkspaceManager instance)` (new) registers `services.AddSingleton(type, instance)` for each type the instance
  implements and `services.AddSingleton(type, _ => null!)` for each type it lacks (last registration wins, so a test
  container that also called `AddRoslynSentinelEnginesBasic()` never falls through to the production factory and a
  second real PWM; `AddSingleton(Type, object)` rejects a null instance, hence the factory; comment both points). No `IScopedOperationLedger`
  (D7; comment why: PWM's ctor takes it, `PersistentWorkspaceManager.cs:364`). The `null!` in the factory carries a
  comment (null is intended when the instance lacks the role), so no CS8603 is added. Add `public static IServiceCollection
  AddPersistentWorkspace(this IServiceCollection services)` (new): `AddSingleton<PersistentWorkspaceManager>()` then
  `AddWorkspaceRoles(sp => sp.GetRequiredService<PersistentWorkspaceManager>())`. In `AddRoslynSentinelEnginesBasic`,
  replace the three forwards (lines 43-45) and `services.AddSingleton<PersistentWorkspaceManager>();` (line 47) with
  `services.AddPersistentWorkspace();`; lines 46 (`MsToolAugmentEngine`) and 48 (`IRepoProbe`) stay.
- Done when: `Build` 0 errors.
- Dispatcher checks: `Search(mode: text, query: "GetRequiredService<PersistentWorkspaceManager>", fileGlob:
  "RoslynSentinel.Engines.Basic/**")` returns 1 hit; no new warning against the known-warnings file.
- Tests (dispatcher): `TestServiceProviderBuilderTests`, `DependencyInjectionTests`.
- Defaults: plan-wide. Registration style matches the file (`AddSingleton`, last wins).
- Effort: S.
- Done: 03a7f24f

### Step 2 - Test containers register roles through `AddWorkspaceRoles` (D8, D14)
- Files: `RoslynSentinel.Tests.Support.Basic/TestEngines.cs`, `RoslynSentinel.Tests.Support.Advanced/TestEnginesAdvanced.cs`,
  `RoslynSentinel.Tests.Server/TestServiceProviderBuilder.cs`.
- Depends on: 1.
- Effect: text-neutral for production; test containers now resolve every role from the instance the test passed.
- Change: in `TestEngines.cs:41-45` and `TestEnginesAdvanced.cs:41-45`, replace the role registrations
  (`AddSingleton<ISolutionProvider>(workspaceManager)`, the `IWorkspaceManager` one and the `is IWorkspaceReader reader` /
  `AddSingleton(reader)` pair) with `services.AddWorkspaceRoles(workspaceManager)` (instance mode, D19); keep any
  registration of the instance's own static type. In `TestServiceProviderBuilder.cs:32-43`, replace the 10 role-interface
  registrations of the fake with `AddWorkspaceRoles(fake)`, keeping the fake's own registration and its `IScopedOperationLedger`
  registration; fix its XML doc reference `ServiceRegistrationExtensionsBasic.AddRoslynSentinelEnginesBasic` to
  `EngineServiceCollectionExtensionsBasic.AddRoslynSentinelEnginesBasic`.
- Done when: `Build` 0 errors.
- Tests (dispatcher): all of `RoslynSentinel.Tests.Server`; `WorkspaceReloadTrackingTests`, `UndoChangeTests`,
  `BasicRefactoringEngineTests` (`TestEngines` consumers).
- Defaults: plan-wide. If a line differs from the description (variable type, extra registration), keep its behaviour
  and report it.
- Effort: S.
- Done: 0b644cd8

### Step 3 - DI registration tests (D15)
- Files: `RoslynSentinel.Tests.Server/PersistentWorkspaceRegistrationTests.cs` (new).
- Depends on: 1, 2. Pairs with: 4a.
- Effect: text-neutral (tests only).
- Change: four NUnit tests (test table): `EveryRoleInterface_ResolvesToManagerSingleton` (container from
  `TestServiceProviderBuilder.BuildWithRealWorkspace()`; for each `typeof(PersistentWorkspaceManager).GetInterfaces()`
  except the D20 exclusion set `IDisposable`, `IScopedOperationLedger`, `ICircuitBreaker`, `IEolResolver` (one-line reason
  each), `GetService(type)` `Is.SameAs` the resolved PWM), `ScopedOperationLedger_IsNotRegistered`
  (`GetService<IScopedOperationLedger>()` is null: guards against a circular forward being added, D7), and
  `FakeContainer_RolesTheFakeLacks_ResolveNull` (`new ServiceCollection().AddWorkspaceRoles(FakeWorkspaceManager.ReadOnly())`
  (`FakeWorkspaceManager.cs:66`, instance mode D19); the five roles resolve null, `IWorkspaceManager` resolves the fake), and
  `FakeBuilderContainer_RolesTheFakeLacks_ResolveNull` (container from `TestServiceProviderBuilder.Build()`, which also
  calls `AddRoslynSentinelEnginesBasic`; the five roles resolve null, not a second PWM).
- Done when: `Build` 0 errors; the four tests pass.
- Defaults: plan-wide. Assert identity and null only; no text.
- Effort: S.
- Done: 1dbee1ac

### Step 4a - Breaker casts become implicit upcasts in tools (D16)
- Files: `RoslynSentinel.Tools.Basic/ServerStatusTools.cs`, `RoslynSentinel.Tools.Advanced/AsyncifyTools.cs`.
- Depends on: none. Pairs with: 3 or 4b.
- Effect: text-neutral.
- Change: `ServerStatusTools.McpServerStatusTool` lines 87-89: `var manual = (IManualCircuitBreaker)_workspaceManager;` and
  the `automatic` / `unrecoverable` lines become `IManualCircuitBreaker manual = _workspaceManager;` etc. (probe
  validated). `AsyncifyTools` line 4027 `((IManualCircuitBreaker)_workspaceManager).Reset();` becomes an implicit
  `IManualCircuitBreaker` local followed by `.Reset()`. One comment per site: the implicit upcast compiles only while
  `IWorkspaceManager` carries the role, so a later move fails at compile time.
- Done when: `Build` 0 errors.
- Dispatcher checks: each literal `Search(mode: text)` for `(IManualCircuitBreaker)_workspaceManager`,
  `(IAutomaticCircuitBreaker)_workspaceManager` and `(IUnrecoverableBreaker)_workspaceManager` returns 0 production hits.
- Tests (dispatcher): `McpServerStatusToolListingTests`, `McpServerStatusOperatingModeTests`, `AsyncifyToolsTests`.
- Defaults: plan-wide. Size (item 4): `AsyncifyTools.cs` is 4,047 lines; the edit is one cast expression, no new logic.
- Effort: S.
- Done: 66039949

### Step 4b - `Trip` casts become direct calls (D16)
- Files: `RoslynSentinel.Common/OperationBlobHelper.cs`, `RoslynSentinel.Common/ValidateAndApplyHelper.cs`.
- Depends on: none. Pairs with: 4a.
- Effect: text-neutral.
- Change: `((IUnrecoverableBreaker)workspaceManager).Trip(` becomes `workspaceManager.Trip(` in
  `OperationBlobHelper.WriteBlobForApplyAsync` (line 44, probe validated) and `ValidateAndApplyHelper.ValidateAndApplyAsync`
  (line 282).
- Done when: `Build` 0 errors.
- Dispatcher checks: literal `Search(mode: text, query: "(IUnrecoverableBreaker)workspaceManager")` returns 0 hits.
- Tests (dispatcher): `UnrecoverableBreakerTests`, `WriteChokepointGuardrailTests`.
- Defaults: plan-wide.
- Effort: S.
- Done: 2f7847d1

### Step 5a - Server filters resolve roles instead of the concrete manager (D2, D6, Q13)
- Files: `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`.
- Depends on: 1.
- Effect: text-neutral in production (same instance); fake-based containers now see the fake's roles (Risks).
- Change: one `batchEdits` call. Each `GetService<PersistentWorkspaceManager>()` resolves the role its site uses:
  617 `IWorkspaceHealthReporter` (`GetContentExternalFileChangesAsync`); 659 and 1203 `ISolutionProvider` (`GetSolutionRoot`);
  743 `IAutomaticCircuitBreaker`; 841 with the `HaltInfo.From` casts at 865-868: resolve `IWorkspaceHealthReporter`,
  `IUnrecoverableBreaker`, `IAutomaticCircuitBreaker`, `IManualCircuitBreaker` and pass them without casts, keeping the
  existing null guard's behaviour; 909-910 `GetService<IWorkspaceReloadFailureProvider>()?.ReloadFailure`; 947-953
  `IEditAttributionLedgerProvider`, `IEditEffectIndexProvider`, `ISolutionProvider` (`GetSolutionRoot`, `CurrentSolution`),
  `IWorkspaceReloadFailureProvider` (`ReloadFailure`). Line 511 (`WarmupAndAutoLoadBasic`) keeps
  `GetRequiredService<PersistentWorkspaceManager>()` with the comment "Concrete type: the 5-argument LoadSolutionAsync
  overload is on no interface." `ILogger<PersistentWorkspaceManager>` (623, 681) stays.
- Done when: `Build` 0 errors.
- Tests (dispatcher): all of `RoslynSentinel.Tests.Server` (includes `HaltStampFilterTests`).
- Defaults: plan-wide. A filter whose fake-container test changes branch is a RESCOPE, not a test edit.
- Effort: S.
- Done: c0feebcc

### Step 5b - Remaining concrete lookups (D2)
- Files: `RoslynSentinel.Server.Advanced/BreakerFilters.cs`, `RoslynSentinel.Server.Advanced/LargeResultOffloadFilter.cs`,
  `RoslynSentinel.Common/ToolResultMarshaller.cs`.
- Depends on: 1, 5a (Done-when counts both). Pairs with: 5a.
- Effect: text-neutral in production.
- Change: `BreakerFilters.cs:94` resolves `IUnrecoverableBreaker`; `LargeResultOffloadFilter.cs:27` and
  `ToolResultMarshaller.cs:71` resolve `ISolutionProvider` for `GetSolutionRoot()`. `LargeResultOffloadFilter.cs:28`
  (`ILogger<PersistentWorkspaceManager>`) stays.
- Done when: `Build` 0 errors.
- Dispatcher checks: `Search(mode: text, query: "Service<PersistentWorkspaceManager>")` (production) returns exactly 2
  hits: `AddPersistentWorkspace` and `ServiceRegistrationExtensionsBasic.cs` `WarmupAndAutoLoadBasic`.
- Tests (dispatcher): all of `RoslynSentinel.Tests.Server`; `GetLargeResultTests`.
- Defaults: plan-wide.
- Effort: S.
- Done: 58a53a1b

### Step 6a - `WorkspaceRoles.Of<T>` and typed `LedgerOf` (D17, D11)
- Files: `RoslynSentinel.Common/Workspace/WorkspaceRoles.cs` (new), `RoslynSentinel.Common/WriteRefusal.cs`.
- Depends on: the split plan closed (it creates `Common/Workspace/`). Pairs with: 6b.
- Effect: text-neutral (new members; old overload marked obsolete).
- Change: `CreateFile`: `internal static class WorkspaceRoles` (namespace `RoslynSentinel.Common`) with
  `internal static T? Of<T>(IWorkspaceManager? workspaceManager) where T : class => workspaceManager as T;`, a summary
  ("the single sanctioned role lookup for static code that holds only an IWorkspaceManager") and
  `// TODO remove when ValidateAndApplyHelper becomes an injected service (follow-up F-P1a in plan_pwm_di_role_registration)`.
  `WriteRefusal`: `Member addMember` `public static EditAttributionLedger? LedgerOf(IEditAttributionLedgerProvider? provider)
  => provider?.EditAttributions;` (probe validated) and `[Obsolete("Use LedgerOf(IEditAttributionLedgerProvider?)")]` on
  `LedgerOf(object? workspaceManager)`. Append the TODO's INBOX line.
- Done when: `Build` 0 errors.
- Tests (dispatcher): `StaleReadGuardTests` (StaleRead refusals name the last writer through `LedgerOf`).
- Defaults: plan-wide. `internal`: every caller is in `Common`; tests reach it through the existing IVT.
- Effort: S.
- Done: b96800ce

### Step 6b - Typed `ForCurrentCaller` and `LoadWaitTimedOutFor` (D11)
- Files: `RoslynSentinel.Common/EditAttributionFindings.cs`, `RoslynSentinel.Common/SolutionLoadState.cs`.
- Depends on: none. Pairs with: 6a.
- Effect: text-neutral.
- Change: add `EditAttributionFindings.ForCurrentCaller(IEditAttributionLedgerProvider? provider, IEnumerable<string> paths)`
  beside `ForCurrentCaller(object? workspaceManager, IEnumerable<string> paths)` (line 85) and
  `SolutionNotLoadedMessage.LoadWaitTimedOutFor(IBackgroundReloadSource? reloadSource, <same remaining parameters>)` beside
  the `object?` overload (`SolutionLoadState.cs:134`); same return types, bodies identical except the `as`/`is` probe
  reads the parameter. Mark both old overloads `[Obsolete("Use the <role interface> overload")]`, bodies unchanged.
  `PersistentWorkspaceManager.cs` `LoadWaitTimedOutFor(this, ...)` (~1754) binds to the typed overload with no edit (PWM
  implements `IBackgroundReloadSource`).
- Done when: `Build` 0 errors.
- Tests (dispatcher): `SolutionNotLoadedMessageTests`, `EditAttributionFindingsTests`.
- Defaults: plan-wide.
- Effort: S.
- Done: c4ecf846

### Step 7a - `ServerStatusTools` injects `IWorkspaceReloadFailureProvider` (D4)
- Files: `RoslynSentinel.Tools.Basic/ServerStatusTools.cs`; sweep batch A: `new ServerStatusTools(` sites in
  `RoslynSentinel.Tests.Tools.Basic` (5 files); sweep batch B: sites in `RoslynSentinel.Tests.Server` (5 files) and
  `RoslynSentinel.Tests.Git` (1 file). One commit after all three slices.
- Depends on: 1, 2, 4a.
- Effect: text-neutral in production (DI supplies the forward, `ToolClassRegistry.cs:101` row).
- Change: one `batchEdits` call (probe-validated shape): field, trailing `IWorkspaceReloadFailureProvider?
  reloadFailureProvider = null` after `IWorkspaceWarmup? warmup = null`, assignment; line 137
  `_workspaceManager as IWorkspaceReloadFailureProvider` reads the field. Sweeps per D18.
- Done when: `Build` 0 errors.
- Dispatcher checks: literal `Search(mode: text, query: "as IWorkspaceReloadFailureProvider", fileGlob:
  "RoslynSentinel.Tools.Basic/ServerStatusTools.cs")` returns 0 hits.
- Tests (dispatcher): `WorkspaceReloadFailureStatusTests`, `WorkspaceBrokenProjectReloadTests`, `McpServerStatusToolListingTests`.
- Defaults: plan-wide.
- Effort: S.
- Done: 0e525dec

### Step 7b - `WorkspaceFileEditService` injects attribution and edit-effect roles (D4, D11)
- Files: slice 1 `RoslynSentinel.Tools.Basic/WorkspaceFileEditService.cs` (fields, ctor, the three cast sites); slice 2
  the same file's two `LedgerOf` calls and `RoslynSentinel.Tools.Basic/WorkspaceTools.cs`; sweep: `new
  WorkspaceFileEditService(` test sites (9 sites, 4 files) per D18. One commit after all three slices.
- Depends on: 1, 2, 6a.
- Effect: text-neutral in production.
- Change: WFES ctor (line 90) gains trailing `IEditEffectIndexProvider? editEffectIndexProvider = null,
  IEditAttributionLedgerProvider? editAttributionLedgerProvider = null`; line 538 `(_workspaceManager as
  IEditEffectIndexProvider)?` reads `_editEffectIndexProvider?`; lines 609 and 705 read `_editAttributionLedgerProvider?`;
  `WriteRefusal.LedgerOf(_workspaceManager)` at 1613 and 1640 passes `_editAttributionLedgerProvider`. The
  `IScopedOperationLedger` cast at 532 stays (D7). `WorkspaceTools` ctor (line 46) gains the same two optional
  parameters and passes them to `new WorkspaceFileEditService(...)` at line 67.
- Done when: `Build` 0 errors.
- Dispatcher checks: literal searches for `as IEditEffectIndexProvider` and `as IEditAttributionLedgerProvider` in
  `RoslynSentinel.Tools.Basic/WorkspaceFileEditService.cs` return 0 hits.
- Tests (dispatcher): `UndoChangeConcurrentEditTests`, `UndoChangeTests`, `EditEffectMoveSignatureEmitterTests`,
  `EditEffectDeleteFileEmitterTests`, `ReplaceRangeTests`.
- Defaults: plan-wide. Size (item 4): `WorkspaceFileEditService.cs` is 2,760 lines; edits are a ctor parameter pair and
  call-site reads, no new logic.
- Effort: S.
- Done: 0c244775

### Step 7c - `WholeFileWriteService` injects edge-gate and attribution roles (D4, D11)
- Files: slice 1 `RoslynSentinel.Tools.Basic/WholeFileWriteService.cs` (fields, ctor, line 924); slice 2 the same
  file's five `LedgerOf` calls and `RoslynSentinel.Tools.Basic/WholeFileWriteTools.cs`. One commit after both slices.
- Depends on: 1, 2, 6a.
- Effect: text-neutral in production.
- Change: WFWS ctor (line 21) gains trailing `IEdgeGateLeaseSource? edgeGateLeaseSource = null,
  IEditAttributionLedgerProvider? editAttributionLedgerProvider = null`; line 924 `(_workspaceManager as
  IEdgeGateLeaseSource)?.Lease` reads `_edgeGateLeaseSource?.Lease`; the five `WriteRefusal.LedgerOf(_workspaceManager)`
  calls (73, 170, 1227, 1376, 1519) pass `_editAttributionLedgerProvider`. `WholeFileWriteTools` ctor (line 16) gains the
  two optional parameters and passes them at line 19. No test `new`s WFWS (tests build `WholeFileWriteTools` through
  `TestTools`, which Step 2 covers).
- Done when: `Build` 0 errors.
- Dispatcher checks: literal searches for `LedgerOf(_workspaceManager)` and `as IEdgeGateLeaseSource` in
  `RoslynSentinel.Tools.Basic/WholeFileWriteService.cs` return 0 hits.
- Tests (dispatcher): `CreateFileDeleteFileTests`, `ApplyDiffSizeGuardTests`, `StaleReadGuardTests`, `EdgeGateLeaseTests`.
- Defaults: plan-wide. Size (item 4): `WholeFileWriteService.cs` is 1,593 lines; edits are a ctor parameter pair and
  call-site arguments, no new logic.
- Effort: S.
- Done: 9d3c96f7

### Step 7d - `WorkspaceProjectManagementService` injects reload and attribution roles (D4, D11)
- Files: `RoslynSentinel.Tools.Basic/WorkspaceProjectManagementService.cs`, `RoslynSentinel.Tools.Basic/WorkspaceTools.cs`;
  sweep: `new WorkspaceProjectManagementService(` test sites (8 sites, 6 files) per D18. One commit after both slices.
- Depends on: 2, 6a, 6b, 7b.
- Effect: text-neutral in production.
- Change: WPMS ctor (line 42) gains trailing `IBackgroundReloadSource? backgroundReloadSource = null,
  IEditAttributionLedgerProvider? editAttributionLedgerProvider = null` after `restoreSolution = null`; line 818
  `LoadWaitTimedOutFor(_workspaceManager, timeout)` passes `_backgroundReloadSource`; line 1014 `LedgerOf(_workspaceManager)`
  passes `_editAttributionLedgerProvider`. `WorkspaceTools` gains `IBackgroundReloadSource? backgroundReloadSource = null`
  and passes both roles at line 63.
- Done when: `Build` 0 errors.
- Tests (dispatcher): `LoadSolutionWaitTests`, `CreateProjectOwnWritesTests`, `StaleReadEngineToolsTests`.
- Defaults: plan-wide.
- Effort: S.
- Done: d601aa50

### Step 7e - `WorkspaceBuildTestService` injects the attribution role (D4, D11)
- Files: `RoslynSentinel.Tools.Basic/WorkspaceBuildTestService.cs`, `RoslynSentinel.Tools.Basic/WorkspaceTools.cs`; sweep:
  `new WorkspaceBuildTestService(` test sites (4 sites, 3 files, 2 projects) per D18. One commit after both slices.
- Depends on: 2, 6b, 7d.
- Effect: text-neutral in production.
- Change: WBTS ctor (line 26) gains trailing `IEditAttributionLedgerProvider? editAttributionLedgerProvider = null`; the
  `ForCurrentCaller(_workspaceManager, ...)` calls at 263 and 275 pass the field; `WorkspaceTools` passes the role at line 66.
- Done when: `Build` 0 errors.
- Tests (dispatcher): `BuildDiagnosticsAttributionFindingsTests`, `SurfaceAwareHintsBuildTestingTests`;
  `RepoPathWorktreeTests` with suite "full" (`[Category("OutOfProcess")]`).
- Defaults: plan-wide.
- Effort: S.
- Done: ed034dbf

### Step 7f - `GitService` injects the attribution role (D4, D11)
- Files: `RoslynSentinel.Tools.Basic/GitService.cs`, `RoslynSentinel.Tools.Basic/GitTools.cs`; sweep: the `new GitTools(`
  test sites passing a real PWM (`RoslynSentinel.Tests.Git/GitStatusAttributionFindingsTests.cs:38`,
  `GitStatusRenameHintTests.cs:47`; the 13 fake sites stay) per D18. One commit after both slices.
- Depends on: 2, 6b.
- Effect: text-neutral in production.
- Change: `GitService(IWorkspaceManager workspaceManager, ILogger<GitTools> logger)` (line 14) gains
  `IEditAttributionLedgerProvider? editAttributionLedgerProvider = null`; line 38 `ForCurrentCaller(_workspaceManager, paths)`
  passes the field. `GitTools` ctor gains the same optional parameter and passes it at line 17 (`new GitService(...)`).
- Done when: `Build` 0 errors.
- Tests (dispatcher): `GitStatusAttributionFindingsTests`, `GitStatusRenameHintTests` with suite "full"
  (`[Category("OutOfProcess")]`).
- Defaults: plan-wide.
- Effort: S.
- Done: 353b20aa

### Step 7g - `ValidateAndApplyHelper` uses `WorkspaceRoles.Of` (D17)
- Files: `RoslynSentinel.Common/ValidateAndApplyHelper.cs`.
- Depends on: 4b, 6a, 6b.
- Effect: text-neutral.
- Change: line 237 `WriteRefusal.LedgerOf(workspaceManager)` passes
  `WorkspaceRoles.Of<IEditAttributionLedgerProvider>(workspaceManager)`; lines 246 and 333
  `EditAttributionFindings.ForCurrentCaller(workspaceManager, ...)` likewise.
- Done when: `Build` 0 errors.
- Tests (dispatcher): `EditAttributionFindingsSurfaceTests`, `EditAttributionRevalidationTests`, `WriteChokepointGuardrailTests`.
- Defaults: plan-wide.
- Effort: S.
- Done: aa41b309

### Step 7h - `SubAgentModelRun.AwaitSolutionLoadAsync` takes a typed reload source (D17)
- Files: slice 1 `RoslynSentinel.Tools.Advanced/SubAgentModelRun.cs`, `SubAgentService.cs`, `SubAgentTools.cs`; slice 2
  `SubAgentEvalService.cs`, `SubAgentEvalTools.cs` (all `RoslynSentinel.Tools.Advanced`). One commit after both slices.
- Depends on: 2, 6b.
- Effect: text-neutral in production.
- Change: `AwaitSolutionLoadAsync(IWorkspaceManager workspaceManager, CancellationToken cancellationToken)` (line 174)
  gains trailing `IBackgroundReloadSource? reloadSource = null` (after the token: optional, so its two test callers
  compile unchanged; comment the deviation from token-last) and its `LoadWaitTimedOutFor(workspaceManager, ...)` call
  (line 183) passes `reloadSource`. `SubAgentService(IWorkspaceManager workspaceManager, ILogger logger)` and
  `SubAgentEvalService(...)` (primary ctors) gain `IBackgroundReloadSource? backgroundReloadSource = null` and pass it at
  lines 52 and 25; `SubAgentTools` and `SubAgentEvalTools` gain the same optional ctor parameter and pass it at their
  `new SubAgent*Service(workspaceManager, logger)` (line 14 each).
- Done when: `Build` 0 errors.
- Tests (dispatcher): `SubAgentModelRunTests` (its two `AwaitSolutionLoadAsync` tests cover the no-wait path; the typed
  timed-out message is covered by `SolutionNotLoadedMessageTests`, the pass-through by Q21's test).
- Defaults: plan-wide.
- Effort: S.
- Done: fd9a9b6a

### Step 8 - Tests for the typed helpers and `WorkspaceRoles`
- Files: `RoslynSentinel.Tests/SolutionNotLoadedMessageTests.cs`, `RoslynSentinel.Tests.Basic/EditAttributionFindingsTests.cs`,
  `RoslynSentinel.Tests/WorkspaceRolesTests.cs` (new).
- Depends on: 6a, 6b.
- Effect: text-neutral (tests only).
- Change: move the three test calls that still bind to the obsolete overloads: `SolutionNotLoadedMessageTests.cs:171`
  (`new object()`), `:172` (`fake`) and `EditAttributionFindingsTests.cs:132` (`new object()`). Lines 173 (`null`), 179 and
  191 (`ReloadSourceStub`) already bind to the typed overload after Step 6b. An "absent provider" case passes `null` or
  `WorkspaceRoles.Of<T>(fake)`; keep one assertion per absent-provider case. New `WorkspaceRolesTests` (test table).
- Done when: `Build` 0 errors; no CS0618 from these files; the tests pass.
- Defaults: plan-wide. Values and identity only.
- Effort: S.

### Step 8b - Production-injection tests (D21)
- Files: `RoslynSentinel.Tests.Tools.Basic/RoleInjectionTests.cs` (new),
  `RoslynSentinel.Tests.Tools.Advanced/RoleInjectionAdvancedTests.cs` (new).
- Depends on: 7a-7h. Pairs with: none (runs before Step 9).
- Effect: text-neutral (tests only).
- Change: container shape copied from `ToolClassRegistrationTests.Setup` (`RoslynSentinel.Tests.Tools.Basic/ToolClassRegistrationTests.cs:27-41`:
  `AddLogging`, `AddRoslynSentinelEnginesBasic`, `AddRoslynSentinelToolServicesBasic`, `AddRoslynSentinelToolClassesBasic`,
  the `ToolsetService` stand-in, `ValidateOnBuild`), and for the Advanced file the same from
  `ToolClassRegistrationAdvancedTests.Setup` (`RoslynSentinel.Tests.Tools.Advanced/ToolClassRegistrationAdvancedTests.cs:~30`).
  `RoleInjectionTests.ProductionContainer_InjectsRolesIntoBasicConsumers`: resolve `WorkspaceTools`, `WholeFileWriteTools`
  and `GitTools` from the container, and build `ServerStatusTools` with
  `ActivatorUtilities.CreateInstance<ServerStatusTools>(provider, <ActiveToolSurface>, new StoppedByScriptMarker(WasFound:
  false, Details: null))`, constructing the `ActiveToolSurface` exactly as `McpServerStatusOperatingModeTests.cs:35` does. `RoleInjectionAdvancedTests.ProductionContainer_InjectsRolesIntoSubAgentTools`:
  resolve `SubAgentTools` and `SubAgentEvalTools`. Each test walks private instance fields selected by field type,
  recursing one level into fields whose type is one of the consumer services (`WorkspaceFileEditService`,
  `WorkspaceProjectManagementService`, `WorkspaceBuildTestService`, `WholeFileWriteService`, `GitService`,
  `SubAgentService`, `SubAgentEvalService`), and asserts every field typed as one of the five optional roles `Is.SameAs`
  the container's `PersistentWorkspaceManager`, with at least one such field per consumer service.
- Done when: `Build` 0 errors; both tests pass.
- Defaults: plan-wide. Field selection by type only, never by name. A consumer the container cannot build is reported;
  supplying a new registration is a RESCOPE.
- Effort: S.

### Step 9 - Remove the obsolete `object?` overloads (D11)
- Files: `RoslynSentinel.Common/WriteRefusal.cs`, `RoslynSentinel.Common/EditAttributionFindings.cs`,
  `RoslynSentinel.Common/SolutionLoadState.cs`.
- Depends on: 7a-7h, 8, 8b.
- Effect: text-neutral.
- Change: `Member remove` the three `object?` overloads, each selected with `memberName` plus a `contextSnippet` of its
  `object?` signature line (overloaded names).
- Done when: `Build` 0 errors.
- Dispatcher checks: no CS0618 for these members; literal searches for `LedgerOf(object?`, `ForCurrentCaller(object?` and
  `LoadWaitTimedOutFor(object?` return 0 hits; literal searches for `as IEditAttributionLedgerProvider`,
  `as IEditEffectIndexProvider`, `as IEdgeGateLeaseSource`, `as IWorkspaceReloadFailureProvider` and
  `is IBackgroundReloadSource` return 0 production hits.
- Tests (dispatcher): `SolutionNotLoadedMessageTests`, `EditAttributionFindingsTests`, `WorkspaceRolesTests`,
  `PersistentWorkspaceRegistrationTests`.
- Defaults: plan-wide.
- Effort: S.

### Step 10 - Docs and close-out
- Files: `docs/current/proposals/proposal_pwm_composition_facade.md` (P1 status line), `docs/current/TODO.md` (F-P1a line),
  `docs/generated/todo_markers.md` (`scripts/Get-TodoMarkers.ps1`).
- Depends on: 1-9.
- Effect: text-neutral.
- Change: mark P1 done in the proposal with this plan's commits; add F-P1a to TODO.md; regenerate TODO markers.
- Done when: `scripts/Test-GuidanceHygiene.ps1` passes.
- Defaults: plan-wide.
- Effort: S.

### Test table (checklist 8-11)

| Test | Behaviour covered | Fixture | Asserts | Pass criterion |
| --- | --- | --- | --- | --- |
| `PersistentWorkspaceRegistrationTests.EveryRoleInterface_ResolvesToManagerSingleton` (Step 3) | D14, D15: every PWM role interface is registered as a forward | `TestServiceProviderBuilder.BuildWithRealWorkspace()` (real PWM: identity with the production singleton cannot be shown with a fake) | `Is.SameAs` per interface from `GetInterfaces()` | all same instance |
| `PersistentWorkspaceRegistrationTests.ScopedOperationLedger_IsNotRegistered` (Step 3) | D7 | same | `GetService<IScopedOperationLedger>()` | null |
| `PersistentWorkspaceRegistrationTests.FakeContainer_RolesTheFakeLacks_ResolveNull` (Step 3) | D4, D19 instance mode | `FakeWorkspaceManager.ReadOnly()` in a clean `ServiceCollection` | null for 5 roles; `Is.SameAs` fake for `IWorkspaceManager` | as stated |
| `PersistentWorkspaceRegistrationTests.FakeBuilderContainer_RolesTheFakeLacks_ResolveNull` (Step 3) | D19: instance mode overrides the production factories | `TestServiceProviderBuilder.Build()` (fake plus `AddRoslynSentinelEnginesBasic`) | null for 5 roles | all null |
| `WorkspaceRolesTests.Of_OnManager_ReturnsSameInstanceForEachOptionalRole` (Step 8) | D17 lookup finds every optional role on PWM | `TestEngines.PersistentWorkspaceManager(...)` (real PWM: the fake lacks the roles by design) | `Is.SameAs` for the 5 roles | all same |
| `WorkspaceRolesTests.Of_OnFake_ReturnsNull` / `Of_Null_ReturnsNull` (Step 8) | D17 null path | `FakeWorkspaceManager.ReadOnly()` / none | null | null |
| `RoleInjectionTests.ProductionContainer_InjectsRolesIntoBasicConsumers` (Step 8b) | D21, D6: production-shaped DI injects every optional role into `ServerStatusTools`, `WorkspaceTools` services, `WholeFileWriteService`, `GitService` | container shape of `ToolClassRegistrationTests.Setup` (real PWM: identity with the singleton) | per role-typed private field (selected by type, one level deep) `Is.SameAs` PWM; at least one per service | all same, none missing |
| `RoleInjectionAdvancedTests.ProductionContainer_InjectsRolesIntoSubAgentTools` (Step 8b) | same for `SubAgentService`, `SubAgentEvalService` | container shape of `ToolClassRegistrationAdvancedTests.Setup` | same | same |
| `SolutionNotLoadedMessageTests`, `EditAttributionFindingsTests` (moved, Step 8) | D11 typed overloads keep behaviour | existing | existing structured asserts | pass |
| Existing fixtures named per step | each step is behaviour-neutral | existing | existing | 0 failing vs the pinned baseline |

No schema, description, response-size or eval work. No out-of-process tests.

## Out of scope

- Removing any interface from PWM or adding properties to it (proposal P2, P5).
- Any change to `PersistentWorkspaceManager.cs` or to an interface's members.
- Behaviour changes.
- The 94 `READCHOKEPOINT-CAST` sites (`design_read_chokepoint.md:306-310`), the ~49 role calls through
  `IWorkspaceManager` that fail at compile time when P2 moves a role, the ledger casts (D7), casts in test code (Q3).

### Follow-ups (not in this run)

- **F-P1a** [L]: turn `ValidateAndApplyHelper` into an injected `ValidateAndApplyService` singleton (roles by DI; 13
  production and 17 test callers; migration-first), then delete `WorkspaceRoles` (D17).
- Proposal P2: move the ledger (opener logic into a decorator, D7), the ready roles and the breaker cleanup.

## Risks and open decisions

### Grounding facts (2026-11-30, explore-tier2 sonnet; text searches at HEAD, no build or test run)

- `IWorkspaceManager` already inherits 10 role interfaces (`IWorkspaceManager.cs:16-18`, verified): `ISolutionProvider`,
  the three breakers, `IWorkspaceHealthReporter`, `IWorkspaceMutator`, `IRateLimiter`, `ISymbolResolver`,
  `IWorkspaceReader`, `IObservedContentLedger`. A cast from an `IWorkspaceManager`-typed value to one of them is a
  compile-time upcast and cannot return null. Six interfaces sit outside that closure: `IScopedOperationLedger`,
  `IWorkspaceReloadFailureProvider`, `IEditAttributionLedgerProvider`, `IEditEffectIndexProvider`,
  `IEdgeGateLeaseSource`, `IBackgroundReloadSource`.
- 119 production cast sites, 13 of them `as`/`is`. 94 target `IWorkspaceReader`: 66 upcasts from `IWorkspaceManager`
  fields, 28 downcasts from `ISolutionProvider` fields (`SymbolNavigationEngine` 25, `ValidationEngine` 2,
  `SymbolRelationshipService` 1). They are the documented `READCHOKEPOINT-CAST` pattern
  (`docs/current/design/design_read_chokepoint.md:306-310`), chosen to avoid widening 40-55 construction sites.
- The five fake-lacking interfaces are kept off `IWorkspaceManager` on purpose "so no fake has to implement it"
  (`EdgeGateLease.cs:5-9`, `IBackgroundReloadSource.cs:5-9`, `SolutionLoadState.cs:128-133`); tests pin the null path
  (`SolutionNotLoadedMessageTests.cs:171-173`, `EditAttributionFindingsTests.cs:132`). Three static helpers take
  `object?`: `WriteRefusal.LedgerOf` (9 production calls), `EditAttributionFindings.ForCurrentCaller` (5 production, 1
  test), `SolutionNotLoadedMessage.LoadWaitTimedOutFor` (3 production, 5 test).
- PWM's ctor takes `IScopedOperationLedger? ledger = null` and falls back to `new ScopedOperationLedgerEngine()`
  (`PersistentWorkspaceManager.cs:416-419`, verified). Registering `IScopedOperationLedger` as a forward to PWM would
  make PWM depend on itself (production hosts use `ValidateOnBuild`, `ServerStdio.cs:94`), and
  `ActivatorUtilities.CreateInstance<PersistentWorkspaceManager>` in `TestEngines.cs:53` (~617 test sites) would build a
  second PWM for the parameter. `EngineServiceCollectionExtensionsAdvanced.cs:54` registers an unused
  `ScopedOperationLedgerEngine`.
- Test containers: `TestEngines.cs:41-45` / `TestEnginesAdvanced.cs:41-45` register 3 interfaces from the caller's
  instance; `Tests.Server/TestServiceProviderBuilder.cs:32-43` registers the fake for 11 of 17. Any other interface
  would resolve the production forward, i.e. a second real PWM even when the caller passed a fake.
- Concrete-PWM resolutions: 15 production sites (12 in `ServiceRegistrationExtensionsBasic.cs`: 511, 617, 659, 743,
  841, 909, 947, 948, 950, 951, 953, 1203; `BreakerFilters.cs:94`; `LargeResultOffloadFilter.cs:27`;
  `ToolResultMarshaller.cs:71`). All but `:511` use members a role interface covers; `:511`
  (`WarmupAndAutoLoadBasic`) calls the 5-argument `LoadSolutionAsync` overload, which is on no interface.
- Home: every host and test funnels through `AddRoslynSentinelEnginesBasic`
  (`EngineServiceCollectionExtensionsBasic.cs`, 82 lines, namespace `Microsoft.Extensions.DependencyInjection`);
  `Common` has no `IServiceCollection` extension today.
- Ctor cascades: services `new`-ed by tool classes (`WholeFileWriteTools.cs:19`, `WorkspaceTools.cs:67,73`,
  `CoreRefactoringTools.cs:31`); test `new` sites: `ServerStatusTools` 14, `WorkspaceFileEditService` 9, `AdminTools` 7,
  `SymbolNavigationService` 6, `AsyncifyTools` 4. `ServerStatusTools` already uses optional trailing `= null` params.
- Touched files over 1,500 lines (checklist item 4): `AsyncifyTools.cs` 4,047, `SymbolNavigationEngine.cs` 3,913,
  `WorkspaceFileEditService.cs` 2,760, `BasicRefactoringEngine.cs` 1,979, `SignatureEditEngine.cs` 1,922,
  `WholeFileWriteService.cs` 1,593, `RefactoringStructuralService.cs` 1,543 (edits are ctor and cast-site changes only).
- No test asserts registration counts; DI test models: `Tests.Server/TestServiceProviderBuilderTests.cs`,
  `DependencyInjectionTests.cs`, `TestServiceProviderBuilder.BuildWithRealWorkspace()` (real PWM, `ValidateOnBuild`).
- Prior work: closed blocker `blocking_error_iworkspacereader_never_registered_server_wont_start.md` (a missed
  forward broke startup). The abandoned narrow-interface attempt is documented only by the proposal's one sentence.

### Open

None (Q19-Q21 settled as D19-D21; text kept below as history).

- Q19 (settled, D19) Test containers and disposal: D8's `AddWorkspaceRoles(_ => instance)` is a factory
  registration, so disposing a test provider would dispose the caller's manager (today's instance registrations are not
  disposed by the container). Option A (recommended): one static role list in Engines.Basic, two registration modes:
  `AddWorkspaceRoles(Func<IServiceProvider, IWorkspaceManager>)` (factories, production) and
  `AddWorkspaceRoles(IWorkspaceManager instance)` (instance registrations, tests; roles the instance lacks are skipped,
  so `GetService` returns null). Option B: keep factories in tests and accept container disposal of the caller's manager.
- Q20 (owner; adjusts D15) The DI test's exclusion set: `GetInterfaces()` also returns inherited `ICircuitBreaker`
  (`ICircuitBreaker.cs:19,48,86`; PWM's implementation throws "Ambiguous", `PersistentWorkspaceManager.cs:3310`) and
  `IEolResolver` (`IWorkspaceMutator.cs:18`). Option A (recommended): explicit exclusion set `IDisposable`,
  `IScopedOperationLedger`, `ICircuitBreaker`, `IEolResolver`, each with a one-line reason in the test; a new role
  interface added to PWM still fails the test. Option B: exclude every interface another PWM interface inherits (also
  drops `ISolutionProvider`, `IWorkspaceReader` and the other inherited roles from the assertion).
- Q21 (owner; checklist item 8) No test shows the production container injects non-null roles into the seven consumers.
  Option A (recommended): one test in Step 8, `ProductionContainer_InjectsRolesIntoConsumers`: build each consumer
  (`ServerStatusTools`, `WorkspaceTools` and its inner services, `WholeFileWriteTools`, `GitTools`, `SubAgentTools`,
  `SubAgentEvalTools`) with `ActivatorUtilities.CreateInstance` over `BuildWithRealWorkspace()` and assert, by reflection
  on private fields selected by field TYPE (not name), that each role field `Is.SameAs` the PWM. Option B: rely on the
  existing behaviour tests per step (they run through `new` or test factories, not the production container).

(Q18 settled as D18; text kept below as history.)

- Q18 (settled, D18) Test `new` sites of the consumers that gain an optional role (Steps 7a, 7b, 7d, 7e): a test that passes a
  real PWM and relies on the role (for example `UndoChangeConcurrentEditTests` with the attribution ledger,
  `WorkspaceReloadFailureStatusTests` with the reload failure) would get null after the step. Counts of `new` sites:
  `ServerStatusTools` 14 (11 files), `WorkspaceFileEditService` 9, `WorkspaceProjectManagementService` 8,
  `WorkspaceBuildTestService` 4. Options: A (recommended) each step includes an `implementer-sweep` slice that adds the
  role as a named argument (`reloadFailureProvider: manager`) at every `new` site passing a PWM, fake sites unchanged,
  one commit with the production slice; B a ctor fallback `?? workspaceManager as T` (tests untouched, but a silent
  cast stays in production code until P2, against D6).

### Risks

- Fake-based containers: `TestServiceProviderBuilder.Build` also calls `AddRoslynSentinelEnginesBasic`, so today
  `GetService<PersistentWorkspaceManager>()` there returns a real second PWM. After Steps 2 and 5 the role lookups
  return the fake, whose breaker members throw `NotImplementedException` (`FakeWorkspaceManager.cs:347`). Only two tests
  use `Build` (`TestServiceProviderBuilderTests.cs:15,34`) and neither runs a filter, so the practical risk is small;
  Steps 5a/5b run all of `Tests.Server`, and a changed branch is a RESCOPE.
- Disposal: MS DI disposes what a factory registration returns, once per registration. Production already registers 3
  forwards; Step 1 makes it 16, so `PersistentWorkspaceManager.Dispose` (no early return; calls
  `_warmup?.OnManagerDisposed()`) runs up to 17 times at container dispose (inferred, not run). Q19 covers the test side.
- An `AddSingleton<T>(factory)` whose factory returns null (a role the fake lacks) must resolve null through `GetService`
  and through an optional ctor parameter; Step 3's fake-container test checks the first, Step 7's tests the second
  (MS DI behaviour inferred, not run).
- Line numbers are from HEAD after `522e9389` (PWM 3,551 lines; ctor at 364, `LoadWaitTimedOutFor(this, ...)` at 1757,
  `ScopedLedgerOpenerConflict` at 3446, `TryOpen` at 3483); Grounding facts and the Q10 entry quote pre-split lines.
- Step 8b's container is production-shaped (Engines and Tools registration), not the Server host path: the host's
  `ActiveToolSurface` factory, the gated `WriteToolAdviceHelper` and per-mode class registration
  (`ServiceRegistrationExtensionsBasic.cs:398-440`) are not exercised. Role injection itself comes from
  `AddPersistentWorkspace()` inside `AddRoslynSentinelEnginesBasic`, which the host also calls.
- `WorkspaceTools.cs` is edited by Steps 7b, 7d and 7e in sequence; its ctor ends with three new optional parameters.

### Question history (all settled except Q18; answers in the Decision log)

Questions known at intake (numbers fixed for the session):
- Q1 Home of `AddPersistentWorkspace()`: `Engines.Basic` (where the three forwards live today) or `Common` (beside PWM).
- Q2 Are the concrete-type resolutions (`GetRequiredService<PersistentWorkspaceManager>` / `GetService<...>` in
  `ServiceRegistrationExtensionsBasic.cs` (17 hits), `LargeResultOffloadFilter.cs:27`, `BreakerFilters.cs:94`,
  `ToolResultMarshaller.cs:71`) in scope?
- Q3 Are casts in test code in scope?
- Q4 How do tests that build consumers with `FakeWorkspaceManager` supply the five interfaces it lacks
  (`IWorkspaceReloadFailureProvider`, `IEditAttributionLedgerProvider`, `IEditEffectIndexProvider`,
  `IEdgeGateLeaseSource`, `IBackgroundReloadSource`)?

Raised by grounding:
- Q6 (owner, upstream) Scope: narrowed P1 (only what proposal P2/P5 need) vs fold P1 into P2/P5 per role vs the
  original full sweep including the 94 `READCHOKEPOINT-CAST` sites.
- Q7 (owner) `IScopedOperationLedger` ownership: register `ScopedOperationLedgerEngine` as the singleton PWM receives
  through its existing ctor parameter, instead of a forward to PWM. Depends on Q10.
- Q8 (owner) Test containers: one helper that registers every role from a given instance, used by `TestEngines`,
  `TestEnginesAdvanced` and `TestServiceProviderBuilder`.
- Q9 (investigation) Consumers that call members of the roles P2 removes from `IWorkspaceManager` (breakers,
  `IRateLimiter`, `ISymbolResolver`, `IObservedContentLedger`) through an `IWorkspaceManager`/`ISolutionProvider`
  reference, counted per role. Gates Q6 sizing.
- Q10 (investigation) Is PWM's `IScopedOperationLedger` implementation a pure forward to `_ledger`, or does it add logic
  (`ScopedLedgerOpenerConflict`, `TryOpen` at `PersistentWorkspaceManager.cs:3874-3929`)? Gates Q7.
- Q11 (owner) Retype the three `object?` helpers (`LedgerOf`, `ForCurrentCaller`, `LoadWaitTimedOutFor`) to the
  nullable role interface so a later move is compile-checked.
- Q12 (implementer default, proposed) Injected roles are optional trailing ctor parameters (`= null`), matching the
  `ServerStatusTools` idiom; null keeps today's `as`-null behaviour.
- Q16 (owner) Explicit casts to roles inside `IWorkspaceManager`'s closure used for disambiguation or clarity
  (`ServerStatusTools.cs:87-89`, `AsyncifyTools.cs:4027`, `OperationBlobHelper.cs:44`, `ValidateAndApplyHelper.cs:282`)
  are the same runtime hazard D6 targets: replace with implicit upcasts / direct calls (compile-caught later), inject
  the breakers, or leave to P2.
- Q17 (owner; partly reopens Q4/D4 and Q11/D11) Callers that hold only an `IWorkspaceManager` in a static context cannot
  receive an injected role: `ValidateAndApplyHelper.ValidateAndApplyAsync` (static; `LedgerOf` at :237,
  `ForCurrentCaller` at :246, :333; 13 production and 17 test callers of the helper) and `SubAgentModelRun` (static
  class; `LoadWaitTimedOutFor` at :183). `PersistentWorkspaceManager.cs:1754` passes `this`, which binds to a typed
  overload without an edit. Options: one named lookup `WorkspaceRoles.Of<T>(IWorkspaceManager?)` for static contexts
  only; the same lookup everywhere instead of ctor injection; or widen the static helpers with typed parameters.
- Q13 (implementer default, proposed) `WarmupAndAutoLoadBasic` (`ServiceRegistrationExtensionsBasic.cs:511`) keeps
  resolving concrete PWM, with a comment naming the 5-argument `LoadSolutionAsync` overload as the reason.

## Moved from TODO.md (2026-12-08)

- [OPEN] Migrate the last production caller off the obsolete ISolutionProvider.CurrentSolution (2026-11-30) - NOT DESIGNED; owner chose option C (async evidence chain): `ToolCallContext.CurrentSolution` (a sync `Func<Solution?>`) becomes an async source read via `IWorkspaceReader.GetSolutionAsync(ReadSource.Committed)`, which makes `EditEffectEvidence.ReadSolution`/`ForCurrentCall`/`FactForCurrentCall`, `NotFoundEvidence.ForCurrentCall`, `SpeculativeAdvice.Resolve`/`ResolveForFile` and `WorkspaceReadNavigationService.AddZeroHitEvidence` async and deletes the CS0618 pragma at `ServiceRegistrationExtensionsBasic.cs` `AddAgentIdentityFilter`; open: GetSolutionAsync throws when no solution is loaded (the note wants null) and may fold pending changes on read; about 170 test references to `CurrentSolution` remain; effort L - [plan](../../plans/closed/plan_pwm_di_role_registration.md)

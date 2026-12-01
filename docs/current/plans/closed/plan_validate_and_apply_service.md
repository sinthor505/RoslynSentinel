# Plan: turn ValidateAndApplyHelper into an injected ValidateAndApplyService and delete WorkspaceRoles

**Status:** IMPLEMENTED 2026-11-30. a6998fd4 (1), f1e398ad (2), 938a4a5c (2t), 7c7ced35 (3), 47f427b0 (4), 3c976cb7 (5), 52958a34 (6), 0f22f75c (7), aab2e827 (8), 0708ef92 (9), 1c205ce6 (10a), 4e4d1849 (10b), 49895bfd (10c), f40bb281 (11a), ceebc069 (11b); full run at ceebc069 had only 2 Harness failures from the JSON toolset session.

## Problem
`ValidateAndApplyHelper` (static, `RoslynSentinel.Common/ValidateAndApplyHelper.cs`, 549 lines) is the shared write
chokepoint. It needs one workspace role, `IEditAttributionLedgerProvider`, but is static, so plan pwm_di_role_registration
(D17, Step 6a) added a temporary lookup `WorkspaceRoles.Of<T>(IWorkspaceManager?)`
(`RoslynSentinel.Common/Workspace/WorkspaceRoles.cs`, 11 lines) with a `// TODO` naming follow-up F-P1a. The lookup is used at
three sites only (`ValidateAndApplyHelper.cs:237`, `:246`, `:336`) plus `WorkspaceRolesTests.cs` and
`SolutionNotLoadedMessageTests.cs:171`. This plan is F-P1a: the two role-reading members become instance members of an
injected `ValidateAndApplyService`, their callers move over migration-first, and `WorkspaceRoles` is deleted.

Sources: [TODO.md F-P1a](../../TODO.md), [closed plan](plan_pwm_di_role_registration.md) (D17), INBOX 2026-11-30 19:48.

Goal: no static role lookup; the apply chokepoint receives its role by constructor injection. Non-goals: moving roles out of
`IWorkspaceManager` (proposal P2), any change to validation or apply behaviour or wire output.

Measured size (grounding 2026-11-30): `ValidateAndApplyAsync` has 13 production callers (12 files) and 17 test calls (10
files; 9 on `FakeWorkspaceManager`, 8 on `PersistentWorkspaceManager`); `BuildValidationRejectionAsync` has 1 external caller
(`WholeFileWriteService.cs:948`). The six other static members have ~35 production and ~15 test callers and do not change.

## Decision
- 2026-11-30 Q1 (owner, "as recommended"): D1 "service stays in Common". `ValidateAndApplyService` lives in
  `RoslynSentinel.Common` beside the helper; registered from `Engines.Basic`. Why: `TestCategoryApplyEngine` (Engines.Basic)
  is a caller, so Common or Engines.* is required; no file move. Rejected: Engines.Core (touches every using), a Common DI extension.
- 2026-11-30 Q2 (owner): D2 "only role-reading members become instance". `ValidateAndApplyAsync` and
  `BuildValidationRejectionAsync` become instance members; `ComputeLineChangesAsync`, `DescribeUntouchedFileErrors`,
  `DetachChangedFiles`, `BuildDiffFromPreImages`, `BuildDiffAsync`, `ReadBeforeTextsAsync` stay static (none reads a role).
  Rejected: converting all members (~50 extra call-site edits).
- 2026-11-30 Q3 (owner): D3 "ctor takes only the ledger provider". `ValidateAndApplyService(IEditAttributionLedgerProvider? ledgers)`;
  `ValidationEngine`, `IWorkspaceManager`, `ILogger` stay per-call arguments. Rejected: holding engine and logger (4 hand-built + 5 test `new` sites).
- 2026-11-30 Q5 (owner): D5 "static and convenience-constructor classes". `MoveFileCopyAndObsolete.RunAsync` takes the service as a
  parameter. (The convenience-constructor half of D5 is reopened and replaced by D12.)
- 2026-11-30 Q12 (owner, reopens D5; readiness round 1 finding 10): D12 "delete the convenience constructors".
  `AdvancedRefactoringTools(IWorkspaceManager)` (`AdvancedRefactoringTools.cs:32-46`) and `GenerationTools(IWorkspaceManager,
  ILogger<GenerationTools>)` (`GenerationTools.cs:29-40`) have no direct callers (production, tests, registry; only the
  `ActivatorUtilities` factories at `TestToolsAdvanced.cs:21,24,27`, which resolve from a container that registers every engine,
  so they pick the DI constructor). They are deleted in Step 9, avoiding two `as IEditAttributionLedgerProvider` casts. A test
  factory that did select one fails loudly and is fixed in the same step. Rejected: keep and build a default service with a cast.
- 2026-11-30 Q7 (owner): D7 "land first". This plan lands before the roadmap plan's `ToolErrorMapper` cut; migration-first slice
  order keeps them compatible. `FirstMatchRatchetTests.cs:152` key for `DetachChangedFiles` is unaffected (member stays static).
- 2026-11-30 Q10 (investigation, settled): D10 "no other role reads". `ToolErrorMapper.ToResultError` takes `ISolutionProvider` and
  ignores it; `OperationBlobWriter.WriteApplyBlobAsync` takes only `solutionRoot`; `EditAttributionFindings.ForCurrentCaller` and
  `WriteRefusal.LedgerOf` take the typed provider. The only role lookup is `WorkspaceRoles.Of` at the three sites. D3 stands.
- 2026-11-30 Q11 (investigation, settled): production `new` sites: `CoreRefactoringTools.cs:31`, `NamedArgumentsTools.cs:26`,
  `SemanticFindReplaceTools.cs:28`, `WholeFileWriteTools.cs:19`; `MoveFileCopyAndObsolete.RunAsync` has one caller
  (`WholeFileWriteService.cs:364`). Test `new` sites (corrected by readiness round 1; `ChangeSignature` dry runs report the
  authoritative list per step): `CoreRefactoringTools` x2 (`MoveMemberToolCollateralRefusalTests.cs:102`,
  `MoveMemberToolMultiAgentRefusalTests.cs:72`; `TestPlacementRatchetTests.cs:146` is inside a source literal, not a call);
  `QualifyCrefsService` x2 (`QualifyCrefsToolTests.cs:97`, `QualifyCrefsProjectMissTests.cs:18`); `RefactoringSignatureService` x2
  (`ConstructorParameterCallSiteFixupTests.cs:73`, `RoslynSentinel.Tests.Advanced/MassiveRefactoringTests.cs:59`);
  `NamedArgumentsService` x1 (`NamedArgumentsMissTests.cs:45`); `SemanticFindReplaceService` x4
  (`SemanticFindReplaceConstructionTests.cs:137`, `SemanticFindReplaceNullForgivingTests.cs:106`,
  `SemanticReplaceUnresolvedIdTests.cs:45`, `UndoChangeConcurrentEditTests.cs:59`). Classes built through `ActivatorUtilities`
  (`TestTools.cs`, `TestToolsAdvanced.cs:21,24,27`) absorb the new parameter from the container and are not rewritten.
- 2026-11-30 Tool probe (dry run, `ChangeSignature`, `QualifyCrefsService` ctor, added `IEditAttributionLedgerProvider ledgers`
  with `defaultValue: "null!"`): `dry_run_ok`, "old signature removed: every caller migrated"; the expression in `defaultValue`
  is written as the argument at every call site, including test projects (2 test files changed). With a plain `null` default and
  a nullable type the parameter is optional and no caller changes, so a missed caller would silently get null. A new parameter
  needs `name`, `type` and `defaultValue` (null `defaultValue` is refused). Route used in Steps 3-9: add the required parameter
  with `ChangeSignature(oldSignature: remove, defaultValue: "new ValidateAndApplyService(null)")`, then wire the field by hand.
  A test that needs the persistent ledger fails loudly and is fixed with the Step 2 factory (not silent).
  Second probe (dry run, `RefactoringSignatureService` ctor, trailing optional `activeToolSurface = null`): the parameter list
  `[0..5, {new}, 6]` inserts the new required parameter before the optional one, `dry_run_ok`, two test files changed, plus a
  Caution that `ActivatorUtilities.CreateInstance` sites (`TestTools.cs:95`) are not rewritten (they resolve at runtime). So in
  classes with trailing optional parameters the new parameter goes immediately after the last required one (CS1737 otherwise).
- Implementer defaults (stated, not asked): Q4 migration-first (service beside static, static members `[Obsolete("Use
  ValidateAndApplyService")]`, callers in slices, statics and `WorkspaceRoles` removed last); Q6 factory
  `TestEngines.ValidateAndApplyService(IWorkspaceManager)` in `Tests.Support.Basic/TestEngines.cs`; Q8 nullable ctor
  parameter (null when the manager lacks the role, as `AddWorkspaceRoles(fake)` registers); Q9 use
  `((IWorkspaceManager)fake) as IBackgroundReloadSource` at `SolutionNotLoadedMessageTests.cs:171` (`FakeWorkspaceManager` is
  sealed and lacks the role, so `Of` returned null and a direct `as` on `fake` would be CS0039; line 172 asserts the null case).
- 2026-11-30 Readiness (plan-design): independent review clean at 784ff36b. Round 1 (11 findings, incl. two compile errors and a
  layering-ratchet failure) fixed; round 2 marked 10 fixed and 1 partly, then raised 6 low findings (N1-N6), all applied
  (T6 list, `BuildDiffAsync` in Step 1, unused `using` and baseline line in Step 11a, per-step placeholder search, the
  `IWorkspaceManager` cast in Step 11b, Step 9 edit count). Accepted unverified: `ActivatorUtilities` preferring the DI constructor
  (covered by T6), no DI cycle through the new singleton (a cycle would fail T1).
- Peers (2026-11-30 `ListAgents`): `roslynsentinel-de` (JSON toolset definitions plan) and `pwm_di_role_registration`, both idle; git status clean at start.

### Current design
Built: `ValidateAndApplyService(IEditAttributionLedgerProvider? ledgers)` in Common with `ValidateAndApplyAsync` and
`BuildValidationRejectionAsync` as instance members (bodies moved from the helper; the three `WorkspaceRoles.Of` calls become
the `_ledgers` field); singleton registration in `AddRoslynSentinelEnginesBasic`; 15 consumer classes take it as a required
constructor parameter (the two convenience constructors are deleted, D12); test factory; `WorkspaceRoles`, its test and the
helper's two obsolete wrappers deleted last; `docs/known-services-namespace-users.txt` updated for the layering ratchet.
Left out: the other static helper members, `ToolErrorMapper` cut (roadmap plan), roles leaving PWM (P2). Exceptions: none.
Still open: none.

## Design review (checklist 1-12)
1 pass: no tuple or anonymous type added (the existing `describeEditImpact` tuple delegate moves unchanged). 2 pass: no value
duplicated; `ChangedFilesPayloadName` stays one constant in the helper. 3 pass: reuses `ValidationEngine`, the
`TestEngines.ValidationEngine(manager)` pattern and the existing `AddWorkspaceRoles` registrations; no precedent conversion
found in the repo. 4 pass with justification: the service is moved code, not new logic, so the "new code to Common" rule is
met by D1; edits to `WholeFileWriteService.cs` (1597 lines) and `RefactoringStructuralService.cs` (1543) are ctor
parameter, field and call renames only, no new members of substance; no plan IN PROGRESS is splitting either file (the
roadmap and shared-pipeline plans are DRAFT/parked). 5: next change to this behaviour touches one place (the service); a
missed consumer is a compile error (required parameter); hot path (write chokepoint): the change removes a per-call `as`
cast and adds one singleton resolution at construction, no per-call cost, so no performance probe. 6 pass: no wire or
typed-signal change. 7: simplest version is the status quo plus the `WorkspaceRoles` lookup, rejected by the TODO and D17
(a temporary shim with a TODO); the second simplest is an explicit `IEditAttributionLedgerProvider?` parameter on the static
`ValidateAndApplyAsync` (as `WriteRefusal.LedgerOf` and `ForCurrentCaller` already take), rejected because it needs the same
16-class fan-out so consumers can supply the provider, grows a 19-parameter signature to 20 and leaves no object to hold the
role; the smallest design that deletes the lookup is a one-parameter service (D3) with every other member left static (D2). 8-11: test table below; fakes first; no out-of-process work; no text asserts. 12: slice map below.



## Execution rules
Run mode: Batched (15 consumer classes across 4 projects, a full test run at the end); not Direct because the plan has 16
steps and slices and several need `implementer-senior` or the sweep lane.

Gates: one `Build`/`RunTest` at a time (the dispatcher builds; lanes edit). Baseline: full test suite at 0 failures at HEAD
`0502a6fe`; build warnings compared with `docs/known-build-warnings.*.txt`, CS0618 from the `[Obsolete]` wrappers expected
between Step 1 and Step 11a and gone after it. No schema, description or response change, so no schema-budget delta.

Sizing rule: "Files" counts files an implementer edits by hand (tier D1: 3 files, 10 edits). Files a `ChangeSignature` call writes
(call sites in other projects, mostly tests) are listed by its `dryRun` `affectedFiles`; a slice whose dry run plus hand edits
exceeds 8 files (tier S0) is split before it is applied. `ChangeSignature` calls count as operations, not edits.

| Step | Hand-edited files | Edits | Tool-written test files (probe or grounding) | Projects | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 3 (new service, helper, ratchet baseline txt) | 3 + move | 0 | Common, docs | implementer-senior |
| 2 | 2 | 2 | 0 | Engines.Basic, Tests.Support.Basic | implementer |
| 2t | 1 (new) | 2 tests | 0 | Tests | test-writer |
| 3 | 1 | 3 | 0 | Engines.Basic | implementer |
| 4 | 3 | 9 | 4 | Tools.Basic (+2 test projects) | implementer |
| 5 | 3 | 9 | 1 (+ structural tests per dry run) | Tools.Basic | implementer |
| 6 | 2 | 6 | 4 | Tools.Basic | implementer |
| 7 | 2 | 7 | 2 | Tools.Basic | implementer |
| 8 | 3 | 10 | per dry run | Tools.Basic | implementer (senior on first failure) |
| 9 | 3 (two tools classes, `TestToolsAdvanced.cs` comment) | 9 | 1 | Tools.Advanced | implementer |
| 10a | 5 | 8 sites | 0 | Tests.Battery.Basic, Tests.Basic | implementer-sweep |
| 10b | 3 | 6 sites | 0 | Tests.Tools.Basic, Tests.Basic | implementer-sweep |
| 10c | 2 | 3 sites | 0 | Tests | implementer-sweep |
| 11a | 3 + baseline txt | 4 | 0 | Common | implementer |
| 11b | 1 edit + 2 deletes | 3 | 0 | Common, Tests | implementer |
| 12 | docs, scripts | - | - | - | dispatcher |

Slice map, one builder (the dispatcher). Order: 1, 2, then pairs (2t with 3), (4 with 5), (6 with 7), (8 with 9), then (10a with
10b), 10c, 11a, 11b, 12. Pairs touch disjoint files. Steps 3-9 each leave the tree compile-green (required parameter added by
`ChangeSignature`, which fixes all direct call sites; the static wrappers stay until Step 11a). Every step is text-neutral (no
wire or behaviour change); no cross-plan baseline.

## Steps

### Step 1 - `ValidateAndApplyService` and obsolete helper wrappers (D1, D2, D3, D10)
- Files: `RoslynSentinel.Common/ValidateAndApplyService.cs` (new), `RoslynSentinel.Common/ValidateAndApplyHelper.cs`,
  `docs/known-services-namespace-users.txt`.
- Depends on: none.
- Effect: text-neutral. New `public class ValidateAndApplyService` with `public ValidateAndApplyService(IEditAttributionLedgerProvider? ledgers)`,
  instance `ValidateAndApplyAsync` (the helper's current signature, `ValidateAndApplyHelper.cs:81-129`, 19 parameters) and
  `internal BuildValidationRejectionAsync` (same signature as `ValidateAndApplyHelper.cs:312`).
- Change: create the file with `WriteFile`; move both bodies from the helper (`GetMethodSource` for each), replacing the three
  `WorkspaceRoles.Of<IEditAttributionLedgerProvider>(workspaceManager)` calls (helper lines 237, 246, 336) with the `_ledgers`
  field. Statics the moved code calls and that stay in the helper: `ReadBeforeTextsAsync`, `BuildDiffFromPreImages`,
  `DetachChangedFiles`, `DescribeUntouchedFileErrors`, `BuildDiffAsync` (public), and the private `ComputeLineChanges` (:474, also used by
  `ComputeLineChangesAsync` at :508, so make it `internal`); call them as `ValidateAndApplyHelper.X`. Other private helpers used
  only by the moved methods (`MergeFindings`, `TryAutoCorrectAsync`) move with them; one also used elsewhere becomes `internal` in
  the helper. The moved code calls `ToolErrorMapper` (namespace `RoslynSentinel.Services.Core`), so the new file needs that using:
  add its path to `docs/known-services-namespace-users.txt` (same format as the helper's line 27; the helper stays listed until
  Step 11a). In the helper replace the two method bodies with forwarders marked `[Obsolete("Use ValidateAndApplyService")]`:
  `=> new ValidateAndApplyService(WorkspaceRoles.Of<IEditAttributionLedgerProvider>(workspaceManager)).ValidateAndApplyAsync(...)`
  (same for `BuildValidationRejectionAsync`). Keep the three `// TODO` markers (:112, :130, :190) with the moved code.
- Done when: `Build` 0 errors; `Search(mode: text, query: "WorkspaceRoles", fileGlob: "RoslynSentinel.Common/ValidateAndApplyService.cs")`
  finds none; dispatcher runs `RunTest` for `LayeringRatchetTests` and it passes.
- Defaults: lower-risk option on a tie (`internal` rather than moving a shared private); new `// TODO` for anything left; a body edit
  beyond the role swap is a RESCOPE.
- Effort: M

### Step 2 - Registration and test factory (D1, Q4, Q6)
- Files: `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`, `RoslynSentinel.Tests.Support.Basic/TestEngines.cs`.
- Depends on: Step 1.
- Effect: text-neutral. In `AddRoslynSentinelEnginesBasic` add `services.AddSingleton(sp => new ValidateAndApplyService(sp.GetService<IEditAttributionLedgerProvider>()))`
  next to the `ValidationEngine` registration (factory form, so a container whose role resolves to null still builds). Add
  `public static ValidateAndApplyService ValidateAndApplyService(IWorkspaceManager workspaceManager)` to `TestEngines` returning
  `new ValidateAndApplyService(workspaceManager as IEditAttributionLedgerProvider)` (the one test-side cast; same shape as
  `TestEngines.ValidationEngine(workspaceManager)` at `TestEngines.cs:74`).
- Done when: `Build` 0 errors.
- Defaults: registration placed after the existing engine registrations.
- Effort: S

### Step 2t - tests T1, T2
- Files: `RoslynSentinel.Tests/ValidateAndApplyServiceTests.cs` (new).
- Depends on: Step 2. Pairs with: Step 3.
- Effect: text-neutral. T1 builds its container with `new ServiceCollection().AddRoslynSentinelEnginesBasic().AddWorkspaceRoles(fake)`
  (both public; `TestEngines.CreateProvider` is internal to `Tests.Support.Basic`). T2 per the test table.
- Done when: `Build` 0 errors; `RunTest` T1 and T2 pass.
- Defaults: how an agent id is set on `ToolCallContext` follows `EditAttributionFindingsSurfaceTests`; the asserted code is `ToolErrorCode.ValidationFailed`.
- Effort: S

### Step 3 - `TestCategoryApplyEngine` (D1)
- Files: `RoslynSentinel.Engines.Basic/TestCategoryApplyEngine.cs`.
- Depends on: Step 2. Pairs with: Step 2t.
- Effect: text-neutral. Engine takes `ValidateAndApplyService` (DI singleton; engine registered at `EngineServiceCollectionExtensionsBasic.cs:55`).
- Change: `ChangeSignature` on its constructor adding `ValidateAndApplyService validateAndApply` with `defaultValue: "new ValidateAndApplyService(null)"`
  (after the last required parameter; `dryRun` first, no `new` sites are expected); add a `private readonly ValidateAndApplyService _validateAndApply`
  field and assignment; replace `ValidateAndApplyHelper.ValidateAndApplyAsync(` (line 147) with `_validateAndApply.ValidateAndApplyAsync(`.
- Done when: `Build` 0 errors; `Search(mode: text, query: "ValidateAndApplyHelper.ValidateAndApplyAsync", fileGlob: "RoslynSentinel.Engines.Basic/**/*.cs")` finds none;
  `Search(mode: text, query: "new ValidateAndApplyService(null)", fileGlob: "RoslynSentinel.Engines.Basic/**/*.cs")` finds none.
- Defaults: field named `_validateAndApply` in every consumer (Steps 3-9); ctor position as in the Steps 4-9 note.
- Effort: S

Note for Steps 4-9: the new parameter goes immediately after the last required constructor parameter (before any trailing
optional one; the probe confirmed `ChangeSignature` accepts that list). A production file must not keep the placeholder
`new ValidateAndApplyService(null)`: where `ChangeSignature` writes it inside a production `new XService(...)` (the `*Tools`
classes), replace it by hand with the tool's own new parameter. Each such step's Done when includes
`Search(mode: text, query: "new ValidateAndApplyService(null)")` restricted (`fileGlob`) to that step's own production files with
zero hits (test files may keep it; the scope is per step because paired lanes run concurrently in the same project).

### Step 4 - `QualifyCrefsService`, `RefactoringSignatureService`, `RefactoringExtractionDocsService`
- Files: `RoslynSentinel.Tools.Basic/QualifyCrefsService.cs`, `RefactoringSignatureService.cs`, `RefactoringExtractionDocsService.cs`
  (all DI-registered in `ToolServiceCollectionExtensionsBasic.cs:44-47`; no registration edit needed). Tool-written test files
  (probes 2026-11-30): `QualifyCrefsToolTests.cs`, `QualifyCrefsProjectMissTests.cs`, `ConstructorParameterCallSiteFixupTests.cs`, `RoslynSentinel.Tests.Advanced/MassiveRefactoringTests.cs`.
- Depends on: Step 2. Pairs with: Step 5.
- Effect: text-neutral. Per file as Step 3: `ChangeSignature` ctor parameter (`RefactoringSignatureService` has trailing optional `activeToolSurface`), field,
  assignment, call renamed (`QualifyCrefsService.cs:177`, `RefactoringSignatureService.cs:65`, `RefactoringExtractionDocsService.cs:58`).
- Done when: `Build` 0 errors; no `ValidateAndApplyHelper.ValidateAndApplyAsync` text in the three files; placeholder search clean in production projects.
- Defaults: a test that needs the persistent ledger (a test fails after the run) is changed to `TestEngines.ValidateAndApplyService(manager)`; a dry run touching more than 8 files splits the slice.
- Effort: S

### Step 5 - `RefactoringStructuralService`, `NamedArgumentsService`, `NamedArgumentsTools`
- Files: `RoslynSentinel.Tools.Basic/RefactoringStructuralService.cs` (:79; DI-registered; 1543 lines, wiring edits only),
  `NamedArgumentsService.cs` (:121), `NamedArgumentsTools.cs` (`new NamedArgumentsService(` at :26). Tool-written: `NamedArgumentsMissTests.cs:45` plus whatever the dry run lists.
- Depends on: Step 2. Pairs with: Step 4 (disjoint files).
- Effect: text-neutral. Services as Step 3. `NamedArgumentsTools` constructor gains the same parameter and passes it into `new NamedArgumentsService(...)` (replacing the placeholder).
- Done when: `Build` 0 errors; no `ValidateAndApplyHelper.ValidateAndApplyAsync` text in the three files; placeholder search clean in production projects.
- Defaults: as Step 4.
- Effort: S

### Step 6 - `SemanticFindReplaceService`, `SemanticFindReplaceTools`
- Files: `RoslynSentinel.Tools.Basic/SemanticFindReplaceService.cs` (:193), `SemanticFindReplaceTools.cs` (`new` at :28). Tool-written: `SemanticFindReplaceConstructionTests.cs:137`, `SemanticFindReplaceNullForgivingTests.cs:106`, `SemanticReplaceUnresolvedIdTests.cs:45`, `UndoChangeConcurrentEditTests.cs:59`.
- Depends on: Step 2. Pairs with: Step 7.
- Effect: text-neutral. As Step 5.
- Done when: `Build` 0 errors; no `ValidateAndApplyHelper.ValidateAndApplyAsync` text in the two files; placeholder search clean in production projects.
- Defaults: as Step 4.
- Effort: S

### Step 7 - `CoreRefactoringService`, `CoreRefactoringTools`
- Files: `RoslynSentinel.Tools.Basic/CoreRefactoringService.cs` (two sites, :51 and :559; trailing optional parameters), `CoreRefactoringTools.cs` (`new` at :31; trailing optional parameters). Tool-written: `MoveMemberToolCollateralRefusalTests.cs:102`, `MoveMemberToolMultiAgentRefusalTests.cs:72`.
- Depends on: Step 2. Pairs with: Step 6.
- Effect: text-neutral. As Step 5.
- Done when: `Build` 0 errors; no `ValidateAndApplyHelper.ValidateAndApplyAsync` text in the two files; placeholder search clean in production projects.
- Defaults: as Step 4.
- Effort: S

### Step 8 - `WholeFileWriteService`, `WholeFileWriteTools`, `MoveFileCopyAndObsolete` (D5)
- Files: `RoslynSentinel.Tools.Basic/WholeFileWriteService.cs` (1597 lines, wiring edits only; `ValidateAndApplyAsync` at :904, `BuildValidationRejectionAsync` at :948, `MoveFileCopyAndObsolete.RunAsync` call at :364; trailing optional parameters), `WholeFileWriteTools.cs` (`new` at :19), `MoveFileCopyAndObsolete.cs` (static class, :71).
- Depends on: Step 2. Pairs with: Step 9.
- Effect: text-neutral. As Step 5 for the service and tool; `MoveFileCopyAndObsolete.RunAsync` gains a `ValidateAndApplyService` parameter (`ChangeSignature`, `defaultValue: "new ValidateAndApplyService(null)"`; read the dry run's `affectedFiles`) and its call at :71 uses it; `WholeFileWriteService` passes `_validateAndApply` at :364 (replacing the placeholder).
- Done when: `Build` 0 errors; no `ValidateAndApplyHelper.ValidateAndApplyAsync` or `ValidateAndApplyHelper.BuildValidationRejectionAsync` text in the three files; placeholder search clean in production projects.
- Defaults: as Step 4; senior lane on the first failed attempt, not a retry.
- Effort: M

### Step 9 - `AdvancedRefactoringTools`, `GenerationTools` (D12)
- Files: `RoslynSentinel.Tools.Advanced/AdvancedRefactoringTools.cs` (:88; DI ctor `:48-63`, convenience ctor `:32-46`), `GenerationTools.cs` (:78; DI ctor `:42-60`, convenience ctor `:29-40`), `RoslynSentinel.Tests.Support.Advanced/TestToolsAdvanced.cs` (comment at lines 18-19). Tool-written: `RoslynSentinel.Tests.Tools.Advanced/BatteryNineteenTests.cs:79` (7-argument `GenerationTools` form).
- Depends on: Step 2. Pairs with: Step 8.
- Effect: text-neutral. Delete both convenience constructors (D12); `ChangeSignature` the DI constructors (before the trailing optional `activeToolSurface`); field, assignment, call renames (:88, :78); update the `TestToolsAdvanced.cs` comment so it no longer names a convenience constructor.
- Done when: `Build` 0 errors; no `ValidateAndApplyHelper.ValidateAndApplyAsync` text in the two classes; placeholder search clean in production projects; dispatcher runs `RunTest` for the classes that use the `TestToolsAdvanced` factories (`TestFactoryResolveAdvancedTests`, `BatteryNineteenTests`, `BatteryTwentyFourTests`, `ComprehensiveToolTests`) and they pass.
- Defaults: if a test factory fails because the container cannot supply the DI constructor's parameters, add the missing registration to the test container in `TestEnginesAdvanced`/`TestToolsAdvanced`; anything else is a RESCOPE.
- Effort: S

### Step 10a, 10b, 10c - move the 17 test callers (Q4, Q6)
- Files 10a (8 sites): `RoslynSentinel.Tests.Battery.Basic/MoveMemberCollateralTripwireGuardFiresTests.cs` (134, 147, 154), `MoveMemberCollateralTripwireRouteTests.cs` (169), `RoslynSentinel.Tests.Basic/MoveMemberCallBindingTests.cs` (51, 92), `MoveMemberCarriesUsingsTests.cs` (207), `WriteChokepointGuardrailTests.cs` (27). All pass `FakeWorkspaceManager`.
- Files 10b (6 sites): `RoslynSentinel.Tests.Tools.Basic/MoveFileCopyAndObsoleteTests.cs` (376, 383, 388), `RoslynSentinel.Tests.Basic/EditAttributionRevalidationTests.cs` (166, 178), `EditAttributionFindingsSurfaceTests.cs` (50). All pass `PersistentWorkspaceManager` (the persistent ledger is under test).
- Files 10c (3 sites): `RoslynSentinel.Tests/WorkspaceReloadTrackingTests.cs` (158, 167; persistent), `EditImpactGateWiringTests.cs` (98; fake).
- Depends on: Step 2 (factory), Step 1. 10a pairs with 10b (disjoint files, two projects each); 10c follows.
- Effect: text-neutral. Replace `ValidateAndApplyHelper.ValidateAndApplyAsync(` with `TestEngines.ValidateAndApplyService(<the manager argument already passed>).ValidateAndApplyAsync(` using each file's existing `TestEngines` class and namespace alias (the `Battery.Basic.TestEngines` form where the file already uses it for `ValidationEngine`).
- Change: one `ReplaceSnippet` batch pattern per file; same manager expression as the call's second argument.
- Done when: `Build` 0 errors; `Search(mode: callers)` on the helper's `ValidateAndApplyAsync` forwarder (with `includeTests: true`) returns none.
- Defaults: a file whose `TestEngines` alias is ambiguous uses the fully qualified `Battery.Basic.TestEngines`; a call whose manager is not `IWorkspaceManager` is a RESCOPE.
- Effort: S each

### Step 11a - remove the obsolete wrappers
- Files: `RoslynSentinel.Common/ValidateAndApplyHelper.cs`, `NearMissCorrection.cs` (cref at :8 names `ValidateAndApplyHelper.ValidateAndApplyAsync`; point it at `ValidateAndApplyService.ValidateAndApplyAsync`), `EditImpactGate.cs` (`<c>` mention at :16, same change); in the helper remove the now-unused `using RoslynSentinel.Services.Core;` (only `ToolErrorMapper` needed it; the remaining statics use Common types), and the dispatcher removes the helper's line from `docs/known-services-namespace-users.txt` (if a Services using genuinely remains, keep both and say why in the commit).
- Depends on: Steps 3-10c done (`Search(mode: callers)` on the two forwarders returns none, tests included).
- Effect: text-neutral. Delete the two `[Obsolete]` forwarders (`ValidateAndApplyAsync`, `BuildValidationRejectionAsync`) and any private helper left unused; the file keeps the statics listed in D2.
- Done when: `Build` 0 errors with no CS0618 left; `Search(mode: text, query: "WorkspaceRoles", fileGlob: "RoslynSentinel.Common/ValidateAndApplyHelper.cs")` finds none; dispatcher runs `RunTest` for `LayeringRatchetTests` and it passes (both the "users in the baseline" and "baseline only shrinks" tests).
- Defaults: a remaining caller found by the search is a RESCOPE back to its step.
- Effort: S

### Step 11b - delete `WorkspaceRoles`
- Files: `RoslynSentinel.Tests/SolutionNotLoadedMessageTests.cs` (:171 `WorkspaceRoles.Of<IBackgroundReloadSource>(fake)` becomes `((IWorkspaceManager)fake) as IBackgroundReloadSource`, which keeps the "fake lacks the role" intent and yields null, Q9), `RoslynSentinel.Common/Workspace/WorkspaceRoles.cs` and `RoslynSentinel.Tests/WorkspaceRolesTests.cs` (both `DeleteFile`).
- Depends on: Step 11a.
- Effect: text-neutral. Removes the temporary lookup and its `// TODO`; `AddWorkspaceRoles` in `Engines.Basic` is a different member and stays.
- Done when: `Build` 0 errors; `Search(mode: text, query: "WorkspaceRoles\\.", includeTests: true)` finds none.
- Defaults: none beyond the above.
- Effort: S

### Step 12 - close-out (dispatcher)
- Files: `docs/current/TODO.md`, `docs/current/INBOX.md`, this plan, `docs/generated/todo_markers.md` (regenerated), `docs/current/references/reference_architecture_map.md` (lines ~223, 262, 302), `docs/current/references/reference_code_file_write_paths.md` (lines ~152, 157, 202), `scripts/tool-comparison/tasks.psd1` (lines ~29-35, task R2 gold regex; update only if it names the removed static call).
- Depends on: Steps 1-11b.
- Change: stale doc references updated to `ValidateAndApplyService`; one full `RunTest` (`suite: "full"`) at 0 failures; build warnings compared with `docs/known-build-warnings.*.txt` (no CS0618 from this plan); close F-P1a with `scripts/Close-TodoItem.ps1`; update the INBOX line; move the plan to `plans/closed/`; the final commit carries `Closes: plan_validate_and_apply_service`.
- Done when: the above all hold.
- Effort: S

## Test table
| # | Test (class.method) | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| T1 | `ValidateAndApplyServiceTests.Resolve_FromEnginesProvider_ReturnsSingleton` (new, Step 2t) | D1 registration builds when the role is null | `new ServiceCollection().AddRoslynSentinelEnginesBasic().AddWorkspaceRoles(FakeWorkspaceManager)` | `GetRequiredService<ValidateAndApplyService>()` not null; two calls return the same instance | passes |
| T2 | `ValidateAndApplyServiceTests.ValidateAndApplyAsync_RejectedChangeWithAgentAndNullLedger_ReturnsValidationFailed` (new, Step 2t) | D3 null ledger on the `BuildValidationRejectionAsync` path, reached with an agent id set so the ledger branch of `EditAttributionFindings.ForCurrentCaller` runs | `InMemoryWorkspace` + `TestEngines.ValidateAndApplyService(fake)` + a `ToolCallContext` with `AgentId` set | result is an error whose code is `ToolErrorCode.ValidationFailed`; no exception thrown | passes |
| T3 | existing 17 callers migrated in Steps 10a-10c (ledger paths: `EditAttributionRevalidationTests`, `EditAttributionFindingsSurfaceTests`, `WorkspaceReloadTrackingTests`, `MoveFileCopyAndObsoleteTests`, all on `PersistentWorkspaceManager`) | D3 the injected ledger equals the one the old lookup produced | existing fixtures, unchanged (heavy fixture already in place) | unchanged asserts | same result as before |
| T4 | `WorkspaceRolesTests` (3 tests) deleted in Step 11b | the lookup no longer exists | - | - | compile proves removal; `AddWorkspaceRoles` role-null behaviour stays covered by its existing tests |
| T5 | `LayeringRatchetTests` (existing, Steps 1 and 11a) | the Services-namespace baseline matches the code | existing | baseline tests pass | passes |
| T6 | `TestFactoryResolveAdvancedTests`, `BatteryNineteenTests`, `BatteryTwentyFourTests`, `ComprehensiveToolTests` (existing, Step 9) | D12 test factories still construct the two tool classes | existing | unchanged | pass |

Every Decision maps to a test or a compile-time guarantee: D1 T1, D2 compile (callers cannot use the removed statics), D3 T2/T3, D5 Step 8 build, D7 none, D12 T6.

## Out of scope
- Roles leaving `IWorkspaceManager` (PWM composition redesign P2+).
- Any change to validation or apply behaviour; converting the six other static members; the `ToolErrorMapper` cut (roadmap plan).

## Risks and open decisions
- None open. Watch in the run: (1) the helper's private `MergeFindings`/`TryAutoCorrectAsync` placement (Step 1 default stated); (2) `ChangeSignature` writing `new ValidateAndApplyService(null)` at test sites, so a persistent-ledger test failing after Steps 4-9 is fixed with the Step 2 factory; (3) a test container in `TestEnginesAdvanced` not supplying the DI constructor's parameters after Step 9 (default stated).

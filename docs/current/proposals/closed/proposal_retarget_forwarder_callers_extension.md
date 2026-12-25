# Extend `RetargetForwarderCallers` so tool tests can be retargeted onto services in bulk

**Status:** SUPERSEDED 2026-12-20 (closed in the 2026-12-23 doc cleanup). The engine extension was not built: the plan-design session found it failed its own static gate (31.4% unretargetable against the 15% rule) and the owner chose a scripted codemod with a compiler-driven repair loop instead ([plan_tool_tests_codemod_retarget](../../plans/closed/plan_tool_tests_codemod_retarget.md), Q7). Cut from [plan_tool_tests_to_services.md](../../plans/closed/plan_tool_tests_to_services.md) (owner decision, Q2 in [plan_retarget_forwarder_callers_holder_identity_fix.md](../../plans/closed/plan_retarget_forwarder_callers_holder_identity_fix.md)).

Earlier status: APPROVED 2026-12-20. Plan: plans/closed/plan_tool_tests_codemod_retarget.md. The engine extension itself is superseded: the plan-design session found it failed its own static gate (31.4% unretargetable against the 15% rule) and the owner chose a scripted codemod with a compiler-driven repair loop instead (Q7 in the plan). Cut from [plan_tool_tests_to_services.md](../../plans/closed/plan_tool_tests_to_services.md) (owner decision, Q2 in [plan_retarget_forwarder_callers_holder_identity_fix.md](../../plans/closed/plan_retarget_forwarder_callers_holder_identity_fix.md)).

This is the former Slice 2 and Slice 3 (Steps 7 to 14) of that plan, carried over so the design work is not lost. The
former step numbers are kept in the headings because the blocker doc refers to them. It was not reviewed to approval:
a readiness review found a defect in the tool as it ships and gaps in this design (see "Review findings").

## Motivation
Tests reach services through tool classes and read `.SuccessData`/`.ErrorData` through `TestCall`. After the plan's
Slices 0 and 1, about 141 files in `Tests.Tools.Basic` and 31 in `Tests.Tools.Advanced` still name a tool class, so
roadmap Phase 5.2b and tool boundary plan 4 stay open. The owner's hard requirement (2026-12-20): no hundreds or
thousands of repeated hand or agent edits; a tool or script does the bulk.

Measured 2026-12-20 (scratch prototypes `measure.ps1` and `forwarder-shapes.ps1` under `plan_tool_tests_to_services` in
the scratch root; name-based counts, so upper bounds):

- **Call sites in scope:** 2,044 lines in 201 files (1,924 lines in 183 files when restricted to files that name the
  class token). `Tests.Server` holds 151 more lines in 41 files and stays on the tools (MCP correctness). Largest per
  class: `WorkspaceTools` 622 lines (68 files), `RefactoringStructuralTools` 289, `CoreRefactoringTools` 212, `GitTools`
  165, `GitRemoteTools` 121, `WholeFileWriteTools` 111, `RefactoringSignatureTools` 89; 26 classes have lines.
- **Holder shapes** (text heuristic over the 2,044 lines): local variable 964 lines in 125 files; field 724 in 55;
  parameter 178 in 11; factory-call receiver 167 in 36; unknown 11 in 2. Field + local + factory = 90.8%. Holder
  initializers (1,007 declarations): `TestTools.X(m)` 461 in 72 files; a helper method such as `BuildTools(m)` 312 in 34;
  `BatteryToolFactory.CreateX(m)` 96 in 15; `CreateX(...)` helper 18 in 3; `new X(...)` 14 in 10;
  `TestTools.Create<T>()` 6 in 2; other (mostly `null!` fields assigned in `SetUp`) 99 in 35.
- **Forwarder shapes of the 128 tool methods:** (A) same name, own parameters in order = what `ForwarderShapeReader`
  accepts today: 58; (B) renamed or reordered, every argument a tool parameter incl. `cancellationToken:
  cancellationToken`: 46; (C) a constant or expression argument: 13 (11 are `autoStage: true`, 2 are
  `ChildPromptPreamble()` in SubAgent tools with no test lines); not a forwarder (block bodies): 11. By call-site lines:
  A 515, B 1,014, C 354, two-hop `WorkspaceTools` delegators 161. A + B on supported holders = 69.4% of lines.
- **Argument differences a receiver-only rewrite would break silently:** `includeTests` defaults false in the tool and
  true in the service for `ListAll`, `SearchSolutionText`, `FindReferences`; `autoStage` precedes `dryRun` in 11 service
  methods; `Member`, `RenameSymbol` and `ConstructorParameter` order parameters differently. Services take `reason`
  first. `WorkspaceTools` holds 7 service fields and forwards five methods to `WorkspaceReadNavigationTools` (two hops).

### Probe record (2026-12-20, dry run only, private playbook server on build 10ec86d5, no repo writes)
`RetargetForwarderCallers` (`deriveInitializers: true`, dry run) over the 26 tool classes that have test call sites:
13 recognize forwarders (60 lines retargeted, 303 unresolved: `HolderNotSupported` 197, `InitializerNotDerivable` 85,
`NonSimpleReceiver` 17, `NameOfUse` 4; sums of the per-class reports); 12 report `TargetIneligible: no forwarder method`
(559 call-site lines: Admin, Declaration, ParameterEdit, RefactoringExtractionDocs, RefactoringSignature,
RefactoringStructural, SymbolNavigation, SymbolRelationship, TestCategoryTagging, TypedMember, TypePlacement,
WorkspaceReadNavigation); `AsyncifyTools` was refused `ValidationFailed` ("introduces new compiler errors - change not
applied", 67 lines). Responses stayed small (largest 14 KB, `WorkspaceTools`). Apply was never run. Run directories
under the scratch root: `playbook\probe-tool-tests-to-services-*`, `playbook\measure-tool-tests-baseline-*`. An earlier
dry run on `CoreRefactoringTools` (`MoveAllTypesToFilesTool`, `MoveMemberTool`, `ChangeSignatureTool`): 0 retargeted,
131 unresolved, listed ones all `HolderNotSupported`; `ChangeSignatureTool` was in `refusedMembers`.

## Proposal
Extend the tool, then run it per tool class. Decisions already taken by the owner (2026-12-20):

- **Q1 text for these slices:** extend `RetargetForwarderCallers` with local-variable holders, argument mapping, include
  and exclude path scopes, and a refusal for holders built with custom engines or loggers; per-holder partial apply or
  a dry run that reports unresolved counts per tool class. It runs only after a dry run shows the unresolved counts.
  Then retarget the remaining files per tool class (playbook or sweep, one tool class per call).
- **Wire change accepted:** changes to `RetargetForwarderCallers` toward the target design are fine; list them.
- **Gate rule ("as recommended"):** proceed when refusals by design are at most 15% of in-scope call sites; within 3
  points goes to the owner; a class with more than 40% unresolved is skipped; per-class floor 80%.
- **Not gating:** this work does not gate the roadmap move of delivery and tool-surface types (Q8).

### Prerequisite: the shipped defect (fixed in d4ea7a69e)
[blocking_error_retargetforwardercallers_rewrites_call_to_another_holders_field.md](../../blockers/closed/blocking_error_retargetforwardercallers_rewrites_call_to_another_holders_field.md):
a call on one holder was rewritten to the field introduced for another, silently. Fixed in d4ea7a69e: a plan matches
a site only when its receiver binds to the plan's old field (`IntroductionPlan.OldField`, an `IFieldSymbol` that this
design widens to locals).

### Generator additions (for the plan's `scripts/Get-ToolTestInventory.ps1`)
- Forwarder shape per tool method (A, B, C, block) and the service method it calls, in `tool-classes.csv`.
- `callsite-classes.csv`: per in-scope call-site line, holder shape (local, field, parameter, factory-call, unknown),
  holder initializer shape (`TestTools.X(m)`, trivial pass-through helper, non-trivial helper, `new X(...)`, other) and
  forwarder shape; a per-class summary with **E**, the expected supported-line count: the class's call-site lines whose
  holder shape is local, field, factory-call or trivial helper AND whose forwarder shape is A, B or a C accepted below.
- `playbooks\retarget-<ToolClass>.json`: one `RetargetForwarderCallers` step per tool class: `filePath`, `className`,
  `includePaths` (the test project directories of files that name the class), `excludePaths`
  (`RoslynSentinel.Tools.Basic/`, `RoslynSentinel.Tests.Server/`), `introduceInitializers` (one fully qualified template
  per service the class holds, from the plan's `service-factories.csv`, so Basic services use
  `RoslynSentinel.Tests.Support.Basic.TestServices` and Advanced services
  `RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced`), `removeForwarders: false`, `deriveInitializers: false`.

### Former Step 7 - Measuring dry run, decision gate
With the private playbook server on the newest committed build, run the generated playbooks `-DryRunOnly` for all 26
classes and record per class: forwarders recognized, retargeted, unresolved by `RetargetRefusalReason`. Combine with
`callsite-classes.csv`; also measure the share of helper-method holders that are trivial pass-throughs of
`TestTools.X(m)` and the number of holders built with custom engines or loggers. Let U be the share of in-scope
call-site lines the extended tool will still refuse by design (parameter holders, unknown holders, non-trivial helper
holders, custom construction, non-mappable arguments, method groups, `nameof`, conditional access, cref, inside the old
class). Apply the gate rule above (X = 15%). Static estimate so far: parameter + unknown holders = 9.2% of lines, plus
unmeasured custom construction and non-trivial helpers.

### Former Step 8 - Scope parameters and the contract skeleton for the new refusals
- Files: `Tools.Basic/CoreRefactoringTools.cs`, `Tools.Basic/RetargetForwarderCallersCallArgs.cs`,
  `Services.Basic/Refactoring/CoreRefactoringService.cs` (`RetargetForwarderCallersTool`, also called by
  `MoveMemberWithForwardingAsync`, which passes no scope), `Engines.Basic/ForwarderRetargetEngine.cs`,
  `Engines.Basic/ForwarderSiteRetargeter.cs`, `Engines.Basic/TestRefactor/FixtureFieldIntroducer.cs`,
  `Engines.Basic/ForwarderRetargetResult.cs` (`RetargetRefusalReason`), `Rendering/ForwarderRetargetHintRenderer.cs`.
- Two new optional parameters `includePaths` and `excludePaths` (string arrays, repo-relative path prefixes with `/`
  separators, case-insensitive; `excludePaths` wins; `null` means all and none), applied where call sites are collected
  and where holders and initializers are introduced, so no document outside the scope is edited. No new DTO.
- New enum values `NonMappableArgument` and `CustomHolderConstruction`, rendered by the hint renderer as a fact with a
  concrete block reason. A path that matches no document is a fact in the result, not an error.

### Former Step 9 - Shape reader: another service method name, argument mapping
- Files: `Engines.Basic/CopyAndObsolete/ForwarderShapeReader.cs`, `Engines.Basic/ForwarderSiteRetargeter.cs`,
  `Engines.Basic/CopyAndObsolete/ForwarderCleanup.cs`, `Engines.Basic/ForwarderRetargetEngine.cs`.
- `TryReadForwarder` accepts a single invocation of any method name (resolved through the semantic model) on a field,
  `this.` field or static type, with the same return type as the tool method (an envelope-returning tool is not a
  forwarder), where each argument is a tool parameter identifier (positional or named), a literal constant passed as a
  named argument (`autoStage: true`), or the `cancellationToken` pass-through; anything else (calls such as
  `ChildPromptPreamble()`, member accesses, conditionals) is `NonMappableArgument`.
- The mapping (tool parameter to service parameter, constants, defaults) lives on the existing `ForwarderMethod` record.
  At a call site: bind each caller argument to a tool parameter, emit named arguments with the service's parameter
  names, add the constants, and write the tool's default where the caller omitted a parameter whose service default
  differs or is absent. A service parameter the forwarder does not bind and that has no default refuses the forwarder.
- No `[Obsolete]` is added to a kept `[McpServerTool]` method. The cleanup must handle a renamed forwarder
  (`removeForwarders: true`, also reached by `MoveMember` with forwarding). Two-hop forwarders stay recognized as
  forwarders to the next tool class; run outermost first.

### Former Step 10 - Local and factory-call holders, per-holder atomicity, custom-construction refusal
- Files: `Engines.Basic/TestRefactor/FixtureFieldIntroducer.cs`, `Engines.Basic/ForwarderSiteRetargeter.cs`,
  `Engines.Basic/ForwarderRetargetEngine.cs`.
- **Local holder** (`var tools = TestTools.X(m);` or `new X(...)`): introduce a sibling local from the template
  (placeholders `{arg1}`.. and `{oldArgs}`), named from the service type in lower camel case and unique in scope; point
  the sites at it; remove the old local when no use remains.
- **Factory-call receiver** (`TestTools.X(m).Method(...)`, `Create<X>(m).Method(...)`, a trivial helper call
  `BuildTools(m).Method(...)`): replace the receiver by the template expression; no local.
- **Per-holder atomicity:** a holder is retargeted in all its supported sites or not at all; one refused holder never
  blocks another. A whole-change `ValidationFailed` stays all-or-nothing in the engine (the safety net); the caller
  narrows by `includePaths` per project, then per file.
- **Custom construction:** every top-level argument of the old holder initializer must be consumed by the template,
  otherwise `CustomHolderConstruction` names the argument; `NullLogger<T>.Instance` counts as consumed. (The review
  found this rule too coarse; see "Review findings".)
- **Helper-method holders:** retargeted only when the helper body is a single return of a trivial pass-through.
  **Parameter holders** stay `HolderNotSupported`.

### Former Step 11 - Tool description, goldens and generated docs
Describe the new behaviour and parameters with facts and options only. Regenerate `Tests.Harness/ToolSurfaceGolden` and
`Tests.ModelEval/ToolSurfaceGolden` (`ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1`) and `docs/generated/`
(`ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1`, `--filter ArchitectureDocFreshness`). Run `Tests.Server`
`SchemaBudget|ArchitectureDocFreshness|TestCategory=Ratchet`, `Tests.Harness`
`ToolSurface|ToolsetSurfaceParity|ToolManifest`, `Tests.ModelEval` `EvalToolSurfaceParity|EvalToolsetParity`; record
the `SchemaBudget` headroom. **Wire changes:** two new parameters; new description text; two new unresolved reasons;
more forwarders recognized (also in `MoveMember` with forwarding); golden and generated files.

### Former Step 12 - Retarget the callers per tool class
Per tool class with call-site lines, two-hop classes outermost first (`WorkspaceTools` before
`WorkspaceReadNavigationTools`), smallest class first, on a private server built from the description commit:
dry run first and require retargeted lines >= 80% of E (else stop the class, record the pattern, extend the tool); then
the real run, `Build`, filtered `RunTest`, one commit per class. `Tests.Server` and `Tools.Basic/` are excluded.

### Former Step 13 - Hand-fix the leftovers
At most 10 sites per class by hand to the service call; a pattern in more than about 10 places goes back to the tool.
Sites that stay on the tool get `// TODO:`. Never weaken an assertion.

### Former Step 14 (retarget part) - Move the newly tool-free files
Regenerate the plan's `move-list.csv`, `MoveFile` in batches of at most 25 files per destination project, repoint the
ratchet path lists in the same commit, and compare per-project passing test counts before and after.

### Tests designed for the extension

| # | Test (class.method) | Behaviour | Pass criterion |
| --- | --- | --- | --- |
| T7 | `ForwarderDetectionTests.RenamedAndReorderedForwarder_IsRecognized` | differently named service method, reordered parameters, mapping read | recognized |
| T8 | `ForwarderDetectionTests.ConstantArgument_IsMappedAsNamed` | `autoStage: true` recorded as a constant | recognized |
| T9 | `ForwarderDetectionTests.CancellationTokenPassThrough_IsAccepted` | pass-through accepted | recognized |
| T10 | `ForwarderDetectionTests.ExpressionArgument_IsNonMappable` | call expression or different return type refused `NonMappableArgument` | refused |
| T11 | `ForwarderRetargetSiteTests.RenameReorderAndDefault_AreEmittedNamed` | service names, constants, tool default where it differs | exact text |
| T12 | `ForwarderCleanupTests.RenamedForwarder_IsRemovedWhenUnused` | `removeForwarders` removes a renamed forwarder | removed |
| T13 | `ForwarderIntroduceTests.LocalHolder_IsRetargeted_OldLocalRemoved` | sibling local, old removed | exact text |
| T14 | `ForwarderIntroduceTests.LocalHolder_StillUsed_KeepsOldLocal` | a refused site keeps the old local | exact text |
| T15 | `ForwarderIntroduceTests.FactoryCallReceiver_IsReplacedByTemplate` | receiver replaced by the template | exact text |
| T16 | `ForwarderRetargetEngineTests.OneRefusedHolder_DoesNotBlockOthers` | one refused, another retargeted | 1 and 1 |
| T17 | `ForwarderIntroduceTests.CustomConstruction_IsRefused_NullLoggerAllowed` | custom argument refused and named; `NullLogger` accepted | refused / accepted |
| T18 | `ForwarderIntroduceTests.ParameterHolder_StaysHolderNotSupported` | parameter holder refused | `HolderNotSupported` |
| T19 | `ForwarderRetargetEngineTests.IncludePaths_LimitTheEditedFiles` | only included files change | edited set equals scope |
| T20 | `ForwarderRetargetEngineTests.ExcludePaths_WinOverInclude` | excluded file inside an included path | untouched |
| T21 | `ForwarderRetargetEngineTests.MissingTemplate_IsRefusedWithReason` | no template stays `MissingInitializerTemplate` | refused |
| T22 | `RetargetForwarderCallersToolTests.ScopeParameters_ReachTheEngine` | parameters pass tool, service, engine | scoped |

The blocker adds a further regression test (two holders, one plannable).

### Source facts verified 2026-12-20

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Engines.Basic/ForwarderRetargetEngine.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/ForwarderSiteRetargeter.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/ForwarderRetargetResult.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/CopyAndObsolete/ForwarderShapeReader.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/CopyAndObsolete/ForwarderCleanup.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/TestRefactor/FixtureFieldIntroducer.cs` | exists |
| path | `RoslynSentinel.Rendering/ForwarderRetargetHintRenderer.cs` | exists |
| path | `RoslynSentinel.Tools.Basic/RetargetForwarderCallersCallArgs.cs` | exists |
| path | `RoslynSentinel.Services.Basic/Refactoring/RetargetForwarderCallersResult.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/RetargetForwarderCallersToolTests.cs` | exists |
| type | `RoslynSentinel.Engines.Basic.RetargetRefusalReason` | exists; public |
| type | `RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService` | exists; public |
| tool | `RetargetForwarderCallers.introduceInitializers`, `.deriveInitializers`, `.removeForwarders` | parameters exist; off by default |

## Alternatives considered, not pursued
- **Move files and keep calling tools:** does not make services the test surface.
- **A receiver-only bulk rewrite (today's tool):** dry run retargets 60 lines of about 2,000; silently wrong where
  argument order or defaults differ.
- **Rewrite assertions to DTOs in the same pass** (owner Q4, 2026-12-20): rejected; needs a complex one-off tool and
  risks weaker assertions. It stays a later follow-up.
- **Hand edits or agent sweeps over the call sites:** excluded by the hard requirement.

## Open questions
- (Settled 2026-12-20: the holder-confusion defect is fixed in d4ea7a69e by matching plans on the old field.)
- The design gaps in the blocker's "Other gaps" list are all unresolved.
- Helper-method holders (312 declarations, 31% of initializers) may not be trivial pass-throughs.
- Whether E and U as defined above are the right measures; neither has been computed by a script.
- `AsyncifyTools.FlagAsyncMigrationCandidates` runs `ThrowIfOpen()` before delegating; a direct service call skips it
  (it is a block body, so the design leaves its test calls on the tool). The cause of the `AsyncifyTools`
  `ValidationFailed` dry run is not known.
- Whether the thresholds (15%, 3 points, 40%, 80%) still fit after a redesign.

## Cost / risk
Touches an engine, its service and tool wrapper, the hint renderer, goldens, and then up to about 183 test files. The
main risk is a silent wrong rewrite that compiles and passes; apply has never been run on the real tree. Try one small
class in a worktree before approving a design.

## Review findings
- The readiness review of the plan found the shipped defect and the extension gaps (templates without usings and per
  flavor, `{arg1}` not always a workspace manager, the custom-argument rule per factory, dropped tool parameters,
  `RefusedMembers` as strings, `DeriveRetryFactsAsync` ignoring scopes, no two-hop rule, cleanup adding `[Obsolete]`,
  no template apply tried). They are listed with detail in the
  [blocker](../../blockers/closed/blocking_error_retargetforwardercallers_rewrites_call_to_another_holders_field.md); read it
  first.
- The review also asked how E is computed; the definition is under "Generator additions" and is untested.

## Related
- [plan_tool_tests_to_services.md](../../plans/closed/plan_tool_tests_to_services.md) (Slices 0 and 1)
- [plan_tool_boundary_design.md](../../plans/plan_tool_boundary_design.md), Step 4 and Q7
- [plan_retarget_forwarder_callers_tool.md](../../plans/closed/plan_retarget_forwarder_callers_tool.md) (the tool as built)
- [TODO.md](../../TODO.md): the PARKED `TOOL-GAP` item on retargeting instance-method calls

## Moved from TODO.md (2026-12-25)
- [READY] TOOL-GAP: no tool retargets instance-method calls to another type (2026-12-10) - unparked 2026-12-23 (owner: the need has already come up); the receiver expression written for the new target is the one design point to settle first; `SemanticFindReplace` handles static methods only; `RetargetForwarderCallers` exists but does not fit these holders (Tools methods are renamed and remapped, holders are helper- or local-held); let `replaceInvocation` map a forwarder instance method to its target; effort L. 2026-12-20: the planned `RetargetForwarderCallers` extension was cut from plan 4 (owner; [proposal](proposal_retarget_forwarder_callers_extension.md), designed in a separate session); its silent wrong rewrite is fixed in d4ea7a69e ([blocker](../../blockers/closed/blocking_error_retargetforwardercallers_rewrites_call_to_another_holders_field.md)). 2026-12-20: the extension was not built; the 25 test classes go through [plan_tool_tests_codemod_retarget.md](../../plans/closed/plan_tool_tests_codemod_retarget.md) instead

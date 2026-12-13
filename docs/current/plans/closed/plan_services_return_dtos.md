# Plan: The Basic services and RefactoringToolHelpers return DTOs instead of envelopes

**Status:** IMPLEMENTED 2026-12-13. c67e6bfb, 4d397e54, c680e4b8, 9f0cbc85, 8579a769, 95a7f9a8, d229a734, b5b6d363, bff23aa1, 7413b49b, 7d5de5de, 36a8d282, adc2ee06, 66baa9b2, 562b1fe2, 13e2e819, 33381a3e, ee19aa35, 57c55171, 15ef43dc, 27554079.

**Part of:** [result envelope proposal](../../proposals/proposal_result_envelope_ownership_and_flat_wire.md), Phase 4.1e step 7.

## Problem

Services and engines still build `SentinelCallToolResult` envelopes, a tool and wire concern.
[docs/known-envelope-references.txt](../../../known-envelope-references.txt) counted 594 references in 21 files, with 104
envelope-returning methods (HEAD 6208ddaf). Layering fix per proposal D60: services return domain results or throw typed
exceptions; the tool method builds the envelope through `ToolCall.RunAsync`.

Success: the baseline file has no entries; the wire is unchanged apart from error wording (D63) and cancellation (D4 below);
tests stay at 0 failures; a broken message-text check becomes a check on a code or field (D64).

Non-goals: the `Tools.Advanced` services (part 2 of the Services.Advanced move converts them); `Tools.*` envelope sites with no
service behind them (D60); proposal step 8 (`data` slot, typed pipeline); moving the envelope type out of `Common` (Phase 6).

## Decision

- **2026-12-13 (owner, intake):** scope is all 21 baseline files, including the two Git services, `WorkspaceBuildTestService` and
  `RefactoringToolHelpers`.
- **2026-12-13 (owner, intake):** [plan_envelope_unwrap_tool.md](plan_envelope_unwrap_tool.md) is a prerequisite
  (implemented, c59554ce); the conversion uses the tool and hand-converts what it refuses.
- **2026-12-13 D1 (owner, Q1):** enabling steps first, a small tool change that ignores callers in test projects, then the tool
  for what it accepts and hand conversion for the rest. If the tool change proves complex it is dropped. Why: a dry run accepted
  2 of 104, with 30 refused only over callers and 21 refusals being result helpers.
- **2026-12-13 D2 (owner, Q2):** direct service calls in tests are wrapped in a test helper; assertions are not rewritten.
  The owner approves this manual sweep (no tool wraps a call in a lambda).
- **2026-12-13 D3 (owner, Q3):** `GetLargeResult`'s envelope paging code moves to the tool layer.
- **2026-12-13 D4 (owner, defaults not objected to):** step 7 runs after part 2 of the Services.Advanced move, then the envelope
  helpers of `RefactoringToolHelpers` leave `Engines.Basic`; two-argument envelope methods become one-argument (same wire);
  forwarding tool classes get a logger; synchronous methods use a synchronous `ToolCall.Run`; error codes are carried unchanged;
  a deleted catch-all makes cancellation rethrow.
- **2026-12-13 D5 (implementer default, changes one D1 enabler):** catch labels are NOT made constant. A label such as
  `"WriteFile for '{path}'"` puts the file path in the error message; making it constant would drop it. Such methods are
  converted by hand and keep their labels.
- **2026-12-13 D6 (implementer default):** result helpers are converted inside their service's step, not in a shared earlier
  step: rewriting them alone would add envelope references and fail `EnvelopeReferenceRatchetTests`.
- **2026-12-13 D7 (implementer default, replaces "service-set hints become payload facts"):** the three payloads that carry a
  service-set hint hold the finished `ResponseHint` in a `[JsonIgnore]` member (`IHasResponseHints`), and `ToolCall` copies it
  onto the envelope. Why: facts turn into hints only in the marshaller, so direct tool and service calls in tests would lose them.
- **2026-12-13 D8 (implementer default, exception to D2):** the 10 `AddZeroHitEvidence` tests pass an envelope in; its signature
  changes, so those tests are rewritten in Step 18 instead of wrapped.
- **2026-12-13 D9 (implementer default):** no dedicated test for the four reshaping catches (Step 16, Step 18); their refusal
  paths are rare and a wrong message is not a silent wrong write. Done-when checks the rethrow lines exist.
- **2026-12-13:** Readiness (plan-design): independent review clean at 3b6d98f8 (second round; no blockers, its five
  should-fix and nit findings applied).

## Grounding (2026-12-13)

Dry run, `UnwrapResultEnvelope(dryRun: true, errorPolicy: keepValid)` on all 21 classes: 2 of 104 accepted
(`RetryFailedChanges`, `SplitProjectByFolder`). First refusal per method: `CallerNotForwarder` 30 (passed every body check),
`SynchronousMethod` 25 (21 are result helpers), `ReturnShapeNotSupported` 22, `CatchNotSupported` 19,
`UnsupportedMethodShape` 6.

- Direct test calls (text matches, not semantic references): `RoslynSentinel.Tests.Services.Basic` 218 in 37 files,
  `...Tests.Tools.Basic.BuildRunTest` 11 in 2, `...Tests.Tools.Basic` 13 in 7, plus some in `RoslynSentinel.Tests`.
- `Tests.Support.Basic` is referenced by those test projects and reaches `Tools.Core` through `Tools.Basic`.
- `Tools.Core` references only `Common` and `Services.Core`; it cannot see `Engines.Basic`.
- `ResultUnwrapEngine.ForwarderLogger` accepts a non-async `=> _field.Method(args)` with exactly one logger field on the class;
  literal arguments are allowed.
- `ToolErrorMapper.ToResultError` returns a `ResultErrorException`'s error unchanged.
- The non-generic envelope view is `IErrorItemsEnvelope` (`Common/SentinelCallToolResult.cs`); only the envelope implements it.
  `Hints` is `IReadOnlyList<ResponseHint>? { get; init; }`.
- Catches that would reshape a thrown refusal: `Build`, `RunTest` (`catch (ToolException)`), `LoadSolution`,
  `ListWorkspaceSolutions`, `GetLargeResult`.
- Service-set hints: `SymbolNavigationService.cs:129` (payload `SymbolSearchResult`, `Engines.Basic`),
  `WorkspaceFileEditService.cs:1579`, set at `:1284` (`ReplaceSnippetResult`, `Common/Snippets`),
  `RefactoringSignatureService.cs:379` (`RenameSymbolView`, `Services.Basic`).
- `GitTools`, `GitRemoteTools`, `DocumentationTools`, `NamedArgumentsTools`, `SemanticFindReplaceTools`, `CoreRefactoringTools`,
  `WholeFileWriteTools` already take an `ILogger<TClass>` constructor parameter but keep no field.

## Current design

Built: see Decision D1-D9 and Steps. Left out: constant catch labels (D5); a tool that wraps test calls; new fact types; any
change to the wire shape. Exceptions to the design checklist: none.

### Design review (checklist 1-7)

| Item | Result |
| --- | --- |
| 1 named types | pass: no tuple or anonymous boundary type added |
| 2 one definition | pass: hint texts keep their one builder; `RenameLifter.AlreadyUpdatedSentence` is reused |
| 3 reuse | pass: `ToolCall`, `ResultErrorException`, `ToolErrorMapper`, `ResponseHint`, `TestProjectDetector.IsTestProject` |
| 4 layering, size | justified: `WorkspaceFileEditService` (2630 lines), `WorkspaceReadNavigationService` (2359), `RefactoringStructuralService` (1635), `WholeFileWriteService` (1609) are over 1500; the steps remove code from them. `IHasResponseHints` goes in `Common.EngineHints`: services and `Tools.Core` must both see it |
| 5 blast radius | about 242 test call sites once (Steps 5-8); after that a service signature change touches the service and one forwarder |
| 6 structured | pass |
| 7 simplicity | simplest version: hand-convert 104 methods and about 242 test calls in the same edits. The enabling steps decouple test edits from conversions and let the tool take more methods |

## Execution rules

- Run mode: Batched (21 files, many slices).
- Start condition: Step 1. Overnight run (2026-12-13): coordinated by the session in tab "Overnight orchestration of four
  sessions"; start on its RUN message; no commits or builds before it.
- `Build` 0 errors (whole solution) before every commit; one commit per step, `Plan: plan_services_return_dtos` trailer. One
  `Build`/`RunTest` at a time. No solution-wide unfiltered test run.
- **Standard test set**, run by every step from 5 on: `RoslynSentinel.Tests.Services.Basic`, `RoslynSentinel.Tests.Tools.Basic`,
  `EnvelopeReferenceRatchetTests` (`Tests.Engines.Basic`), `WireGoldenTests` (`Tests.Server`), and the classes in
  `RoslynSentinel.Tests` that reference a service the step changes. A step's Done when lists what it adds to this set.
- Test baseline: 0 failures (`docs/known-failing-tests.*.txt`). Wire goldens do not change in any step.
- `EnvelopeReferenceRatchetTests` must pass at every commit. Refresh lowered baselines with
  `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`. A per-file ratchet (transport field setters, exception code uses, literal
  codes) that fails only because code moved files, with the same total, is refreshed the same way.
- After Step 10 is committed, the dispatcher restarts its own server (`McpServerControl(StopServer)`) so the build includes the
  change.
- Conversion steps (11-21) run one at a time: they share `WorkspaceTools.cs` and the baseline file.
- Step 10 is optional (D1): if it is dropped or reverted, Steps 11-21 still run; convert by hand what the tool refuses.
- **RESCOPE or a failure the step cannot fix:** revert that step's uncommitted changes, record it in the tracker, skip the steps
  that depend on it, continue with the others, report at the end.

### Conversion recipe (Steps 11-21)

1. In each listed service, convert the result helpers first (uncommitted until the step ends): inline them or make them return
   `ResultError` / the payload.
2. `McpToolsetControl(reason, names: ["CodeTransformTools"], enabled: true)`, then
   `UnwrapResultEnvelope(dryRun: true, errorPolicy: keepValid)` per class; apply what it accepts. A compile failure rejects the
   whole call: narrow with `methodNames`. Hand-convert what it refuses.
3. Hand conversion:

| Today | Becomes |
| --- | --- |
| `return envelope { IsError = false, SuccessData = x }` | `return x;` |
| `return envelope { ErrorData = e }` (anywhere, including a catch) | `throw new ResultErrorException(e);` |
| catch-all that only logs, maps with `ToolErrorMapper.ToResultError` and returns | delete; its constant label becomes the `RunAsync` label |
| catch with an interpolated or second label, or extra statements | keep; replace its `return` with the `throw` above |
| `try` containing such a throw, with a later `catch` that reshapes a `ToolException` or `Exception` | add `catch (ResultErrorException) { throw; }` first |
| `return otherEnvelope;` | return the payload. Never `return` an envelope: with payload `object` it compiles and nests |
| envelope with `Hints = ...` | set the payload's `IHasResponseHints` member (D7) |
| tool method, pure forwarder | `=> ToolCall.RunAsync("<label>", _logger, () => _service.X(args))` (synchronous: `ToolCall.Run`) |
| tool method with its own logic (switch, dispatch, error rewrite) | keep the logic; wrap each service call in `ToolCall.RunAsync` |

4. Test files do not change (calls are wrapped), except as a step says. A test that fails on message wording is changed to
   assert the error code or field.

### Sizing

| Step | Files | Sites | Lane |
| --- | --- | --- | --- |
| 1 | 0 | - | main session or dispatcher |
| 2 | 3 | - | implementer |
| 3 | 2 (new) | - | implementer |
| 4 | about 7 | 6 methods | implementer-senior |
| 5-7 | at most 20 each | at most 90 each | implementer-sweep (limits: 25 files, 100 sites, 3 projects, 60 tool calls) |
| 8 | about 10 | about 30 | implementer-sweep |
| 9 | about 19 | 1 pattern, 11 forwarders | implementer-senior |
| 10 | 2 | 1 | implementer-senior |
| 11-22 | per step | per step | implementer-senior |

## Steps

### Step 1 - Preconditions and inventory
- Files: none (tracker only)
- Depends on: none
- Effect: none
- Change: (a) if [part 2 of the Services.Advanced move](plan_move_advanced_services_into_services_advanced.md) is not
  IMPLEMENTED, stop and report; (b) re-run the dry run facts that matter: the baseline total and file list; (c) list the test
  files that call an envelope-returning method of the 21 classes (`Search(mode: callers)` per method, test projects included),
  sorted by path, with a site count each; exclude the `AddZeroHitEvidence` calls (D8) and the `Tests.Engines.Basic` helper
  tests (Step 22); split the `Tests.Services.Basic` files into three slices for Steps 5-7 (more slices if they exceed 20
  files or 90 sites each) and put every other test project's files into Step 8; write the lists into the tracker.
- Done when: the tracker holds the four file lists with counts.
- Defaults: re-locate every line number named in this plan by member name.
- Effort: S
- Done: 2026-12-13 (no commit). 594 references in 21 files; 230 test call sites in 45 files. Found since the review:
  Step 4 also covers the two-argument tool methods in `WorkspaceTools.cs`; Steps 17/18 need the rethrow line in the
  catch that moves with `LargeResultReader`, and the `LargeResultOffloadFilter.cs` comment names moving members;
  Step 21 also switches `ToSummaryResult` calls in `RefactoringStructuralService`; Step 22: `AdvancedRefactoringService`
  calls `RequireUpdatedText`, switch to `CheckUpdatedText`.

### Step 2 - `ToolCall`: synchronous form, hint copy, hardening
- Files: `RoslynSentinel.Tools.Core/ToolCall.cs`, `RoslynSentinel.Common/EngineHints/IHasResponseHints.cs` (new),
  `RoslynSentinel.Tests.Tools.Basic/ToolCallTests.cs`
- Depends on: 1
- Effect: text-neutral (nothing implements the interface or throws yet)
- Change: add `public static SentinelCallToolResult<T> Run<T>(string toolName, ILogger logger, Func<T> call)` with the same
  mapping as `RunAsync`. Both: return a `ResultErrorException`'s error without `LogError`; fail when the returned value is
  `IErrorItemsEnvelope` (throw `InvalidOperationException` inside the `try`); when the value is `IHasResponseHints` with a
  non-empty list, set the envelope's `Hints` to it. New interface in namespace `RoslynSentinel.Common.EngineHints`:
  `public interface IHasResponseHints { IReadOnlyList<ResponseHint>? ResponseHints { get; } }`.
- Done when: `Build` 0 errors; `ToolCallTests` passes with the tests in the test table.
- Defaults: cancellation keeps rethrowing.
- Effort: S
- Done: c67e6bfb

### Step 3 - Test call helper
- Files: `RoslynSentinel.Tests.Support.Basic/TestCall.cs` (new), `RoslynSentinel.Tests.Tools.Basic/TestCallTests.cs` (new)
- Depends on: 2
- Effect: text-neutral
- Change: `public static class TestCall` with four `Run<T>` overloads: `Func<Task<SentinelCallToolResult<T>>>` and
  `Func<SentinelCallToolResult<T>>` return the envelope as is; `Func<Task<T>>` and `Func<T>` delegate to `ToolCall.RunAsync` /
  `ToolCall.Run` with `NullLogger.Instance` and label `"test"`. C# binds an envelope call to the envelope overload (spike
  2026-12-13, scratch `plan_design_services_return_dtos/overload.cs`).
- Done when: `Build` 0 errors; `TestCallTests` passes.
- Defaults: no other helper members.
- Effort: S
- Done: 4d397e54

### Step 4 - Two-argument envelope methods become one-argument
- Files: `WorkspaceReadNavigationService.cs` (`GetMethodSource`, `GetFileOutline`), `SymbolRelationshipService.cs`
  (`GetBestInsertionPoint`), `WorkspaceHealthMiscService.cs` (`GetWorkspaceHealth`), `WorkspaceProjectManagementService.cs`
  (`ListProjectFrameworkTargets`, `ListWorkspaceSolutions`), and their tool methods in `RoslynSentinel.Tools.Basic`
- Depends on: 1
- Effect: text-neutral (`TError` is always `ResultError`)
- Change: `SentinelCallToolResult<T, ResultError>` becomes `SentinelCallToolResult<T>` in signatures and returns.
- Done when: `Build` 0 errors; no two-argument use remains in `Services.*` (`Search(mode: text)`); the standard test set passes.
- Defaults: nothing else in these methods changes.
- Effort: M
- Done: c680e4b8

### Step 5 - Wrap direct service calls in `Tests.Services.Basic`, slice 1 of 3
- Files: slice 1 from Step 1
- Depends on: 3, 4
- Effect: text-neutral
- Change: `await x.M(args)` becomes `await TestCall.Run(() => x.M(args))`; a synchronous call becomes `TestCall.Run(() => ...)`.
  Assertions are not touched. Calls to methods that do not return an envelope are not wrapped. Use `ReplaceSnippet` with one
  batch per file.
- Done when: `Build` 0 errors; the standard test set passes.
- Defaults: a call that cannot be a lambda (`out`/`ref` argument) is left and reported.
- Effort: M
- Done: 9f0cbc85

### Step 6 - Same, slice 2 of 3
- Files: slice 2 from Step 1
- Depends on: 3, 4
- Effect: text-neutral
- Change, done when, defaults: as Step 5
- Pairs with: Step 5
- Effort: M
- Done: 8579a769

### Step 7 - Same, slice 3 of 3
- Files: slice 3 from Step 1
- Depends on: 3, 4
- Effect: text-neutral
- Change, done when, defaults: as Step 5
- Effort: M
- Done: 95a7f9a8 (7 more calls than the inventory)

### Step 8 - Wrap direct service calls in the other test projects
- Files: the Step 1 list for `Tests.Tools.Basic`, `Tests.Tools.Basic.BuildRunTest` and `RoslynSentinel.Tests`
- Depends on: 3, 4
- Effect: text-neutral
- Change: as Step 5. Helper tests in `Tests.Engines.Basic` are left for Step 22.
- Done when: `Build` 0 errors; the standard test set, `Tests.Tools.Basic.BuildRunTest` and the edited classes in
  `RoslynSentinel.Tests` and any other project pass.
- Defaults: as Step 5.
- Effort: S
- Done: d229a734

### Step 9 - Loggers and one-line forwarders
- Files: the `RoslynSentinel.Tools.Basic` tool classes that call a baseline service and have no `ILogger` field
- Depends on: 1
- Effect: text-neutral
- Change: the seven classes that already take an `ILogger<TClass>` parameter (Grounding) store it in a new `_logger` field. The
  others get an optional `ILogger<TClass>? logger = null` constructor parameter and
  `_logger = logger ?? NullLogger<TClass>.Instance`. Exactly one logger field per class. Block forwarders that only declare
  `bool autoStage = true;` become expression-bodied and pass `autoStage: true`. `QualifyCrefsTools` and
  `TestCategoryTaggingTools` forwarders drop `async`/`await`.
- Done when: `Build` 0 errors; the standard test set passes.
- Defaults: a forwarder with real logic (`EditSnippetsTools`, `DeclarationTools`, `ParameterEditTools`,
  `WorkspaceReadNavigationTools.DispatchSearch`) is not reshaped.
- Effort: M
- Done: b5b6d363. Left: `WorkspaceTools` builds its own `WorkspaceReadNavigationTools` without a logger (Steps 17/18);
  `TypedMemberTools.TypedMember` is still a block-bodied forwarder (Step 21).

### Step 10 - The unwrap tool ignores callers in test projects
- Files: `RoslynSentinel.Engines.Advanced/ResultUnwrapEngine.cs`,
  `RoslynSentinel.Tests.Engines.Advanced/ResultUnwrapEngineTests.cs`
- Depends on: 1
- Effect: behaviour-changing for `UnwrapResultEnvelope` only
- Change: `CollectReferencesAsync` skips a location whose project `TestProjectDetector.IsTestProject` accepts. The compile gate
  still rejects an edit that breaks an unwrapped test call. The test needs a second in-memory project with a real csproj path on
  disk (`IsTestProject` reads the file).
- Done when: `ResultUnwrapEngineTests` passes with the new test.
- Defaults: if this is not a small change, drop the step and hand-convert (D1).
- Effort: S
- Done: bff23aa1

### Step 11 - Convert `GitService`, `GitRemoteService`, `DocumentationService`, `NamedArgumentsService`, `QualifyCrefsService`
- Files: those five services; `GitTools`, `GitRemoteTools`, `DocumentationTools`, `NamedArgumentsTools`, `QualifyCrefsTools`
- Depends on: 2-9 (10 if it landed)
- Effect: behaviour-changing only for cancellation (D4)
- Change: conversion recipe.
- Done when: `Build` 0 errors; the five files leave the baseline; standard test set, `RoslynSentinel.Tests.Git` and
  `RoslynSentinel.Tests.Git.ProcessState` pass.
- Defaults: a shape the recipe does not cover is a RESCOPE.
- Effort: M
- Done: 7413b49b. Exceptions that NamedArguments (and, in Step 12, SemanticFindReplace) did not catch before now become
  error envelopes through `ToolCall`, as for every other converted tool.

### Step 12 - Convert `SemanticFindReplaceService`, `TestCategoryTaggingService`, `WorkspaceHealthMiscService`
- Files: those services; `SemanticFindReplaceTools`, `TestCategoryTaggingTools`, `WorkspaceTools`
- Depends on: 2-10
- Effect, change, defaults: as Step 11
- Done when: `Build` 0 errors; the three files leave the baseline; standard test set passes.
- Effort: M
- Done: 7d5de5de

### Step 13 - Convert `SymbolNavigationService`, `SymbolRelationshipService`
- Files: those services; `SymbolNavigationTools`, `SymbolRelationshipTools`, `WorkspaceReadNavigationTools`;
  `RoslynSentinel.Engines.Basic/SymbolSearchResult.cs`
- Depends on: 2-10
- Effect, change, defaults: as Step 11. `SymbolSearchResult` implements `IHasResponseHints` (`[JsonIgnore]` member).
- Done when: `Build` 0 errors; both files leave the baseline; standard test set passes (including
  `LocateSymbolNotFoundCandidateTests` and `LocateSymbolIncludeTestsTests` unchanged).
- Effort: M
- Done: 36a8d282 (one message assertion removed from `FindReferencesAmbiguityToolTests`; the label now comes from the tool)

### Step 14 - Convert `RefactoringSignatureService`
- Files: the service; `RefactoringSignatureTools`, `DeclarationTools`, `ParameterEditTools`; `RenameSymbolView.cs`
- Depends on: 2-9 (10 if it landed)
- Effect, change, defaults: as Step 11. `RenameSymbolView` implements `IHasResponseHints` (`[JsonIgnore]` member).
- Done when: `Build` 0 errors; the file leaves the baseline; standard test set and `MassiveRefactoringTests`
  (`Tests.Engines.Advanced`) pass.
- Effort: M
- Done: adc2ee06 (also dropped the unused `SymbolRelationshipService` logger)

### Step 15 - Convert `CoreRefactoringService`
- Files: the service; `CoreRefactoringTools`
- Depends on: 2-10
- Effect, change, defaults: as Step 11. `ChangeSignatureFailure` and the local `Failed` function become throws.
- Done when: `Build` 0 errors; the file leaves the baseline; standard test set passes.
- Effort: M
- Done: 66baa9b2

### Step 16 - Convert `WorkspaceProjectManagementService`, `WorkspaceBuildTestService`
- Files: those services; `WorkspaceTools`
- Depends on: 2-10
- Effect, change, defaults: as Step 11. `Build`, `RunTest`, `LoadSolution` and `ListWorkspaceSolutions` have reshaping catches:
  add `catch (ResultErrorException) { throw; }` first in each.
- Done when: `Build` 0 errors; `Search(mode: text, query: "catch (ResultErrorException)")` finds one in each of the four
  methods; both files leave the baseline; standard test set and `Tests.Tools.Basic.BuildRunTest` pass.
- Effort: M
- Done: 562b1fe2

### Step 17 - Move `GetLargeResult` paging to the tool layer
- Files: `WorkspaceReadNavigationService.cs`, `RoslynSentinel.Tools.Basic/LargeResultReader.cs` (new),
  `WorkspaceReadNavigationTools.cs`, `WorkspaceTools.cs` (constructs the tool class),
  `ToolServiceCollectionExtensionsBasic.cs`
- Depends on: 9
- Effect: text-neutral
- Change: move `EnvelopePagePaths`, `PageSequence`, `PageEnvelope`, `DescribeMissingPagePath`, `DescribeLargeResultMiss`,
  `StoredResultFromOlderServer` with its message constant, `GetLargeResult` and their private dependencies into
  `LargeResultReader` (takes `IWorkspaceManager` and a logger; registered in DI). Not a `*Tools` name. Try `MoveMember`; if it
  refuses, move by creating the class and removing the members. The transport-setter and exception-code ratchets will flag the
  new file: refresh them (same totals).
- Done when: `Build` 0 errors; `GetLargeResultTests`, `EnvelopeLargeResultPagingTests`, `SequenceLargeResultPagingTests`,
  `LargeResultMissTests`, `ResidualMentionDetailPagingTests` and the standard test set pass unchanged.
- Defaults: bodies move as they are.
- Effort: M
- Done: 13e2e819 (`MoveMember` refused; bodies retyped and compared with the removed lines)

### Step 18 - Convert the rest of `WorkspaceReadNavigationService`
- Files: the service; `WorkspaceReadNavigationTools`, `WorkspaceTools`;
  `RoslynSentinel.Tests.Services.Basic/ZeroHitSearchHintToolTests.cs`
- Depends on: 2-10, 13, 17
- Effect, change, defaults: as Step 11. `AddZeroHitEvidence` takes and returns the payload (`object`); rewrite its tests to pass
  and assert payloads, and delete the `IsError_Unchanged` test (D8). Add the rethrow line to any reshaping catch that now
  contains a throw.
- Done when: `Build` 0 errors; the file leaves the baseline; standard test set passes.
- Effort: M
- Done: 33381a3e

### Step 19 - Convert `WorkspaceFileEditService`
- Files: the service; `WorkspaceTools`, `EditSnippetsTools`; `RoslynSentinel.Common/Snippets/ReplaceSnippetResult.cs`
- Depends on: 2-10
- Effect, change, defaults: as Step 11. `ReplaceSnippetResult` implements `IHasResponseHints` (`[JsonIgnore]` member).
- Done when: `Build` 0 errors; the file leaves the baseline; standard test set passes.
- Effort: M
- Done: ee19aa35

### Step 20 - Convert `WholeFileWriteService`, `MoveFileCopyAndObsolete`
- Files: those two; `WholeFileWriteTools`
- Depends on: 2-10
- Effect, change, defaults: as Step 11. Expect mostly hand conversion with kept labels (D5).
- Done when: `Build` 0 errors; both files leave the baseline; standard test set passes.
- Effort: M
- Done: 57c55171

### Step 21 - Convert `RefactoringExtractionDocsService`, `RefactoringStructuralService`
- Files: those services; `RefactoringExtractionDocsTools`, `RefactoringStructuralTools`, `DeclarationTools`,
  `TypedMemberTools`; `RoslynSentinel.Engines.Basic/RefactoringToolHelpers.cs`
- Depends on: 2-10, 14
- Effect, change, defaults: as Step 11. First add to `RefactoringToolHelpers`, beside the old member (mark it `[Obsolete]`):
  `public static AppliedChangeSummary? CheckUpdatedText(DocumentEditResult updated, string operationName, FilePathWrapper filePath, string? recoveryHint = null)`
  (null = proceed; throws `ResultErrorException` on error). Callers here switch to it. The batch loops with
  `catch (ToolException)` keep their catches; check none can receive a new throw.
- Done when: `Build` 0 errors (CS0618 expected from the Advanced caller); both files leave the baseline; standard test set passes.
- Effort: L
- Done: 15ef43dc

### Step 22 - Finish `RefactoringToolHelpers`
- Files: `RefactoringToolHelpers.cs`, `RoslynSentinel.Tools.Experimental/EngineResultGuards.cs` (new),
  `RoslynSentinel.Tools.Experimental/CodeTransformTools.cs`, the `Services.Advanced` callers (`AdvancedRefactoringService`,
  `IntelligenceService`), `RoslynSentinel.Tests.Engines.Basic` helper tests (`RefactoringToolHelpersTests`,
  `ErrorPolicyGuardRouteTests`), `docs/known-envelope-references.txt`
- Depends on: 11-21
- Effect: text-neutral
- Change: in `Engines.Basic` add
  `public static string? CheckEngineResult(DocumentEditResult result, string operationName, string subject, string hint, NoOpHandling noOp)`
  (the no-op success message or null; throws `ResultErrorException`). Move the envelope form `GuardEngineResult` into
  `Tools.Experimental` class `EngineResultGuards` as a wrapper over it (`Tools.Core` cannot see `Engines.Basic`; only
  `CodeTransformTools` needs the envelope form). Switch the `Services.Advanced` callers to the envelope-free forms. Delete
  `RequireUpdatedText`, `ToSummaryResult`, `GuardEngineResult`, `GuardNothingToDo`, `GuardEngineFailure` from
  `Engines.Basic`. Re-point the helper tests at the envelope-free forms (assert the exception's code). Fix the doc crefs in
  `RefactoringToolHelpers.cs` that name deleted members.
- Done when: `Build` 0 errors; `known-envelope-references.txt` has no entry line (total 0); `Tests.Engines.Basic`,
  `Tests.Server`, `Tests.Tools.Advanced`, `Tests.Asyncify`, `Tests.Engines.Advanced` and the standard test set pass.
- Defaults: a caller not listed here is converted the same way.
- Effort: M
- Done: 27554079. Beyond the file list: `EnvelopeReferenceRatchetTests` required at least one reference and now requires
  that source files were parsed.
- Close verification (2026-12-13): 0 failures in Engines.Basic, Server, Tools.Basic, Services.Basic, Tools.Advanced,
  Asyncify, Engines.Advanced, RoslynSentinel.Tests (fast) and Git, Git.ProcessState, Tools.Basic.BuildRunTest (full).
- Behaviour beyond D4, kept for the owner to confirm: some exceptions raised outside a method's old `try` (Steps 11-12,
  15-16, 20-21) now come back as error envelopes through `ToolCall`.

## Test table

| Test | Layer | Covers | Asserts |
| --- | --- | --- | --- |
| `ToolCallTests.Run_Value_IsSuccess` | tool | D4 sync wrapper | `IsError` false, `SuccessData` is the value |
| `ToolCallTests.Run_CarriedError_ReturnsSameInstance` | tool | D4 sync wrapper | `ErrorData` is the thrown instance |
| `ToolCallTests.RunAsync_CarriedError_IsNotLoggedAsError` | tool | Step 2 | recording logger has no Error entry |
| `ToolCallTests.RunAsync_EnvelopePayload_IsError` | tool | nesting guard | `IsError` true, code `ToolErrorCode.Exception` |
| `ToolCallTests.RunAsync_PayloadHints_AreOnEnvelope` | tool | D7 | `Hints` is the payload's list |
| `ToolCallTests.RunAsync_Cancellation_Rethrows` (keep if present) | tool | D4 cancellation | throws `OperationCanceledException` |
| `TestCallTests.EnvelopeCall_PassesThrough`, `TestCallTests.PayloadCall_IsWrapped` | tool | D2 | same instance; `SuccessData` is the value |
| `ResultUnwrapEngineTests.TestProjectCaller_DoesNotRefuse` | engine | D1 | method converted, no refusal |
| existing zero-hit, locate-symbol, rename-lift hint tests | service, tool | D7 | unchanged (except D8) |
| existing `GetLargeResult` classes, `WireGoldenTests`, ratchets | tool, server | D3, no wire change | unchanged |

Loggers (D4) and two-argument signatures (D4) are covered by the existing tool tests and the compiler. No eval or live
measurement: the steps change no tool text or response shape.

## Out of scope

See Non-goals in "Problem".

## Risks and open decisions

- No owner question open.
- The share of methods the tool accepts after Steps 5-10 is unknown (at least the 2 accepted today; 30 more were refused only
  over callers). The recipe covers the hand route for all of them.
- Test-call counts are text matches; Step 1 measures them.

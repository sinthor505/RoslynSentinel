# Plan: Tool tests move to service tests (tool boundary plan 4, includes roadmap Phase 5.2b)

**Status:** DRAFT 2026-12-20. plan-design phase 8: readiness round 1 failed (see "Readiness round 1"); 1 owner question
open (Q13, in or out of this run). Not runnable.
**Design review:** checklist items 1-7, 14, 15 pass. Simplest version: move files and keep calling tools; rejected,
it does not make services the test surface.

**Part of:** [plan_tool_boundary_design.md](plan_tool_boundary_design.md), Step 4 (plan 4, tests to services), under
[the roadmap](plan_roadmap_layering_and_project_splits.md), Phase 5.2b.

## Problem
Tests reach services through tool classes and read `.SuccessData`/`.ErrorData` through `TestCall`. Source: tool boundary
design, Step 4 outline and Decision Q7.

## Original intent
- **Goal:** tool-class tests that only check a service call the service and move into `Tests.Services.*`; MCP
  correctness stays in `Tests.Server`. Assertions and `TestCall` stay (owner, 2026-12-20, Q4).
- **Follow-up, not in this plan:** assertions read DTOs and use `Assert.ThrowsAsync`, and `TestCall` is retired.
- **Non-goals:** changing product behaviour or wire output; writing new coverage.
- **Hard requirements:** no test coverage lost; 0 failures; every slice leaves a building solution so the run can stop
  after any slice.
- **Aim:** the bulk is done by a playbook through the tools, edge cases by hand.
- **Parent target state:** roadmap "Target state", Layers table (`Services.*` is the main test surface).

## Decision
- 2026-12-20, scope (owner): part of an overnight run with roadmap area plans 6 to 8. After the plans, ready TODO items
  as filler, leaving out anything that needs a model host or an action from the owner.
- 2026-12-20, Q4 (owner): retarget the calls and move the files now; keep `TestCall` and the assertions. The assertion
  rewrite stays a possible follow-up. Why: it needs a complex one-off tool and risks weaker assertions. Changes
  boundary design Q7.
- 2026-12-20, hard requirement (owner): no hundreds or thousands of repeated hand or agent edits; a tool or script does
  the bulk. The number of affected call sites is not a concern.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Tests.Support.Basic/TestCall.cs` | exists |
| path | `RoslynSentinel.Tests.Support.Basic/TestTools.cs` | exists |
| path | `RoslynSentinel.Tools.Core/ToolCall.cs` | exists |
| path | `docs/known-envelope-returning-tools.txt` | exists |
| path | `RoslynSentinel.Engines.Basic/ForwarderRetargetEngine.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/CopyAndObsolete/ForwarderShapeReader.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/CopyAndObsolete/ForwarderCleanup.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/ForwarderSiteRetargeter.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/ContosoOrdersInMemory.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Advanced/BatteryToolFactory.cs` | exists |

## Grounding (2026-12-20, text counts)
- About 3,970 test lines read `.SuccessData`/`.ErrorData`; 2,242 `TestCall.Run` lines in 250 files (1,782 name a tool
  variable); 214 of them are already in `Tests.Services.Basic`. `Tests.Services.Advanced` is empty.
- About 85% of tool-using test files only check a service; 5-15 files check the MCP surface; about 20 are mixed.
  Roughly 130 files move; the rest of about 190 are retargeted in place.
- `RetargetForwarderCallers` exists (Basic, off by default). It swaps only the receiver: same method name, arguments are
  the tool's own parameters in order, holder is a field. `ToolForwarderUnwrapEngine` selects nothing on today's
  forwarders.
- Probe, 2026-12-20, dry run on `CoreRefactoringTools` (`MoveAllTypesToFilesTool`, `MoveMemberTool`,
  `ChangeSignatureTool`): 0 retargeted, 131 unresolved, the listed ones all `HolderNotSupported` (test holders are
  `var tools` locals). `ChangeSignatureTool` was in `refusedMembers`. Kept forwarders would gain `[Obsolete]`.
- Inside `TestCall.Run` a direct service call loses nothing (same `ToolCall` mapping and hint lift). Only
  `FlagAsyncMigrationCandidates` would lose its `ThrowIfOpen`.
- Silent risks of a receiver-only rewrite: `ListAll`, `SearchSolutionText` and `FindReferences` default `includeTests`
  false in the tool and true in the service; `autoStage` precedes `dryRun` in 11 service methods; `Member`,
  `RenameSymbol` and `ConstructorParameter` order parameters differently.
- Services take `reason` first and every forwarded-to service class is public. No tool exposes its service;
  `TestTools.Create<T>` resolves registered services, others need a factory. In Advanced only `AsyncifyService` is
  registered.
- `WorkspaceTools` forwards `GetMethodSource`, `GetFileOutline`, `ListAll`, `SearchSolution`, `GetOperationDetail` to
  another tool class (two hops).
- Not one-call forwarders: `ApplyFileCodeTransform`, `ApplyMethodCodeTransform`, `ApplyClassCodeTransform`,
  `Generate`, `GenerateMapping`, `DescribeAdvancedToolOptionsTool`, `UnwrapResultEnvelope`, `EditSnippetsTool`,
  `TypeConsumersTool`, `FlagAsyncMigrationCandidates`, and the server-control tools.
- Shared helpers in the tool test projects that moved files need: `ContosoOrdersInMemory`, `SeededContosoOrders`,
  `DeclarationNotFoundAssert`, `BatteryToolFactory` (189 lines in 47 files).
- Hard-coded paths: `TestPlacementRatchetTests` (reads `Tests.Tools.Advanced/BatteryToolFactory.cs`),
  `RealWorkspaceManagerRatchetTests`, `ProcessStateWriteRatchetTests`.
- `MoveFile` refuses an existing destination. Duplicate names: `FoldOnReadToolTests`, `SearchUsageSelectorTests`.
- `Tests.Support.Basic` references `Tools.Basic`, so the compiler does not catch a moved file that still uses a tool.

## Current design
1. Move the shared test helpers into the test Support projects; add service factories there; add
   `Tests.Services.Advanced` references and global usings.
2. Extend `RetargetForwarderCallers` (same tool name, no new mandatory parameter): local-variable holders; a different
   service method name; arguments mapped by meaning (reorder, constants, tool default written where the service
   default differs), emitted named; no `[Obsolete]` on `[McpServerTool]` methods.
3. Retarget in place by tool class and commit (two-hop classes outermost first), run through `run-playbook` on a private
   server so the new build is live.
4. Rename the two colliding fixtures, then move files with `MoveFile` in a separate commit; update the ratchet paths.
5. A check that `Tests.Services.*` names no tool class.

Implementer defaults:
- One service field or local per holder, on the same manager as the tool; a fixture that passes custom engines or
  loggers into the tool constructor stays on the tool with a `// TODO:`.
- Methods that are not one-call forwarders stay on the tool; so do tests of tool descriptions, the marshaller and the
  tool surface.
- Basic service-only files move to `Tests.Services.Basic`, Advanced to `Tests.Services.Advanced`; `Tests.Asyncify`,
  `Tools.Basic.BuildRunTest`, `Tests.Git`, `Tests.Server` and `RoslynSentinel.Tests` keep their files (retarget in
  place); `MoveFileProjectEdgeTests` stays.
- Argument forwarding stays covered by a generated check over the tool forwarders (every tool parameter reaches the
  service call), not by hand-kept smoke tests.
- 11 tools still return the envelope; their assertions stay.
- A refusal pattern that repeats in more than about 10 places extends the tool; it is not hand-edited.

## Execution rules
Run mode: Batched (orchestrator per batch).

- **Precondition:** `plan_move_signature_rename_typed_facts` closed, then
  `plan_lookup_helpers_and_advanced_typed_facts` and `plan_remove_engines_basic_references` implemented.
- **Build:** 0 errors before every commit; one `Build`/`RunTest` at a time. One commit per step or tool class.
- **No lost coverage:** after each retarget or move commit, the passing test count of the touched projects does not
  drop.
- **Defaults for every step:** the lower-risk option on a tie; a call that cannot be retargeted stays on the tool with
  a `// TODO:`; behaviour the step does not specify is a RESCOPE.

## Steps

### Step 1 - Shared test helpers move to the Support projects
- Files: `ContosoOrdersInMemory.cs`, `SeededContosoOrders.cs` (Tests.Tools.Basic); `BatteryToolFactory.cs`
  (Tests.Tools.Advanced); the three copies of `DeclarationNotFoundAssert.cs` (Tests.Tools.Basic, .Advanced, .Server);
  `Tests.Support.Basic`/`.Advanced`; `Tests.Services.Basic`/`.Advanced` project files and global usings;
  `TestPlacementRatchetTests` (factory path)
- Depends on: none
- Effect: tests only.
- Change: `MoveFile` each helper into the matching Support project, make it public, one `DeclarationNotFoundAssert`;
  add service factories for unregistered services (Advanced has only `AsyncifyService` registered).
- Done when: Build 0 errors; `Tests.Ratchets` passes.
- Defaults: a helper used by one flavor goes to that flavor's Support. Lane: implementer-senior.
- Effort: M

### Step 2 - `RetargetForwarderCallers` handles local-variable holders
- Files: `Engines.Basic/ForwarderRetargetEngine.cs`, `ForwarderSiteRetargeter.cs`; engine tests
- Depends on: none
- Effect: behaviour-changing: sites held in locals are retargeted instead of listed `HolderNotSupported`.
- Change: for a `var x = <tool construction or factory>` local, introduce a sibling local from
  `introduceInitializers` and point the call at it; remove the old local when unused.
- Done when: new tests (local holder, local still used elsewhere, no template) pass.
- Defaults: no new parameter; a holder shape not covered stays listed with its typed reason. Lane:
  implementer-senior and test-writer.
- Effort: M

### Step 3 - `RetargetForwarderCallers` maps arguments
- Files: `ForwarderShapeReader.cs`, `ForwarderSiteRetargeter.cs`, `ForwarderCleanup.cs`; tests
- Depends on: 2
- Effect: behaviour-changing: reordered, renamed and constant arguments are accepted.
- Change: accept a forwarder that is one invocation with a different method name or argument list; bind each caller
  argument to a tool parameter and emit named arguments with the service's names; write the tool's default where the
  caller omitted it and the service default differs; add no `[Obsolete]` to a kept `[McpServerTool]` method.
- Done when: tests for reorder, constant, differing default, and MCP method pass; dry run on `CoreRefactoringTools`
  lists no `HolderNotSupported`.
- Defaults: an argument expression that uses a tool-only value refuses that forwarder. Lane: implementer-senior and
  test-writer.
- Effort: M

### Step 4 - Retarget the Basic tool callers
- Files: test files only, one commit per tool class
- Depends on: 1, 3
- Effect: tests only.
- Change: run `RetargetForwarderCallers` per tool class in `Tools.Basic` through `run-playbook` (private server built
  from the Step 3 commit). Two-hop forwarders (`WorkspaceTools`) before their target class.
- Done when: Build 0 errors; touched test projects pass; the unresolved list is in the run report.
- Defaults: an unresolved pattern in more than about 10 places extends the tool (back to Step 3), it is not
  hand-edited. Forwarder tools are not removed (`removeForwarders: false`). Lane: implementer-senior.
- Effort: M

### Step 5 - Retarget the Advanced tool callers
- Files: test files only, one commit per tool class
- Depends on: 4
- Effect: tests only.
- Change: as Step 4 for `Tools.Advanced` classes.
- Done when: as Step 4.
- Defaults: as Step 4. Lane: implementer-senior.
- Effort: M

### Step 6 - Move the service-only files
- Files: retargeted files in `Tests.Tools.Basic` and `Tests.Tools.Advanced`; the two colliding fixtures;
  `RealWorkspaceManagerRatchetTests`, `ProcessStateWriteRatchetTests` path lists
- Depends on: 5
- Effect: tests only.
- Change: `RenameSymbol` the `Tools.Basic` `FoldOnReadToolTests` and `SearchUsageSelectorTests` fixtures (and files)
  to `...ServiceForwardingTests`; `MoveFile` (`update`) every file that names no tool class to `Tests.Services.Basic`
  or `.Advanced`.
- Done when: Build 0 errors; `Tests.Services.*`, `Tests.Tools.*` and `Tests.Ratchets` pass.
- Defaults: a file that still names a tool class stays; `MoveFileProjectEdgeTests` stays. Lane: implementer-sweep.
- Effort: M

### Step 7 - Guards and docs
- Files: two new tests in `Tests.Ratchets`; `TODO.md`; `plan_tool_boundary_design.md`; the roadmap
- Depends on: 6
- Effect: tests and docs.
- Change: (a) no file under `Tests.Services.*` names a `*Tools` class; (b) every tool parameter of a one-call
  forwarder reaches the service call. Add the follow-up line (assertion rewrite) and the Q4 Decision line.
- Done when: `Tests.Ratchets` passes.
- Defaults: (b) reads the tool sources; a forwarder it cannot parse is listed by the test, not silently skipped. Lane:
  test-writer, then implementer.
- Effort: S

## Out of scope
Rewriting assertions; removing `TestCall`; changing tools or services.

## Readiness round 1 (2026-12-20, open)
- Step 1 as written makes a reference cycle: `ContosoOrdersInMemory` and `SeededContosoOrders` use `Tests.Fakes`, and
  `RoslynSentinel.Tests` already references `Tests.Support.Basic`; the assert needs NUnit. Likely home:
  `RoslynSentinel.Tests`, only `BatteryToolFactory` to `Support.Advanced` (excluded there from the placement ratchet's
  symbol collection).
- Step 4 would retarget nothing: no `introduceInitializers` templates per holder shape, and no minimum-count check.
- Factory-call receivers (`Create<X>().M()`, `BuildTools(m).M()`, at least 181 lines in 41 files) are refused
  `NonSimpleReceiver`; not handled.
- The tool works solution-wide with no file or holder exclusion: it would rewrite `Tools.Basic/WorkspaceTools.cs` and
  Tests.Server files; needs include/exclude and refusal of holders built with custom engines or loggers.
- One bad holder aborts a whole tool class (apply is all-or-nothing).
- Steps 2 and 3 name the wrong or too few files (`TestRefactor/FixtureFieldIntroducer.cs`, `CoreRefactoringTools.cs`
  description, goldens) and do not define holder shapes, accepted argument expressions, dropped parameters or the
  dry-run call.
- The tool extension is a wire change that "Out of scope" rules out; it must be allowed and listed.
- Steps 4 to 7 need a tool-class list, a definition of "tool class" (declares `[McpServerTool]`) and a way to produce
  the move list.

## Risks and open decisions
- Q13 (owner): rework and include in this run, or leave out.
- Forwarder shapes were measured on a sample; Step 3's dry runs show the real set.
- How many of the about 190 files still name a tool class after retargeting is not measured.
- At finalize: a TODO line for the follow-up, and a Decision line in the boundary design for Q4.

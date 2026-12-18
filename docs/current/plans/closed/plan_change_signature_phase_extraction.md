# Plan: move the ChangeSignature cluster to ChangeSignatureEngine and extract the phases of ChangeSignatureAsync

**Status:** IMPLEMENTED 2026-12-18. Steps 1-15 done (Step 1 baseline at b904ce47b, Step 2 86d1cb210, Step 3 694aa5903, Step 4 cc8b1fb8f, Step 5 3d79cd3d2, Step 6 48cd00ef5, Step 7 113fa7b19, Step 8 6d91aa6d3, Step 9 59a09e077, Step 10 b760cb387, Step 11 1d427cff1, Step 12 8fef03c4a, Step 13 42d55398d, Step 14 2fb788f39, Step 15 the closing commit). Moved the ChangeSignature cluster into `ChangeSignatureEngine` (one `MoveMember`) and extracted the phases of `ChangeSignatureAsync`; 15 steps, Batched. Open follow-up: `ChangeSignatureEngine.cs` ended at 1779 lines (above the 1700 RESCOPE line), see Risks.

**Part of:** [finding_class_split_candidates_from_code_metrics.md](../../findings/finding_class_split_candidates_from_code_metrics.md), item 6 (SignatureEditEngine). This plan does the "ChangeSignature operation class" half of the split and decomposes the method; the constructor-parameter and params editors stay a later plan.

## Problem
`SignatureEditEngine.ChangeSignatureAsync` (`RoslynSentinel.Engines.Basic/SignatureEdit/SignatureEditEngine.cs`, 1289-1926 at HEAD
`37a462b6e`, 638 lines) has cyclomatic complexity 129 (finding, item 6, metrics export
`RoslynSentinel-ScratchDir\CodeMetrics\2026-12-17.csv`). The finding says moving members without decomposing it gains little. The class is
2512 lines (over the 1500-line limit); the ChangeSignature cluster is 1341 of them. Basic tier, core tool: one production caller
(`CoreRefactoringService`), 60 test call sites in 18 files.

## Original intent
Owner-confirmed 2026-12-17 (the first scope, "private phase extraction, no moves", was replaced by decision Q1).
- **Goal:** (1) move the ChangeSignature cluster out of `SignatureEditEngine` into a new class `ChangeSignatureEngine` so the old class
  drops to about 1170 lines; (2) decompose `ChangeSignatureAsync` into phase methods so no method is a new blob. The behaviour of the
  ChangeSignature tool does not change.
- **Non-goals:** the constructor-parameter editor and params editor splits; any behaviour, wire, text or golden change; an interface for
  the engine (rejected: callers would still change, one implementation); the `RemoveMethodParameterAsync` overlap TODO.
- **Hard requirements:** `Build` 0 errors and no new warnings versus `docs/known-build-warnings.*.txt`; every existing ChangeSignature test
  passes unchanged in behaviour (fixtures change only to hold the new engine); no extracted phase is itself a new blob.
- **Aims:** "no new blob" is measured by the proxy "no method this plan creates or reshapes is over 120 lines" (generated check, Step 15),
  with CC confirmed by an owner re-export out of the run; the new class ends near the 1500-line limit (see Q11: about 1600 accepted).
- **Why:** the 638-line CC 129 method is the real defect of the core tool and blocks a meaningful class split.
- **Parent target state:** the finding's item 6 split of `SignatureEditEngine` into a ChangeSignature operation class, a
  constructor-parameter editor and a params editor, method decomposed first. This plan reaches the first of the three classes.
- **Differences to confirm in the final direction check:** the 120-line proxy for "no blob" (Q7), move-before-decompose order (Q9), the new
  generic phase carrier (Q13).

## Decision
Dates are 2026-12-17. "Owner" = the owner answered in chat.
- **Q1 (owner, replaced twice):** move the whole ChangeSignature cluster (23 members, 1341 lines) into a new class `ChangeSignatureEngine` in
  `SignatureEdit/ChangeSignatureEngine.cs`; decompose inside the new class. Why: it is the only option that gets `SignatureEditEngine`
  under 1500 lines and it is the finding's split anyway. Rejected: single file with no move (class stays over 2600 lines), partial-class file
  (class unchanged), interface (callers still change), moving the other members out instead (same caller count: 67 test calls in 12 files plus
  production calls in one service file; and a grab-bag class name).
- **Q2 (owner):** tuples across method boundaries become named records. `PlanCallSiteArguments` and its 11 spellings of
  `(int SrcIndex, ExpressionSyntax? Literal, string? Name)` become `PlanArgument`; its `(Plan, SkipReason)` return and the plans dictionary value
  `(Optional, Filled)` also get named records. This lifted the first scope's rule "do not touch `PlanCallSiteArguments`".
- **Q3 (probe):** `ExtractMethod` (gated; `McpToolsetControl(reason, names: ["ExtractMethod"], enabled: true)`) works only on a pure, exit-free
  block (dry run on the skipped-sites message block was `dry_run_ok` but emitted a non-static method and dropped `string?` nullability); a
  block with early `return Refuse(...)`, throws or a local-function capture fails (CS0103 on `Refuse`) and cannot model two outputs. Route:
  manual `Member`/`ReplaceSnippet` edits for every phase with an exit; the first enabling step hoists the local `Refuse`.
- **Q4 (investigation):** no generic value-or-refusal type exists in `Common`, `Engines.*` or `Services.*`; refusal carriers are concrete records
  (`ChangeSignatureResult.Error`). Reuse `ChangeSignatureResult` and `Refuse`. (Q13 adds a private nested carrier because phases A-F need to return
  values as well as refusals.)
- **Q5 (investigation, test bodies read):** reachable and untested: the non-wrapper "New parameter ... has no defaultValue" refusal
  (inline, `SignatureEditEngine.cs:1413` at HEAD) and the skipped-site cap (inline 1760-1785, literal `5` at 1766, 1774, 1776; every existing
  test has 1 skipped site); `DocumentChangeSet` insertion order is asserted nowhere. Plausible and unrun: unrewritable cref skip, `VerifyBinding`
  refusal. Defensive, no test: wrapper-generation failure, null model/symbol/roots guards. Already covered:
  `ChangeSignatureRenameStageTests.Wrapper_KeepsOldNames` (`oldArgumentNames` for a skipped site).
- **Q6 (investigation, owner hint on variable groups):** the variable groups are the right hand-off types, not the loop bodies. Phase G has no
  method-aborting exit (15 outer `continue`, 3 inner `continue`, 1 inner `break`); phase J has 2 aborting refusals, so it returns a nested record
  (`ApplyEditsOutcome`, because `RoslynSentinel.Common.EditApplication.ApplyOutcome` exists and a nested `ApplyOutcome` would shadow it).
- **Q7 (implementer default):** "no method this plan creates or reshapes is over 120 lines" by `GetFileOutline` ranges (generated); the helpers moved
  verbatim over 120 are exempt and listed as follow-ups: `PlanCallSiteArguments` (132 lines; Step 8 changes only its return type and local list type); CC is confirmed by an owner Visual Studio metrics re-export,
  out-of-run (no script exists; the finding's data is a manual export).
- **Q9 (default, owner did not object):** move first, decompose after, so every extraction edit lands in the final class.
- **Q10 (probe on a throwaway worktree of HEAD, removed):** `MoveMember` of the 23 members with `fieldMap {"_workspaceManager":
  "_workspaceManager"}` validates (`dry_run_ok`). The 20 static members are classified StaticDirectRewrite and their callers
  (`ChangeSignatureHierarchy` lines 241 and 268, one doc cref at `BasicRefactoringEngine.cs:2079`) are rewritten automatically. The 3 instance members
  (`ChangeSignatureAsync`, `ResolveChangeSignatureTargetAsync`, `GetChangeSignatureTargetShapeAsync`) leave 63 call sites unresolved
  (`NoCandidateIntroducible`) in 19 classes: `CoreRefactoringService` (3 sites) and 18 test classes (60). The tool's own fix: add a
  field/parameter of the new type initialised like the old receiver; verified on `ChangeSignatureParamsTests` (63 -> 62). A wildcard
  `callSiteFixups` is unusable for real callers (every receiver becomes the fixup text; an unqualified type name fails CS0246 where the
  using is missing; a fully qualified name works). Only dry runs were done; the real apply is unprobed (the dispatcher runs the dry run first).
- **Tool gap logged:** `TODO.md` entry for an opt-in `introduceReceivers` / retype mode / per-file summary in `MoveMember` (owner will
  change `MoveMember` in a separate session). **Ruling 2026-12-18 (supersedes any "collapse" wording in this plan):** that work is `plan_movemember_unresolved_call_sites` (`unresolvedSites`),
  and this plan does NOT use it. Keep `unresolvedSites` at its default `refuse`; Steps 4 and 6 do not collapse (the forwarding modes need a `ChangeSignatureEngine` field in the fixtures or a
  `forwarderReceiver`, which this plan never adds, and they leave `[Obsolete]` forwarders and 14 of the 63 sites unresolved); leftovers are resolved with `callSiteFixups`.
  The refusal text may name `unresolvedSites: "introduceThenForward"` as its retry: ignore that retry here. Using the new mode would also need a commit, server restart and `LoadSolution` first.
  **Landed 2026-12-18 (informational; the ruling above stands):** `plan_movemember_unresolved_call_sites` is IMPLEMENTED (closed, `plans/closed/`; commits e25c059c..6211602e, tool tests 5e30ebb6). A later change could use `unresolvedSites: "introduceThenForward"` for Steps 4 and 6 once a `ChangeSignatureEngine` field exists in `SignatureEditEngine`; the limits are in that plan's "Risks and open decisions" (methods only, `oldMember: remove`, `[Obsolete]` forwarders stay for sites it cannot derive, two change ids with undo in reverse order, the live server needs a restart first).
- **Q11 (owner, exception to checklist item 4):** accept the new `ChangeSignatureEngine` ending at about 1600 lines (estimate: 1341 moved + about
  150 of hand-off types + about 100 of helper signatures and glue), about 100 over the 1500-line limit. Why: a split now needs another
  MoveMember probe and grows scope. Follow-up (a later plan, recorded in the finding at Step 15): move the phase G family and its hand-off types
  into a sibling class `ChangeSignatureCallSitePlanner`, which brings the engine to about 1200 lines.
- **Q12 (implementer default, verified need):** no upfront skeleton step for the hand-off types. The extraction steps are strictly serial in one
  file (no parallel lanes), so the skeleton rule's purpose does not apply; each step defines the types it first needs (the Current design section is the catalog).
- **Q13 (implementer default):** a private nested `readonly record struct Phase<T>(T? Value, ChangeSignatureResult? Refusal)` (with `Ok` and `Refused`
  helpers) carries a phase's output or its refusal in phases A-F. Reverses Q4's "no new generic type": the review found a nullable result cannot carry outputs.
  The orchestrator pattern is `var p = Load(...); if (p.Refusal is { } r) return r; var loaded = p.Value!;`.
- **Q14 (implementer default):** `ReferenceLocation(Document Document, TextSpan Span)` (readonly record struct) is the result of the reference search and
  `internal sealed record PlannedSite(string FilePath, int Line)` replaces the `(string FilePath, int Line)` tuple in the findings and in the parameter of
  `RequireSignatureChangeKeepsCallBindingsAsync` (internal static, one caller).
- **Final direction check (owner, 2026-12-17): accepted** the 120-line proxy for "no blob" (Q7), move-before-decompose (Q9) and the private nested `Phase<T>` carrier (Q13), plus the drift from the first
  "private extraction, no moves" scope to the class move (Q1, Q2, Q11).
- **Readiness (plan-design): independent review clean at `37a462b6e`** (round 3; round 1 found 2 blocking and 10 should-fix, round 2 four should-fix, all fixed).
- **Name-check results (HEAD `37a462b6e`):**
  - `ChangeSignatureEngine` needs no `SentinelConfiguration`: `SignatureEditEngine._config` is assigned and never read (lines 28, 33); ctor is
    `ChangeSignatureEngine(IWorkspaceManager workspaceManager)`.
  - `services.AddSingleton<ChangeSignatureEngine>();` beside `EngineServiceCollectionExtensionsBasic.cs:80` is required (`TestTools.Create<T>`,
    and `GetRequiredService` in `RegressionTests` and `BugFixTests`). No test pins the registration list.
  - `ChangeSignatureEngine.cs` uses `ToolCallHint` (`RoslynSentinel.Services.Core.Hints`), so it needs a hand-added line in
    `docs/known-services-namespace-users.txt` (the ratchet has no generator) or `LayeringRatchetTests.ServicesNamespaceUsers_BelowTheServicesLayer_AreInTheBaseline`
    (Tests.Ratchets) fails; `SignatureEditEngine.cs` keeps its line (`ToolCallHint` still used at line 380).
  - `PlanArgument` is an `internal sealed record` in its own file (`SignatureEdit/PlanArgument.cs`), because `ChangeSignatureWrapper.cs:207` also spells the tuple.
  - `RefuseWhenRemovedParameterIsStillUsed` (two overloads) stays: shared with `RemoveMethodParameterAsync` and `ChangeSignatureHierarchy.cs:176`.
  - `ClassifySlots`'s `(bool[] AddedRequired, bool[] DefaultDropped)` return and `FindMethodOrPrimaryConstructorAsync`'s `(Method, PrimaryType)` return are
    existing tuples this plan does not touch (out of scope).

## Current design
Built: new class `ChangeSignatureEngine` (ctor `IWorkspaceManager`) holding the 23 moved members; callers hold a `ChangeSignatureEngine` field; DI registers it.
Records and types (catalog; each is introduced by the step that first needs it, with exact members decided there from the code):
- Step 8: `internal sealed record PlanArgument(int SrcIndex, ExpressionSyntax? Literal, string? Name)`; private `ArgumentPlan(List<PlanArgument>? Plan, string? SkipReason)`;
  private `CallSitePlan(List<PlanArgument>? Optional, List<PlanArgument>? Filled)`; `internal sealed record PlannedSite(string FilePath, int Line)` (internal because
  `RequireSignatureChangeKeepsCallBindingsAsync` is `internal static`); `internal const int MaxListedSkippedSites = 5`.
- Step 10: `Phase<T>`; one record per phase output: A+B `TargetResolution` (committed solution, solution, document, root, model, methodDecl (null for a primary constructor, with `primaryType` set), primaryType, declaredParameterList, declaredSymbol),
  C `ParameterCheck` (originalParams, existingIndexes), D `HierarchyContext` (hierarchy, declPath, declarations, changedDeclarations, and the three raw dictionaries
  rootByPath, documentByPath, modelByPath that `ChangeSignatureHierarchy.OntoRootsAsync` fills; Step 11 builds the `FileSet` from them), E `WrapperGate` (oldSignatureText, newSignatureText, wrapperRefusal), F `DefaultsAnalysis`
  (scopeCheckedDefaults, nonConstantDefaultSlots); then an immutable `ChangeContext` built once after F from the request parameters (filePath, methodName, parameters,
  oldSignature, autoRequested, keepRequested, renamedBase, cancellation token) and the A-F results.
- Step 11: `FileSet` (adopts the same three dictionary instances as `HierarchyContext` - never copies them - plus PlansByPath of `CallSitePlan` by invocation node seeded from `rootByPath.Keys`, DeclPath; `Register` adds root, document and an empty plans
  entry together; invariant PlansByPath.Keys == RootByPath.Keys == DocumentByPath.Keys, ModelByPath a subset), `Findings` (Skipped, PlannedLines of `PlannedSite`, Migrated settable,
  OldArgumentNames, CrefListsByPath), `ReferenceLocation`, `ReferenceSite` (Path, Line, Root, Model, Span).
- Step 12: `CrefOutcome(bool Handled, string? SkipReason)`, `BoundCall` (invocation, boundMethod, receiverOffset), `CallResolution(BoundCall? Call, string? SkipReason)` (both null = silent skip),
  `CallArgumentMap` (arguments by original index, ParamsExtraIndexes, Arguments, ReceiverOffset, ParamsOrdinal, SkipReason).
- Step 13: phase H returns `Phase<bool>` (value = `wrapperMode`); phase K takes plain parameters (the result `DocumentChangeSet`, new lists, `wrapperMode`, `trialChanges`, signature texts, the findings and context), no new record.
- Step 14: `DeclarationRewrite` for phase J only (new lists, wrapperMode, old and new signature text, declared parameter list, method decl, declared symbol, DeclPath, annotations, parameters and originalParams
  that the wrapper text needs), `ApplyEditsOutcome(Result, TrialChanges, Error)`; `ApplyEditsAsync(ctx, files, findings, rewrite, ct)`.
Rule for the G family: `PlanReference` is the only method that calls `Findings.Skipped.Add` (it adds the single entry itself and returns nothing); every helper it calls returns its skip reason or a named record containing it;
helpers may write `Findings` fields other than `Skipped`. The check that extra params arguments need the params parameter's own argument (`paramsOrdinal`) belongs to the tail of `MapCallArguments`.
`ChangeSignatureAsync` becomes an orchestrator over about 15 helpers.
Left out: constructor/params editor splits, behaviour change, an interface, the `RemoveMethodParameterAsync` overlap.
Exceptions: Q11 (class about 100 lines over 1500, owner-approved). Q2 lifted the first scope's "do not touch `PlanCallSiteArguments`" (owner).

### Text-identity hazards (every extraction brief carries these)
1. `oldArgumentNames[invocation]` is written (line 1614 at HEAD) BEFORE the later skips and is read by the apply loop for skipped sites kept on a wrapper: the write stays a side effect of the planner on every path.
2. One shared `callSitePlansByPath` dictionary, created from `rootByPath.Keys` before the reference loop; its insertion order (declaring file first, then reference files in first-seen order) fixes the
   order of `result`, `trialChanges` and `DocumentChangeSet`. The wrapper block keys on `path.Equals(declPath)`, not on order; do not regroup entries by file.
3. The reference path is registered in the file set (root, document, plans) BEFORE the model-null skip; a later reference to the same path retries the model load. Do not register only after both loads succeed.
4. `TryAdd` on the plans gates `plannedCallSiteLines` and `migratedCallSites`; first plan wins for a duplicate invocation node. `migratedCallSites.Add` uses the filled plan
   (`filledPlan`) while `TryAdd` stores `filledEdit`; they differ when the plan leaves the call unchanged. Keep both as written.
5. Pass the registered `refRoot` (node identity keys the plans); the model comes from `documentByPath[refDocPath]`, not from `refDoc`.
6. `migratedCallSites` is reassigned near the end (the list instance is not stable): the orchestrator or `Findings` must allow reassignment.
7. `skippedCallSites` order feeds the first-5 message and the `[var unmigrated, ..]` method-group check; the same list instance is returned in the result and passed to the call-binding check.
8. Await order in the apply loop (wrapper insertion, `VerifyBinding`, `FormatAnnotatedSpansAsync`, write) is preserved.
9. Refusals are returns, not throws; the 3 `TargetIneligibleException` throws (parameterless method, empty parameters list, removed-parameter check) stay throws.
10. Orientation line numbers in step texts are from HEAD `37a462b6e` before the move; anchor on the quoted code, not the number.
11. `wrapperMode` is computed from `keepRequested`, `autoRequested`, `skippedCallSites.Count`, `wrapperRefusal` and `declarations.Count`; it is computed once (phase H) and carried to I, J and K.
12. Of the 15 outer `continue`s in phase G, some add a skip and some are silent (`nameof`, name-only cref, null cref symbol; and the inner-loop `continue` for a null named parameter): a helper that returns "no reason" must mean "silent skip or planned", never "add nothing but mark planned".
13. Nullable flow: `declaredSymbol` and similar are non-null only inside the one method; carry them as non-null fields of the phase records so splitting adds no new nullable warnings (`!` only at the single `p.Value!` unwrap).
    `methodDecl` is legitimately null for a primary constructor (`primaryType` set instead); keep it nullable and keep the existing `methodDecl!` at its two use sites in the apply phase.
14. The apply phase needs `filePath` and `methodName` (via `ChangeContext`); closures `PlanFor` and `RewrittenList` capture `plans`, `wrapperMode`, `declaredParameterList`, `newLists`, `memberAnnotation`.

## Test table
Engine layer, fixture `FakeWorkspaceManager.ReadWrite()` + `TestSolutionBuilder.CreateSolutionWithProject` + `TestTools.Create<ChangeSignatureEngine>`
(in-process, no heavy fixture, no out-of-process work). New file `RoslynSentinel.Tests.Engines.Basic/ChangeSignaturePhaseCharacterizationTests.cs`
(Step 7), pattern copied from `ChangeSignatureParamsTests`.
| Test | Behaviour | Asserts (structured) | Pass criterion |
| --- | --- | --- | --- |
| NonWrapper_NewParameterWithoutDefault_IsRefused | refusal for a new parameter with empty `DefaultValueExpression`, `oldSignature: auto` | `Error` not null, `Changes` empty, `SkippedCallSites` empty | green before and after every extraction step |
| SkippedSites_BeyondCap_ListsCapAndCountsRemainder | 7 method-group call sites, `oldSignature: remove` | `SkippedCallSites.Count == 7`, `Changes` empty, `Error` not null and contains the remainder `7 - cap` (cap = `ChangeSignatureEngine.MaxListedSkippedSites` from Step 8; a local `const int` before) | green before and after |
| Result_DeclaringFileIsFirstEntry | `DocumentChangeSet` insertion order | first key of `Changes` is the declaring file; call sites are in two other files | green before and after |
| CrefWithUnrewritableParameterList_IsSkippedWithReason (best effort) | cref skip | `SkippedCallSites` has one entry | dropped with a one-line note if the repro does not trigger |
| WrapperWouldBindToExistingOverload_IsRefused (best effort) | `VerifyBinding` refusal | `Error` not null, `Changes` empty | dropped with a one-line note if not reproducible |
Text is asserted only for the cap remainder, against the constant (the wording itself is under test, item 11).

Safety net (run by the dispatcher at the end of every code step, one `RunTest` at a time): in `RoslynSentinel.Tests.Engines.Basic`
`RunTest(scope: project, scopeName: "RoslynSentinel.Tests.Engines.Basic", filter: "FullyQualifiedName~ChangeSignature|FullyQualifiedName~BasicRefactoringEngineFormatCharacterization|FullyQualifiedName~RefactoringEngineTests|FullyQualifiedName~RegressionTests")`
(the vstest `|` is OR; if the tool rejects it run the four filters separately; about 200 tests plus the three extra classes, which this plan edits); `RoslynSentinel.Tests.Engines.Advanced`
with `FullyQualifiedName~ChangeSignature` (BugFixTests, 11); `RoslynSentinel.Tests.Tools.Basic` with `FullyQualifiedName~ChangeSignature` (about 50);
`RoslynSentinel.Tests.Services.Basic` with `FullyQualifiedName~EditEffectMoveSignatureEmitterTests|FullyQualifiedName~EditEffectDeleteFileEmitterTests|FullyQualifiedName~EditEffectSeedAtLoadTests` (the classes of `EditEffectSliceFourTests.cs`; there is no class named `EditEffectSliceFour`; corrected at Step 1, 16 tests). After Step 5 also `RoslynSentinel.Tests.Ratchets` with
`FullyQualifiedName~LayeringRatchetTests`. Baseline pin: Step 1 records the HEAD hash and the red list (the 2026-12-17 nightly had 9 red cref-retarget tests, another tool);
a test red at Step 1 is not this plan's failure.

## Execution rules
Run mode: Batched (an orchestrator per batch): 15 steps, all in one file after Step 5, strictly serial except the Step 6/7 pair. Direct mode would hold too much C# context in the main session.
- Dog-fooding applies: C# through `Member`, `ReplaceSnippet`, `MoveMember`, `Search`, `GetMethodSource`; `Build` (0 errors) and one `RunTest` at a time by the dispatcher; implementers never run tests.
- Every step is text-neutral except Step 7 (adds tests) and Step 5 (class and receiver types change; wire and text unchanged).
- Overlap: no plan IN PROGRESS touches `SignatureEditEngine`. Peers at design time: "Code metrics split candidates" (idle, wrote the finding) and "Roadmap layering and project splits plan" (idle); neither
  holds files here. An untracked `plan_pwm_p2_role_interface_removal.md` (another session) may touch DI registration files: re-read `EngineServiceCollectionExtensionsBasic.cs` at Step 2 and commit only this plan's files.
  Baseline is pinned by commit (Step 1), not by a HOLD message. `TODO.md` carries this plan's tool-gap entry: commit only that hunk.
- Tool routes (probed 2026-12-17, see Decision): `MoveMember` (Q10, dry runs), `ExtractMethod` only for pure blocks (Q3; gated, enable with `McpToolsetControl(reason, names: ["ExtractMethod"], enabled: true)`).
- Sizing (implementer-tiers.json: depth tier 1 = 3 files / 10 edits / 25 tool calls; sweep tier 3 = 2 operations / 25 files / 100 call sites / 3 projects / 60 tool calls):
| Step | Files | Edits | Call sites | Projects | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 0 | 0 | 0 | 0 | dispatcher (RunTest) |
| 2 | 2 | 2 | 0 | 1 | implementer |
| 3 | 2 | 4 | 0 | 2 | implementer |
| 4 | 18 | about 36 | 0 | 2 | implementer-senior (one job; shapes differ per fixture) |
| 5 | 1 call (auto-edits about 25 files) | 1 tool call + up to 5 fixups | 63 | 4 | implementer-senior |
| 6 | about 20 | about 40 | 0 | 4 | implementer-senior |
| 7 | 1 | new file | 0 | 1 | test-writer |
| 8 | 4 | about 30 | 11 spellings | 1 | implementer-senior |
| 9 | 1 | 3 | 0 | 1 | implementer-senior |
| 10 | 1 | about 8 | 0 | 1 | implementer-senior |
| 11 | 1 | about 6 | 0 | 1 | implementer-senior |
| 12 | 1 | about 8 | 0 | 1 | implementer-senior |
| 13 | 1 | about 6 | 0 | 1 | implementer-senior |
| 14 | 1 | about 5 | 0 | 1 | implementer-senior |
| 15 | 3 | 3 | 0 | 1 | dispatcher + implementer |
Steps 9-14 edit one file and are serial, so no skeleton step is needed (Q12). Each stays within a few members, so each is one senior slice.

## Steps

### Step 1 - Baseline
- Files: none.
- Depends on: none.
- Effect: text-neutral (no change).
- Change: dispatcher runs the safety net (Test table section) on HEAD, one `RunTest` at a time, and `Build`. Record in the tracker: HEAD hash, pass/fail counts per project, and the names of any already-red tests (expected: the cref-retarget tests from the nightly).
- Done when: the tracker holds the hash and the red list. A red ChangeSignature test stops the run (a finding, not this plan's bug).
- Defaults: a test red at baseline is excluded from "unchanged" comparisons by name; an unexplained red ChangeSignature test is a RESCOPE.
- Effort: S. Lane: dispatcher.
- Done: baseline at HEAD `b904ce47b` (2026-12-18), `Build` 0 errors, 75 warnings; no red tests. Safety net counts: `Tests.Engines.Basic` 303 passed (the four-filter OR form works); `Tests.Engines.Advanced` 11 passed; `Tests.Tools.Basic` 54 passed;
  `Tests.Services.Basic` 16 passed. Plan/code mismatch fixed: there is no class `EditEffectSliceFour`; `EditEffectSliceFourTests.cs` holds the classes `EditEffectMoveSignatureEmitterTests`, `EditEffectDeleteFileEmitterTests`
  and `EditEffectSeedAtLoadTests`, so the safety net filter for that project is `FullyQualifiedName~EditEffectMoveSignatureEmitterTests|FullyQualifiedName~EditEffectDeleteFileEmitterTests|FullyQualifiedName~EditEffectSeedAtLoadTests` (16 tests; the plan's filter matched 0).
  `Tests.Ratchets` `LayeringRatchetTests` is added after Step 5 and has no baseline here.

### Step 2 - Skeleton class and DI registration
- Files: `RoslynSentinel.Engines.Basic/SignatureEdit/ChangeSignatureEngine.cs` (new), `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`.
- Depends on: Step 1.
- Effect: text-neutral (a new empty class, registered).
- Change: `CreateFile` with `namespace RoslynSentinel.Engines.Basic.SignatureEdit; public class ChangeSignatureEngine` having `private readonly IWorkspaceManager _workspaceManager;` and ctor
  `ChangeSignatureEngine(IWorkspaceManager workspaceManager)` (using `RoslynSentinel.Common.WorkspaceManagement`). `Member` or `ReplaceSnippet`: add `services.AddSingleton<ChangeSignatureEngine>();` directly after
  `services.AddSingleton<SignatureEditEngine>();` (line 80 at HEAD).
- Done when: `Build` 0 errors; `Search(mode: symbol, query: ChangeSignatureEngine)` finds the class and the registration.
- Defaults: no `SentinelConfiguration` parameter (the old `_config` is never read); one summary line of XML doc at most.
- Effort: S. Lane: implementer.
- Done: 86d1cb210 (Build 0 errors, 75 warnings = baseline).

### Step 3 - Production receiver in CoreRefactoringService
- Files: `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs`, `RoslynSentinel.Tools.Basic/CoreRefactoringTools.cs`.
- Depends on: Step 2.
- Effect: text-neutral.
- Change: in `CoreRefactoringService` add `private readonly ChangeSignatureEngine _changeSignatureEngine;` and an optional ctor parameter `ChangeSignatureEngine? changeSignatureEngine = null` placed after `forwarderRetargetEngine`,
  initialised `changeSignatureEngine ?? new ChangeSignatureEngine(workspaceManager)` (mirror line 53's pattern for `_signatureEditEngine`); in `CoreRefactoringTools` add the same optional parameter and pass it through to
  `new CoreRefactoringService(...)` (line 34). Do not change the three `_signatureEditEngine.*ChangeSignature*` call sites (Step 5 rewrites them).
- Done when: `Build` 0 errors; safety net green (dispatcher). `TestTools.cs:160-161,187-189` build both by `ActivatorUtilities` and need no edit.
- Defaults: the new parameter is last and optional, so no existing call breaks.
- Effort: S. Lane: implementer.
- Done: 694aa5903 (Build 0 errors, 75 warnings = baseline; safety net green: 303 + 11 + 54 + 16, same as Step 1).

### Step 4 - Test fixtures hold a ChangeSignatureEngine
- Files: the 18 test classes (all `RoslynSentinel.Tests.Engines.Basic/`, except `BugFixTests` in `RoslynSentinel.Tests.Engines.Advanced/`):
  `ChangeSignatureConstructorWrapperTests`, `ChangeSignatureExtensionCallTests`, `ChangeSignatureLayoutTests`, `ChangeSignatureNamedArgumentTests`, `ChangeSignatureNonConstantDefaultTests`, `ChangeSignatureParamsTests`,
  `ChangeSignaturePrimaryConstructorTargetTests`, `ChangeSignaturePrimaryConstructorTests`, `ChangeSignatureReflectionConstructionTests`, `ChangeSignatureRemovedParameterUseTests`,
  `BasicRefactoringEngineFormatCharacterizationTests`, `RefactoringEngineTests` (field `_signatureEditEngine`, `Setup` creates it with `TestTools.Create<SignatureEditEngine>(_workspaceManager)`);
  `ChangeSignatureWrapperTests` (field, created with `TestEngines.SignatureEditEngine(_workspaceManager, _config)`); `RegressionTests` and `BugFixTests` (field from `provider.GetRequiredService<SignatureEditEngine>()`);
  `ChangeSignatureCallBindingTests` (static `CreateEngine`, helpers take a `SignatureEditEngine engine` parameter); `ChangeSignatureHierarchyTests` (local `var engine` in static `ChangeAsync`);
  `ChangeSignatureRenameStageTests` (inline `new SignatureEditEngine(workspace.Manager)` at two places).
- Depends on: Step 2 (the registration).
- Effect: text-neutral (fixtures gain a second engine reference; nothing is called through it yet).
- Change: per class, add a field (or, for the three odd shapes, a local or parameter in scope at the call) of type `ChangeSignatureEngine`, initialised the same way as the old receiver
  (`TestTools.Create<ChangeSignatureEngine>(_workspaceManager)`, `GetRequiredService<ChangeSignatureEngine>()`, `new ChangeSignatureEngine(<same manager expression>)`); name the field `_changeSignatureEngine`.
  Do NOT retype or remove the old receiver yet, and do not touch any call. For `ChangeSignatureCallBindingTests`, `ChangeSignatureHierarchyTests` and `ChangeSignatureRenameStageTests` do only what stays compile-green and is a clean
  in-scope reference; if none exists, report it: Step 5 resolves leftover sites with `callSiteFixups`.
- Done when: `Build` 0 errors.
- Defaults: unused-field warnings (CS0414/IDE0052) in this window are expected and cleared in Step 6; the lower-risk option on a shape question is to leave the fixture for Step 5's fixups.
- Effort: M. Lane: implementer-senior. Does not collapse into Step 5 (see the Decision entry "Tool gap logged": `unresolvedSites` stays at `refuse`).
- Done: cc8b1fb8f (Build 0 errors, 75 warnings = baseline; safety net Engines.Basic 303 and Engines.Advanced 11 green). 15 of the 18 fixtures gained `_changeSignatureEngine`; `ChangeSignatureCallBindingTests`, `ChangeSignatureHierarchyTests` and `ChangeSignatureRenameStageTests` were left unchanged (no clean in-scope reference) for Step 5's fixups.

### Step 5 - Move the cluster
- Files: `SignatureEditEngine.cs`, `ChangeSignatureEngine.cs`, `ChangeSignatureHierarchy.cs`, `RoslynSentinel.Engines.Basic/TypeFiles/BasicRefactoringEngine.cs` (doc cref at line 2079, retargeted by the tool), `CoreRefactoringService.cs`, the 18 test classes
  (auto-edited by the tool), `docs/known-services-namespace-users.txt`.
- Depends on: Steps 2, 3, 4.
- Effect: text-neutral for the wire; class and receiver types change.
- Change: `MoveMember(sourceFilePath: RoslynSentinel.Engines.Basic/SignatureEdit/SignatureEditEngine.cs, sourceClassName: SignatureEditEngine, targetClassName: ChangeSignatureEngine,
  targetFilePath: RoslynSentinel.Engines.Basic/SignatureEdit/ChangeSignatureEngine.cs, fieldMap: {"_workspaceManager": "_workspaceManager"}, memberNames: [ChangeSignatureAsync, ResolveChangeSignatureTargetAsync,
  GetChangeSignatureTargetShapeAsync, FindChangeSignatureTargetAsync, BuildSignatureNarrowingMissAsync, FindInterfaceDeclarationOfPairAsync, DescribeParameters, FindMethodOrPrimaryConstructorAsync, ClassifySlots,
  PlanCallSiteArguments, LeavesCallUnchanged, IsCommentTrivia, HasLineBreakBetweenItems, ListKeepsLayout, WithoutComments, AddCommentsWithIndent, RebuildListKeepingLayout, RequireSignatureChangeKeepsCallBindingsAsync,
  IsNameofInvocation, FindNearestCall, IsCalleeToken, BuildCrefParameterList, FindTargetTypedConstructorCallsAsync])`; run `dryRun: true` first. If unresolved sites remain (expected only for the Step 4 odd fixtures),
  re-call with `callSiteFixups` keyed as the tool's error shows (`"<full path>:<line>"`) whose value is a FULLY QUALIFIED receiver, e.g.
  `new RoslynSentinel.Engines.Basic.SignatureEdit.ChangeSignatureEngine(<the old receiver's manager expression>)`. `RefuseWhenRemovedParameterIsStillUsed` (both overloads) stays. Then add the `ChangeSignatureEngine.cs` line to
  `docs/known-services-namespace-users.txt` in the file's existing format (hand-maintained; the file uses `ToolCallHint`; `SignatureEditEngine.cs` keeps its line).
- Done when: `Build` 0 errors (whole solution, `scripts/build.ps1 -Flavor Solution` for the layering check); `GetFileOutline` of `SignatureEditEngine.cs` shows about 1170 lines; the dispatcher runs the safety net plus `LayeringRatchetTests`, all green or equal to Step 1.
- Defaults: a leftover unresolved site is fixed by a fixup, never by hand-editing 60 call sites; if the tool refuses with a different companion list, take the list from its error text (it names them) but never pass `unresolvedSites`; the real apply is unprobed, so
  on any unexpected failure undo (`UndoChange`) and report instead of patching by hand.
- Effort: M. Lane: implementer-senior (one tool call plus fixups).
- Done: 3d79cd3d2. The dry run was refused with exactly 4 `NoCandidateIntroducible` sites (`ChangeSignatureHierarchyTests.cs:27`, `ChangeSignatureCallBindingTests.cs:35`, `ChangeSignatureRenameStageTests.cs:183` and `:291`); the real apply was one `MoveMember` call with `callSiteFixups` for those 4 keys (value `new RoslynSentinel.Engines.Basic.SignatureEdit.ChangeSignatureEngine(workspace.Manager)`), `unresolvedSites` left at `refuse`.
  It moved 23 members (3 instance, 20 static) and also retargeted `ChangeSignatureHierarchy.cs` (2 lines), the doc cref in `BasicRefactoringEngine.cs`, `CoreRefactoringService.cs` and 18 test classes. `SignatureEditEngine.cs` is 1150 lines (target "about 1170"), `ChangeSignatureEngine.cs` 1394 lines.
  `docs/known-services-namespace-users.txt` is a plain path list: one line added for `ChangeSignatureEngine.cs`. Build 0 errors, 75 warnings (= baseline); safety net 303 + 11 + 54 + 16 equal to Step 1; `LayeringRatchetTests` 6 passed. `scripts/build.ps1 -Flavor Solution` was NOT run: it stops every running RoslynSentinel* process (including the live MCP server); the solution `Build` plus `LayeringRatchetTests` covered the layering check.

### Step 6 - Remove the old receivers
- Files: the 18 test classes, `CoreRefactoringService.cs`, `CoreRefactoringTools.cs`, `RoslynSentinel.Tests.Support.Basic/TestEngines.cs` (only if a factory becomes unused and is not used elsewhere).
- Depends on: Step 5.
- Effect: text-neutral.
- Change: in each test class, remove the old `_signatureEditEngine` field/initialiser (or the unused helper parameter/local) where no member of `SignatureEditEngine` is still called through it (`Search(mode: references)` per field; the
  verification found none of the 18 calls another member), and `ChangeSignatureWrapperTests._config` if it becomes unused. In `CoreRefactoringService`, remove `_signatureEditEngine` and its ctor parameter if the three call sites were its only use,
  and the matching `CoreRefactoringTools` parameter; keep them if anything else uses them. Fix the stale comment `ChangeSignatureExtensionCallTests.cs:16` ("TODO in BasicRefactoringEngine.ChangeSignatureAsync") to name `ChangeSignatureEngine`.
- Done when: `Build` 0 errors and no new CS0414/IDE0052/CS0618 warnings versus `docs/known-build-warnings.*.txt`; safety net green.
- Defaults: when unsure whether a field is still used, keep it; the unused-warning count must go down, not up.
- Effort: M. Lane: implementer-senior. Pairs with Step 7 (disjoint files; the dispatcher builds once).
- Done: 48cd00ef5. Removed `_signatureEditEngine` (and `_config` in `ChangeSignatureWrapperTests`) from 14 classes; `ChangeSignatureCallBindingTests` lost the `SignatureEditEngine engine` parameter of `ChangeAsync` and `RefusalMessageAsync` (via `ChangeSignature`) plus 30 locals and `CreateEngine`; `ChangeSignatureHierarchyTests` lost its local; `ChangeSignatureRenameStageTests` needed no edit.
  `CoreRefactoringService` and `CoreRefactoringTools` lost the `signatureEditEngine` constructor parameter (the three ChangeSignature call sites were its only use; `TestTools.cs` builds both by `ActivatorUtilities` and is unaffected). `TestEngines.cs` not edited (its `SignatureEditEngine` factories are used by about 10 other test files). Stale comment fixed. Warnings 75 = baseline (73 CS0618 in `Tests.Harness`, CS8620, CS8602; no CS0414/IDE0052 appeared and none disappeared, the removed fields were assigned-but-unused reference fields that the compiler did not flag).

### Step 7 - Characterization tests
- Files: `RoslynSentinel.Tests.Engines.Basic/ChangeSignaturePhaseCharacterizationTests.cs` (new).
- Depends on: Step 5. Pairs with Step 6.
- Effect: adds tests; production unchanged.
- Change: write the Test table's five tests (the last two best effort) against `ChangeSignatureEngine` using the `ChangeSignatureParamsTests` fixture shape. Repro inputs from the verification:
  (1) `public class Pair { public void Set(int a, int b) {} }`, request `[Existing(0), Existing(1), New("c","int","")]`, `oldSignature: auto`;
  (2) `Saver.cs` `public class Saver { public int Save(int id, string name) => id; }` plus 7 method-group references (`System.Func<int,string,int> f1 = s.Save;` ... `f7`) in another file, request `[Existing(1), Existing(0)]`, `oldSignature: remove`;
  (3) a declaring file and two caller files, assert the first `Changes` key is the declaring file;
  (4) tuple-typed new parameter on a method with `<see cref="M(int)"/>`;
  (5) `class C { public void Set(int a) {} public void Set(int a, string s) {} }`, keep mode, `[Existing(0), New("o","object","\"x\"")]`.
- Done when: the new class passes on the post-move code (dispatcher runs `FullyQualifiedName~ChangeSignaturePhaseCharacterization`); each dropped best-effort test is named in the report with the reason.
- Defaults: assert structured fields only; the remainder text is asserted via a local `const int Cap = 5` until Step 8 swaps it for the constant; a test that cannot be made green on the unchanged code is dropped, never adapted to the extracted code.
- Effort: S. Lane: test-writer.
- Done: 113fa7b19 (Engines.Basic safety net plus the new class: 307 passed = 303 + 4). Written: `NonWrapper_NewParameterWithoutDefault_IsRefused`, `SkippedSites_BeyondCap_ListsCapAndCountsRemainder` (asserts "and {7 - Cap} more." against a local `const int Cap = 5`, category `MessageTextSubject`), `Result_DeclaringFileIsFirstEntry`, `WrapperWouldBindToExistingOverload_IsRefused` (uses `signatureEntry: "Set(int)"` to avoid an ambiguous-target refusal; that the refusal comes from `VerifyBinding` rather than another path was not confirmed, only `Error` not null and `Changes` empty are asserted).
  Dropped: `CrefWithUnrewritableParameterList_IsSkippedWithReason`: a tuple-typed new parameter is a writable cref type, so the cref is rewritten, not skipped (the null return of `BuildCrefParameterList` covers only types that fail to parse or bind); the repro does not trigger.

### Step 8 - Named records and constant (enabling, text-neutral)
- Files: `ChangeSignatureEngine.cs`, `RoslynSentinel.Engines.Basic/SignatureEdit/PlanArgument.cs` (new), `ChangeSignatureWrapper.cs`, `ChangeSignaturePhaseCharacterizationTests.cs`.
- Depends on: Steps 6 and 7.
- Effect: text-neutral.
- Change: (a) hoist the local function `Refuse` (14 call sites, defined near the method start) to `private static ChangeSignatureResult Refuse(string error)`;
  (b) new `internal sealed record PlanArgument(int SrcIndex, ExpressionSyntax? Literal, string? Name)` replacing the 11 spellings (in the old file: the plans dictionary value x2, the local declarations of the two plans, `RebuildArguments`, `RebuildInitializer`,
  `PlanFor`, `PlanCallSiteArguments`' return and its local `new List<...>`, `LeavesCallUnchanged`' parameter; and `ChangeSignatureWrapper.cs:207`); the positional record keeps `p.SrcIndex/Literal/Name` and the
  `var (srcIndex, literal, name) = plan[index];` deconstruction in `LeavesCallUnchanged`;
  (c) `private sealed record ArgumentPlan(List<PlanArgument>? Plan, string? SkipReason)` as `PlanCallSiteArguments`' return and `private sealed record CallSitePlan(List<PlanArgument>? Optional, List<PlanArgument>? Filled)` as the plans dictionary value
  (written by `TryAdd(invocation, (optionalEdit, filledEdit))`, read as `.Filled` and `.Optional`);
  (d) `internal sealed record PlannedSite(string FilePath, int Line)` replacing the `(string FilePath, int Line)` tuple of `plannedCallSiteLines` and the parameter of `RequireSignatureChangeKeepsCallBindingsAsync`;
  (e) `internal const int MaxListedSkippedSites = 5;` replacing the literals `5` in the skipped-sites loop (`count >= 5`, `Count > 5`, `Count - 5`); in the characterization test replace the local `Cap` with the constant.
- Done when: `Build` 0 errors; `Search(mode: text, query: "int SrcIndex, ExpressionSyntax? Literal")` finds only the record; safety net green.
- Defaults: keep tuple element names as record property names; `ClassifySlots` and `FindMethodOrPrimaryConstructorAsync` tuples stay (out of scope).
- Effort: M. Lane: implementer-senior.
- Done: 6d91aa6d3. `Refuse` is a private static (captured nothing); `PlanArgument` in `SignatureEdit/PlanArgument.cs` replaces all tuple spellings including three `plan.Add`/`AddRange` literals in `PlanCallSiteArguments` and `ChangeSignatureWrapper.DescribeMigratedCall`; `ArgumentPlan`, `CallSitePlan` and `PlannedSite` are nested in the engine; `MaxListedSkippedSites` replaces the three literals and the characterization test uses it. `ChangeSignatureCallBindingCheck.CheckAsync` (outside the named files) still takes `(string FilePath, int Line)` tuples: the engine converts at the call (`plannedSites.Select(s => (s.FilePath, s.Line))`), same as the existing `skippedSites` conversion; retyping `CheckAsync` is a possible later cleanup. Build 0 errors, 75 warnings (= baseline); Engines.Basic 307, Engines.Advanced 11, Tools.Basic 54 green.

### Step 9 - Pure extractions
- Files: `ChangeSignatureEngine.cs`.
- Depends on: Step 8.
- Effect: text-neutral.
- Change: extract (a) the skipped-sites refusal builder (header "Nothing was changed. Could not rewrite N call site(s)" through `string.Join("; ", lines)`) as
  `private static string BuildSkippedSitesRefusal(IReadOnlyList<SkippedCallSite> skippedCallSites, string? wrapperRefusal)`; (b) the removed-parameter loop that throws `TargetIneligibleException`
  (about 8 lines after the `changedDeclarations` build) as a `private static` method (signature from the code); (c) the non-wrapper "New parameter ... has no defaultValue" guard as
  `private static ChangeSignatureResult? RefuseNewParameterWithoutDefault(...)`.
- Done when: `Build` 0 errors; safety net green; characterization tests 1 and 2 still green.
- Defaults: refusal and message text is moved verbatim; write (a) by hand (`ExtractMethod` makes it non-static and drops `string?`, Q3), `ExtractMethod` only if it saves work on (b) or (c).
- Effort: S-M. Lane: implementer-senior.
- Done: 59a09e077. New private static methods at the end of the class: `BuildSkippedSitesRefusal(IReadOnlyList<SkippedCallSite>, string?)`, `RequireRemovedParametersUnused(...)` (void, the throw stays a throw) and `RefuseNewParameterWithoutDefault(IReadOnlyList<SignatureParameterSpec>, bool)`. Hand edits, no `ExtractMethod`. Build 0 errors, 75 warnings (= baseline); Engines.Basic 307, Engines.Advanced 11, Tools.Basic 54 green.

### Step 10 - Phases A-F
- Files: `ChangeSignatureEngine.cs`.
- Depends on: Step 9.
- Effect: text-neutral.
- Change: add the private nested `Phase<T>` (Q13) and the phase records from the Current design catalog (Step 10 row). Extract, in order, as `private`/`private async` methods called from `ChangeSignatureAsync`, each returning `Phase<TheirRecord>`:
  A+B load and target resolve (solution, document, root, model; method or primary constructor, record policy, symbol; refusals for a null model, not found, null symbol), C pre-validate (static-constructor refusal, the two `TargetIneligibleException` throws,
  `existingIndexes` range check), D hierarchy and roots (`ChangeSignatureHierarchy.FindAsync`, `OntoRootsAsync` filling raw dictionaries, `changedDeclarations`, the removed-parameter call from Step 9), E default and wrapper gate (Step 9's no-default guard,
  `ChangeSignatureWrapper.Prepare` / primary-constructor `WrapperRefusal`), F defaults analysis (`AnalyzeNewDefaults`). Build the immutable `ChangeContext` once after F. The orchestrator keeps the `if (p.Refusal is { } r) return r;` lines.
- Done when: `Build` 0 errors with no new nullable warnings (hazard 13); safety net green; no new method over 120 lines (`GetFileOutline`).
- Defaults: keep the redundant `if (declaredSymbol != null)` guard (always true after the earlier refusal) for text identity or remove it and say so in the report; throws stay throws (hazard 9); the exact members of each record come from what the later phases read.
- Effort: M. Lane: implementer-senior.
- Done: b760cb387. Methods: `LoadTargetAsync` (A+B, 53 lines), `PreValidateParameters` (C, 28), `ResolveHierarchyAsync` (D, 35), `GateWrapper` (E, 48), `AnalyzeDefaults` (F, 9); records are private nested (`Phase<T>`, `TargetResolution`, `ParameterCheck`, `HierarchyContext` holding the three raw dictionaries as the same instances, `WrapperGate`, `DefaultsAnalysis`, `ChangeContext`). Deviations, all decided by the implementer: F returns `DefaultsAnalysis` directly, not `Phase<DefaultsAnalysis>`, because it has no refusal; `DefaultsAnalysis.ScopeCheckedDefaults` keeps the 7-element tuple list type `AnalyzeNewDefaults` already returns (marked `DTO-EXEMPT`, an existing tuple not touched by this plan); `ChangeContext` is built after F but nothing reads it yet (phases G-K still read re-declared plain locals; Steps 11-14 move them onto it); the redundant `if (declaredSymbol != null)` guard is kept. `ChangeSignatureAsync` 606 -> 506 lines (253-758), still over 120 until Step 14; no new method over 120. `ChangeSignatureEngine.cs` is 1536 lines. Build 0 errors, 75 warnings (= baseline, no new nullable warning); Engines.Basic 307, Engines.Advanced 11, Tools.Basic 54, Services.Basic 16, `LayeringRatchetTests` 6 green.

### Step 11 - Phase G, stage one: the reference loop as methods
- Files: `ChangeSignatureEngine.cs`.
- Depends on: Step 10.
- Effect: text-neutral.
- Change: add `FileSet`, `Findings`, `ReferenceLocation`, `ReferenceSite` (catalog, Step 11 row; `FileSet.Register` keeps the lockstep invariant and the `rootByPath.Keys` seeding order, hazard 2). Extract `FindReferenceLocationsAsync` (reference collection incl.
  `FindTargetTypedConstructorCallsAsync` and the `(path, span)` dedup, which may move before processing without changing behaviour) returning `List<ReferenceLocation>`; `LoadReferenceFileAsync` (lazy root/document/model load into the `FileSet`, returning `ReferenceSite?`,
  null = silent skip; hazards 3 and 5); the per-reference body as `PlanReference(ReferenceSite site, ChangeContext ctx, FileSet files, Findings findings)` returning nothing (it adds the single `Skipped` entry itself, per the G-family rule; the
  `oldArgumentNames` write stays inside, hazard 1); and a driver `PlanReferencesAsync(ctx, files, findings, ct)` that only loops. Build `FileSet` from `HierarchyContext`'s dictionaries (shared instances) and seed the plans there.
- Done when: `Build` 0 errors; safety net green; characterization test 3 (insertion order) green.
- Defaults: if a `continue` cannot become a return without changing which entries are added (hazards 1, 3, 4, 12), keep that path inline and report it.
- Effort: M-L. Lane: implementer-senior.
- Done: 1d427cff1. New private nested `FileSet` and `Findings` (sealed classes), `ReferenceLocation` (readonly record struct; shadows `Microsoft.CodeAnalysis.ReferenceLocation` without ambiguity) and `ReferenceSite` (sealed record); methods `PlanReferencesAsync` (13 lines), `FindReferenceLocationsAsync` (34), `LoadReferenceFileAsync` (31), `PlanReference` (234, split in Step 12). `FileSet` shares the three `HierarchyContext` dictionaries; every outer `continue` became `return`, no path kept inline. Deviations: the redundant `if (declaredSymbol != null)` guard was removed (`TargetResolution.DeclaredSymbol` is non-null, so planning always runs); `FindTargetTypedConstructorCallsAsync` keeps its tuple signature (tuple groups stay inside `FindReferenceLocationsAsync` and convert to `ReferenceLocation` at the dedup, first-seen order preserved). `ChangeSignatureAsync` 506 -> 224 lines. Build 0 errors, 75 warnings (= baseline); Engines.Basic 307, Engines.Advanced 11, Tools.Basic 54, Services.Basic 16, `LayeringRatchetTests` 6 green.

### Step 12 - Phase G, stage two: split the reference body
- Files: `ChangeSignatureEngine.cs`.
- Depends on: Step 11.
- Effect: text-neutral.
- Change: add `CrefOutcome`, `BoundCall`, `CallResolution`, `CallArgumentMap` (catalog, Step 12 row) and split `PlanReference` (which keeps the single `Skipped.Add`) into `PlanCref` (cref branch; returns `CrefOutcome`, writes `findings.CrefListsByPath` as a side effect but not `Skipped`), `ResolveBoundCall` (nameof/callee/bound-method checks, receiver offset
  and renamed-named-argument handling; returns `CallResolution`: both null = silent skip), `MapCallArguments` (the argument-mapping loop incl. the inner `break` as a returned reason, producing `CallArgumentMap`) and `PlanSiteVariants` (default-scope check, `ClassifySlots`, the two
  `PlanCallSiteArguments` calls, `LeavesCallUnchanged`, `TryAdd`, planned-site and migrated writes; hazard 4; returns `string? skipReason`).
- Done when: `Build` 0 errors; safety net green; each G-family method is at most 120 lines.
- Defaults: a split that needs a tuple or `out` parameter is not made; keep the larger method and report it.
- Effort: M. Lane: implementer-senior.
- Done: 8fef03c4a. `CrefOutcome`, `BoundCall`, `CallResolution`, `CallArgumentMap` (members `ByOriginalIndex, ParamsExtraIndexes, Arguments, ParamsOrdinal, SkipReason`; `ReceiverOffset` lives on `BoundCall`) are private sealed records. Line counts: `PlanReference` 37 (was 239; holds the only `Skipped.Add` calls), `PlanCref` 35, `ResolveBoundCall` 54, `MapCallArguments` 68, `PlanSiteVariants` 69. The "extension receiver moved or removed" skip sits at the end of `ResolveBoundCall`, after the `OldArgumentNames` write (hazard 1); the unbound-default check is in `PlanSiteVariants` after the params-extra check. No tuple or `out` needed. `ChangeSignatureEngine.cs` is 1714 lines (Q11 accepted about 1600, RESCOPE threshold 1700 applies at Step 15 - Steps 13-14 add records but remove inline code; re-measure there). Build 0 errors, 75 warnings (= baseline); Engines.Basic 307, Engines.Advanced 11, Tools.Basic 54, Services.Basic 16, `LayeringRatchetTests` 6 green.

### Step 13 - Phases H, I, K
- Files: `ChangeSignatureEngine.cs`.
- Depends on: Step 12.
- Effect: text-neutral.
- Change: extract H (`DecideOldSignature`: computes `wrapperMode` once, hazard 11; the `[var unmigrated, ..]` method-group refusal; the skipped-sites refusal using `BuildSkippedSitesRefusal`; returns `Phase<bool>`: value = `wrapperMode`, refusal = the method-group or skipped-sites result), I (`BuildNewParameterLists`
  plus the static local functions `RebuildArguments` and `RebuildInitializer` become `private static` methods), K (`RunFinalGateAsync`: placeholder check, `RequireSignatureChangeKeepsCallBindingsAsync` inside the only `try/catch (InvalidArgumentException) when (renamedBase is not null)`,
  `migratedCallSites` restore (hazard 6), reflective-site list, `ChangeSignatureResult` build). Keep the catch exactly as is.
- Done when: `Build` 0 errors; safety net green; no method over 120 lines.
- Defaults: unchanged `ChangeSignatureResult` field order and values.
- Effort: M. Lane: implementer-senior.
- Done: 42d55398d. New private methods `DecideOldSignature(ChangeContext, Findings)` returning `Phase<bool>` (22 lines), `BuildNewParameterLists` (11), `RunFinalGateAsync(context, findings, result, newLists, wrapperMode, trialChanges)` (38); `RebuildArguments` (12) and `RebuildInitializer` (6) are now private static. Hazard 6 is covered by the `Findings.Migrated` setter. The orchestrator locals `committed`, `solution`, `declarations`, `oldSignatureText`, `wrapperRefusal` and `nonConstantDefaultSlots` became unused and were removed. No new record, tuple or `out`. `ChangeSignatureAsync` 224 -> 150 lines; file 1740. Build 0 errors, 75 warnings (= baseline); Engines.Basic 307, Engines.Advanced 11, Tools.Basic 54, Services.Basic 16, `LayeringRatchetTests` 6 green.

### Step 14 - Phase J: apply per path
- Files: `ChangeSignatureEngine.cs`.
- Depends on: Step 13.
- Effect: text-neutral.
- Change: add `DeclarationRewrite` and `ApplyEditsOutcome`. `ApplyEditsAsync(ctx, files, findings, rewrite, ct)` returns `ApplyEditsOutcome` (driver loop over `PlansByPath` in dictionary order, hazard 2; the two aborting refusals - wrapper generation failure and `VerifyBinding` error - become `Error`;
  the orchestrator calls `Refuse(error)` and discards partial results); `RewritePathRoot` (synchronous: node list plus `ReplaceNodes` plus the closures `PlanFor` and `RewrittenList`, hazard 14); `InsertDeprecatedWrapperAsync` (the `wrapperMode && path.Equals(declPath)` block; hazard 8).
  The two annotations are created once outside the per-path method.
- Done when: `Build` 0 errors; safety net green; `ChangeSignatureAsync` itself is at most 120 lines and so is every method this plan created.
- Defaults: awaits keep their order; `Refuse` returns the empty `DocumentChangeSet` and a fresh skipped list, so do not pass `skippedCallSites` through it.
- Effort: M-L. Lane: implementer-senior.
- Done: 2fb788f39. New private nested records `DeclarationRewrite` and `ApplyEditsOutcome(Result, TrialChanges, Error)`; methods `ApplyEditsAsync` (35 lines), `RewritePathRoot` (38), `InsertDeprecatedWrapperAsync` (22). Deviations decided by the implementer: `InsertDeprecatedWrapperAsync` returns the existing `Phase<SyntaxNode>` (its `Refusal.Error` text becomes `ApplyEditsOutcome.Error`, then goes through `Refuse` once, text unchanged) instead of a third record; `DeclarationRewrite` has no old-signature text, `parameters` or `originalParams` members (the loop never reads the old text; the wrapper text reads `ctx.Parameters` and `ctx.Check.OriginalParams`; `DeclPath` comes from `files.DeclPath`); the intermediate state of removing the old loop did not compile, so one `ReplaceSnippet` ran with `validateOnApply: false` and the final state validated clean. `ChangeSignatureAsync` 150 -> 82 lines; file 1779. Build 0 errors, 75 warnings (= baseline); Engines.Basic 307, Engines.Advanced 11, Tools.Basic 54, Services.Basic 16, `LayeringRatchetTests` 6 green.

### Step 15 - Verify and close
- Files: `ChangeSignatureEngine.cs` (only if a size miss is fixed), `docs/current/findings/finding_class_split_candidates_from_code_metrics.md`, `docs/current/TODO.md`.
- Depends on: Steps 1-14.
- Effect: text-neutral.
- Change: (a) `GetFileOutline` on both engine files: list every method this plan created or reshaped over 120 lines, and the two file line counts (generated); (b) the full safety net, one `RunTest` at a time, compared with the Step 1 record; (c) `Build` and warning comparison with
  `docs/known-build-warnings.*.txt`; (d) `Search(mode: text, query: "TODO: implement")` over `ChangeSignatureEngine.cs` finds none; (e) update the finding's item 6 (done: ChangeSignature class and decomposition; open: constructor-parameter and params editors, and the follow-up
  split of the phase G family into `ChangeSignatureCallSitePlanner`, Q11; moved-verbatim helpers over 120 lines such as `PlanCallSiteArguments`) and this plan's Status with the commit hashes; (f) report the owner follow-up: re-export the Visual Studio code metrics and compare `ChangeSignatureAsync` CC 129.
- Done when: (a) shows no method this plan created or reshaped over 120 lines (the exempt `PlanCallSiteArguments` is reported, not failed) and `SignatureEditEngine.cs` under 1500 lines (a miss is listed as a follow-up with name and size, not forced); (b) and (c) equal the baseline. Out-of-run: the owner's CC re-export.
- Defaults: `ChangeSignatureEngine.cs` about 1600 lines is the accepted overshoot (Q11); above 1700 is reported as a RESCOPE.
- Effort: S. Lane: dispatcher.
- Done: closing commit (trailer `Closes:`). (a) `GetFileOutline`: `ChangeSignatureAsync` 82 lines (was 638); no method this plan created or reshaped is over 120 lines (largest new: `PlanSiteVariants` 69, `MapCallArguments` 68, `LoadTargetAsync` 53); only the exempt moved-verbatim `PlanCallSiteArguments` (132) is over 120 and `RebuildListKeepingLayout` (62) is under. `SignatureEditEngine.cs` 1150 lines (under 1500). `ChangeSignatureEngine.cs` 1779 lines: ABOVE the 1700 RESCOPE line (Q11 accepted about 1600). Per the step's rule this is recorded, not forced: see Risks. (b) the full safety net after Step 14 equals the Step 1 record plus Step 7's 4 tests: Engines.Basic 307, Engines.Advanced 11, Tools.Basic 54, Services.Basic 16, `LayeringRatchetTests` 6, all green. (c) solution `Build` 0 errors, 75 warnings = baseline (`scripts/build.ps1 -Flavor Solution` not run, it stops the MCP server). (d) `Search(text, "TODO: implement")` over `ChangeSignatureEngine.cs`: 0 matches. (e) the finding's item 6 and Status updated. (f) owner follow-up, out of run: re-export the Visual Studio code metrics and compare `ChangeSignatureAsync` CC 129 (expected far lower, the method is now an 82-line orchestrator).

## Out of scope
Constructor-parameter and params editor classes; behaviour, wire, text or golden changes; the `RemoveMethodParameterAsync` overlap TODO; the existing tuples in `ClassifySlots` and `FindMethodOrPrimaryConstructorAsync`; defensive null-guard tests; the follow-up
`ChangeSignatureCallSitePlanner` split (Q11); the stale historical mentions in other docs (dated notes); an interface.

## Risks and open decisions
- No open owner questions. Hypotheses: the two best-effort test repros (cref skip, `VerifyBinding` refusal) are unrun; Step 7 drops them if they do not trigger. The real `MoveMember` apply is unprobed (dry runs only).
- The three odd fixtures (`ChangeSignatureCallBindingTests`, `ChangeSignatureHierarchyTests`, `ChangeSignatureRenameStageTests`) may need `callSiteFixups` in Step 5; Steps 4 and 6 do not shrink or disappear (see the Decision entry "Tool gap logged", ruling 2026-12-18).
- `docs/generated/todo_markers.md:203` lists the TODO at `SignatureEditEngine.cs#L1299` (already off by 11); regenerated by the doc-freshness script, not hand-edited.
- Peer risk: `EngineServiceCollectionExtensionsBasic.cs` may be edited by another session's DI plan; Step 2 re-reads it first.
- **Deferred decision (2026-12-18, Step 15 RESCOPE rule):** `ChangeSignatureEngine.cs` ended at 1779 lines, 179 over the Q11 estimate of about 1600 and 79 over the 1700 RESCOPE line (it was 1394 right after the move; the phase extraction added method signatures and about 20 nested records). Not forced here (scope not extended). Recommendation: do the Q11 follow-up, moving the phase G family (`PlanReferencesAsync` ... `PlanSiteVariants`, `ClassifySlots`, `PlanCallSiteArguments` and the layout/cref helpers they use) with `FileSet`, `Findings`, `ReferenceLocation`, `ReferenceSite`, `CrefOutcome`, `BoundCall`, `CallResolution`, `CallArgumentMap`, `PlanArgument` into a sibling `ChangeSignatureCallSitePlanner`; recorded in the finding's item 6.
- Step 10 and Step 11 design the phase records from the code at run time (the catalog fixes the names and constraints, not every member); the senior implementer reports a record that needs a tuple or `out` instead of making one.

# Plan: RetargetForwarderCallers never rewrites a call to a field planned for a different holder

**Status:** IMPLEMENTED 2026-12-20. d4ea7a69e (Steps 1-3), 59ff526ce (Step 4). A site whose receiver is not the planned old holder gets no edit and a `HolderNotSupported` refusal.

This plan is a prerequisite of the parked
[extension](../../proposals/closed/proposal_retarget_forwarder_callers_extension.md), which tool boundary plan 4 and roadmap
Phase 5.2b need (see [plan_tool_boundary_design.md](../plan_tool_boundary_design.md)); it is not a step of either, so
it has no `Part of` line and no parent Progress row.

## Problem
`ForwarderSiteRetargeter.FindPlan` matches an introduction plan by (holder type, service type) only. A call
through one old-class receiver of a type is rewritten to the field introduced for another old-class receiver of
the same type, with no error, and the site appears in `retargeted`. Source:
[blocking_error_retargetforwardercallers_rewrites_call_to_another_holders_field.md](../../blockers/closed/blocking_error_retargetforwardercallers_rewrites_call_to_another_holders_field.md)
(traced to source and re-verified at HEAD on 2026-12-20; not reproduced by a run: the first action of Step 1 is
to run the new tests on the unfixed tree).

Exposure is wider than the blocker says (verified by reading source, 2026-12-20):
- `MoveMember(unresolvedSites: introduceThenForward)`, a default Basic tool, runs this retarget phase applied
  with `deriveInitializers: true` and `removeForwarders: true`; its dry run does not preview that phase, so the
  blocker's workaround (dry run, reject sites in both lists) cannot be used there.
- `this._b.Foo()`: the introducer skips a receiver that is not a plain identifier without a refusal row, while the
  retargeter accepts `this.` receivers, so that variant is rewritten with no `unresolved` row at all.

## Original intent
Confirmed by the owner 2026-12-20 (Q1).
- **Goal:** `RetargetForwarderCallers` makes no silent wrong write: a site whose receiver is not the old
  holder the introducer planned a field for gets no edit.
- **Hard requirements:**
  - Such a site is absent from `retargeted` and present in `unresolved` with a reason.
  - A regression test has two holders of the old class, one plannable and one not, and asserts the second
    holder's call text is unchanged and absent from `retargeted`.
  - A caller's `callSiteFixups` entry for such a site is honoured (the plan no longer preempts it).
- **Aims:** one change covers the `this._b.Foo()` variant (no refusal row today) and the
  `MoveMember(unresolvedSites: introduceThenForward)` route, which reaches the same code on a default tool.
- **Non-goals:** supporting a second plannable holder field; local, parameter or factory-call holders;
  argument mapping and path scopes (all the parked extension); the tool-tests-to-services migration.
- **Why:** the result compiles and `removeForwarders` plus holder-field cleanup delete the evidence, so tests
  can pass against the wrong workspace.
- **Target state:** bulk, verified retargeting of tool callers onto services (tool boundary plan 4). This plan
  is not interim; it removes a defect.

## Decision
- 2026-12-20 Q1: the Original intent section is confirmed as written, by the owner.
- 2026-12-20 Q2: the parked extension is wanted. It is designed in its own plan-design session after this
  fix lands, and that session starts with the read-only Former Step 7 measuring dry run as the go/no-go
  gate. Why: the owner's priority is finishing the layering and roadmap 5.2b has no other bulk route. This
  plan only keeps the extension possible: the plan records the old holder as a symbol, which later widens
  from a field to a local.
- 2026-12-20 D1 (decided by the session, reported): a plan matches a site only when the site's receiver binds
  to the plan's old holder field, so `IntroductionPlan` gains `IFieldSymbol OldField`. The match is: the receiver
  is a plain identifier or `this.Name`, `model.GetSymbolInfo` gives an `IFieldSymbol` whose `Name` equals
  `OldField.Name` and whose `ContainingType` is `SameType` as `OldField.ContainingType` (the idiom the introducer
  already uses at its second-field check). Why: the old receiver is the only fact `FindPlan` lacks; both phases
  read the same solution. Any other receiver (local, parameter, property, `other._a`, a chain) matches no plan.
  Accepted behaviour change (owner-visible, no test, low likelihood): in the zero-candidate branch, a property or
  chain receiver (`Fixture.Engine`) or `other._a` that the old code rewrote by holder alone is now refused when a
  plan exists for that holder. Simplest alternative considered: store only the old field's name (`string
  OldFieldName`, the holder type is already on the plan); the symbol is kept because the introducer already has it
  bound and the extension widens it to locals. `SameType` is the retargeter's own existing private helper.
- 2026-12-20 D2 (decided, reported): a site that matches no plan falls through to the fixups, then refuses. When
  a plan exists for the (holder, service type) the refusal is `HolderNotSupported` with
  `RelatedNames = [plan.OldField.Name]`; with no plan the reason is unchanged. No new `RetargetRefusalReason`, no
  wire shape change; the block reason is the typed pair (reason, `RelatedNames`), and the one-call retry is a
  `callSiteFixups` entry `<file>:<line>` that fills the site (T5). `RelatedNames` gets a third meaning, so Step 3
  updates the `UnresolvedSite` doc comment, its single definition. Why: `MergeUnresolved` keeps the
  retargeter row and replaces a `NoCandidateIntroducible` row by the introducer's, so this adds no new reason and
  fixes the `this._b` variant. The fixup runs before the refusal, so the fixup preemption is gone.
- 2026-12-20 D3 (decided, reported): the single-candidate branch (exactly one member of the service type in scope)
  stays receiver-agnostic, as the closed design and its pinned tests intend. Step 3 leaves a `// TODO:` on it and
  Step 4 an INBOX line. Why: it needs a second old holder plus an existing service member in the same type, which
  no caller has hit; the cheapest safe action is to state it.
- 2026-12-20 D4 (decided, reported): regression tests are engine-layer tests in `Tests.Engines.Basic` on
  `InMemoryWorkspace`; no tool-level test (the tool only passes arguments). The `MoveMember(introduceThenForward)`
  route shares this code; Step 3 runs the existing tool-level tests that reach it, without a new one.
- 2026-12-20 D5 (decided, reported): a second plannable old field per holder stays refused as today
  (`HolderNotSupported`); lifting it belongs to the extension.

- 2026-12-20 Readiness (plan-design): independent review clean at 24b3e9022 (two rounds; round 1 had 4 MECH and
  5 JUDGE findings, all fixed; round 2 had 3 small findings, fixed; anchors 23 of 23 MATCH).
- 2026-12-20 Final direction check: no change of direction from Original intent. Related growth listed, not
  asked: `HolderNotSupported` rows from this path gain `RelatedNames`; the `this._old2.M()` variant and the
  `MoveMember(introduceThenForward)` route are covered by the same fix.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Engines.Basic/ForwarderSiteRetargeter.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/TestRefactor/FixtureFieldIntroducer.cs` | exists |
| path | `RoslynSentinel.Tests.Engines.Basic/ForwarderIntroduceTests.cs` | exists |
| path | `RoslynSentinel.Tests.Engines.Basic/ForwarderDeriveInitializerTests.cs` | exists |
| path | `docs/current/blockers/closed/blocking_error_retargetforwardercallers_rewrites_call_to_another_holders_field.md` | exists |
| path | `docs/current/proposals/closed/proposal_retarget_forwarder_callers_extension.md` | exists |
| type | `RoslynSentinel.Engines.Basic.IntroductionPlan` | exists; public |
| type | `RoslynSentinel.Engines.Basic.TestRefactor.FixtureFieldIntroducer` | exists; public |
| type | `RoslynSentinel.Engines.Basic.RetargetRefusalReason` | exists; public |
| snippet | `RoslynSentinel.Engines.Basic/ForwarderSiteRetargeter.cs`: `public sealed record IntroductionPlan(INamedTypeSymbol HolderType, INamedTypeSymbol NewEngineType, string FieldName);` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/ForwarderSiteRetargeter.cs`: `var plan = FindPlan(model, name, forwarder, plannedIntroductions, cancellationToken);` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/ForwarderSiteRetargeter.cs`: `return plannedIntroductions.FirstInOrderOrDefault(p => SameType(p.HolderType, holder) && SameType(p.NewEngineType, forwarder.TargetType));` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/ForwarderSiteRetargeter.cs`: `if (candidates is [var onlyCandidate])` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/TestRefactor/FixtureFieldIntroducer.cs`: `plans.Add(new IntroductionPlan(holder, forwarder.TargetType, fieldName));` | 1 match |
| snippet | `RoslynSentinel.Tests.Engines.Basic/ForwarderIntroduceTests.cs`: `public async Task OldFieldKept_WhenARefusedSiteStillUsesIt()` | 1 match |
| snippet | `RoslynSentinel.Tests.Engines.Basic/ForwarderIntroduceTests.cs`: `Task<ForwarderRetargetResult> RetargetAsync(InMemoryWorkspace workspace, IReadOnlyDictionary<string, string>? templates)` | 1 match |
| snippet | `RoslynSentinel.Tests.Engines.Basic/ForwarderDeriveInitializerTests.cs`: `Task<ForwarderRetargetResult> DeriveAsync(InMemoryWorkspace workspace, IReadOnlyDictionary<string, string>? templates)` | 1 match |
| path | `RoslynSentinel.Engines.Basic/ForwarderRetargetResult.cs` | exists |
| slice | Step 1: 1 file, 11 edits | within tier D1 |
| slice | Step 2: 1 file, 3 edits | within tier D1 |
| slice | Step 3: 3 files, 9 edits | within tier D1 |
| number | `(Get-Content RoslynSentinel.Engines.Basic/ForwarderSiteRetargeter.cs).Count` | <= 1500 |
| number | `(Get-Content RoslynSentinel.Engines.Basic/TestRefactor/FixtureFieldIntroducer.cs).Count` | <= 1500 |

## Execution rules
Run mode: Direct. Four small steps on disjoint files, no baseline-dependent step, and the only supervision
needed (run the new tests red, then green) is a plain `RunTest` by the dispatcher.

- **Commit boundary:** Steps 1, 2 and 3 land in ONE commit, after Step 3 is green, so the baseline of 0
  failing tests holds at every commit. Step 4 is a second commit. Trailer `Plan: plan_retarget_forwarder_callers_holder_identity_fix`.
- **Red first:** after Steps 1 and 2 the dispatcher runs the tests on the unfixed tree and records which fail
  (Step 1 "Done when"). That run is the reproduction of the defect.
- **Tools:** edits through `Member` / `ReplaceSnippet` (Tools.Basic default set); `Build`, `RunTest`. No bulk
  operation, `MoveMember`, `MoveType` or script route is used, so no probe row applies.
- **Overlap (checked with `Git(diff)` 2026-12-20):**
  - `ForwarderSiteRetargeter.cs`: one uncommitted `// TODO:` line at the top of `FindPlan`, from the session that
    wrote the blocker (owner not identified). Step 3 replaces that method's comment, so no change of that session
    remains in the file. Tell the owner of the blocker session in the report.
  - `TODO.md`: the dirty hunk is that session's edit of the PARKED `TOOL-GAP` line, the very line Step 4 rewrites.
  - `INBOX.md`: the dirty hunk is another session's line (the `MoveFile addInternalsVisibleTo` note).
  - `plan_tool_boundary_design.md`: one unrelated dirty line; not touched here.
  - Step 4 never waits: it edits `TODO.md` and `INBOX.md` and stages only its own hunks (`Git(stage, hunkIds ...)`);
    for the PARKED line, whose dirt it overwrites, it asks the owner of that edit via `OWNS`/`COMMIT`
    (`peer-coordination` skill) and otherwise commits the line with the other session named in the report.
    No A/B or baseline-dependent step exists.
- **Acceptance:** the implementer's acceptance (tier limit 1) is `Build` 0 errors. The dispatcher runs every
  `RunTest` listed in a step, one at a time, and the red runs of Steps 1 and 2.
- **Sizing table** (tier limits from `.claude/implementer-tiers.json`, depth tier 1: 3 files, 15 edits, 1 acceptance, 35 tool calls):

| Step | Files | Edits | Call sites | Projects | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 1 | 11 | 0 | 1 | `test-writer` |
| 2 | 1 | 3 | 0 | 1 | `test-writer` |
| 3 | 3 | 9 | 1 (`IntroductionPlan` constructor) | 1 | `implementer` |
| 4 | 4 docs | 8 | 0 | 0 | main session (Markdown, direct) |

- Tool authoring rules (Step 3 changes a refusal): no raw exceptions; the refusal carries facts only
  (`HolderNotSupported` plus the planned old field's name in `RelatedNames`), no policy text.

## Steps

### Step 1 - Regression tests in `ForwarderIntroduceTests` (red first)
- Files: `RoslynSentinel.Tests.Engines.Basic/ForwarderIntroduceTests.cs`
- Depends on: none. Pairs with: Step 2 (disjoint file).
- Effect: text-neutral (tests only); expected red on the unfixed tree.
- Change: add four caller consts, one private `LineOf` helper and five tests, copying the shape of
  `OldFieldKept_WhenARefusedSiteStillUsesIt` (`InMemoryWorkspace.Create((ShapesFileName, Program(<caller>)))`,
  `RetargetAsync(workspace, Templates())`, `ChangedTextOf`). Build each const on the `SetupCaller` shape (class
  `Caller`, non-readonly field `_old` assigned in `Setup()` with `_old = new Old(1, 2);`) minus its `N` call, so
  call ONLY `M` (never `N`: `EngineTypes` has two forwarders and `Templates()` covers both, so an `N` call
  creates a second plan and changes every count below). In `EngineTypes` the names `_a` and `_b` belong to `Old`;
  the caller's fields are `_old` and `_old2`. Add an optional third parameter
  `Dictionary<string, string>? callSiteFixups = null` to the private `RetargetAsync` helper, passed to the engine
  call (the engine already takes it; see `ForwarderRetargetSiteTests.RetargetOldAsync`). `LineOf(string text,
  string snippet)` returns the 1-based line of the first line containing the snippet in `Program(<caller>)`.

| # | Test | Caller shape (field `_old` assigned once in `Setup()`, called first as `_old.M(1);`) | Asserts |
| --- | --- | --- | --- |
| T1 | `SecondHolderViaLocal_IsNotRewrittenToPlannedField` | `Run()` also has `var other = new Old(3, 4); other.M(2);` | the text `other.M(2);` is still in `ChangedTextOf`; `Retargeted.Count == 1` and no row has old text `other`; `Unresolved` has one row for it, `HolderNotSupported`, `RelatedNames` = `["_old"]` |
| T2 | `SecondOldField_IsNotRewrittenToFirstFieldsEngine` | the blocker shape: second field `_old2` assigned once in `Setup()` (`_old2 = new Old(3, 4);`); `Run()` calls `_old.M(1); _old2.M(2);` in that order | `_old2.M(2);` unchanged; `Retargeted.Count == 1`; `Unresolved` has `HolderNotSupported` for that site, `RelatedNames` = `["_old"]`; `RemovedHolderFields` contains no `_old2` |
| T3 | `ThisQualifiedOtherHolder_IsNotRewritten` | as T2 but the second call is `this._old2.M(2);` | `this._old2.M(2);` unchanged and absent from `Retargeted`; one `Unresolved` row for it, `HolderNotSupported`, `RelatedNames` = `["_old"]` |
| T4 | `ThisQualifiedPlannedHolder_IsRewritten` | `Run()` calls `_old.M(1); this._old.M(2);` | both calls rewritten to the introduced field (`Retargeted.Count == 2`); `Unresolved` empty. Guard against over-refusing; green before and after the fix |
| T5 | `Fixup_FillsSite_WhenPlanBelongsToAnotherHolder` | as T1, with `callSiteFixups` `{ [workspace.PathOf(ShapesFileName) + ":" + LineOf(Program(<the T1 const>), "other.M(2)")] = "_fixup" }` | the text `_fixup.M(2);` is present; `Retargeted.Count == 2`; `Unresolved` empty |

Layer: engine. Fixture: `InMemoryWorkspace` (`FakeWorkspaceManager` over an AdhocWorkspace); no process. Pass
criterion: the asserts in the row. T2 depends on `_old` being planned first (its call is first in source order);
if the engine plans `_old2` instead, swap the declaration and call order and report it.

- Done when: `Build` 0 errors, and the dispatcher's red run: `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Engines.Basic, filter: FullyQualifiedName~ForwarderIntroduceTests)`
  fails T1, T2, T3 and T5 and passes T4 and every pre-existing test. Record the result in the tracker. If T1, T2,
  T3 or T5 passes on the unfixed tree, the shape does not trigger the defect: fix the test shape (the defect is
  real per the source trace), never weaken the assert; T4 failing means T4 is wrongly written.
- Defaults: the forwarder method name, the `Old`/`Target` types and the template come from the file's existing
  `EngineTypes` and `Templates()`; do not change `EngineTypes`. A shape that cannot be built with them is a
  RESCOPE, not an extra change. Never assert on message text; assert on `Reason`, `RelatedNames`, counts and document text.
- Effort: S
- Done: d4ea7a69e

### Step 2 - Regression test in `ForwarderDeriveInitializerTests` (red first)
- Files: `RoslynSentinel.Tests.Engines.Basic/ForwarderDeriveInitializerTests.cs`
- Depends on: none. Pairs with: Step 1.
- Effect: text-neutral; expected red on the unfixed tree.
- Change: add `SecondHolder_WithDeriveInitializers_IsNotRewritten` (T6) and one caller const: copy `SetUpCaller`
  (field `_old` derived from `provider.GetRequiredService<Old>()`) and add to `Run()`
  `var other = new Old(new Ws()); other.M(2);`. Run it through `DeriveAsync`. Asserts as T1: the text `other.M(2);`
  is unchanged, `Retargeted.Count == 1` with no row whose old text is `other`, one `Unresolved` row for it,
  `HolderNotSupported`, `RelatedNames` = `["_old"]`. Engine layer, `InMemoryWorkspace`, no process.
- Done when: `Build` 0 errors; the red run
  `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Engines.Basic, filter: FullyQualifiedName~ForwarderDeriveInitializerTests)`
  fails T6 and passes every pre-existing test.
- Defaults: as Step 1.
- Effort: S
- Done: d4ea7a69e

### Step 3 - Match plans by old receiver
- Files: `RoslynSentinel.Engines.Basic/ForwarderSiteRetargeter.cs`, `RoslynSentinel.Engines.Basic/TestRefactor/FixtureFieldIntroducer.cs`, `RoslynSentinel.Engines.Basic/ForwarderRetargetResult.cs` (doc comment only)
- Depends on: Steps 1 and 2 (red evidence recorded).
- Effect: behaviour-changing, no wire shape change: a site whose receiver is not the planned old field is no
  longer edited and is refused `HolderNotSupported` (`RelatedNames` = the planned old field's name); a
  caller fixup is no longer preempted. Property and chain receivers and `other._a` are refused when a plan
  exists (D1). `this.<plannedField>` receivers behave as before (rewritten; T4 guards it). `HolderNotSupported`
  rows from this path gain `RelatedNames`.
- Change:
  1. `IntroductionPlan` (record in `ForwarderSiteRetargeter.cs`) gains a fourth positional member
     `IFieldSymbol OldField`. `FixtureFieldIntroducer.PlanAsync` passes the already-bound `oldField`:
     `plans.Add(new IntroductionPlan(holder, forwarder.TargetType, fieldName, oldField));` (the only construction site).
  2. In `ForwarderSiteRetargeter`: `FindPlan` is unchanged (plan for (holder, service type)). Add a private
     `static bool ReceiverIsPlannedOldField(SemanticModel model, ExpressionSyntax receiver, IntroductionPlan plan, CancellationToken cancellationToken)`:
     syntactically the receiver must be an `IdentifierNameSyntax` or a `SimpleMemberAccessExpression` whose
     expression is `ThisExpressionSyntax`; then `model.GetSymbolInfo(receiver).Symbol` is an `IFieldSymbol` with
     `Name == plan.OldField.Name` and `SameType(ContainingType, plan.OldField.ContainingType)` (D1).
     `ResolveInstanceReceiver` (zero-candidate branch): `var plan = FindPlan(...)`; if `plan` is not null and
     the receiver matches, return `plan.FieldName` as today; if `plan` is not null and it does not match, keep it
     in a local, continue to the fixup lookup unchanged, and when no fixup fills the site set
     `refusal = HolderNotSupported` and `relatedNames = [plan.OldField.Name]`. No plan: refusal unchanged
     (`NoCandidateIntroducible`; `Ambiguous` for two or more candidates).
  3. Delete the uncommitted `// TODO:` line at the top of `FindPlan`; update the `// NOTE:` at the introducer's
     second-field refusal to say plans are matched by old field. In `ForwarderRetargetResult.cs` extend the
     `UnresolvedSite` doc comment: `RelatedNames` is also the planned old field's name for `HolderNotSupported`
     rows from the retargeter. Add on the `if (candidates is [var onlyCandidate])` branch: `// TODO: uses the lone candidate without comparing it to the old receiver; with two old holders and one service member in the type a call is rewritten to the wrong one (plan_retarget_forwarder_callers_holder_identity_fix.md, D3).`
- Done when: `Build` 0 errors with warnings compared against `docs/known-build-warnings.*.txt`; then, one at a time:
  `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Engines.Basic, filter: FullyQualifiedName~ForwarderIntroduceTests|FullyQualifiedName~ForwarderDeriveInitializerTests|FullyQualifiedName~ForwarderRetargetSiteTests|FullyQualifiedName~ForwarderRetargetEngineTests|FullyQualifiedName~ForwarderCleanupTests|FullyQualifiedName~ForwarderDetectionTests)`
  all green (T1-T6 pass, the pinned single-candidate tests `InstanceForwarder_ReceiverRetargeted_ArgsAndNameUnchanged` and `Fixup_DoesNotOverwriteResolvedSite` unchanged);
  `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Tools.Basic, filter: FullyQualifiedName~RetargetForwarderCallersToolTests|FullyQualifiedName~MoveMemberUnresolvedSitesTests|FullyQualifiedName~MoveMemberToolCollateralRefusalTests)` green;
  `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Server, filter: FullyQualifiedName~MoveSignatureHintRenderingTests)` green.
  The existing `NoCandidate_NoTemplates_SiteReportedAndUntouched` covers "no plan: reason unchanged".
  Then Steps 1-3 are committed together.
- Defaults: ties go to refusing. A receiver kind D1 does not list matches no plan. If `SameType(ContainingType)` plus
  name fails to match in T2 or T4, compare with `SymbolEqualityComparer.Default` on `OriginalDefinition`; any
  other unspecified behaviour is a RESCOPE. Do not add a `RetargetRefusalReason` value or change the hint renderer.
  No tool description, parameter or golden change (no schema budget delta).
- Effort: S
- Done: d4ea7a69e

### Step 4 - Documents
- Files: the blocker (`docs/current/blockers/closed/blocking_error_retargetforwardercallers_rewrites_call_to_another_holders_field.md`), `docs/current/proposals/closed/proposal_retarget_forwarder_callers_extension.md`, `docs/current/TODO.md`, `docs/current/INBOX.md`
- Depends on: Step 3 (the commit hash).
- Effect: text-neutral.
- Change:
  - Blocker: Status `RESOLVED <date> by <hash>`; correct the exposure text (the `introduceThenForward` route, the
    `this._b` variant) and drop the workaround; then move it per `reference_blocker_workflow.md` and repair the
    links to it from the proposal, this plan and `TODO.md`.
  - Proposal: Status `WANTED <date>. Design next in its own plan-design session; starts with Former Step 7.`
    Remove the "Prerequisite: fix the shipped defect" wording in favour of "fixed in <hash>"; update its Open
    question about the holder-confusion defect.
  - `TODO.md`: in the PARKED `TOOL-GAP` line, drop "fix its silent wrong rewrite first"; add one `[DS]` line
    "design the RetargetForwarderCallers extension (plan-design) starting from the proposal; effort DS".
  - `INBOX.md` (append only, format in its header): the single-candidate gap (D3) with its code `// TODO:`
    location; and `HolderNotSupported` / `InitializerNotDerivable` rows from `PlanAsync` carry no `RelatedNames`
    or one-call retry (the retarget fix names the planned field only for the rows it produces).
- Done when: the four files carry the edits; `Git(status)` shows only this session's files staged for the second commit.
- Defaults: never stage another session's lines. `INBOX.md`: the other session's dirty line is adjacent to the
  append, so stage by `Git(stage, lineRange ...)`, not `hunkIds`. `TODO.md`: stage the plan's own `[READY]` and
  `[DS]` lines by `hunkIds`/`lineRange`; the dirty PARKED line is rewritten by this step and is staged whole (its
  earlier author is named in the report). The plan's `[READY]` line in `TODO.md` is closed by the
  implement-plan close step. Do not wait for any session.
- Effort: S
- Done: 59ff526ce

## Out of scope
The parked extension (wanted, own plan), a second plannable holder field per type (D5), the single-candidate
branch (D3, a `// TODO:`), local, parameter and factory-call holders, `HolderNotSupported` rows without a retry
elsewhere (INBOX), the tool-tests-to-services migration.

## Risks and open decisions
- Not reproduced by a run until Step 1's red run; if a Step 1 shape stays green on the unfixed tree, the defect
  analysis needs a second look before Step 3.
- `SameType` falls back to a display-string comparison; a generic holder type is unverified. Step 3 names the
  fallback comparison; a failure there is a RESCOPE.
- Overlap: see Execution rules (dirty `TODO.md` and `INBOX.md` hunks, another session's `// TODO:` line).
- T2 depends on the engine planning the first-called old field; Step 1 says what to do if it does not.

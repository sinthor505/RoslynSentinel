# `RetargetForwarderCallers` rewrites a call on one holder to the field introduced for another

**Status:** RESOLVED 2026-12-20 by d4ea7a69e (`IntroductionPlan.OldField`; a site whose receiver is not the planned
old field gets no edit and a `HolderNotSupported` row with the planned field in `RelatedNames`; regression tests
T1-T6 were red on the unfixed tree and are green). Plan:
[plan_retarget_forwarder_callers_holder_identity_fix.md](../../plans/closed/plan_retarget_forwarder_callers_holder_identity_fix.md). Found by the readiness review of
[plan_tool_tests_to_services.md](../../plans/plan_tool_tests_to_services.md).

## What was being attempted
Planning to extend `RetargetForwarderCallers` (Engines.Basic) so tool tests can be moved onto services
(formerly plan 4, Steps 7-13; parked in
[proposal_retarget_forwarder_callers_extension.md](../../proposals/closed/proposal_retarget_forwarder_callers_extension.md)).
The defect is in the tool as it ships today, independent of that extension.

Trigger (all of):
- `introduceInitializers` or `deriveInitializers` is set;
- a type `H` calls an instance forwarder of the old class through two or more receivers of the old
  class, and at least one is a field of `H` that the introducer can plan for target type `T`;
- another such call goes through a receiver the introducer did not plan (second field, local,
  parameter, property, or a field whose initializer is custom or not derivable);
- no member of type `T` is in scope at that call.

Example shape:

```csharp
class Fixture
{
    OldTools _a;   // = new OldTools(workspaceA)  -> plannable, becomes field _engine
    OldTools _b;   // = new OldTools(workspaceB)  -> refused: second field
    void Test() { _a.Foo(); _b.Foo(); }
}
// Result: _engine.Foo(); _engine.Foo();   (the second call now runs against workspaceA)
```

## The exact symptom
No error. The rewrite compiles. The site is listed in `retargeted`, and, when the introducer refused it,
also in `unresolved` (`HolderNotSupported` or `InitializerNotDerivable`).

## Source trace
All in `RoslynSentinel.Engines.Basic/`.

1. `TestRefactor/FixtureFieldIntroducer.cs`, `PlanAsync`: keys plans by (holder type, target type).
   A second old field is refused with a `// NOTE:` saying the retarget step resolves by
   `(HolderType, NewEngineType)` only. A refusal adds an `unresolved` row and nothing else.
2. `ForwarderSiteRetargeter.cs`, `ResolveInstanceReceiver`: when no receiver of type `T` is in scope,
   calls `FindPlan` and returns `plan.FieldName`. `memberAccess.Expression` (the old receiver) is never
   inspected.
3. Same file, `FindPlan`: matches `HolderType` and `NewEngineType` only. `IntroductionPlan` carries no
   old-holder symbol, so it cannot do better.
4. `ForwarderRetargetEngine.cs`, `RetargetAsync`: site edits are dropped only when they overlap an
   introducer edit. `MergeUnresolved` adds the refusal row but does not remove the edit or the
   `retargeted` row.
5. `CopyAndObsolete/ForwarderCleanup.cs`, `RemoveOldHolderFieldsAsync`: once every call through `_b`
   is rewritten, `_b` has only assignments left, so the field and its `new OldTools(workspaceB)` are
   deleted. The evidence of the wrong rewrite goes with them.

Also from item 2: `FindPlan` returns before `callSiteFixups` is consulted, so a caller's fixup for such
a site is silently overridden by another holder's plan.

## What is and is not confirmed
- Confirmed by reading the source: items 1-5 and the fixup preemption.
- Not confirmed: no test or live run reproduces it. No test was found that asserts the document text
  for a second-holder site (`HolderNotSupported` has 4 matches in `Tests.Engines.Basic`, not opened).
- Related, suspected: with exactly one member of type `T` already in scope, the same method rewrites to
  it without looking at the old receiver either. The closed design
  [plan_retarget_forwarder_callers_tool.md](../../plans/closed/plan_retarget_forwarder_callers_tool.md)
  intends this; whether it should, when old holders differ, is a question for the design session.

## Why this matters
A silent wrong write: the result compiles, `removeForwarders` and the holder-field cleanup make it look
finished, and tests can keep passing against the wrong workspace. Exposure was wider than first written (found
while designing the fix): `MoveMember(unresolvedSites: introduceThenForward)`, a default Basic tool, runs the same
retarget phase applied and its dry run does not preview it; and `this._b.Foo()` produced no `unresolved` row at
all, because the introducer skips a non-identifier receiver while the retargeter accepted `this.` receivers.
Fixed by d4ea7a69e; the single-candidate branch (exactly one member of the service type in scope) still does not
compare the old receiver, by design of the closed plan, and carries a `// TODO:` (INBOX line).

## Suggested direction (implemented in d4ea7a69e)
- Put the old holder symbol on `IntroductionPlan` and have `FindPlan` match the call's receiver symbol
  against it (field, and locals if they become plannable). A site the introducer refused must produce no
  edit.
- Regression test: two holders where one is plannable, asserting the second call's text is unchanged and
  absent from `retargeted`.

## Other gaps found for the planned extension (not defects in today's tool)
Inputs for the same design session, from the plan 4 review. Only the defect above was re-verified.
- Templates are pasted without usings; some test projects and `Tools.Advanced` lack the `Support` global
  using, and Advanced services also need `TestServicesAdvanced`. Fully qualify, per flavor.
- `{arg1}` is not always a workspace manager, and `new WholeFileWriteTools(manager, new BuildTools(manager))`
  would be refused as a custom argument. The rule needs to be per factory.
- A tool parameter the service does not take would be dropped, losing the caller's argument.
- `RefusedMembers` is a list of strings, so a test cannot assert why a member was refused.
- `DeriveRetryFactsAsync`'s trial run would not honour new path scopes.
- No rule for the two-hop `WorkspaceTools` to `WorkspaceReadNavigationTools` forwarder.
- Cleanup adds `[Obsolete]` to every kept forwarder even with `removeForwarders: false`. This is the
  documented behaviour, but the plan needs it off for tools that stay.
- No template-based apply has been tried; apply one small class in a worktree before approving a design.

See also the PARKED `TOOL-GAP` item on retargeting instance-method calls in
[TODO.md](../../TODO.md).

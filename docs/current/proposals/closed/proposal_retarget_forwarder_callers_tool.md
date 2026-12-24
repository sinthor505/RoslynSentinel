# RetargetForwarderCallers: move callers of an old class's forwarders onto the engine the forwarder delegates to

**Status:** IMPLEMENTED 2026-11-29. Built by plan_retarget_forwarder_callers_tool (plans/closed/): d28557ec..033daa29; anchors and counts corrected.

## Motivation

`plan_split_member_refactoring_engine` splits `MemberRefactoringEngine` (6,120 lines) into six engines. It leaves the old
class as temporary `[Obsolete("Use X.Method")]` forwarders (`M(...) => _newEngine.M(...)`) so each step builds, and
removes them last (plan Step 18). Between those two points every caller of every forwarder has to move to the new
engine. No tool does that.

Corrected 2026-11-29 (HEAD 06fc275f, `plan_retarget_forwarder_callers_tool` grounding; the 259/38/221 first measured here were stale):
0 production sites remain (split-plan Step 14 moved them); 341 test call sites on `MemberRefactoringEngine` in 33 files
(217 on `_memberRefactoringEngine`, 102 `engine`, 11 `CreateEngine(workspace).X`, 10 `_memberEngine`, 1 static), plus 54
`BasicRefactoringEngine.ChangeSignatureAsync` sites in 14 files. 15 holder files keep the engine in a private field
(227 sites); helper-, tuple- and local-held holders (about 114 sites) stay manual. The built tool's dry run on the repo
matched this census (retargeted 228 and 53; see the plan's Step 20).

The plan's own estimate for the manual route is 12-15 hand-made `ReplaceSnippet` receiver batches, "a lower bound"
(plan Step 16 text and risk R5). Owner decision Q10 (plan, 2026-11-29) makes Steps 16, 18 and 19 wait for this tool
instead; Steps 1-15 and 17 proceed.

### Why no existing tool can do it

Every caller edit here is the same shape: keep the method name and the arguments, change only the receiver
(`_memberRefactoringEngine.Xxx(a, b)` becomes `_memberMoveEngine.Xxx(a, b)`), where the new receiver must be something in
scope at that site. Survey of the tool surface (each claim checked against source on 2026-11-29 unless marked):

| Tool | Why it does not fit |
| --- | --- |
| `RenameSymbol` | One name to one name; call shape and receiver are untouched. |
| `ChangeSignature` / `MethodSignature` | Parameters only. `ChangeSignature` does update call sites solution-wide, but only for the parameter list (tool description, `CoreRefactoringTools.cs:35`); it cannot change a receiver or retype. |
| `ConstructorParameter` with `callSiteFixups` | Adds a parameter and threads an expression to every constructor call (`RefactoringSignatureImpl.cs:480-530` region; `ConstructorCallSiteFinder.FindAsync`, `ConstructorCallSiteFinder.cs:96`). No retype of an existing parameter ([finding](../../findings/closed/finding_constructorparameter_methodsignature_no_retype_operation.md)), and it cannot see reflective callers such as `ActivatorUtilities.CreateInstance<RefactoringStructuralImpl>(...)` at `RoslynSentinel.Tests.Support.Basic/TestTools.cs:62-67`. |
| `MoveMember` | An instance move rewrites receivers but also moves the member bodies. Keep modes (`keepDelegator`, `keepAsDeprecatedWrapper`) deliberately leave callers alone: `MemberRefactoringEngine.cs:4549-4553` does `rows = rows.Take(0).ToList()` when `oldMember != remove`, and the closed keep-mode proposal records it as a decision ([proposal](proposal_movemember_keep_delegator_and_same_class_calls.md), open question 1, line 262). |
| `Inline` | `InlineMethodAsync` (`AdvancedStructuralEngine.cs:2077`) replaces call sites with the method body and then removes the declaration. A forwarder body `_impl.M(x)` reads an instance field, so a call site whose receiver is another object is refused as "instance member of another instance" (`ThrowIfInlinedNamesDoNotRebind`, `:1966-1969`), and a non-plain receiver is refused at `:1971-1974`. Not run live against a forwarder; the refusal is read from source. Also, `Engines.Basic` cannot see `Engines.Advanced` (CLAUDE.md layering), so the shared lookup could not be reused from there. |
| `SemanticFindReplace` | Modes are `invertBoolean`, `replaceConstruction` (`new T(...)` only) and `removeNullForgiving` (plan Step 16 text). No receiver mode. |
| `ReplaceSnippet` / `ApplyDiff` | One site (or one exact text) at a time; no replace-all. This is the 12-15-slice route the plan wants to avoid. |

### Why `ExtractClassWithForwarders` does not cover it either

`ExtractClassWithForwarders` takes any `targetClassName` verbatim (`CoreRefactoringTools.cs:70`; the "Impl" suffix is only
the Phase 5.1 naming convention). It leaves the source class's signatures in place, and its own description says "callers
stay unchanged" (`CoreRefactoringTools.cs:69`). It rewrites no external caller, by construction:

- It renames the source class to a sentinel solution-wide and renames it back (`ExtractionSolutionOps.cs:41`,
  `MemberExtractionEngine.cs:~336`). The round trip yields identical text for every other document, and `DiffAsync`
  skips identical documents (`ExtractionSolutionOps.cs:70-73`, a comment says Roslyn flags a document as changed after
  a text-identical round trip).
- The forwarders it writes (`ForwardMethod`, `ExtractionSolutionOps.cs:479-525`) drop `async` and keep other modifiers.
  Instance forwarders call through a wrapper field named `"_" + lower-first(target)` (`ResolveWrapperFieldName`,
  `MemberExtractionEngine.cs:256-273`), assigned in the constructor by `AppendImplAssignment`
  (`ExtractionSolutionOps.cs:527-531`); static forwarders call `Target.M(...)`.
- It does not add `[Obsolete]`: `ForwardMethod` calls `BuildForwarder(method, receiver, false, targetClassName, eol)` with
  `deprecated: false` and no message (`MoveMemberTextEdits.cs:258-296`). The plan accounts for this by adding
  `[Obsolete("Use <Engine>.<Method>")]` in its Step 13.

Phase 5.1 (commits 73a51d10, d7cabddc, bebfb39d, taken from the brief and not re-checked against `git log`) avoided
retargeting because there the forwarders are the permanent MCP wrapper. This migration is the first case where
forwarders are temporary and every caller has to move.

## Proposal

Everything in this section is a sketch to start the plan-design session. Decided items are marked; nothing else is.

### Shape (decided: placement of the code, not the details)

- A new `[McpServerTool]` method `RetargetForwarderCallers` on the existing `CoreRefactoringTools` /
  `CoreRefactoringImpl` (`RoslynSentinel.Tools.Basic`), with the engine in `RoslynSentinel.Engines.Basic`. Placement as a
  new method rather than an operation on `MoveMember` or `ExtractClassWithForwarders` is a recommendation, see open
  question 3.
- No new `[McpServerToolType]`, so no new `ToolClassRegistry` row: verified, `CoreRefactoringTools` is already in
  `ClaudeLeanToolClasses` (`ToolClassRegistry.cs:76`), `ClaudeLeanOnDemandToolClasses` (`:92`) and the Basic row list.
  A tool that is not in `ClaudeLeanToolNames` (`:55-63`) stays on demand, as `ExtractClassWithForwarders` does.
- Other required edits: a `ToolsetCatalog.ToolsBySet` entry (`moveExtract`, list at `ToolsetCatalog.cs:43-49`, which
  holds `ExtractClassWithForwarders`); an `ErrorPolicyIntentTable` entry (`Fixed(E)` like `ExtractClassWithForwarders`
  at `ErrorPolicyIntentTable.cs:66`; `ErrorPolicyIntentTableTests.EveryDeclaredTool_HasATableEntry` fails without it);
  regenerated `docs/generated` (generator not looked up); a server restart; and a fresh agent session, because a changed
  tool schema is cached per session (CLAUDE.md, gated-tool and new-class notes).
- Tool-count pins: a text search found no test asserting a tool count or tool order. The counts found
  (`ToolTelemetryFilterOrderTests.cs:80,101`) are call-tool filters, not tools, and `McpToolsetControlTests.cs:249`
  checks catalog disjointness. Hypothesis: nothing else pins the count; the search was not exhaustive.

### Input

| Parameter | Meaning |
| --- | --- |
| `filePath`, `className` | The old class that holds the forwarders. |
| `memberNames` (optional) | Forwarders to retarget. Default: every forwarder in the class (detection rule is open question 1). Overloaded names use the signature form `Save(int)`, as `MoveMember` does. |
| `callSiteFixups` (optional) | Same key syntax as `MoveMember`: `FilePath:Line`, `FilePath:*`, `*` (precedence exact, then per-file, then global); value is a receiver expression. Overrides the automatic choice for sites it names. Reuses the parsed map (`CallSiteFixupMap`, `MemberRefactoringEngine.cs:58-159`, lifted to its own file by plan Step 2). |
| `dryRun`, `returnDiff` | As on the other write tools. |

The new class per member is not an input: it is the type of the field (or `Target` of the static call) that the
forwarder body calls through. That is what makes one call retarget a whole class of forwarders whose members went to
different engines.

### Per call site outside the old class

1. If a `callSiteFixups` entry matches, use its receiver expression.
2. Else use the unique in-scope receiver of the new type, found by the existing lookup (below).
3. Else report the site as `NoCandidateIntroducible`, grouped by containing type, and edit nothing for it.

Only the receiver span is edited (an instance forwarder: replace `memberAccess.Expression.Span`; a static forwarder
`Old.M(x)`: `MoveMemberTextEdits.BuildReferenceEdit`, `MoveMemberTextEdits.cs:60-87`, which replaces a qualifier or inserts
`Target.`). Arguments, name, generic arguments and trivia stay as written.

### Sites refused and listed, never guessed

- A non-simple receiver, for example `CreateEngine(workspace).AddRemoveParamsAsync(...)` in
  `MemberRefactoringMissMethodTypeTests.cs:256,268,282,294` (the helper is declared at `:65`). Replacing the receiver
  expression with a field would drop the call that builds the engine.
- A method group (`engine.M` without invocation), `nameof(engine.M)`, and a conditional access `engine?.M(...)`.
- A receiver statically typed as a subclass of the old class that overrides the forwarder. `MoveMemberAsync` is the only
  `virtual` method (plan Decision table), and three test subclasses override it:
  `MoveMemberToolCollateralRefusalTests.cs:386,426` and `MoveMemberToolMultiAgentRefusalTests.cs:145`. Retargeting a call
  on such a receiver would bypass the override.
- Sites inside the old class itself (forwarders calling each other, remaining members).

### Reusable pieces (line numbers as of 2026-11-29; they move in the plan)

- Receiver-candidate lookup inside `PreviewInstanceMoveCallSitesAsync` (method starts `MemberRefactoringEngine.cs:5434`;
  lookup body about `:5675-5770`, the plan quotes ~5622-5770 from its 2026-11-28 snapshot). It calls `LookupSymbols` at the
  receiver's `SpanStart`, keeps fields, properties, parameters and locals whose type is the target
  (`IsDestinationType` `:5708`, which falls back to a fully-qualified-name comparison because the symbol comes from a
  different compilation), and filters out instance members that are only name-visible from a nested class
  (`IsReachableUnqualified` `:5739`, against CS0120). Outcomes are `Valid`, `NoCandidateIntroducible` and `Ambiguous`.
  Both filters exist because of closed defects: [candidate lookup misses sibling field](../../blockers/closed/blocking_error_movemember_candidate_lookup_misses_sibling_field.md)
  and [false CS0120 across nested classes](../../blockers/closed/blocking_error_movemember_batch_false_cs0120_cross_nested_class.md).
  The lookup is inline in a 355-line method with local functions, so it must first be extracted into a helper. The plan
  excludes splitting that method (Out of scope), so this extraction is this tool's work, not the plan's.
- Receiver-only edit: `new TextChange(receiverSpan, newReceiver)` with `receiverSpan = memberAccess.Expression.Span`
  (`MemberRefactoringEngine.cs:4739` and `:4751`) inside `MoveInstanceMembersAsync`, with the overlap guard at `:4746`.
- `CallSiteFixupMap` (`:58-159`), `PreviewCallSite` (`:11`, a row with `Status`, `SuggestedFix`, `Candidates`; reusable for the
  report), `BuildIntroduceFieldSuggestion` (`:5798`) and `EnsureNewFixupsAreConstructibleAsync` (`:5816`, enforces the `new`
  keyword contract).
- Members move in plan Step 11 (lookup into `MemberMoveEngine`) and Step 2 (`CallSiteFixupMap` to its own file), so build
  the tool after Step 11 and before Step 16, as plan Q10 says.

### Optional later slice: `introduce: siblingField`

Where a type has a field of the old type but none of the new type, add a field (and constructor parameter) of the new type
beside it, initializer derived from the old one: match constructor parameter names; for test fixtures swap the factory,
for example `TestEngines.MemberRefactoringEngine(...)` to `TestEngines.MemberEditEngine(...)` (`TestEngines.cs:106-110` holds
the existing factory). This is the hard part: it edits declarations, constructors and every construction site of the
containing type, which is the territory of the `ConstructorParameter` cascade and its reflective-caller blind spot.
Recommendation: leave it out of the first version.

### Expected coverage

- Handled by the core once a new-typed receiver is in scope: the 221 test sites and the 38 production sites.
- Left manual: about 54 fixture field or `SetUp` factory lines in about 38 files (brief figure), the `CreateEngine(...)`
  receivers, the 3 overriding subclasses, reflective constructor callers (`TestTools.cs:62-67`), and the
  `RefactoringStructuralImpl` constructor swap (plan Step 14).
- Size: core M; with `introduce` L.

### What "verified" has to mean for this tool

This is a planning requirement recorded here so the plan-design session does not inherit a gap. A green `Build` and a green
`RunTest` run prove only the paths they exercise, and several hazards here compile cleanly:

- A receiver rewritten to a same-typed field of a different instance compiles and changes behaviour. Needs a test that
  asserts which field was chosen when two instances of the new type exist (the `Ambiguous` path).
- A reflective caller (`ActivatorUtilities`, `TestTools.cs:62-67`) is invisible to the compile gate; a green build says
  nothing about it. Needs a runtime test or an explicit refusal listing.
- Instance and static forwarders take different edit paths (receiver span vs `BuildReferenceEdit`); each needs its own
  test, a test of one does not cover the other.
- The two lookup filters exist because of two closed defects (cross-compilation type identity, nested-class CS0120); each
  needs a regression test against the extracted helper, not only against `MoveMember`.
- Planner role: define these cases in the plan. Reviewer role: confirm the tests listed actually reach the changed path.
  An implementer reaching green on tests it was handed has not shown the change correct beyond those tests.

## Alternatives considered, not pursued

- **Hand-made `ReplaceSnippet` receiver batches (the plan's current Step 16).** 12-15 slices, a lower bound; each slice is
  an exact old-to-new text batch with no semantic check that the new receiver exists in scope. Lost to Q10: the owner
  chose to build a tool. It is also the fallback if this tool is cancelled.
- **Make the forwarders permanent (the Phase 5.1 approach).** Keeps all callers compiling at no cost. Lost because the plan's
  goal is removing the 6,120-line class, and permanent forwarders keep two public surfaces for every member.
- **`MoveMember` keep mode with call-site rewriting.** Keep modes leave callers untouched by decision, and they move member
  bodies, which is not wanted here (the bodies already moved). Changing the decision would couple two unrelated behaviours.
- **`Inline` on each forwarder.** Refuses an instance-field body at a foreign receiver (see survey), deletes the declaration
  as part of the same call, and lives in a project `Engines.Basic` cannot reference.
- **Generalize [`RedirectCalls`](../proposal_redirect_calls_tool.md).** See the comparison below; the receiver choice needs an
  in-scope semantic lookup, which a syntactic call-shape remap does not have.
- **A new `SemanticFindReplace` mode.** It would fit the "replace-all" shape, but that tool is match-and-substitute; the
  inputs here (which old class, per-member target discovered from the forwarder body, in-scope candidate lookup,
  `callSiteFixups` precedence) belong with the move cluster, which owns that machinery. Not pursued; revisit only if the
  placement question (open question 3) goes the other way.
- **`ChangeSymbolType`** ([proposal](../proposal_changesymboltype_tool.md), unimplemented). Rewrites references when a
  declaration's type changes; it is not a receiver retarget and does not pick a different object.

### How this differs from `RedirectCalls`

[`proposal_redirect_calls_tool.md`](../proposal_redirect_calls_tool.md) is also unimplemented and covers a different rewrite:

| | `RedirectCalls` (proposed) | `RetargetForwarderCallers` (this) |
| --- | --- | --- |
| What changes at the site | The callee and the call shape: `receiver.Old(args)` becomes `NewType.New(receiver, args)`; the receiver moves into the argument list. | Only the receiver expression: `old.M(args)` becomes `new.M(args)`; name and arguments stay. |
| Addressed by | One method symbol (docCommentId or file and name). | A class; every forwarder in it (or a named subset). |
| New target | Given by the caller (the new method). | Discovered from each forwarder's body. |
| Needs scope analysis | No: the rewrite is syntactic, and the receiver is already at the site. | Yes: the new receiver must exist in scope at the site; this is the main work. |
| v1 scope | Extension call to static wrapper call only. | Instance and static forwarders; no argument change. |
| Motivating case | About 40 `NormalizeWhitespace` call sites (note: that proposal records the helper as deleted, 2026-10-19). | The `MemberRefactoringEngine` split: 259 sites. |

They share only the mechanics already used elsewhere: find references, build per-site edits, one atomic
`ValidateAndApplyAsync`, `dryRun` and `returnDiff`. Neither subsumes the other.

## Open questions

All open; each lists options and a recommendation, none is decided.

1. **Forwarder detection rule.** Three forwarder forms will exist in the tree at once: (a) the shape
   `field.SameName(same args)` / `Target.SameName(same args)` that `ExtractClassWithForwarders` and keep mode write, with no
   `[Obsolete]` (`ForwardMethod` passes `deprecated: false`); (b) the plan's `[Obsolete("Use X.Y")]` forwarders (Step 13);
   (c) keep-mode `keepAsDeprecatedWrapper` output, whose message is `"Deprecated wrapper: call <Target>.<M>"`
   (`MoveMemberTextEdits.cs:296`), a different string. Options: (i) body shape only; (ii) `[Obsolete("Use X.Y")]` only;
   (iii) either, and refuse a member that matches neither unless named in `memberNames`. Recommendation: (iii), and parse
   the target from the body in every case, never from the attribute text, so the attribute is only a selector. Open
   sub-question: how to treat an overloaded forwarder whose overloads delegate to different engines.
2. **Is `introduce: siblingField` in v1?** Options: (a) core only, introduce by hand (about 54 lines in about 38 files);
   (b) include it. Recommendation: (a). It roughly doubles the size (M to L), edits declarations and constructors, and
   inherits the reflective-caller blind spot. Reconsider after the core ships and the real count of "no candidate" sites
   is known from `dryRun`.
3. **Placement.** Options: (a) new `[McpServerTool]` method on `CoreRefactoringTools`; (b) an operation on `MoveMember`;
   (c) an operation on `ExtractClassWithForwarders`; (d) a `SemanticFindReplace` mode. Recommendation: (a). (b) and (c)
   would overload tools whose parameter lists are already long (`MoveMemberTool` in `CoreRefactoringTools.cs`
   has 14 parameters) and mix a move with a pure receiver rewrite; (d) is rejected above. (a) needs no new
   `ToolClassRegistry` row.
4. **Toolset and lean list.** Options: `moveExtract` (beside `ExtractClassWithForwarders`) or the always-on core set
   (`ClaudeLeanToolNames`). Recommendation: `moveExtract`, on demand; it serves one-off migrations, not routine edits. Open:
   whether plan sessions have `moveExtract` enabled by default (not checked).
5. **Delete the forwarders afterwards in the same call?** Options: (a) never, leave deletion to plan Step 18 after a
   zero-caller check by `Search(mode: callers)`; (b) an opt-in `removeForwarders: true` that deletes each forwarder whose
   callers are all retargeted. Recommendation: (a) for v1. Reflective and manual-left sites would otherwise turn into
   compile errors in the same atomic apply, and (b) overlaps `Member(operation: remove)`. Revisit if Step 18 proves to be
   pure mechanical repetition.
6. **A site with several candidate receivers.** `PreviewInstanceMoveCallSitesAsync` returns `Ambiguous` with the candidate
   names. Options: (a) leave the site untouched and report `Ambiguous` plus candidates, resolved via `callSiteFixups`
   (the `MoveMember` contract); (b) prefer the receiver of the enclosing type over locals and parameters; (c) pick the
   one whose name matches the forwarder field in the old class. Recommendation: (a); it is the existing contract, and
   (b) and (c) can pick the wrong instance and still compile.
7. **Partial application.** If some sites resolve and others do not, options: (a) all-or-nothing, report every unresolved
   site and edit nothing; (b) apply the resolved sites, report the rest, so the migration proceeds in slices. The same
   question is open in `proposal_redirect_calls_tool.md`. Recommendation: (b) with `dryRun` first, because the plan already
   moves files in slices and the compile gate still checks the applied set; note this is a deviation from the all-or-nothing
   `ChangeSymbolType` policy and should be stated in the tool description.

Facts not verified while writing this doc: the three Phase 5.1 commit hashes (no read-only git access in this session);
the "about 24" other-receiver sites and the "about 54 fixture lines in about 38 files" counts (brief figures; plan Step 15a
measures them); the `docs/generated` generator name; that no other test pins the tool count; behaviour of `Inline` against a
real forwarder (read from source only).

## Cost / risk

- **Touches:** `Engines.Basic` (a new engine plus an extracted lookup helper in the move cluster), `Tools.Basic`
  (`CoreRefactoringTools`, `CoreRefactoringImpl`, a result record), `Common` (`ToolsetCatalog`, `ErrorPolicyIntentTable`),
  DI registration for the new engine, tests, `docs/generated`.
- **Ordering risk:** the lookup helper is extracted from `MemberMoveEngine` after plan Step 11. If the tool starts earlier
  it extracts from a 6,120-line class that is mid-split and its line numbers move under it (plan Execution rules note they
  shift). Starting after Step 11 delays Steps 16, 18 and 19, which wait on the tool.
- **Behavioural risk:** a rewrite that compiles but binds to the wrong instance (see "What verified has to mean"). A
  `Valid` status from the lookup is only as strong as its two filters.
- **Extraction risk:** moving the lookup out of `PreviewInstanceMoveCallSitesAsync` must leave `MoveMember` behaviour
  unchanged; the existing `MoveMember` tests are the regression net for that part only, not for the new tool.
- **Makes harder:** nothing structural. The tool is single-purpose and tied to a migration pattern; if the pattern does not
  recur it is a maintained tool with one use. Plan risk R5 said "propose building a tool only if this migration pattern
  recurs"; Q10 chose to build it now anyway, so the generality (forwarders for any extraction, not only this plan) is what
  justifies keeping it.
- **Schema churn:** a new tool means a fresh session for every agent that should see it.

## Related

- Plan: [plan_split_member_refactoring_engine](../../plans/plan_split_member_refactoring_engine.md) (Q10, risk R5, Steps 2, 11, 13, 16, 18, 19).
- [proposal_redirect_calls_tool](../proposal_redirect_calls_tool.md) - different rewrite, compared above.
- [proposal_changesymboltype_tool](../proposal_changesymboltype_tool.md) - declaration retype, unimplemented.
- [finding_constructorparameter_methodsignature_no_retype_operation](../../findings/closed/finding_constructorparameter_methodsignature_no_retype_operation.md).
- [blocking_error_movemember_no_retype_tool_for_di_chain_call_sites](../../blockers/closed/blocking_error_movemember_no_retype_tool_for_di_chain_call_sites.md) - the constructor-threading precedent; `callSiteFixups` shipped, retype did not.
- [proposal_movemember_keep_delegator_and_same_class_calls](proposal_movemember_keep_delegator_and_same_class_calls.md) - keep modes leave callers untouched.
- Closed defects behind the lookup filters: [candidate lookup misses sibling field](../../blockers/closed/blocking_error_movemember_candidate_lookup_misses_sibling_field.md), [false CS0120 across nested classes](../../blockers/closed/blocking_error_movemember_batch_false_cs0120_cross_nested_class.md).
- Memory `project_caller_fixup_tool_audit_idea` (an audit, not started, 2026-09-14 note): asks which breaking tools could share a
  caller-fixer. This tool is a concrete second instance: its extracted receiver lookup is the candidate shared fixer for any
  tool that must pick a receiver. The audit should be re-opened when this ships, with this tool as an input; this proposal
  does not start it. The memory also says `ChangeSignature` is "believed to have a built-in caller fixer, not yet
  verified": its tool description now states it updates all call sites solution-wide (`CoreRefactoringTools.cs:35`),
  parameter changes only.

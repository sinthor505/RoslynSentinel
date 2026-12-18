# Plan: MoveMember resolves instance call sites that have no receiver (introduce receivers, retype, forwarder fallback, per-file summary)

**Status:** IMPLEMENTED 2026-12-18. e25c059c, ff1cc0ea, 7fb4a4aa, 89c7e83a, a993930d, 6211602e (Steps 4, 5, 7), 5e30ebb6 (Step 6), closing commit (Steps 8, 9; trailer `Closes:`). `MoveMember` gains `unresolvedSites` (`refuse` | `forwardUnresolved` | `introduceThenForward`): the move runs with a kept forwarder, then `RetargetAsync` retargets what it can (derived per-holder initializers), and unresolved sites are reported as one group per file.

## Problem
`MoveMember` of instance members leaves every call site whose caller class has no in-scope receiver of the new target type as
`NoCandidateIntroducible` (`MemberMoveEngine.cs:2726`, at HEAD `37a462b6e`). The move is then rejected whole: `UnresolvedCallSitesError`
(`CoreRefactoringService.cs:116-123`, thrown about `:664-670`), no partial apply. The tool computes a prose `suggestedFix` (add a field of the
new type, initialised where the old receiver is initialised; `BuildIntroduceFieldSuggestion`, `:2754`) and leaves the work to the caller.
Evidence ([TODO.md](../../TODO.md) TOOL-GAP of 2026-12-17; measured in
[plan_change_signature_phase_extraction.md](../plan_change_signature_phase_extraction.md), Decision Q10): moving 3 instance members of the
ChangeSignature cluster left 63 sites in 19 classes unresolved, and the error detail was about 118 KB so the envelope showed 1 of 63 items.
`oldMember` (`remove` | `keepDelegator` | `keepAsDeprecatedWrapper`) is chosen once per move: keep modes rewrite no callers at all
(`rows = rows.Take(0)`, `MemberMoveEngine.cs:1843-1846`), so there is no way to rewrite the eligible sites and keep a forwarder only for the rest.
Basic tier (in `claude-lean`, likely promoted), so first-class support, not a refusal.

## Original intent
Owner-confirmed 2026-12-17 and 2026-12-18 (final direction check before the commit).
- **Goal:** `MoveMember` can complete an instance move that today stops on unresolved call sites, in the caller's one call:
  (1) add the missing receiver (field/initializer) to caller classes, (2) replace an existing receiver in place when every member it is used for
  moves (native to `RetargetAsync`; no separate retype mode, Q14), (3) report unresolved sites as a per-file summary instead of a 118 KB list, (4) a fallback that keeps a forwarder on the old
  class only for the sites that cannot be rewritten; delivered as an explicit mode (Q5, Q14), not a knob.
- **Non-goals (confirmed by the owner's scope answers 2026-12-17):** DI registration of the new type (nothing generates it today; retype-cascade plan: "never auto-edit
  registrations"); changing the default behaviour before the opt-in has proved itself (see Q7); static members (already rewritten).
- **Hard requirements:** a safe default: no write that silently drops configuration (a closed blocker rejects inferring constructor
  arguments for `"new"`); every refusal names a verified one-call retry; `Build` 0 errors; existing MoveMember tests unchanged unless the
  default changes (Q7).
- **Aims:** re-running the ChangeSignature 3-instance-member move (63 sites, 19 classes) completes in one call, retargets every site the tool can derive
  (49 of 63 by the census), and lists the rest per file with their `FilePath:Line` keys; they stay on `[Obsolete]` forwarders and builds stay green. A receiver field
  in the old class is added by hand first. (Owner changed this Aim on 2026-12-18, Q15; the earlier wording was "0 unresolved sites, no manual caller edits".)
- **Why:** `MoveMember` is a key tool; the manual receiver-fixing after a large move dominates its cost.
- **Parent target state:** none. First consumer: the ChangeSignature plan's Steps 4-6 (collapse into one call if this lands first).

## Decision
Dates are 2026-12-17.
- **Q1 (owner):** scope is all three parts (introduce receivers, retype, per-file summary); `MoveMember` is a key tool (likely future
  promotion), so it gets first-class support. The owner also asked about a rewrite-eligible-sites-plus-forwarder-fallback mode and suggested
  the knob name `addForwarderFallback`; its shape is Q5. Evidence: grounding found the gap, no doc describes it (`oldMember` is per move).

- **Q7 (owner):** not default-on. The new behaviour is an explicit higher MODE (a fourth mode beside the existing ones), not another
  boolean knob. The default stays the narrow move, and refusal messages suggest switching to the higher mode (a verified one-call retry).
  Why: an explicit choice, no silent caller-class writes. Consequence: Q5 and Q6 become "what are the modes and how do they relate"
  (one mode parameter, not several booleans); the meaning of "fourth mode" (a fourth `oldMember` value vs a new mode parameter or ladder)
  is Q5/Q6.

- **Q2 (owner, Option A; revised by Q14: the introducer is `FixtureFieldIntroducer` with per-holder derivation, not a new class; the "introduceReceivers" name is the dropped strict mode):** the introduction supports FIELD holders whose assignment is a creation: `new Old(..)`, `Create<Old>(..)` or
  `GetRequiredService<Old>()`. It writes the new assignment right after the old one with the type swapped (same method for a `[SetUp]` assignment
  from a `provider` local), and the new initializer is compile-checked only for the `new New(..)` shape (a generic helper such as `Create<New>(..)` compiles for any type argument: the plan reports that the new type must be registered, Step 4(5), Q16). Every other holder (factory call, ctor-injected
  `?? new`, local, parameter, property, inline `new`, several assignments) is refused with a named reason per site; arguments are never inferred.
  Why: bulk is automated (49 of the 63 sites in 14 classes), edge cases stay hand-fixed or fall to the forwarder fallback (Q5); rejected: an
  `introduceInitializers` template map (B, schema cost, caller authors about 7 templates) and local/parameter support (C, overlaps retype).

- **Q4 (owner, Option A; revised by Q14):** retype covers FIELD holders only (superseded: there is no separate retype mode; in-place field replacement is what `RetargetAsync` does natively when every reference moves, probe 2026-12-18). Within the higher mode, per holder: when every reference to the old field in
  the class binds to a moved member, the field is retyped in place (type and initializer swapped, same machinery as Q2);
  otherwise a sibling field is introduced (Q2). No extra user choice. Constructor-injected holders (the 3 `CoreRefactoringService` sites) are
  refused with a named reason or covered by the forwarder fallback (Q5). Why: no dead field left behind, and the constructor-parameter cascade
  is the unbuilt retype-cascade design, its own plan. Rejected: constructor-parameter retype with cascade (L), no retype (leaves unused fields).

- **Q5 (owner, row R1; revised by Q14: three values):** one new enum parameter (working name `unresolvedSites`; `oldMember` unchanged) with four values: `refuse` (default,
  today's narrow move), `introduceReceivers` (dropped by Q14), `forwardUnresolved`, `introduceThenForward`. The two forward values rewrite the sites that resolve
  and keep a forwarder on the old class only for the rest; they require `oldMember: remove` (refuse with a fact otherwise). Defaults stated: the
  fallback forwarder is an `[Obsolete]` wrapper (as `keepAsDeprecatedWrapper` and `ChangeSignature oldSignature: auto`); the forwarder receiver
  is `forwarderReceiver`, else the single existing field, else `new Target()` for a new stateless class (today's rules), else refuse naming the
  retry (add the field with `Member`, or pass `forwarderReceiver`) plus a `// TODO:` for an old-class introducer. The narrow-mode
  `UnresolvedCallSites` refusal names the retry `unresolvedSites: "introduceThenForward"` (after Q14). Rejected: R2 (`oldMember: auto`
  plus a boolean, two knobs), R3 (no forward-only value). Why: an explicit choice with one parameter that also covers the owner's original
  hybrid ask. The decision point is after `unresolvedRows` (`MemberMoveEngine.cs:1966-1970`); `rows.Take(0)` (`:1843-1846`) must not empty the
  rows in the new modes.
- **Q6 (owner, approved 2026-12-18):** one parameter, so one schema delta (about 250-365 characters, measured when the step runs). The owner approves raising the
  `ClaudeLeanSchemaBudgetTests` total budget by the measured delta plus 200 (the file's convention), pre-authorized in the step.

- **Q14 (owner, Option B):** compose in `CoreRefactoringService.MoveMemberTool`: phase 1 `MoveMember` with `oldMember: keepAsDeprecatedWrapper`
  (compile-gated, applied); phase 2 `ForwarderRetargetEngine.RetargetAsync(removeForwarders: true)` on those forwarders (compile-gated,
  applied). Partial application is native: sites that cannot be retargeted keep the `[Obsolete]` forwarder and are listed. Consequences (the
  owner accepted by choosing B, each reopened decision restated):
  - Q5 revised: `unresolvedSites` has three values, `refuse` (default), `forwardUnresolved` (retarget only sites that resolve with existing
    receivers), `introduceThenForward` (also introduce receivers). The strict "introduce or fail" value is dropped (it would need a preflight).
    The forward values require `oldMember: remove` from the caller's view (the service passes the keep mode internally) and are limited to
    public/internal methods (keep-mode eligibility, `MemberMoveEngine.cs:60-120`); other member kinds refuse with a fact and a `// TODO:`.
  - Q2 revised: `FixtureFieldIntroducer` gains one enhancement: when no template is given, copy the old holder's creation initializer
    (`new Old(..)`, `Create<Old>(..)`, `GetRequiredService<Old>()`) with the type swapped (compile-checked for `new New(..)` only; Q16); a factory call, ctor-injected
    `??`, local, parameter or inline `new` stay refused (already refused by the engine). The caller-supplied template still wins when given.
  - Q4 revised: no in-place retype; the end state is a sibling field plus removal of the old holder field when every reference was
    retargeted (engine behaviour today); preferring the old field name for the new field is an implementer default if cheap, else the engine's name.
  - Q9 revised: no `ReceiverFieldPlanner` extraction and no new introducer class; the enhancement lands in `FixtureFieldIntroducer`.
  - Two applies and two change ids (undo grouping unchecked, Q11); a phase 2 failure leaves a compiling state with forwarders.
  - The old class needs a forwarder receiver (a field of the new type, or `forwarderReceiver`); `RetargetAsync` does not recognise `new
    Target().M()` or property receivers. The tool refuses naming the retry (add the field with `Member`, or pass `forwarderReceiver`).
  - The summary (`UnresolvedCallSiteGroup`) stays and also groups the retarget `Unresolved` list. Option C (a `Solution` overload for one atomic
    apply) is a later upgrade, not planned.

- **Q12 (owner):** one plan with ordered slices (the introducer enhancement, the summary, the mode parameter and composition, tests/docs/budget).
  Why: no feature depends on another's measured result; the mode parameter ties them together.
- **Q11 (owner, probes approved 2026-12-17):** tool-route probe on a synthetic fixture; results in the next entry.

- **Q11 probe results (2026-12-18, synthetic fixture `RoslynSentinel-ScratchDir\plan_design_movemember_unresolved_call_sites`, git baseline 611cac07;
  tools `RetargetForwarderCallers` and `GetOperationDetail` were gated, enabled with `McpToolsetControl`):**
  - P0: `MoveMember(oldMember: remove, fieldMap {_ws:_ws})` of A and B refused `UnresolvedCallSites`, 8 sites, all `NoCandidateIntroducible`
    (reproduces the problem).
  - P1: `keepAsDeprecatedWrapper` applied (changeId f2881d6e); forwarders are `[Obsolete(..., DiagnosticId = "RSDEPRECATED")] public int A(int x) =>
    this._new.A(x);` (receiver picked from the single `New` field); callers untouched; build 0 errors.
  - P2: `RetargetForwarderCallers(removeForwarders: true)` without `introduceInitializers` retargets 0 sites, reports the 8 sites as
    `NoCandidateIntroducible` (not `MissingInitializerTemplate`, which appears only when the map is non-empty without a `New` entry) and its text
    offers no retry call (defect for the standalone tool; recorded as an INBOX line in Step 9, not fixed in this plan).
  - P3: with the template `Make.Create<New>({oldArgs})` it retargeted 6 sites (S1 `[SetUp]` field, S2 provider-local field, S4 factory-call field)
    and REPLACED each old field and assignment in place (so in-place retype is native here); one template per target type applies to every
    holder, so the factory holder got `Make.Create<New>(_ws)` silently (the engine accepts any invocation initializer, which is the hazard that
    per-holder derivation removes); `{oldArgs}` bound to the old assignment's arguments. Forwarders stayed because the S3 local still referenced
    them. S3 (method-local) is `HolderNotSupported` once a map is given; a `callSiteFixups {"CallerS3.cs:*": ...}` receiver is pasted per call
    site (two calls produced two instances: a semantic change). No file filter exists on the tool.
  - P4: three apply operations (f2881d6e, 75999321, 2416862e), no grouping; undo only in reverse order, otherwise refused `PreconditionNotMet`
    naming the newer change. After undoing all three, git was clean and the build green.
  - Consequences recorded: the composed result lists both change ids and the reverse undo order; after forwarders are removed the old class keeps
    its now-unused receiver field (reported as a note naming the field, `// TODO:` for a removal helper); derived initializers are per holder from
    the holder's own creation initializer (type argument or created type swapped), not per target type.

- **Implementer-level design choices (decided and reported, 2026-12-18, no owner question):** the summary groups by file (the explorer found no caller-class
  field on `CallSiteLedgerEntry`; the file path is the `callSiteFixups` key); the phase 2 outcome is carried as `OtherData` items (existing payload home, checklist
  item 13) with a shared source constant, not a new typed field on the shared `AppliedChangeSummary`, and typed `UnresolvedCallSiteGroup` items appear only in the
  refuse-mode error `StructuredDetail`; the new parameter is a service-level `deriveInitializers` flag only (the standalone `RetargetForwarderCallers` tool schema is
  unchanged); `dryRun` of a forwarding mode previews phase 1 only; the three-value enum lives in `Services.Basic.Refactoring` (revised in the readiness fixes below; not in `Common`); `introduceThenForward` introduces receivers only through the derived initializer, and `forwardUnresolved` retargets only sites that already resolve.

- **Q13 (implementer default, recorded 2026-12-18):** DI registration of the new type is a non-goal; nothing generates it today and the retype-cascade plan says "never
  auto-edit registrations".
- **Readiness-review fixes (2026-12-18, decided and reported, no owner question):** `deriveInitializers` is inserted before `cancellationToken` after the 7 callers name their token (migration-first Steps 1b, 1c);
  `UnresolvedSitesMode` lives in `Services.Basic.Refactoring` (lowest layer that needs it; the checklist forbids new top-level `RoslynSentinel.Common` code) and the two source constants go into the existing `OtherDataItem.Sources`;
  the refuse-mode retry text moves after the parameter exists (composition is Step 4, refuse-mode error Step 5), is defined once; the forwarding modes are NOT refused in MultiAgent mode (Q18, peer review 2026-12-18: the existing guard exists because a leftover ledger of unresolved sites could be edited by another agent between steps; the forwarding modes open no ledger, leave a compile-green state with `[Obsolete]` forwarders, and the first consumer is a subagent);
  phase 2 catches `ResultErrorException` and `TargetIneligibleException`; the forwarding modes refuse `autoResolveCallSites: false`; the second change id is its own `OtherData` item with a source constant;
  Step 4 and the schema-budget Step 7 land in one commit. Known limits recorded in Risks: same-class calls inside the old class (`InsideOldClass`), `callSiteFixups: "new"`, new target class, per-holder refusals.
- **Direction (reviewer finding 1, settled by Q15 below):** the original Aim "0 unresolved sites, no manual caller edits" is not reachable: the census derives 49 of 63 sites.

- **Q15 (owner, Option A, 2026-12-18):** the Aim becomes "the move completes in one call, retargets every site the tool can derive, and lists the rest per file with their
  `FilePath:Line` keys". Why: the other 14 of 63 sites (factory, ctor-injected, local, parameter, inline `new`) are the hand-fix edge cases; rejected: template support for refused
  holders (B) and locals/parameters (C, overlaps the unbuilt retype cascade). The ChangeSignature plan's Steps 4 and 6 shrink but do not vanish.
- **Readiness (plan-design): review rounds done at 6240f38b6** (2026-12-18). A fresh `explore-tier2` reviewer (three rounds, resumed) and the ChangeSignature session's two independent reviews (messages, not stored in the repo); every blocker and fix-needed item was fixed; the 2026-12-18 follow-ups (MultiAgent reversal, circular keep-mode refusal text, binding premise Q16, typed-results Q17) are recorded below. Not re-run after the last fixes. Final direction check at 69b7b2935 (after Q16, Q17 and Q18): no unaccepted drift; the Aim change is owner decision Q15, the dropped introduce-or-fail mode and the retype goal are owner decision Q14.

- **Q16 (owner, Option A, 2026-12-18):** accept that a derived `Create<New>(..)` / `GetRequiredService<New>(..)` initializer is not compile-checked (it compiles for any type
  argument and fails at runtime if the type is not registered); the response reports it per run (Step 4(5)) and DI registration stays a non-goal (Q13). Why: the 49-site bulk shape
  is exactly these; rejected: DI-registration checking (B, larger feature) and refusing generic-helper shapes (C, cuts the derivable set far below 49 of 63). The "binding check"
  wording behind Q2 Option A held only for the `new New(..)` shape.
- **Q17 (owner, Option A, 2026-12-18):** the phase 2 outcome stays `OtherData` text with source constants (checklist item 13), no typed field on `AppliedChangeSummary`.
- **Follow-ups from the ChangeSignature session's re-review (2026-12-18):** forwarding modes are allowed in MultiAgent mode (no ledger is opened); phase 1 keep-mode refusals are rethrown with a retry
  that fits a caller who passed `remove`; `plan_tool_migration` slice S-A holds Step 4's wrapper edits until it commits.

- **Q18 (implementer default, 2026-12-18, after the ChangeSignature session's review):** the forwarding modes are allowed in MultiAgent mode. Why: the existing guard
  (`CoreRefactoringService.cs:~644`) protects a leftover ledger of unresolved sites; keep-mode phase 1 empties the rows (`MemberMoveEngine.cs:1843-1846`), so no ledger opens and the guard cannot fire;
  the first consumer (the ChangeSignature plan's Step 5) is a subagent. Rejected: refusing them in MultiAgent mode.
- **Note on older entries:** the bodies of Q2, Q4, Q5, Q8 and Q9 below record the choices as first made; Q14 and "Current design" govern where they differ.

- **Q3 (probe, census by explorer at HEAD, 2026-12-17):** the 63 sites are: 36 sites in 12 classes on a `[SetUp]` field initialised with
  `TestTools.Create<Old>(_workspaceManager)`; 7 sites in 1 class (`ChangeSignatureWrapperTests`) on a field initialised by the factory
  `TestEngines.SignatureEditEngine(ws, _config)`; 13 sites in 2 classes (`BugFixTests`, `RegressionTests`) on a `[SetUp]` field initialised from
  a `provider` local via `GetRequiredService<Old>()`; 3 sites in `CoreRefactoringService` on a ctor-injected readonly field
  (`x ?? new Old(ws)`); 1 local (`ChangeSignatureHierarchyTests`), 1 parameter (`ChangeSignatureCallBindingTests`), 2 inline `new`
  (`ChangeSignatureRenameStageTests`). Field holders: 56 of 63.
- **Q8 (investigation, code-verified, no live repro):** the error-only body reaches `ResultPager.Fit` (no `successData`, so `SequencePager`
  returns None, `SequencePager.cs:77`); the single-line `detail` string (about 45 KB) cannot be cut by line and is blanked, and
  `structuredDetail` is cut to 1 row; the model is told to `GetLargeResult(path: errorData.structuredDetail)` (about 12 rows per page, 5-6
  calls) and `detail` is unreachable. About 1.9 KB per site. Design (decided toward the target state, wire change accepted): build the summary in
  `UnresolvedCallSitesError` (`CoreRefactoringService.cs:116`, the only builder, shared by the MultiAgent and compile-gate paths), replace the
  per-site `structuredDetail` rows with one typed item per file (new DTO named `UnresolvedCallSiteGroup`, not `Summary`;
  final fields in Step 1a: file path, count, reason counts, lines, candidates, one shared fix; no caller class) and cut the duplicated `detail` string to a one-line pointer. The full
  path stays the literal `callSiteFixups` key (`File:*` per-file key already exists). `CallSiteLedgerEntry` has no caller-class field today
  (`MemberMoveEngine.cs:1987` builds the entries). No wire golden contains `UnresolvedCallSites`.
- **Q9 (investigation; revised by Q14: no extraction, the enhancement lands in `FixtureFieldIntroducer`):** `MemberMoveEngine.cs` is 2861 lines, so new code goes elsewhere. Extract the generic core of
  `FixtureFieldIntroducer` (lines 170-419, about 250 lines, plus a symbol-based `TryAddPlanAsync`) into a shared static `ReceiverFieldPlanner`
  as a text-neutral enabling step; `FixtureFieldIntroducer` keeps its forwarder loop; a new `MoveMemberReceiverIntroducer` in `MemberMove/` uses
  the core. Rejected: a copy-paste sibling (duplicates about 250 tricky lines). `MemberEditEngine.AddFieldAsync` is low reuse (single file, no
  initializer copy). `ReceiverCandidateLookup` and `CallSiteFixupMap` are generic and reused as they are.
- **Q10 (investigation):** `plan_tool_response_route` is closed, no conflict. `plan_tool_migration` (APPROVED, not started) Step 5 slice S-A
  converts `CoreRefactoringTools` to a plain return and does not edit `CoreRefactoringService.MoveMemberTool`; keep `throw
  ResultErrorException` so `docs/known-result-error-exceptions.txt` (14 for `CoreRefactoringService.cs`) stays unchanged. The ChangeSignature
  plan session (0a5f6378) is told where this plan lands once it is APPROVED.

## Current design
Built: new enum parameter `unresolvedSites` (in `Services.Basic.Refactoring`) on `MoveMember` (`refuse` default | `forwardUnresolved` | `introduceThenForward`); service-level
composition in `CoreRefactoringService.MoveMemberTool` (move with `keepAsDeprecatedWrapper`, then `RetargetAsync(removeForwarders: true)`); a
`FixtureFieldIntroducer` enhancement that derives the new field's initializer from the old holder's creation initializer (type swapped,
type swapped, no template needed); `UnresolvedCallSiteGroup` (one item per file) replacing the per-site `structuredDetail` rows of
`UnresolvedCallSites` and grouping the retarget `Unresolved` list; refusals in `refuse` mode name the one-call retry with the higher mode.
Left out: in-place retype, constructor-parameter retype with cascade, strict introduce-or-fail mode, an introducer for the old class,
non-method members, one-atomic-apply (option C), DI registration (Q13), new `ReceiverFieldPlanner`.
Exceptions: none. Checklist item 4: `MemberMoveEngine` is not edited by any step; the composition
lives in the service (769 lines, under the limit), the enhancement in `FixtureFieldIntroducer` (509 lines).
Still open: none.

## Grounding notes (verified by explorer 2026-12-17, HEAD `37a462b6e`)
- Engine `Engines.Basic/MemberMove/MemberMoveEngine.cs` is 2861 lines (over 1500): `MoveInstanceMembersAsync` 1835-2309, classifier
  `PreviewInstanceMoveCallSitesAsync` 2439-2746, `oldMember` is read at 1841, 1843, 1924, 2003, 2107, 2233; the keep/remove decision could be
  made after `unresolvedRows` (1966-1970) because the rows are known before edits are built.
- Forwarder receiver (`:2243-2273`): `forwarderReceiver`, else `new Target()` for a new class, else type-qualified for all-static, else the single
  field/property of the target type in the old class; zero or several candidates throw `InvalidArgumentException`. Nothing introduces a field.
- Closest prior art: `Engines.Basic/TestRefactor/FixtureFieldIntroducer.cs` (509 lines; adds a sibling field of the new type after the old holder
  field, copies the initializer through a template; refuses nested/derived holders and local/parameter/property holders; coupled to forwarder
  types); closed `plan_retarget_forwarder_callers_tool` (`introduceInitializers`, `HolderNotSupported`); `ChangeSignature(oldSignature: auto)`
  is the built analogue of "remove if all callers migrate, else keep a wrapper".
- Retype: only design is closed `plan_constructor_parameter_retype_cascade` (Phase 7 `MoveMember(retypeInjectedSource)`, never built);
  `ChangeSignature` refuses type changes (`RefuseTypeChange`).
- Wire: new optional params cost about 200-365 characters each; `ClaudeLeanSchemaBudgetTests` total headroom about 200 (stale, re-measure).
- Tests pinning today's behaviour: `Tests.Battery.Basic/PreviewInstanceMoveCallSitesTests` (suggested-fix text at lines 296, 297, 1419),
  `MoveMemberToolCollateralRefusalTests`, `MoveMemberToolMultiAgentRefusalTests`, keep-mode tests (`MoveMemberKeepDelegatorTests`,
  `MoveMemberOverloadCallSiteIsolationTests`).
- Overlaps: `plan_tool_response_route` (IMPLEMENTED 2026-12-17, closed), `plan_tool_migration` (APPROVED, not started), the ChangeSignature plan (peer
  session 0a5f6378, waiting on this), `issue_movemember_open_followups` (partial `callSiteFixups` fails the whole move at the compile gate).

## Execution rules
- Run mode: Batched (11 steps, two `implementer-senior` slices (Steps 3 and 4), shared files `CoreRefactoringService.cs` (Steps 4 and 5) and `CoreRefactoringTools.cs`).
- Overlap: peer session 0a5f6378 owns `plans/plan_change_signature_phase_extraction.md` (APPROVED, untracked) and the SignatureEdit files, but that plan's Steps 3, 5 and 6
  also edit `CoreRefactoringService.cs` and `CoreRefactoringTools.cs`, and `plan_tool_migration` (APPROVED) Step 5 slice S-A edits `CoreRefactoringTools.cs`. Rule: before the first
  edit of either file the dispatcher runs `Git(status)` and `ListAgents`; a file another session has dirty is requested with `SendMessage` (`COMMIT`/`HOLD`, `peer-coordination`
  skill); S-A is not started and `CoreRefactoringTools.cs` is clean (verified 2026-12-18), so a clean, not-started S-A means Step 4 proceeds; only if S-A is IN PROGRESS or the file is dirty when the run reaches Step 4 does the dispatcher hold that group (Steps 4, 5, 7), and it stops that group and reports if S-A has not committed by the end of the run; `plan_tool_migration` slice S-A converts every `CoreRefactoringTools` method including the `MoveMember` wrapper (`:66`, `:78`) that Step 4 edits: Step 4 holds while S-A is IN PROGRESS or dirty and rebases on it once committed (or S-A rebases on this plan); this plan's edits are in different methods (`MoveMemberTool`, `RetargetForwarderCallersTool`, `UnresolvedCallSitesError`), so they merge cleanly once the file is
  clean. `TODO.md` was dirty at session start (not by this plan); Step 9 edits it only after `Git(status)`. No baseline pin is needed (no A/B).
- Baseline: the nightly at `1c5bbf03` (2026-12-17) was red with 9 tests, three of them in `MoveMember` cref retargeting
  (`QualifiedCrefRetarget_PreservesSourceLineEndings`, `OverloadGroupBareCref_IsNotRetargetedAndIsCountedAsCandidate_WhileQualifiedControlIsRetargeted`,
  `BareCrefInOtherMemberOfSourceClass_IsRetargeted`). The dispatcher runs those three before Step 1a and records the result; a failure there is not
  caused by this plan and is reported, not fixed.
- Layering: new code is in `Engines.Basic` (existing files) and `Services.Basic` (new enum, new DTO, composition); one constant block in the existing `OtherDataItem.Sources`
  (`Common/OtherDataItem.cs`). No `Tools.*` logic. No new `throw new ResultErrorException(` (the ratchet `docs/known-result-error-exceptions.txt` stays 14 for
  `CoreRefactoringService.cs`): refusals use the typed family (`InvalidArgumentException`, `TargetIneligibleException`), and phase 2 failures are caught, not rethrown.
- Commit grouping: Steps 4, 5 and 7 land in one commit (Step 4 grows the schema and `ClaudeLeanSchemaBudgetTests` is red until Step 7 raises the budget; Step 5's retry text names the parameter Step 4 adds).
- Tool authoring rules (every step that writes an error, hint or not-found text): no raw exceptions or paths in `ResultError`; text carries facts and options, never policy
  ("stop", "must"); a refusal names a verified one-call retry or a concrete block reason.
- One `Build`/`RunTest` at a time; the lanes edit, the dispatcher builds and runs tests (implementers never run tests). "Done when" lines name the `Build` for the
  implementer and the tests for the dispatcher.
- Sizing (tiers from `.claude/implementer-tiers.json`: depth tier 1 = 3 files, 10 edits, depth tier 2 = 3 files, 15 edits; sweep tier 1 = 1 operation, 8 files, 25 call sites, 2 projects):

| Step | Files | Edits / call sites | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1a | 2 (both new) | 2 types + 1 static class | 1 | implementer |
| 1b | 6 | 7 call sites (named token argument) | 2 | implementer-sweep (tier 1) |
| 1c | 3 | 5 edits | 1 | implementer |
| 2 | 2 (1 new test file) | 3 bodies + 3 tests | 2 | implementer, then test-writer |
| 3 | 3 (1 new test file) | 6 edits + 7 tests | 2 | implementer-senior, then test-writer |
| 4 | 3 | about 12 edits | 3 | implementer-senior |
| 5 | 2 | 8 edits | 2 | implementer |
| 6 | 2 (1 new) | 10 tests + 1 MultiAgent row | 1 | test-writer |
| 7 | 2 (1 generated doc) | 2 constants + regenerate | 1 | implementer |
| 8 | 0 | none | 0 | dispatcher |
| 9 | docs | none | 0 | dispatcher |

## Test table
All in-process: `InMemoryWorkspace.Create(...)` (`Tests/Fakes/InMemoryWorkspace.cs`), `[Parallelizable(ParallelScope.All)]`; no out-of-process work. Engine
tests use `TestEngines.ForwarderRetargetEngine(workspace.Manager)` (`Tests.Support.Basic/TestEngines.cs:147`) as `ForwarderIntroduceTests` does; tool tests use
`Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager)` as `MoveMemberKeepDelegatorTests` does; the MultiAgent row reuses only the `[NonParallelizable]` mode setup of the existing `MoveMemberToolMultiAgentRefusalTests`
fixture. Asserts are on structured fields (counts, `Reason` enum, `ChangeId`, `OtherData` `Source`, workspace file contents for the written code, which is the behaviour under
test); no wording asserts except the retry mode name taken from the enum.

| Test (class.method) | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| ForwarderDeriveInitializerTests.CreateGeneric_SwapsTypeArgument (new) | engine | `_old = Make.Create<Old>(ws)` field holder, no template, derive on | InMemoryWorkspace, Old/New/Make/caller | `Unresolved` empty; `Retargeted.Count` > 0; caller file contains `Make.Create<New>(` | green |
| ...ObjectCreation_SwapsCreatedType | engine | `_old = new Old(ws)` | same | as above with `new New(` | green |
| ...ProviderLocalGetRequiredService_SwapsTypeArgument | engine | `[SetUp]` field assigned from a `provider` local `GetRequiredService<Old>()` (the 13-site shape) | same | assignment stays in the same method, type swapped | green |
| ...FactoryCall_IsRefusedInitializerNotDerivable | engine | `_old = Factories.OldFor(ws)` (no type argument) | same | `Unresolved.Single().Reason == RetargetRefusalReason.InitializerNotDerivable`; caller file unchanged | green |
| ...ImplicitObjectCreation_IsRefusedInitializerNotDerivable | engine | `_old = new(ws)` | same | same reason | green |
| ...CoalesceCtorInjectedHolder_IsRefusedHolderNotSupported | engine | `_old = old ?? new Old(ws)` | same | `Reason == HolderNotSupported` | green |
| ...ExplicitTemplate_WinsOverDerivation | engine | template for `New` given and derive on | same | caller uses the template text, not the derived one | green |
| UnresolvedCallSiteGroupsTests.FromLedgerEntries_GroupsByFileWithReasonCounts (new, Tests.Services.Basic) | service (pure) | per-file grouping, ordinal path order, reason counts, ascending lines | none (hand-built `CallSiteLedgerEntry` list) | `SiteCount`, `Reasons`, `Lines`, group count | green |
| ...FromRetarget_GroupsUnresolvedSites | service (pure) | same for `UnresolvedSite` with `RetargetRefusalReason` names | none | as above | green |
| ...FormatLine_CarriesFileCountAndCallSiteFixupKeys | service (pure) | the `OtherData` line carries the file, the count and the `FilePath:Line` keys | none | line contains each key (the keys are the behaviour under test) | green |
| MoveMemberToolCollateralRefusalTests.MoveMember_InstanceToNewClass_LocalReceiverCaller_IsRefusedWithUnresolvedCallSitesAndWritesNothing (changed) | tool | refuse mode returns one `UnresolvedCallSiteGroup` per file in `StructuredDetail`, a short `Detail`, and a message naming the retry mode | existing | `StructuredDetail.Count` == file count; items are `UnresolvedCallSiteGroup`; message contains `nameof(UnresolvedSitesMode.introduceThenForward)` and `callSiteFixups` | green |
| MoveMemberUnresolvedSitesTests.ForwardUnresolved_RetargetsResolvableSitesAndKeepsForwarderForTheRest (new, Tests.Tools.Basic) | tool | one caller already holds a `New` field, one does not | InMemoryWorkspace | `ChangeId` not null; resolvable caller rewritten; `[Obsolete]` forwarder stays; an `OtherData` item with `Source == OtherDataItem.Sources.MoveMemberRetarget` | green |
| ...IntroduceThenForward_IntroducesReceiverAndRemovesForwarders | tool | field holder with `new Old(ws)` initializer | InMemoryWorkspace | caller holds a `New` field; Old keeps no forwarder for the moved members; an `OtherData` item with `Source == Sources.MoveMemberRetargetChangeId` whose message is a non-empty id different from `ChangeId` | green |
| ...IntroduceThenForward_LocalHolder_KeepsForwarderAndListsGroup | tool | caller holds Old in a method local (best effort row) | InMemoryWorkspace | forwarder stays; one retarget `OtherData` line for the file; no throw | green |
| ...ForwardMode_NewClassTarget_LeavesCallersOnForwarders | tool | target class does not exist yet, forwarder is `new Target().M()` which `RetargetAsync` does not recognise | InMemoryWorkspace | no throw; move applied; callers unchanged; `OtherData` Warning item with the retarget source | green |
| ...ForwardMode_WithKeepOldMember_IsRefusedInvalidArgument | tool | `unresolvedSites != refuse` with `oldMember: keepDelegator` | InMemoryWorkspace | `InvalidArgument` code, no file changed | green |
| ...ForwardMode_WithAutoResolveCallSitesFalse_IsRefusedInvalidArgument | tool | contradictory options | InMemoryWorkspace | `InvalidArgument` code, no file changed | green |
| ...ForwardMode_PropertyMember_IsRefusedBeforeAnyWrite | tool | non-method member | InMemoryWorkspace | `TargetIneligible` code; message contains the constant `UnresolvedSitesText.ForwardModeRefuseRetry` (the wording under test); source file unchanged (only the property cause is tested; protected, virtual, partial-class and base-pull-up refusals share the same wrapper path, untested by design) | green |
| ...RetargetPhaseCompileFailure_KeepsMoveAndReportsRefusal | tool | derived `new New(ws)` does not bind (New takes `(IWs, int)`) | InMemoryWorkspace | no throw; move applied; forwarders in Old; caller unchanged; Warning `OtherData` item with the retarget source | green |
| ...DryRun_ForwardMode_RunsOnlyThePreMovePhase | tool | `dryRun: true` | InMemoryWorkspace | `DryRun == true`; no file changed; `OtherData` item with the retarget source | green |
| ...IntroduceThenForward_GenericResolvedInitializer_ReportsRegistrationFact | tool | derived `Make.Create<New>(ws)` holder, and a `forwardUnresolved` control | InMemoryWorkspace | the registration-fact `OtherData` item (retarget source) is present when a derived initializer was written (`introduceThenForward`) and absent in `forwardUnresolved` | green |
| MoveMemberToolMultiAgentRefusalTests.MultiAgent_ForwardMode_IsNotRefusedByTheModeCheck (new row; own source text with Old holding a `New` field and one instance method, and a real `MemberMoveEngine` via `CreateTools(...)`: the `[NonParallelizable]` and mode setup of the fixture are reused, but not `CreateSeamTools()`, which injects `PendingLedgerEntries` into every move result and would fire the guard) | tool | forwarding modes are allowed in MultiAgent mode (no ledger is opened) | existing fixture | no `ResultErrorException`; move applied (member in `New`; phase 2 removes the forwarder because no caller references it); `OtherData` item with the retarget source | green |
| ClaudeLeanSchemaBudgetTests (existing, raised if needed) | server | schema budget | existing | green | green |

Behaviour-to-test map: Q2 -> derive tests (Q2 revised by Q14); in-place field replacement (native to `RetargetAsync`, probe 2026-12-18) ->
`IntroduceThenForward_IntroducesReceiverAndRemovesForwarders`; Q5 -> the mode tests; Q6 -> budget test; Q7 -> existing tests unchanged plus the changed refuse-mode test;
Q8 -> group tests and the changed refusal test; Q13 -> none (non-goal). Tests asserting the old behaviour: `MoveMemberToolCollateralRefusalTests` line 245 (updated; it asserts
`Message` contains `callSiteFixups`, which stays), `MoveMemberToolMultiAgentRefusalTests` line 100 (asserts the code and the `MultiAgent mode` text, unchanged),
`PreviewInstanceMoveCallSitesTests` lines 296, 297, 1419 (engine rows, unchanged: the per-site `SuggestedFix` prose stays on the ledger entries).

## Steps
Dependencies: 1a and 1b may pair; 1c after 1b; 2 after 1a; 3 after 1c; 2 and 3 pair; 4 after 2 and 3; 5 after 2 and 4; 7 after 4; 5 and 7 pair (disjoint files); 6 after 4 and 5; 8; 9.
Each pair is disjoint in files; the dispatcher builds once per pair.

### Step 1a - Contract skeleton: enum and DTO (pairs with 1b)
- Files: `RoslynSentinel.Services.Basic/Refactoring/UnresolvedSitesMode.cs` (new; also holds `internal static class UnresolvedSitesText` with `internal const string ForwardModeRefuseRetry`); `RoslynSentinel.Services.Basic/Refactoring/UnresolvedCallSiteGroup.cs` (new).
- Depends on: none.
- Effect: text-neutral (new members unused).
- Change: `UnresolvedSitesMode.cs`: namespace `RoslynSentinel.Services.Basic.Refactoring`, `[JsonConverter(typeof(JsonStringEnumConverter))] public enum UnresolvedSitesMode { refuse, forwardUnresolved, introduceThenForward }`
  with XML doc comments per value as `MoveMemberOldMember` does (`Common/ToolEnums.cs:46`; the meanings go into the tool parameter `[Description]` in Step 4). `UnresolvedCallSiteGroup.cs`: `public sealed record UnresolvedCallSiteGroup(string FilePath, int SiteCount, IReadOnlyList<UnresolvedReasonCount> Reasons, IReadOnlyList<int> Lines, IReadOnlyList<string> Candidates, string SuggestedFix)`,
  `public sealed record UnresolvedReasonCount(string Reason, int Count)` and `public static class UnresolvedCallSiteGroups` with `FromLedgerEntries(IReadOnlyList<CallSiteLedgerEntry> entries, string suggestedFix)` and
  `FromRetarget(IReadOnlyList<UnresolvedSite> sites, string suggestedFix)` (both return `IReadOnlyList<UnresolvedCallSiteGroup>`) and `FormatLine(UnresolvedCallSiteGroup group)` returning `string`; bodies
  `throw new NotImplementedException(); // TODO: implement (Step 2)`. The creating call's `reason` carries:
  `NEW-DTO: UnresolvedCallSiteGroup, UnresolvedReasonCount (Item, Services.Basic.Refactoring) / Evaluated: CallSiteLedgerEntry - per-site, no per-file aggregation; UnresolvedSite - keyed on RetargetRefusalReason, Engines layer; MoveSetErrorGroup - move-set diagnostics, not call-site statuses / Wire impact: errorData.structuredDetail items change from CallSiteLedgerEntry to the group (per-site BlockReason and BrokenExpression leave the wire on the refuse path; candidates are a per-file union, not mapped to sites)`.
- Done when: `Build` 0 errors; `Search(mode: text, query: "NotImplementedException", fileGlob: "RoslynSentinel.Services.Basic/Refactoring/UnresolvedCallSiteGroup.cs")` lists exactly the three stub bodies.
- Defaults: enum value names exactly as above; unspecified behaviour is a RESCOPE.
- Effort: S (`implementer`).
- Done: e25c059c

### Step 1b - Name the cancellation token argument at the seven `RetargetAsync` callers (pairs with 1a)
- Files: `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs` (`:748`); `RoslynSentinel.Tests.Engines.Basic/` `ForwarderRetargetEngineTests.cs` (`:101`), `ForwarderIntroduceTests.cs` (`:182`), `ForwarderCleanupTests.cs` (`:96`, `:309`), `ForwarderRetargetSiteTests.cs` (`:261`), `ForwarderDetectionTests.cs` (`:407`).
- Depends on: none.
- Effect: text-neutral (migration-first: names the last argument so Step 1c can insert a parameter before it without breaking callers).
- Change: in each call to `ForwarderRetargetEngine.RetargetAsync` change the final positional token argument (`cancellationToken` or `CancellationToken.None`) to `cancellationToken: <same expression>`. Verify the 7 sites with `Search(mode: references, query: "RetargetAsync", containerName: "ForwarderRetargetEngine")` before and after; no other edit.
- Done when: `Build` 0 errors; the 7 call sites use `cancellationToken:`.
- Defaults: sweep as a repeated `ReplaceSnippet` batch, one per site; a site not found by snippet is reported, not guessed.
- Effort: S (`implementer-sweep`, tier 1: 6 files, 7 call sites, 2 projects).
- Done: ff1cc0ea

### Step 1c - Engine plumbing: `deriveInitializers` and the new refusal reason
- Files: `RoslynSentinel.Engines.Basic/ForwarderRetargetResult.cs`; `RoslynSentinel.Engines.Basic/ForwarderRetargetEngine.cs`; `RoslynSentinel.Engines.Basic/TestRefactor/FixtureFieldIntroducer.cs`.
- Depends on: Step 1b.
- Effect: text-neutral (parameter defaults to false, unused until Step 3).
- Change: append `InitializerNotDerivable` as the last member of `RetargetRefusalReason` (`ForwarderRetargetResult.cs:18`, after `OverlappingEdit`); insert `bool deriveInitializers = false` between `removeForwarders` and `cancellationToken` in `RetargetAsync`
  (`ForwarderRetargetEngine.cs:30`; every caller names its token after Step 1b); insert `bool deriveInitializers` before `cancellationToken` in `FixtureFieldIntroducer.PlanAsync` (`:30`) and pass it from `ForwarderRetargetEngine.cs:~66` (its only caller). The parameter is not read yet.
- Done when: `Build` 0 errors, no new warnings versus `docs/known-build-warnings.*.txt` (leave the parameter unused; if the build reports an unused-parameter warning, add `_ = deriveInitializers; // TODO: use in Step 3`).
- Defaults: parameter order exactly as stated.
- Effort: S (`implementer`).
- Done: 7fb4a4aa

### Step 2 - Group builders and their tests (pairs with Step 3)
- Files: `RoslynSentinel.Services.Basic/Refactoring/UnresolvedCallSiteGroup.cs`; `RoslynSentinel.Tests.Services.Basic/UnresolvedCallSiteGroupsTests.cs` (new; the project that holds `BatteryTwentyFourTests`).
- Depends on: Step 1a.
- Effect: text-neutral (no callers yet).
- Change: implement the three builders. `FromLedgerEntries`: group by `FilePath` (ordinal, ascending); `Reasons` = count per `CallSiteStatus.ToString()` ordered by name; `Lines` ascending distinct; `Candidates` = the distinct `CandidatesInScope` names across the file's entries (ordinal; empty for `FromRetarget`), so an ambiguous row can still be fixed up; `SiteCount` = entries; `SuggestedFix` = the argument.
  `FromRetarget`: same with `RetargetRefusalReason.ToString()`. `FormatLine`: one line `"<FilePath>: <SiteCount> site(s) (<reason>=<n>, ...); callSiteFixups keys: <FilePath>:<line>, ..."` (the full path stays the literal key). Tests per the test table (3 tests); `test-writer` writes them after the bodies.
- Done when: `Build` 0 errors; no `NotImplementedException` in the file; dispatcher: `RunTest` on `UnresolvedCallSiteGroupsTests` passes.
- Defaults: path comparison ordinal; a tie goes to the lower-risk option.
- Effort: S.
- Done: 89c7e83a

### Step 3 - Derive the initializer per holder (pairs with Step 2)
- Files: `RoslynSentinel.Engines.Basic/TestRefactor/FixtureFieldIntroducer.cs`; `RoslynSentinel.Engines.Basic/ForwarderRetargetEngine.cs`; `RoslynSentinel.Tests.Engines.Basic/ForwarderDeriveInitializerTests.cs` (new).
- Depends on: Step 1c.
- Effect: behaviour-changing only when `deriveInitializers` is true (nothing passes it yet).
- Change:
  - `PlanAsync`: where `initializerTemplates.TryGetValue(forwarder.TargetType.Name, ...)` fails (`FixtureFieldIntroducer.cs:137`) and `deriveInitializers` is true, derive the new initializer from the holder's own initialization source (`FindInitializationSourceAsync`, `:261`):
    when the source is an `InvocationExpression` whose generic method name has exactly one type argument binding to the old class, or an explicit-type `ObjectCreationExpression` whose type binds to the old class, the new initializer is that expression's text with that one type node replaced by the target type name; the derived text is used verbatim: `TryAddPlanAsync` (`~:425-435`) takes a flag (or the finished text) and skips its unconditional `ExpandTemplate` call for a derived initializer, and `PlanAsync` is called with an empty template map. Any other initializer expression that is an invocation or creation (no type argument, `new(ws)`, several type arguments) is refused with `RetargetRefusalReason.InitializerNotDerivable`
    (related name = the initializer text) and nothing is written for that holder. A source that is not an invocation or creation (for example `x ?? new Old(ws)`) keeps today's `HolderNotSupported` (`:121`). An explicit template entry for the type name still wins. A derived initializer is per holder, never shared by type name
    (probe 2026-12-18: one template per type silently rewrote the factory holder).
  - `ForwarderRetargetEngine`: `PlanAsync` is called only when `introduceInitializers is { Count: > 0 }` (`~:64-66`): also call it, with an empty template map, when `deriveInitializers` is true.
  - Tests: the seven engine tests of the test table (`test-writer` after the logic, same step).
- Done when: `Build` 0 errors; dispatcher: `RunTest` on `ForwarderDeriveInitializerTests`, `ForwarderIntroduceTests`, `ForwarderRetargetEngineTests`, `ForwarderRetargetSiteTests`, `ForwarderCleanupTests`, `ForwarderDetectionTests` passes (existing behaviour unchanged).
- Defaults: the compile gate of the apply checks a derived `new New(..)` initializer; a generic-helper shape compiles for any type and is reported (Step 4(5), Q16); the field name stays the engine's current choice; a tie goes to refusing the holder.
- Effort: M (`implementer-senior`; subtle Roslyn rewrite; evidence: probe 2026-12-18, `Make.Create<New>({oldArgs})` retargeted the three field-holder shapes in place and built green).
- Done: a993930d. Note: the derived type text is the target type's minimal display string at the source position (so a namespace-qualified target compiles), not the bare `Name`; `TryAddPlanAsync` takes `bool templateIsDerived` after `template`.

### Step 4 - The `unresolvedSites` parameter and the composition
- Files: `RoslynSentinel.Tools.Basic/CoreRefactoringTools.cs`; `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs`; `RoslynSentinel.Common/OtherDataItem.cs` (two constants in the existing `OtherDataItem.Sources`).
- Depends on: Steps 2 and 3.
- Effect: behaviour-changing, opt-in (default `refuse` = today's behaviour).
- Change:
  - `OtherDataItem.Sources` gets `MoveMemberRetarget` and `MoveMemberRetargetChangeId`.
  - Tool and service `MoveMemberTool` get `UnresolvedSitesMode unresolvedSites = UnresolvedSitesMode.refuse` after `createStaticTarget` and before `cancellationToken` (all existing callers use named arguments after the first six: verified by `Search(mode: references)`; the tool wrapper call at `CoreRefactoringTools.cs:66` is edited to pass it).
    The tool parameter's `[Description]` lists the three values with meanings (refuse: report unresolved call sites and write nothing; forwardUnresolved: move with a kept `[Obsolete]` forwarder, then retarget the call sites that already hold a receiver of the new type and leave the rest on the forwarder; introduceThenForward: also add a receiver field of the new type to callers whose holder field has a creation initializer; methods only; needs `oldMember: remove`).
  - Descriptions that the new mode makes false are edited in the same step: the `forwarderReceiver` parameter text ("refused with remove": valid with a forwarding mode) and the sentence calling `MoveMember` a single atomic change (the forwarding modes apply the move and the retarget as two changes).
  - Service `RetargetForwarderCallersTool` (`CoreRefactoringService.cs:744`; not the tool wrapper's schema) gets `bool deriveInitializers = false` before `cancellationToken`, passed to `RetargetAsync`; the wrapper call at `CoreRefactoringTools.cs:78` is edited to name its token (`cancellationToken: cancellationToken`).
  - In service `MoveMemberTool`, when `unresolvedSites != refuse`:
    (1) refuse with `InvalidArgumentException` (before any write) when `oldMember != remove` (fact: the forwarding modes run the move with a kept forwarder themselves; retry with `oldMember: remove`) or when `autoResolveCallSites` is false (fact: the modes resolve call sites); there is no MultiAgent refusal (phase 1 is a keep-mode move, so `PendingLedgerEntries` is empty and the existing guard at `:~634-646` does not fire);
    (2) run the method recursively (wrapping phase 1: a `TargetIneligibleException` from the keep-mode eligibility check is caught and rethrown as a `TargetIneligibleException` whose message is `unresolvedSites '<mode>' needs members that can keep a forwarder: ` + the engine's message + ` ` + the constant `UnresolvedSitesText.ForwardModeRefuseRetry` (new in Step 1a, `internal`; Tests.Tools.Basic sees it through the existing `InternalsVisibleTo`; text: `Retry with unresolvedSites: refuse (oldMember stays remove there).`, standing alone whatever precedes it), so the retry fits a caller who passed remove; an `InvalidArgumentException` from phase 1 (forwarder receiver, whose retry `forwarderReceiver` is usable here) passes through unchanged) with `oldMember: keepAsDeprecatedWrapper`, `unresolvedSites: refuse`, `callSiteFixups: null` (keep modes rewrite no callers) and everything else as given; keep-mode eligibility applies (non-method members throw `TargetIneligible` before any write);
    (3) when `dryRun`, return that summary plus an `OtherDataItem(Sources.MoveMemberRetarget, "retarget phase not previewed (it runs after the move applies)", Info)`;
    (4) otherwise call `RetargetForwarderCallersTool(reason, sourceFilePath, sourceClassName, memberNames, callSiteFixups, introduceInitializers: null, removeForwarders: true, dryRun: false, returnDiff, deriveInitializers: unresolvedSites == introduceThenForward, cancellationToken: cancellationToken)`;
    (5) return the phase 1 summary with `AffectedFiles` unioned with phase 2's and `OtherData` appended: one `Sources.MoveMemberRetargetChangeId` item whose message is the second change id only; one `Sources.MoveMemberRetarget` Info item with the counts (retargeted, introduced fields, removed forwarders) and the reverse undo order ("undo <second> first, then <first>"; probe 2026-12-18: undo is refused out of order); one `Sources.MoveMemberRetarget` Info item per file from `UnresolvedCallSiteGroups.FormatLine(...FromRetarget(...))` for the sites still unresolved (their forwarders stay `[Obsolete]`); when forwarders were removed, one note stating that the old class keeps its receiver field of type `<TargetType from the removed ForwarderDisposition>`; and, when `IntroducedFields.Count > 0` (a derived initializer was written; `RemovedHolderFields` can be non-empty without derivation, so it is not used), one Info item stating that derived initializers keep each holder's creation shape with the type swapped and that a generic-helper shape (`Create<New>(..)`, `GetRequiredService<New>(..)`) resolves the new type at runtime and compiles for any type argument, so the new type must be registered or constructible there (the note is unconditional per run: the result carries no initializer shape; DI registration is a non-goal, Q13);
    (6) catch `ResultErrorException` and `TargetIneligibleException` from phase 2 (compile-gate refusal, `NoForwardersFound` for a `new Target()` forwarder): return the phase 1 summary with a Warning `Sources.MoveMemberRetarget` item carrying the refusal's `ErrorCode` and message and the fact that the move stays applied and the forwarders remain (never rethrow, no raw exception text).
  - `forwarderReceiver` passes through to phase 1. The old class needs a field of the new type or `forwarderReceiver` (today's rule, `MemberMoveEngine.cs:2243-2273`); the existing refusal names the retry. `// TODO:` markers for: `dryRun` shows phase 1 only (which sites stay on forwarders is unknown until the move applies); moved-effect recording is skipped in keep mode; `LineChanges`/`EditSpans` and `Diff` cover phase 1 only; signature-form `memberNames` are passed as given.
- Done when: `Build` 0 errors; ratchet count for `CoreRefactoringService.cs` unchanged (no new `new ResultErrorException(`); dispatcher: `RunTest` on `MoveMemberKeepDelegatorTests`, `MoveMemberRefusalTests`, `MoveMemberSuccessTests`, `RetargetForwarderCallersToolTests`, `ToolHintRatchetTests` passes.
- Defaults: severities Info except the phase 2 refusal (Warning); `autoStage` as is; a phase 2 outcome with `RefusedMembers` is reported as an `OtherData` line, not an error; unspecified behaviour is a RESCOPE.
- Effort: M (`implementer-senior`).
- Done: 6211602e (one commit with Steps 5 and 7). Notes: the composition is the private `MoveMemberWithForwardingAsync` in `CoreRefactoringService`; the phase 2 warning text caps the refusal message at 600 characters (a compile-gate message can carry paths); the forwarder-removal note names no tool (`ToolHintRatchetTests` flags a hand-written tool name): it states the receiver field stays and can be removed once nothing references it.

### Step 5 - Refuse-mode error: grouped, short, names the retry
- Files: `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs`; `RoslynSentinel.Tests.Tools.Basic/MoveMemberToolCollateralRefusalTests.cs`.
- Depends on: Steps 2 and 4.
- Effect: behaviour-changing (wire, refusal path only): `UnresolvedCallSites` `StructuredDetail` becomes one `UnresolvedCallSiteGroup` per file instead of one row per site; `Detail` shrinks to a one-line pointer; the message names the retry. 118 KB for 63 sites becomes about 19 group items (estimate; verify with the changed test).
- Change: in `UnresolvedCallSitesError` (`CoreRefactoringService.cs:116`) replace `unresolvedEntries.Cast<object>()` by `UnresolvedCallSiteGroups.FromLedgerEntries(entries, retryText)` and build `detail` as `"<N> call site(s) in <M> file(s); see structuredDetail"`. The retry sentence has one definition
  (a private static helper `UnresolvedCallSitesRetrySentence()` beside the method, distinct from the Step 4 constant `UnresolvedSitesText.ForwardModeRefuseRetry`, built as prose from `nameof(UnresolvedSitesMode.introduceThenForward)` / `nameof(UnresolvedSitesMode.forwardUnresolved)`, with no tool-call syntax (no `MoveMember(`), so `ToolHintRatchetTests` and `docs/known-handwritten-tool-hints.txt` stay green; `ToolCallHint.Call` is not used because it would render placeholders for every required parameter): `Retry with unresolvedSites: "introduceThenForward" or "forwardUnresolved" (methods only; a non-method member or a keep-ineligible method is refused with its reason, and a new target class leaves callers on forwarders), or callSiteFixups keyed "FilePath:Line" (FilePath is the literal path listed above).`
  The existing sentence at `:122` is replaced by it, and the inline `new ResultError(FailureCode.UnresolvedCallSites, ...)` at `:676` reuses the helper for its sentence and gets `// TODO: group by file like UnresolvedCallSitesError`. The MultiAgent caller (`:646`) uses the same helper for the retry sentence and its own premise sentence changes from "needs a multi-step edit, which is refused here" to "would leave a scoped ledger of unresolved call sites that another agent could edit around, so nothing was written" (the forwarding modes open no ledger and work in MultiAgent mode); it keeps the phrase `MultiAgent mode`, so the assertion at `MoveMemberToolMultiAgentRefusalTests` line 100 is unchanged. Keep the message's fact that the move was rejected. Update the test at line 245 per the test table.
- Done when: `Build` 0 errors; dispatcher: `RunTest` on `MoveMemberToolCollateralRefusalTests`, `MoveMemberToolMultiAgentRefusalTests`, `BatteryTwentyFourTests`, `ToolHintRatchetTests` passes; the ratchet count stays 14.
- Defaults: do not change the key format; unspecified wording is facts only.
- Effort: S (`implementer`).
- Done: 6211602e. Notes: the refuse-mode test is tagged `[Category("MessageTextSubject")]` (the named retry mode is the behaviour under test; the `LongMessagePins` ratchet counts a Message fragment assert otherwise), which also exempts its older `callSiteFixups` assert from the count, so `docs/known-long-message-pins.txt` went 5 -> 4 for that file; the asserts are unchanged. The `FilePath:*` / `*` wildcard sentence of the old refusal text is gone (the plan's retry sentence replaces it; the keys stay accepted). The inline `SkippedCallSites` refusal reuses the retry sentence, `// TODO:` and INBOX line added for grouping it by file.

### Step 6 - Tool tests
- Files: `RoslynSentinel.Tests.Tools.Basic/MoveMemberUnresolvedSitesTests.cs` (new); `RoslynSentinel.Tests.Tools.Basic/MoveMemberToolMultiAgentRefusalTests.cs` (one new row).
- Depends on: Steps 4 and 5.
- Effect: text-neutral.
- Change: the ten tool tests of the test table in `MoveMemberUnresolvedSitesTests` plus the MultiAgent row, fixtures patterned on `MoveMemberKeepDelegatorTests` (Old with a `New` field, caller shapes from the probe: `[SetUp]` field, local).
- Done when: dispatcher: `RunTest` on `MoveMemberUnresolvedSitesTests` and `MoveMemberToolMultiAgentRefusalTests` passes.
- Defaults: a fixture shape not reproducible in-process drops that row with a one-line note in the report (best-effort rows: local holder, compile failure).
- Effort: S-M (`test-writer`).
- Done: 5e30ebb6. Notes: the file also holds a `forwardUnresolved` generic-holder control (no registration fact); the registration-fact item is identified by the retarget-source item count (3 with `introduceThenForward`, 2 in the control) because no structured field marks it; the MultiAgent row asserts the moved member in `New` and no forwarder left (phase 2 removes a forwarder no caller references), which corrected the table text.

### Step 7 - Schema budget raise (pairs with Step 5; lands in the same commit as Steps 4 and 5)
- Files: `RoslynSentinel.Tests.Server/ClaudeLeanSchemaBudgetTests.cs`; `docs/generated/architecture_tools.md` (regenerated).
- Depends on: Step 4.
- Effect: text-neutral (test constants).
- Change: the dispatcher runs `ClaudeLeanSchemaBudgetTests` first and passes the measured total to the implementer (implementers never run tests); read the measured total from the test's size report (`.roslynsentinel/schema-sizes/*.txt` written by `WriteSizeReport`) or from the failure message; if it fits the current headroom (about 200 characters at 2026-12-15) leave the constants and report; otherwise set `AdvancedTotalBudget` (`:56`) and `BasicTotalBudget` (`:66`) to measured + 200 (pre-authorized by the owner on 2026-12-18),
  adding the dated `// Raised 52874 -> <new> on <date> (MoveMember unresolvedSites)` comment above each. If the per-tool max (5000; MoveMember about 3112 on 2026-11-10) trips, stop and report (RESCOPE). Step 4 edits the tool description sentence that `docs/generated/architecture_tools.md:68` quotes, so regenerate it with `scripts/Generate-ArchitectureMap.ps1` and run `ArchitectureDocFreshnessTests`.
- Done when: dispatcher: `RunTest` on `ClaudeLeanSchemaBudgetTests` and `ArchitectureDocFreshnessTests` passes.
- Defaults: raise formula measured + 200 only; character unit; both constants together.
- Effort: S (`implementer`).
- Done: 6211602e. Measured claude-lean total 53582 (Advanced and Basic) against budget 52874; new budget 53782 (measured + 200); MoveMember schema 4163 of the 5000 per-tool budget. The growth (about 700-900 characters) is larger than the 250-365 estimate: parameter description plus the two edited descriptions. Tool-surface goldens (Harness 12 files, ModelEval 1) and `docs/generated/architecture_tools.md` regenerated in the same commit.

### Step 8 - Leftover stubs and the area test pass
- Files: none edited unless a stub remains.
- Depends on: Steps 6 and 7.
- Effect: text-neutral.
- Change: `Search(mode: text, query: "NotImplementedException", fileGlob: <each file of Steps 1a-5>)` returns none of this plan's stubs; dispatcher `RunTest` on: `ForwarderIntroduceTests`, `ForwarderRetargetEngineTests`, `ForwarderRetargetSiteTests`, `ForwarderCleanupTests`, `ForwarderDetectionTests`,
  `ForwarderDeriveInitializerTests`, `UnresolvedCallSiteGroupsTests`, the `MoveMember*` tool test classes, `PreviewInstanceMoveCallSitesTests`, `MoveMemberStaticnessTests`, `MoveMemberOverloadFallbackTests`, `MoveMemberOverloadCallSiteIsolationTests`, `LayeringRatchetTests`, `ResultErrorExceptionRatchetTests`. Never a solution-wide unfiltered run.
- Done when: no stub; every listed class passes (a failure is reported as new; the three known cref tests are compared with the pre-Step-1a baseline).
- Defaults: none.
- Effort: S (dispatcher).
- Done: no stub in the plan's files; no commit (nothing edited). Runs at HEAD 5e30ebb6: Tests.Engines.Basic `Forwarder*|MoveMember*` 163/163 (includes `MoveMemberStaticnessTests`); Tests.Battery.Basic `MoveMember*|PreviewInstanceMoveCallSitesTests` 127/127 (overload and isolation tests included), the three cref-retarget tests 4/4; Tests.Tools.Basic `MoveMember*|RetargetForwarderCallers*` 126/126; Tests.Services.Basic `UnresolvedCallSiteGroupsTests|BatteryTwentyFour*` 4/4; Tests.Ratchets (all, with `LayeringRatchetTests`, `ResultErrorExceptionRatchetTests`) 125 passed, 1 skipped, 0 failed; Tests.Server `SchemaBudget|ArchitectureDocFreshness|Ratchet` 57 passed, 32 skipped (regeneration tests that need an env var), 0 failed. No failure.

### Step 9 - Close-out (dispatcher, docs)
- Files: `docs/current/TODO.md` (move the TOOL-GAP line to `CLOSED.md` with the commit hashes), `docs/current/INBOX.md` (one line: `RetargetForwarderCallers` unresolved text offers no retry call when no `introduceInitializers` is given, probe 2026-12-18; and the unused old-class receiver field after forwarder removal), `docs/current/plans/plan_change_signature_phase_extraction.md` (a note that its Steps 4 and 6 can use `unresolvedSites: "introduceThenForward"` after a `ChangeSignatureEngine` field is added to `SignatureEditEngine`, with the limits in "Risks"; coordinate with session 0a5f6378 via `SendMessage` first).
- Depends on: Step 8.
- Effect: docs only.
- Done when: the plan's Status is IMPLEMENTED with the hashes and `Closes: plan_movemember_unresolved_call_sites` is on the last commit.
- Defaults: none.
- Effort: S.
- Done: the closing commit (trailer `Closes:`). Notes: TODO.md line moved to CLOSED.md with `scripts/Close-TodoItem.ps1`; two INBOX lines added; the peer session 0a5f6378 was messaged (by tab name) and the note in `plan_change_signature_phase_extraction.md` keeps that plan's 2026-12-18 ruling (`unresolvedSites` stays `refuse` in Steps 4 and 6) instead of recommending the new mode, because the Step 9 wording and the ruling conflict.

## Out of scope
- Constructor-parameter retype with cascade (the unbuilt retype-cascade design), a strict "introduce or fail" mode, introducing a field into the old class, non-method members in the forwarding modes,
  a single atomic apply of both phases (a `Solution` overload of `RetargetAsync`), DI registration of the new type, the `RetargetForwarderCallers` standalone tool's refusal wording (INBOX line in Step 9).

## Risks and open decisions
- Q13 (implementer default, stands): DI registration of the new type is a non-goal.
- Known limits of the forwarding modes (reported, hand-fixed or left on forwarders; `// TODO:` where code exists): calls to moved members from inside the old class are `InsideOldClass` in `RetargetAsync` (remove mode rewrites them natively), so those forwarders stay;
  `callSiteFixups: "new"` is refused in phase 2 as `NonSimpleReceiver`; a new target class (`new Target()` forwarder) is not recognised, so all callers stay on forwarders; locals, parameters, factory calls, ctor-injected `??` holders, inline `new`, inline `provider.GetRequiredService<T>().M()` and static helpers taking the old type (`NonSimpleReceiver`) stay on forwarders; when other references to the old holder remain the derived field is a sibling, so the caller holds two instances (the engine requires that moved members use no unmoved instance state; state inside the target is per instance); the old class needs a receiver field or `forwarderReceiver` first.
- Two applies (two change ids, no grouping, undo only in reverse; probe 2026-12-18): reported in the response; a later atomic apply is option C of Q14.
- The compile gate checks a derived `new New(..)` initializer (a mismatch refuses phase 2 and leaves the move applied with forwarders, test row `RetargetPhaseCompileFailure_KeepsMoveAndReportsRefusal`); a derived `Create<New>(..)` / `GetRequiredService<New>(..)` initializer compiles for any type and fails at runtime if the type is not registered, which the response reports (Step 4(5)); owner acceptance is Q16.
- The nightly cref-retarget failures (baseline) share `MemberMoveEngine` with this area but are not touched by the plan.
- Simplest alternative (checklist item 7): no parameter, the caller runs `MoveMember(keepAsDeprecatedWrapper)` then `RetargetForwarderCallers` with templates by hand. This plan adds per-holder derivation (removes the shared-template hazard), one-call orchestration, and the grouped summary; a parameter-free variant would hide a two-apply write behind the default, which Q7 rejected.

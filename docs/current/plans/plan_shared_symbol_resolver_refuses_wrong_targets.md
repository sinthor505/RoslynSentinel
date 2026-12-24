# Plan: symbol lookups go through one shared resolver that refuses wrong or ambiguous targets

**Status:** IN PROGRESS 2026-12-11. Parent of five plans: plans 1-5 are implemented (plan 5, Basic write residue, 2026-12-11); success criterion D6 (2) holds with exceptions; owner calls remain on D6 (3) and (4) (see D6 check).

**Measured 2026-12-14:** measured refusal causes and recovery after the resolver plans: [finding_ambiguous_refusals_in_practice_and_widening_coverage](../findings/closed/finding_ambiguous_refusals_in_practice_and_widening_coverage.md).

## Problem

Lookups can act on a target the caller did not name, through first-match picks and silent fallbacks.
Evidence and the site list:
[finding_lookups_pick_wrong_target_on_first_match_or_fallback](../findings/closed/finding_lookups_pick_wrong_target_on_first_match_or_fallback.md).

## Decision

All entries are owner decisions dated 2026-12-08.

- **D1: one shared resolver.** It is the standard for this repo.
- **D2: goal.** A caller gets the target it asked for or an error. The resolver checks the hit against the
  requested name, container and kind; no match is NotFound, several is Ambiguous with the candidates; it
  never widens, falls back or takes the first.
- **D3: non-goals.** Project, document and snippet-text lookups stay as they are, except `DocumentLookup`
  resolving a bare file name elsewhere. The harmless `First()` uses are not touched. The fixes in
  `cbbcbf47` are the starting point, not part of this plan.
- **D4: read-only lookups are in scope,** in steps after the writing ones.
- **D5: methods with no production caller get `[Obsolete]`** instead of migration. Done outside the plan in
  `24d2cda9` (19 methods).
- **D6: success criteria.** (1) `InlineMethod`, `InlineClass`, Member replace/remove and SafeDelete each have
  a test that fails before and passes after. (2) Every write-capable site is on the shared resolver or an
  approved exception. (3) The ratchet test catches the patterns it misses today. (4) Calls that name their
  target correctly behave as before, with no new mandatory parameter; a new selector parameter is optional
  and needed only when there is more than one candidate.
- **D7: a resolver test project with a shared ambiguity corpus,** created by this plan, holding the corpus
  and the new resolver tests. Cases cover at least: overloads; the same member name in unrelated types;
  interface member against implementation, including explicit; positional record properties including
  `R(Foo Foo)`; the same type name in two namespaces and two projects; partial and nested types; constructor
  against type name; `int a, b;`; local function against method. Each case states its input and one expected
  outcome (a symbol, NotFound, or Ambiguous with exactly these candidates); each resolver runs every case
  that fits its input kind through a small adapter. Moving existing resolver tests there is a follow-up.
  Long-term goal: test projects and classes organized into cohesive groups.
- **D8 (Q1): the resolver lives in `Engines.Core`.** Message builders that name tools stay in
  `Engines.Basic`. Old helpers get `[Obsolete]` and callers move in slices.
- **D9 (Q2): container matching is exact.** Every name segment given must match, case included; generic type
  arguments stay optional. A mismatch is NotFound listing the near candidates.
- **D10 (Q3): no interface or implementation preference.** Several declarations without a container are
  Ambiguous, each listed with the `containerName` to pass. `NameTargetLookupTests.cs:40` changes. This also
  makes caller search by name Ambiguous where it preferred the class member (`PreferClassMember`).
- **D11 (Q4): a mismatching `contextSnippet` is an error,** also with a single candidate.
- **D12 (Q5): a docCommentId without a parameter list still resolves a sole method,** but a wrong generic
  arity is refused and the note is reported by preview too.
- **D13 (Q6): only a bare file name may resolve by name,** to the real file and with a note on writes; a
  full path that does not exist is NotFound.
- **D14 (Q7): constructor-over-type default stays for reads;** writes are Ambiguous without `preferredTarget`.
- **D15 (Q16): Member(remove) and attribute edits no longer prefer the type over its constructor:** Ambiguous.
- **D16 (Q8): adding a constructor parameter is Ambiguous** when there are several constructors.
- **D17 (Q9): ReplaceRange's repeated `lastLineText` rule stays** (a text anchor, not a symbol lookup).
- **D18 (Q10): IntroduceParameterObject keeps the interface-family rewrite;** a snippet or parameter name
  that matches nothing is an error.
- **D19 (Q17): variable trace is Ambiguous or NotFound,** listing the candidate lines.
- **D20 (Q18): SyncTypeAndFilename is Ambiguous** when there are several types and none is named.
- **D21 (Q19): ExtractLocalVariable refuses partial expression text,** listing the whole expressions.
- **D22 (Q11): Steps 5c-5g of the unknown-parameter plan move into this plan.**
- **D23 (Q12): this plan runs after the result envelope plan finishes.**
- **D24 (Q13): build both selectors.** `containerName`/`contextSnippet` where a tool lacks them, and the
  `selectedHash` design of [plan_ambiguity_selected_hash](closed/plan_ambiguity_selected_hash.md), which this plan
  absorbs. The hash starts hidden (owner: "likely start with the selectedHash as JsonIgnore"); evals decide
  which method works best. Reason: untested, and another tool's `confirmationCode` field had models guessing.
- **D25 (Q14): this plan takes the lookup half of the central-helpers plan;** engines throw facts and the
  tool layer writes the text. The rest of that plan stays parked.

- **D26 (Q20): one startup setting, off by default,** reveals the `selectedHash` parameter (schema hide
  rule), the `Hash` field, the hash text and the retry hints together; modelled on `LiftRenamesOptions`.
- **D27 (Q21): the selector eval is a follow-up plan** with its own arms and thresholds. This plan ends when
  both methods and the setting are built and tested.

- **D28 (Q22): three plans,** run in order; the source-text selectors move into the first.
- **D29 (Q23): a namespace is a valid `containerName` for a type target.**
- **D30 (Q24): an operation that must change an interface and its implementations together treats the family
  as one target.** Unrelated same-named declarations stay Ambiguous. Correction (2026-12-08): the example
  behind this question was wrong. `OptimizeToValueTaskAsync` changes one method only
  (`AsyncOptimizationEngine.cs:65-130`), so the rule applies to `IntroduceParameterObject` alone.

- **D31 (Q25): `ChangeSignature` on an interface-and-implementation pair gives its refusal directly,** with no
  Ambiguous round trip. Changing both together is a TODO.md entry.

- **D32: no new selectors for the low-use tools** (code transforms, `AnalyzeMethod`, `GetMethodComplexity`,
  asyncify). Owner: "F13 is unused/experimental - so we can just ignore that (leave it how it is)". Their
  lookups keep today's behaviour through an `[Obsolete]` helper, so removing the preference elsewhere does not
  wait for them. This replaces the foundation plan's Step F13 and narrows D24's source-text selectors.
  Usage per `finding_tool_surface_usage_review`: Low (transforms: Very low). The asyncify tools write.
  Clarified by the owner: these four tool groups are unused and are not moved at all by this work, so the
  foundation plan's async container-filter step (F12) is dropped too.

- **D33 (Q26): `Member(remove)` honours `preferredTarget` in the foundation plan,** so a caller who says
  class or constructor is not refused as ambiguous.
- **D34 (Q27): D25 (engines throw facts, the tool layer writes the text) belongs to plan 3.**
- **D35 (Q28): the `Member(remove)` caller precheck that ignores `containerName` is fixed in plan 3.** It can
  refuse a correct removal but cannot cause a wrong write.
- **D36 (Q29): a selector for `InlineParameter` belongs to plan 2.** Until then it keeps today's pick through
  the `[Obsolete]` helper.
- **D37 (Q30): `SummaryComment` add and remove have no `preferredTarget` default,** in the foundation plan. A
  type plus its own constructor is Ambiguous until the caller says class or constructor, or selects with the
  container or snippet; a type with no declared constructor still resolves. View keeps the constructor default
  (D14).
- **D38: an explicit `preferredTarget: constructor` on a type that declares no constructor is refused** (NotFound,
  naming the type and `preferredTarget: class`) for the writes `Member(remove)` and `SummaryComment` add/remove.
  This is an application of D2 (never widen or fall back); the owner accepted it when approving plan 1. An
  omitted `preferredTarget` still resolves the type; view and `ReadFile` are unchanged.

Plan 2 additions (2026-12-09, [plan_resolver_writing_tools](./closed/plan_resolver_writing_tools.md)):

- **D19 moves to plan 3 (plan 2 Q2).** `TraceVariableLifetime` is a read-only tool, so plan 3 owns it with the other read sites.
- **D36 reopened (plan 2 Q3).** Its premise, a selector for `InlineParameter`, was moot: that kind throws NotImplemented after
  resolving. Plan 2 instead gave `Inline` optional `containerName`, `contextSnippet`, `lineBefore`, `lineAfter` for the kinds method,
  field and variable; `parameter` stays NotImplemented.

Plan 3 design amendments (2026-12-09, [plan_resolver_selector_parameters](./closed/plan_resolver_selector_parameters.md)):

- **D24 amended: the `selectedHash` half is dropped.** Owner: a hash selector system is "much more complex for and unproven success,
  versus just giving the model more optional params for narrowing". The container and snippet selectors stay; signature selection
  is a signature inside `methodName` (no separate parameter). The `candidateId` design is parked in
  [idea_short_symbol_ids](../ideas/idea_short_symbol_ids.md) as an eval arm (D27).
- **D26 removed:** no startup setting, hidden parameter, `Hash` field or hint text.
- **D28 amended: four plans.** Plan 3 is narrowing parameters and D35; plan 4 is the read side, D19, helper deletion and the ratchet.
- **D25 and D34 reopened:** the typed-facts message path is not built here and returns to roadmap Phase 5 ("no `ToolCallHint` in
  `Engines.*`"). Owner: "I don't want to build a lot of complex machinery where it's not needed (i.e. repo-wide)."
- **Selector gaps are a documented known issue:** a `CLAUDE.md` bullet and
  [reference_selector_gap_options](../references/reference_selector_gap_options.md) (created by plan 3, Step 1). Tools get a
  missing narrowing parameter when a gap bites; no surface-wide sweep. Evidence:
  [finding_recorded_ambiguous_results_are_mostly_overloads](../findings/closed/finding_recorded_ambiguous_results_are_mostly_overloads.md).

Plan 4 amendments (2026-12-10, [plan_resolver_reads_and_ratchet](./closed/plan_resolver_reads_and_ratchet.md)):

- **D28 amended: five plans.** The open Basic write-side picks are plan 5 (plan 4 Q17).
- **D6 exceptions:** the ratchet limits (plan 4 Q8, criterion 3) and the Advanced and Experimental write picks (plan 4 Q9, criterion 2).
- **D10 amended (plan 4 Q40):** in usage search, one override or implementation family is one target.
- **D14 superseded for reads (plan 4 Q31, Q34):** `ReadFile(memberName)` and `Member(view)` with `preferredTarget` omitted are
  Ambiguous over other same-named matches by default; a startup setting restores "the type wins".
- **Usage search and view selectors are named `containerName` on every tool (plan 4 Q35, Q38);** `containingType` is gone.

## Progress

| Plan | Content | State | Effort |
| --- | --- | --- | --- |
| 1 [plan_resolver_foundation](./closed/plan_resolver_foundation.md) | test project, move, containers, preference, three write fixes | done 2026-12-09 | L |
| 2 [plan_resolver_writing_tools](./closed/plan_resolver_writing_tools.md) | wrong-target write paths, D11-D21 (D19 moved to plan 3), D36 reopened as `Inline` selectors, side defects | done 2026-12-09 | U |
| 3 [plan_resolver_selector_parameters](./closed/plan_resolver_selector_parameters.md) | signature inside `methodName` for `GetMethodSource` and `ChangeSignature`, `containerName` on `ChangeSignature`, `containingType` on `FindReferences`, D35, selector-gap reference doc and `CLAUDE.md` line | done 2026-12-10 | M |
| 4 [plan_resolver_reads_and_ratchet](./closed/plan_resolver_reads_and_ratchet.md) | read-side picks, retry call per candidate row, `TraceVariableLifetime` (D19), `Search(references/callers)` signature and `symbolKind`, `containerName` on every tool, ratchet | done 2026-12-11 (`890c7095..13904f54`) | L |
| 5 [plan_resolver_write_residue](./closed/plan_resolver_write_residue.md) | Basic write-side picks ("Plan 5 inputs" and Q18-Q21 in plan 4): 10 wrong-target write fixes, 35 ad-hoc picks migrated onto shared helpers, the rest of the Basic table classified in [finding_write_capable_symbol_picks_remaining](../findings/closed/finding_write_capable_symbol_picks_remaining.md) | done 2026-12-11 (`04555a45..23abe969`) | L |

## D6 check

Checked 2026-12-11 against source and docs at plan 4's close; no test was run for this check (plan 4 records a full green suite
at `13904f54`).

| D6 criterion | Verdict | Evidence |
| --- | --- | --- |
| (1) tests for `InlineMethod`, `InlineClass`, Member replace/remove, SafeDelete | holds | The tests exist: `SafeDeleteTargetTests`, `BugFixTests.InlineMethod_InterfaceMemberDeclaredFirst_RemovesOnlyTheInlinedMethod`, `BatteryThirtyOneTests.InlineClass_*` (two), `MemberTargetToolTests.Replace_WrongContainer_IsNotFoundAndWritesNothing` and `.Remove_WrongContainer_IsNotFoundAndWritesNothing`. "Fails before" is as plan 1 recorded it, not re-run. |
| (2) every write-capable site is on the shared resolver or an approved exception | **holds with exceptions** (re-checked 2026-12-11 after plan 5) | At plan 4's close this did not hold: 123 picks in 89 Basic members were unclassified. Plan 5 classified all 89 ([finding_write_capable_symbol_picks_remaining](../findings/closed/finding_write_capable_symbol_picks_remaining.md), section "Classification of the 89 Basic members"): 35 migrated, 10 real defects fixed (and 3 more outside the 89), 2 wrong refusals fixed and 4 hint-text-only sites marked with a `// TODO:` and an INBOX line, 2 settled by plan 5 Q11, 36 approved exceptions with a one-line reason each (14 excluded by plan 5 Q31, 22 with no lookup to migrate). Exceptions: D32 (low-use tools); plan 4 Q9 (Advanced and Experimental write picks, 86 baselined picks, still baselined); the 36 listed in the finding; the 4 marked hint-text sites. Ratchet baseline `docs/known-symbol-picks.txt`: 214 picks in 163 members (262 in 201 at plan 5's start). Not re-run by this check: the verdict rests on plan 5's Done lines and the finding. |
| (3) the ratchet catches the patterns it missed | holds under plan 4 Q8 | `FirstMatchRatchetTests.SymbolPicks_AreOnlyInTheBaseline` (baseline `docs/known-symbol-picks.txt`). Q8's exception names first-hit `foreach` loops and `??` fallbacks. The rule also skips lambdas that read a position (`IsCountedPick`), so line picks, which the finding listed as a miss, stay undetected; so do picks over a receiver it does not recognise as a symbol set. |
| (4) correctly targeted calls behave as before; no new mandatory parameter | partly | No new mandatory parameter: the added selectors are optional. Behaviour changed for some correct calls by owner decision: `containingType` renamed with no alias (Q35, Q38), a named container narrows usage hits (Q41), variable trace uses the exact line (Q5). **Open:** a snippet such as `new System.Text.StringBuilder()` is now Ambiguous because namespace parts count as identifiers (plan 4, Risks; recommendation: do not count namespaces). **Plan 5 result (2026-12-11, from its Done lines):** no tool gained a new parameter, mandatory or optional. The optional additions are internal: `FindTypeWithPrimaryConstructor` takes optional `containerName`, `text` and `contextSnippet` (Step 5); `BuildRemovalCandidates` takes optional parameters, a snippet flag in Step 10 replaced in Step 14 by the file path and member name (Steps 10, 14); `MoveMembersToBaseTypeAsync` receives `targetFilePath` (Step 6); `SafeDeleteSymbolAsync` gained a sibling overload taking the selected `SyntaxNode?`, the old overload unchanged (Step 4). Not parameters but changed behaviour for calls that were accepted before (owner-approved or step-recorded): a non-matching `contextSnippet` on a single primary-constructor type is NotFound instead of ignored (Step 5); a same-file partial method definition and implementation pair without a selector is Ambiguous (Step 4); `ModifyAttribute`/`Declaration` single-route replace rejects comments in `newAttribute` (Step 8); `ValidateFieldMap` refuses several same-named fields (Step 20); `NamedArguments` and `QualifyCrefs` results now carry a `FileResolved` finding and `NamedArguments` has a named result type with the same JSON field names (Step 12). The plan 5 tests are not re-run here; the criterion stays "partly" until the owner rules on the namespace-identifier snippet case above. |

Left before this plan can be IMPLEMENTED:

1. ~~Write and run plan 5.~~ Done 2026-12-11 (plan_resolver_write_residue).
2. Owner call on the namespace-identifier snippet case (criterion 4), and on the other "to confirm" items under plan 4's Risks,
   which are now in a closed plan.
3. Confirm that the undetected line picks are acceptable under Q8 (criterion 3).

## Current design

Built: a strict "exactly one" layer in `Engines.Core` over a candidate query that never throws; exact
container matching; no preference or fallback picks except D12, D13, D14 (reads), D17 and D18's family
rewrite; narrowing parameters on the frequent tools that lack them (container, signature inside `methodName`; the rest as
gaps bite); a resolver test project with a shared ambiguity corpus; a wider ratchet.
Left out: project, document and snippet-text lookups (except D13); harmless `First()` uses; the eval itself; the hash selector
(parked); typed lookup facts (Phase 5; plan 4 Q37 built the retry-call renderer for the shared lookups).
Exceptions: D32, plan 4 Q8 and Q9. Still open: see D6 check.

## Execution rules

Runs after the result envelope plan (D23). Its remaining steps edit `Services.Basic` FileEdits, Navigation,
BuildTest and GitOps services, tool classes in `Tools.*` and `HealthOrchestrationEngine.cs`; this plan needs
`RefactoringStructuralService.cs`, `WorkspaceReadNavigationService.cs` and `AdvancedRefactoringTools.cs`.

## Steps

Not written yet (plan-design phase 7).

## Out of scope

See D3.

## Risks and open decisions

- Facts for D26 (2026-12-08, source): the schema patcher can hide one parameter
  (`McpToolSchemaPatcher.cs:728-772`); a hidden parameter passed anyway is accepted and bound;
  `ToolCallHint.Call` keeps hidden parameters in rendered calls; ModelEval drops
  `ROSLYNSENTINEL_HIDE_PARAMS` rules, so the default hide needs another rule source.
- Probe 2026-12-08 (dry runs at `664dcd4b`, `MoveFile` with `namespaceHandling: update`,
  `addProjectReferences: true`). `Common/NameTargetLookup.cs` to `Engines.Core`: validated, 36 files, 120
  references. `Engines.Basic/SyntaxTargetResolver.cs` to `Engines.Core`: refused, CS0122 x2 only, because
  `internal BuildDeclarationCandidates` is called by `SymbolNavigationEngine`; make it public first.
  Consequence: the move is one operation each, so D8's staged `[Obsolete]` migration is not needed for it.
- Prior art on guessed codes: `ApplyDiff confirmationCode` was removed (`9e998518`) after models invented
  codes; "retry by reference" was dropped on 2026-11-18 for the same reason
  (`proposals/closed/proposal_server_slip_recovery.md:138-142`).
- Q6 hypothesis, not reproduced: `Member` and other semantic write tools key the change by the requested path,
  so a resolved bare name may create a new file and leave the real one unchanged; needs a failing test.
- Constraint: `RemoveMemberAsync` relies on a null return for an empty candidate list to reach type deletion,
  and `TryApplyStaticConversionAsync` is safe only while both its paths resolve the same way.
- Side defect for a step: ExtractLocalVariable's summary reports the requested name even after suffixing it.

Foundation inventory (2026-12-08, from source, nothing built): steps 5c-5g are not in source (4a-5b are);
`ReadFile` still widens a wrong container (`SymbolNavigationEngine.cs:3090-3095`, `:3138-3143`); more
preference picks exist at `:1225-1230`, `:1668-1678`, `WorkspaceReadNavigationService.cs:363-366` and
`PreferImplementableMember`; new tests must assert codes and `StructuredDetail` (`MessageTextRatchetTests`).
Slice order: split tool-naming builders out (B1, B2), move (B3), test project (A1, A2), then container and
preference slices C1-C12, with the `RequireSingle` collapse removed only after selectors exist.

Implementer defaults: a dotted container may be a partial suffix (`Outer.Inner`); the candidate query returns empty and never throws (a reverted attempt broke four
tests); the "exactly one" layer sits above it and throws `ToolNotFoundException` or
`ToolAmbiguousMatchException` carrying typed `AmbiguousCandidate` lists.

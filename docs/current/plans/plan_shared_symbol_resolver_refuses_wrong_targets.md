# Plan: symbol lookups go through one shared resolver that refuses wrong or ambiguous targets

**Status:** DRAFT 2026-12-08. plan-design phase 7: 0 of 24 owner questions open; parent of three plans, see Progress.

## Problem

Lookups can act on a target the caller did not name, through first-match picks and silent fallbacks.
Evidence and the site list:
[finding_lookups_pick_wrong_target_on_first_match_or_fallback](../findings/finding_lookups_pick_wrong_target_on_first_match_or_fallback.md).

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
  `selectedHash` design of [plan_ambiguity_selected_hash](./plan_ambiguity_selected_hash.md), which this plan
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

## Progress

| Plan | Content | State |
| --- | --- | --- |
| 1 [plan_resolver_foundation](./plan_resolver_foundation.md) | test project, move, containers, preference, selectors | draft |
| 2 writing tools | wrong-target write paths, D11-D21, side defects | not written |
| 3 selectors and reads | hidden `selectedHash` (D26), read sites, ratchet | not written |

## Current design

Built: a strict "exactly one" layer in `Engines.Core` over a candidate query that never throws; exact
container matching; no preference or fallback picks except D12, D13, D14 (reads), D17 and D18's family
rewrite; source-text selectors where missing; a hidden `selectedHash`; a resolver test project with a shared
ambiguity corpus; a wider ratchet.
Left out: project, document and snippet-text lookups (except D13); harmless `First()` uses; the eval itself.
Exceptions: none. Still open: Q20.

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

- Q22: split into three plans (foundation; writing tools; selectors, hash, reads and ratchet). Recommended:
  split, with the selectors for tools that lack them moved into the foundation plan.
- Q23: is a namespace a valid `containerName` for a type target? Recommended: yes.
- Q24: tools that must change an interface and its implementations together (`OptimizeToValueTaskAsync`; test
  `BUG_55_OptimizeToValueTask_InterfaceMethod_BothUpdated`). Recommended: treat the family as one target, as
  D18 does.

Foundation inventory (2026-12-08, from source, nothing built): steps 5c-5g are not in source (4a-5b are);
`ReadFile` still widens a wrong container (`SymbolNavigationEngine.cs:3090-3095`, `:3138-3143`); more
preference picks exist at `:1225-1230`, `:1668-1678`, `WorkspaceReadNavigationService.cs:363-366` and
`PreferImplementableMember`; new tests must assert codes and `StructuredDetail` (`MessageTextRatchetTests`).
Slice order: split tool-naming builders out (B1, B2), move (B3), test project (A1, A2), then container and
preference slices C1-C12, with the `RequireSingle` collapse removed only after selectors exist.

Implementer defaults: a dotted container may be a partial suffix (`Outer.Inner`); the candidate query returns empty and never throws (a reverted attempt broke four
tests); the "exactly one" layer sits above it and throws `ToolNotFoundException` or
`ToolAmbiguousMatchException` carrying typed `AmbiguousCandidate` lists.

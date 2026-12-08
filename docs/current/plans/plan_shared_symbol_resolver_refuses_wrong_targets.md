# Plan: symbol lookups go through one shared resolver that refuses wrong or ambiguous targets

**Status:** DRAFT 2026-12-08. plan-design phase 4: 12 of 12 owner questions open.

## Problem

Lookups can act on a target the caller did not name, through first-match picks and silent fallbacks.
Evidence and the site list:
[finding_lookups_pick_wrong_target_on_first_match_or_fallback](../findings/finding_lookups_pick_wrong_target_on_first_match_or_fallback.md).

## Decision

- **D1 (2026-12-08, owner): one shared resolver.** It is the standard for this repo.
- **D2 (2026-12-08, owner): goal.** A caller gets the target it asked for or an error. The resolver checks
  the hit against the requested name, container and kind; no match is NotFound, several is Ambiguous with
  the candidates; it never widens, falls back or takes the first.
- **D3 (2026-12-08, owner): non-goals.** Project, document and snippet-text lookups stay as they are,
  except `DocumentLookup` resolving a bare file name elsewhere. The harmless `First()` uses are not
  touched. The fixes in `cbbcbf47` are the starting point, not part of this plan.
- **D4 (2026-12-08, owner): read-only lookups are in scope,** in steps after the writing ones.
- **D5 (2026-12-08, owner): methods with no production caller get `[Obsolete]`** instead of migration.
  Done outside the plan in `24d2cda9` (19 methods).
- **D6 (2026-12-08, owner): success criteria.** (1) `InlineMethod`, `InlineClass`, Member replace/remove and
  SafeDelete each have a test that fails before and passes after. (2) Every write-capable site is on the
  shared resolver or an approved exception. (3) The ratchet test catches the patterns it misses today.
  (4) Calls that name their target correctly behave as before, with no new mandatory parameter; a new
  selector parameter is optional and needed only when there is more than one candidate.

- **D7 (2026-12-08, owner; was Q2): a resolver test project with a shared ambiguity corpus.** New test
  project, created by this plan, holding the corpus and the new resolver tests. Cases cover at least:
  overloads; the same member name in unrelated types; interface member against implementation, including
  explicit; positional record properties including `R(Foo Foo)`; the same type name in two namespaces and
  two projects; partial and nested types; constructor against type name; `int a, b;`; local function
  against method. Each case states its input and one expected outcome (a symbol, NotFound, or Ambiguous with
  exactly these candidates); each resolver runs every case that fits its input kind through a small adapter.
  Moving existing resolver tests there is a follow-up, only where they fit the corpus. Long-term goal behind
  it: test projects and classes organized into logically related, cohesive groups.

## Execution rules

Overlap (2026-12-08): session `06e917d4` is running the result envelope plan. Its remaining steps edit
`Services.Basic` FileEdits, Navigation, BuildTest and GitOps services, tool classes in `Tools.*` and
`HealthOrchestrationEngine.cs`. This plan expects to need `RefactoringStructuralService.cs`,
`WorkspaceReadNavigationService.cs` and `AdvancedRefactoringTools.cs` (see Q12).

## Steps

Not written yet (plan-design phase 7).

## Out of scope

See D3.

## Risks and open decisions

Question numbers are fixed. Owner decisions unless marked.

- Q1: which project holds the resolver (`Engines.Core` or `Engines.Basic`). I13 done: it can move; its
  message builders name tools and must stay in `Engines.Basic`. Recommended: `Engines.Core`.
- Constraint from I14: `RemoveMemberAsync` relies on a null return for an empty candidate list to reach type
  deletion, and `TryApplyStaticConversionAsync` is safe only while both its paths resolve the same way.
- Q2: how a requested container name matches a declaring type (three rules today).
- Q3: whether an interface member and its implementation may be chosen between without a container.
- Q4: Member replace/expression-body writing despite a mismatching snippet.
- Q5: docCommentId without a parameter list resolving a sole method.
- Q6: bare or missing file paths resolving elsewhere.
- Q7: class over interface, constructor over type.
- Q8: adding a constructor parameter taking the first constructor.
- Q9: ReplaceRange ambiguous `lastLineText`.
- Q10: IntroduceParameterObject, variable trace, SyncTypeAndFilename, ExtractLocalVariable defaults.
- Q11: absorb Steps 5c-5g of the unknown-parameter plan; what happens to `plan_ambiguity_selected_hash`
  (changes `RequireSingle` and `AmbiguousCandidate`) and the parked central-helpers plan.
- Q12: sequencing against the result envelope plan (shares the SafeDelete tool path).
- I13-I15 (investigation): resolver move feasibility; callers that swallow `ToolException`; direct
  `GetFirstSymbolForDeclarationId` calls.

Implementer defaults: the candidate query returns empty and never throws (a reverted attempt broke four
tests); the "exactly one" layer sits above it and throws `ToolNotFoundException` or
`ToolAmbiguousMatchException` carrying typed `AmbiguousCandidate` lists.

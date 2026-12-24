# Idea: explicit-intent selection helpers instead of bare First/FirstOrDefault

**Status:** IMPLEMENTED 2026-12-12. Part A: plans/closed/plan_explicit_intent_selection_helpers.md (closing commit 49f02679); part B: plans/closed/plan_explicit_intent_selection_migration.md (migration, per-project ban, slim ratchet); reference: references/reference_selection_helpers.md. Raised by the owner during plan-design of resolver plan 5: bare `First`, `FirstOrDefault` and `SingleOrDefault` hide whether the code means "the one" or "any one".

## What happened

Resolver plans 1-5 found most wrong-target writes were a `FirstOrDefault` over symbols or syntax nodes (262 baselined symbol picks in
`docs/known-symbol-picks.txt` at `00c09160`). A count at the same commit finds 794 `First`, `FirstOrDefault`, `Single`,
`SingleOrDefault`, `Last` and `LastOrDefault` calls in 150 production files, so about two thirds are not symbol picks and many are
deliberate (first file from a directory listing, last whitespace trivia, a `GroupBy` representative).

## The actual gap

The call looks the same whether the author meant "this is unique" or "any element will do". Reviewers and the ratchet cannot tell, and
the replacement the owner proposed first, `SingleOrDefault`, throws a bare `InvalidOperationException` with no candidates and still
returns null for zero matches (the not-found versus empty conflation of resolver plan 4 Q26).

## Possible fixes (not decided)

- **Single-or-ambiguous helper (H2 of resolver plan 5, built there):** `SingleOrAmbiguous(kind, name)` throws
  `ToolAmbiguousMatchException` for several elements, returns null for none. Trade-off: structured error; the caller still decides
  what zero means.
- **Deliberately-first helper:** a named form for "first by an ordering rule" (for example `FirstInOrder(sortKey)`) so the ratchet and
  reviewers can tell intentional picks from accidental ones. Trade-off: a naming convention with no enforcement unless the ratchet
  learns it.
- **Wider ratchet:** count `First*` on every receiver in `Engines.*`. Trade-off: about 530 mostly deliberate sites become findings.
- **Playbook sweep:** a script through `SemanticFindReplace` or a Roslyn rewrite that migrates the baselined symbol picks (about 200
  after plan 5) to the helper. Trade-off: large blast radius; needs a tool-gap check first (CLAUDE.md, "Tool gaps").
- **Rejected: blanket `SingleOrDefault`.** It breaks deliberate first-of-many code, leaks raw exceptions and shrinks the ratchet
  baseline without making any error structured.

## Related

[plan_resolver_write_residue](../../plans/closed/plan_resolver_write_residue.md) (H1 and H2),
[finding_write_capable_symbol_picks_remaining](../../findings/closed/finding_write_capable_symbol_picks_remaining.md),
[proposal_throw_typed_exceptions_not_failure_results](../../proposals/proposal_throw_typed_exceptions_not_failure_results.md).

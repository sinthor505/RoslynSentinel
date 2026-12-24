# Idea: a short, solution-wide symbol id that any tool accepts

**Status:** NOT DESIGNED 2026-12-09. Raised by the owner during design of resolver plan 3: a short hash of a symbol's
docCommentId that the server maps back, so models copy 8 characters instead of a 250-character id.

## What happened

Plan 3 gives ambiguity candidates a per-ambiguity `candidateId` (a 4-character hash computed from the candidate's own
fields and recomputed on the retry, no server state). The owner asked whether a solution-wide `symbolId` could do more:
`Search` returns it for every symbol, and any tool takes it. Evidence that long ids are risky: models fabricate placeholder
ids and repeat typos in them ([issue_doc_comment_id_description_gap](../issues/closed/issue_doc_comment_id_description_gap.md));
method ids run about 200-350 characters. A ready-made corrected call raised first-call-correct from 0/10 to 7/10
([eval_scenario_eval_followups](../evals/eval_scenario_eval_followups.md), lines 164-173).

## The actual gap

Tools that take a `docCommentId` (`RenameSymbol`, `DeleteUnusedSymbol`, `PreviewRenameImpact`, `SemanticFindReplace`,
`NamedArguments`) need a long exact string copied from `Search`. Nothing short and verified stands in for it.

## Possible fixes (not decided)

- **Hash of the docCommentId with a server cache** (owner's idea). The server keeps hash to id per `workspaceVersion`.
  Needs about 8 hex characters to stay collision-free across a solution (4 collides above ~65,000 symbols), a cache
  invalidated on every workspace change, a new `Search` output field and a parameter on every id-taking tool. Symbols with
  no doc id (locals, parameters, local functions) stay out.
- **Stateless recompute:** the retry carries the hash and the server recomputes candidates from the name. Works only inside
  an ambiguity, which is what plan 3 builds; it cannot serve a plain `Search` result.
- **Reversible encoding instead of a hash** (the earlier `SSL1:` locator token,
  [plan_rename_symbol_snippet_locator](../plans/closed/plan_rename_symbol_snippet_locator.md), which rejected a hash as one-way):
  no cache, but the token is as long as the payload.

## Parked design: per-ambiguity `candidateId` (dropped from plan 3, 2026-12-09)

Owner, 2026-12-09: a hash selector system is "much more complex for and unproven success, versus just giving the model more
optional params for narrowing", so plan 3 builds narrowing parameters instead. The worked design stays here as an eval arm
(D27) if narrowing parameters prove insufficient:
- `candidateId`: 4 hex characters (6 on a collision) computed from `ContainingNamespace`, `ContainingType`, `Kind`, normalised
  `Signature`, `ProjectNames` and `FilePath` (no line numbers), recomputed on the retry, no server state. Candidates with
  identical inputs are listed without an id.
- Shown as a trailing comment on each candidate's declaration line (`public void Foo(int c)   // candidateId: 7f3a`); the
  parameter accepts the bare token or the whole copied line. A stale id gives Ambiguous again, never NotFound.
- Hidden by default behind a startup setting modelled on `LiftRenamesOptions` (parent D26); a hide rule only in
  `ParameterSurface.FromStartup()`; a test must first prove a hidden parameter's value reaches the method.
- Cheapest pilot: `GetMethodSource` (resolves inline, 2 signatures). `ChangeSignature` is the worst fit (7 signatures, snippet path
  builds no candidates).

## Related

[plan_resolver_selector_parameters](../plans/closed/plan_resolver_selector_parameters.md),
[plan_symbol_handle_impl](../plans/closed/plan_symbol_handle_impl.md),
[proposal_universal_symbol_resolver](../proposals/proposal_universal_symbol_resolver.md),
[finding_ambiguous_refusals_in_practice_and_widening_coverage](../findings/closed/finding_ambiguous_refusals_in_practice_and_widening_coverage.md)
(refusal data: 493 ambiguous refusals, causes, recovery rates) and
[idea_refusal_retry_tokens](./idea_refusal_retry_tokens.md) (the parked stateful variant).

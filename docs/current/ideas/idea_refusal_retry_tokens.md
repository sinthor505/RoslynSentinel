# Idea: refusal retry tokens - value handles and target tokens substituted before parameter binding

**Status:** NOT DESIGNED 2026-12-14. Parked by the owner after measurement showed the motivating costs are rare.

## What happened

A plan-design session on 2026-12-14 worked out a way to keep ambiguous-target retries cheap. Two probes then
showed the costs it targets are rare: no refusal came near the offload threshold, and the median largest argument
of a refused call is 69 chars. The data is in
[finding_ambiguous_refusals_in_practice_and_widening_coverage.md](../findings/closed/finding_ambiguous_refusals_in_practice_and_widening_coverage.md).

## The actual gap

A retry after an ambiguous refusal makes the caller resend every argument and add a selector:
- large string arguments (`Member` `newMemberSource`, `ReplaceSnippet` `newContent`) are retyped;
- per-candidate retry rows echo every original argument (`CandidateCallRenderer.SelectingCall`, TODO at
  `Common/Resolution/CandidateCallRenderer.cs:126`), so a large body is repeated once per row;
- the selectors a caller composes (`lineBefore`/`lineAfter`, line numbers) are where weak models slip.

## Possible fixes (not decided)

The design as far as it got:
- **Value handles** (`#v1`): when a retry row is rendered, each long string argument is stored and the row shows a
  handle instead of the value. Required parameters take the handle as a placeholder, so no schema changes.
- **Target tokens** (`#t3a`): the selector parameter carries a token pinning one resolved candidate (symbol key or
  span plus document version). This reopens the 2026-12-09 decline of hash selectors
  ([idea_short_symbol_ids.md](idea_short_symbol_ids.md)) and needs a pinned-target path no resolver has today.
- **Substitution:** one pass in the `ArgumentValidation` stage
  (`Server.Advanced/Response/GuardStages.cs:222-300`) before `Validate`, in a new class (not
  `ToolArgumentValidator.cs`, over 1500 lines). `ToolCallContext.Arguments` is snapshotted before rewrites, so a
  repeat refusal would echo the handle, not the body.
- **Store:** bounded process-wide LRU, sequential ids, bound to the minting agent id; an expired handle (server
  restart, eviction) is refused with a fact naming the cause; a stale target re-resolves exactly or refuses.
- **Rejected alternatives:** a separate `Retry` tool (opaque to hooks, transcripts and per-tool permissions);
  relaxing `required` on payload parameters (Claude Code validates calls against the schema client-side).

Trade-offs: a new store and pipeline stage, a new failure mode (expired handles), and an unknown effect on model
behaviour (the owner's caveat).

Revisit when any of these is observed: a refusal offloaded because of echoed arguments; refused calls whose largest
argument is routinely over a few KB; or a disambiguation case that neither a server-widened anchor nor member
scope resolves (0.13-0.16% of snippet ambiguity in the 2026-12-14 corpus).

## Related

- [finding_ambiguous_refusals_in_practice_and_widening_coverage.md](../findings/closed/finding_ambiguous_refusals_in_practice_and_widening_coverage.md) - the measurement.
- [idea_short_symbol_ids.md](idea_short_symbol_ids.md) - stateless candidate ids, declined 2026-12-09.
- [issue_contextsnippet_anchor_parameters.md](../issues/issue_contextsnippet_anchor_parameters.md) - `lineBefore`/`lineAfter` removal (parked).
- [reference_selector_gap_options.md](../references/reference_selector_gap_options.md) - selector gap rules.
- Memory `feedback_refusals_need_verified_one_call_retry` - refusals need a verified one-call retry.

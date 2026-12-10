# Plan: resolver plan 4 - read-side lookups, TraceVariableLifetime, helper deletion, wider ratchet

**Status:** DRAFT 2026-12-09. plan-design: stub; designed after [plan_resolver_selector_parameters](./plan_resolver_selector_parameters.md) is APPROVED.

**Part of:** [plan_shared_symbol_resolver_refuses_wrong_targets](./plan_shared_symbol_resolver_refuses_wrong_targets.md), plan 4 of 4
(Q2 split the parent's plan 3 in two).

## Problem

Read-side lookups that still prefer, widen or take the first (`GetMemberSourceAsync`, `GetMethodSource`, caller and
implementation search by name, seven first-type-across-projects picks, symbol info, call graph, rename preview), the
variable trace (D19), the lenient helpers (Q3: delete `PreferNonInterfaceMember`, `FilterByContainingType` and the
`requireContainerMatch` flag; keep the two D32 legacy helpers), and a ratchet that misses most pick patterns (D6 criterion 3).
Evidence: [finding_lookups_pick_wrong_target_on_first_match_or_fallback](../findings/finding_lookups_pick_wrong_target_on_first_match_or_fallback.md).

## Decision

Inherited from plan 3 ([plan_resolver_selector_parameters](./plan_resolver_selector_parameters.md)): Q1 (no lookup facts or
renderer; D25/D34 stay with roadmap Phase 5), Q3 (helper deletion A), Q9 (no hash selector; narrowing parameters instead, so the
first-type-across-projects picks here become Ambiguous only where the tool has, or in this plan gains, a container parameter:
`QuerySymbolRelationships` and `GetTypeInfo` get `containerName` here). Open here: Q8 ratchet rule strictness (needs probe P1).

Added from plan 3's probe P2 (150 real Ambiguous cases): `Search(references/callers)` is the largest source (93 distinct cases:
34 cross-type, 27 overloads, 23 type-versus-member). This plan adds a signature selector inside `query` for those modes (reuse
`MemberSelection.MatchesSignature` from plan 3) and honours the existing `symbolKind` parameter in references mode (journal
`2026-11-24_fc4fe313.md:3`: it is ignored there today), since it rewrites the by-name caller search anyway.

## Out of scope

Parent D3 and D32; control and data flow (`AnalyzeMethod`, D32).

## Risks and open decisions

Grounding facts for this plan are in the plan 3 draft (section "Investigation results") and the parent. Defaults to write
into steps: `TraceVariableLifetime` throws a typed exception with candidate lines (D25); by-name container compare uses the
exact `ContainerMatches` chain (D9); `GetMethodSource` `:361`/`:365` and caller search by name follow D9 and D10; first-type-
across-projects gives Ambiguous listing namespace and project; `Server.Advanced` and `AgentLoop` are scanned with a baseline.

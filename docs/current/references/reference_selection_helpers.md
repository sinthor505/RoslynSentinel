# Reference: which selection helper to use (First, Last, Single, picks over symbols and syntax)

**Status:** CURRENT 2026-12-12. Verified against `IntentSelection.cs`, `SingleElement.cs` and `CandidateSymbolPick.cs` at commit `e367160e`; the migration and the ban are part B and not yet applied.

## Purpose

A bare `First`, `FirstOrDefault`, `Last` or `Single` does not say whether the code means "the one", "any one" or "the first in a
meaningful order". Pick the helper whose name states the claim. Consult this when writing a new pick, or when part B's
migration asks which form a site becomes.

## How it works

| The code means | Use | Where |
| --- | --- | --- |
| Exactly one expected, null-safe structured error on zero or many (reference types) | `SingleElement.OrAmbiguous(items, kind, name)` (returns null on empty, throws on more than one; `where T : class`) | `RoslynSentinel.Engines.Core/Resolution/SingleElement.cs`; `Engines.Core` and above only |
| Exactly one expected, anything else (value types, `Common`, `Git`) | `ExactlyOne`, `ExactlyOneOrDefault` (equal to `Single`, `SingleOrDefault`; predicate overloads) | `RoslynSentinel.Common/Utilities/IntentSelection.cs` |
| Candidate symbols from a `SymbolInfo` (`Symbol ?? CandidateSymbols.FirstOrDefault()`) | `CandidateSymbolPick.FromSymbolInfo(info)` | `RoslynSentinel.Engines.Core/Resolution/CandidateSymbolPick.cs` |
| Every candidate is equivalent, any one will do | `AnyOne`, `AnyOneOrDefault` (equal to `First`, `FirstOrDefault`; predicate overloads) | `IntentSelection.cs` |
| The sequence's own order is meaningful (document order, innermost-first `Ancestors`) | `FirstInOrder`, `FirstInOrderOrDefault`; `LastInOrder`, `LastInOrderOrDefault` (predicate overloads) | `IntentSelection.cs` |
| A key orders the candidates | `FirstInOrderBy(key)`, `FirstInOrderByOrDefault(key)` (stable: ties keep source order) | `IntentSelection.cs` |

Notes:

- The name is the claim; there is no reason argument. `AnyOne*` is written only by a reviewer who has judged the candidates equivalent, never by a mechanical rename. The mechanical mapping is `First*` to `FirstInOrder*`, `Last*` to `LastInOrder*`, `Single*` to `ExactlyOne*`.
- The keyed form is `FirstInOrderBy`, not an overload of `FirstInOrder`: a `Func<T,bool>` lambda and a `Func<T,TKey>` lambda would be ambiguous.
- The helper bodies call `Enumerable` in static style, so an extension-syntax sweep over `Common` cannot turn a helper into a call to itself.
- `ElementAt*` and the `ImmutableArrayExtensions` forms have no helper and are not banned in v1. Indexer picks (`[0]`, `?[0]`) stay with the slim ratchet.
- Moving existing sites: `SemanticFindReplace(operation: replaceInvocation)` retargets extension-syntax calls (`x.FirstOrDefault()` to `x.FirstInOrderOrDefault()`): the receiver and arguments are untouched, only the name changes. The site must bind to the target in a speculative model, so the helper namespace must be in scope (part B adds a project-level global using for `RoslynSentinel.Common.Utilities`). A site that does not bind is skipped with the usual "would not bind" reason.
- The reviewed intent class of every baselined pick was `docs/pick-intent-classification.txt` (a work list; deleted at plan close, see git history at e367160e). Rows marked medium or low confidence in `why` were not escalated to `UNCLEAR`; `UNCLEAR` rows rewrite to the cheapest safe form with `// TODO: confirm intent`.

## Usage

- New code: choose from the table; a pick you cannot name is a design question, not an `AnyOne`.
- The ban (part B): per project, `Microsoft.CodeAnalysis.BannedApiAnalyzers` `RS0030` on the bare `Enumerable` forms, turned on at zero warnings, with `[SuppressMessage]` plus a justification where a bare call is deliberate and for the helper bodies. See plan `plan_explicit_intent_selection_migration` (`../plans/closed/plan_explicit_intent_selection_migration.md`).
- Design and decisions: [plan_explicit_intent_selection_helpers](../plans/closed/plan_explicit_intent_selection_helpers.md) and [idea_explicit_intent_selection_helpers](../ideas/closed/idea_explicit_intent_selection_helpers.md).

## Gotchas

- `ExactlyOne*` throws on more than one element. Moving a former `First*` site over several candidates to it turns a silent pick into an `InvalidOperationException`; that is the intent, but revert and record the site as a non-equivalent pick if a test exposes one.
- `SingleElement.OrAmbiguous` returns null for an empty sequence; use it only where the caller already handles null.
- `RS0030` cannot ban `[0]` or `list[0]`, and a wrong banned-symbol ID bans nothing silently (part B tests that every banned line resolves).

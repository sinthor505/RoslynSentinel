# Reference: narrowing options when a tool refuses an ambiguous target

**Status:** CURRENT 2026-12-10. Parameter lists verified against the tool declarations at d4c038bd; the rows
marked "plan 3" land with [plan_resolver_selector_parameters](../plans/plan_resolver_selector_parameters.md).

## Purpose

Lookups refuse a target that matches several declarations instead of picking one. A tool with no parameter to
narrow that refusal is a known gap, not a bug to fix across the surface: consult this doc when one tool bites.
Most real ambiguities are overloads in one type, then the same name in different types
([finding_recorded_ambiguous_results_are_mostly_overloads](../findings/finding_recorded_ambiguous_results_are_mostly_overloads.md)).

## How it works

| Option | Tools that have it | Add it when |
| --- | --- | --- |
| Container: `containerName` | `Member`, `TypedMember`, `GetBestInsertionPoint`, `GetMethodSource`, `ReadFile`, `Inline`, `ChangeSignature` (plan 3) | the same name is declared in several types |
| Container: `containingType` | `LocateSymbol`, `Search`, `GetFileOutline`, `FindReferences` (plan 3) | same, on a symbol-lookup tool whose service already takes it |
| Signature inside `methodName`, for example `Run(int, string)` | `GetMethodSource`, `ChangeSignature` (both plan 3) | overloads in one type |
| `contextSnippet` with `lineBefore` / `lineAfter` | most editing and inspection tools, `Search` | the declarations differ in their source text |
| `preferredTarget` | `Member`, `SummaryComment`, `ReadFile` | one name is both a type and a member |
| `filePath`, `projectName` | `filePath`: most tools. `projectName`: `Search`, `LocateSymbol`, `GetTypeInfo`, `QuerySymbolRelationships`, `RenameSymbol` and others | the same name is declared in several files or projects |
| `docCommentId` from `Search(mode: symbol)` | `RenameSymbol`, `PreviewRenameImpact`, `DeleteUnusedSymbol` | the caller already holds an exact symbol id |
| `candidateId` (not built) | none; parked in [idea_short_symbol_ids](../ideas/idea_short_symbol_ids.md) | only as an arm of a selector eval |

A signature entry is matched by `MemberSelection.MatchesSignature` (plan 3), in the same class as the entry
parser `MoveMember` and `ExtractMembers` use (`RoslynSentinel.Engines.Basic/MemberSelection.cs`).

## Usage

To close a gap:

1. Add the optional parameter to the one tool that bit. Never sweep the surface.
2. Expose a parameter the service already takes before writing new matching.
3. For an overload, accept the signature inside `methodName`; do not add a separate `signature` parameter.
4. Add a test and regenerate the tool-surface goldens.

## Gotchas

- A lean-core tool pays schema characters. The budget is `AdvancedTotalBudget` in
  `RoslynSentinel.Tests.Server/ClaudeLeanSchemaBudgetTests.cs`; the measured headroom is in the local,
  git-ignored `.roslynsentinel/schema-sizes/claude-lean-Advanced.txt`.
- A retry call written into an error must name only parameters that tool has.

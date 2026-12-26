# Reference: narrowing options when a tool refuses an ambiguous target

**Status:** CURRENT 2026-12-11. Parameter lists verified against the tool declarations, including those added or renamed by
[plan_resolver_selector_parameters](../plans/closed/plan_resolver_selector_parameters.md) and
[plan_resolver_reads_and_ratchet](../plans/closed/plan_resolver_reads_and_ratchet.md).

**Measured 2026-12-14:** measured refusal frequency, causes and recovery per tool - check before proposing a new selector: [finding_ambiguous_refusals_in_practice_and_widening_coverage](../findings/closed/finding_ambiguous_refusals_in_practice_and_widening_coverage.md).

## Purpose

Lookups refuse a target that matches several declarations instead of picking one. A tool with no parameter to
narrow that refusal is a known gap, not a bug to fix across the surface: consult this doc when one tool bites.
Most real ambiguities are overloads in one type, then the same name in different types
([finding_recorded_ambiguous_results_are_mostly_overloads](../findings/closed/finding_recorded_ambiguous_results_are_mostly_overloads.md)).

## How it works

| Option | Tools that have it | Add it when |
| --- | --- | --- |
| Container: `containerName` (the one name on every tool; `containingType` and `containingTypeName` are gone) | `Member`, `TypedMember`, `GetBestInsertionPoint`, `GetMethodSource`, `ReadFile`, `Inline`, `ChangeSignature`, `SummaryComment`, `LocateSymbol`, `Search`, `GetFileOutline`, `FindReferences`, `QualifyCrefs`, `GetTypeInfo`, `QuerySymbolRelationships` (`implementorsOf` and `extensionsFor` only) | the same name is declared in several types or namespaces |
| Signature inside the name parameter, for example `Run(int, string)` | `GetMethodSource` and `ChangeSignature` (`methodName`), `Search` references/callers/implementations (`query`), `FindReferences` (`symbolName`) | overloads in one type |
| `symbolKind` | `Search` (usage modes narrow by it), `LocateSymbol` | one name is declared as several kinds |
| `contextSnippet`, on some tools with `lineBefore` / `lineAfter` | most editing and inspection tools, `Search`, `TraceVariableLifetime` | the declarations differ in their source text |
| `preferredTarget` | `Member`, `SummaryComment`, `ReadFile` | one name is both a type and a member |
| `filePath`, `projectName` | `filePath`: most tools. `projectName`: `Search`, `LocateSymbol`, `GetTypeInfo`, `QuerySymbolRelationships`, `RenameSymbol` and others | the same name is declared in several files or projects |
| `docCommentId` from `Search(mode: symbol)` | `RenameSymbol`, `PreviewRenameImpact`, `DeleteUnusedSymbol` | the caller already holds an exact symbol id |
| `candidateId` (not built) | none; parked in [idea_short_symbol_ids](../ideas/idea_short_symbol_ids.md) | only as an arm of a selector eval |

A signature entry is selected by `SignatureEntries.SelectBySignature`
(`RoslynSentinel.Engines.Core/Resolution/SignatureEntries.cs`): declarations matching as written win; otherwise those
differing only in nullable reference annotations (`int` and `int?` stay different). `MemberSelection` (MoveMember and
ExtractMembers `memberNames`) has its own as-written matcher.

With `preferredTarget` omitted, `ReadFile(memberName)` and `Member(view)` are strict by default. The startup setting
`--member-read-default` / `ROSLYNSENTINEL_MEMBER_READ_DEFAULT` (`strict` or `class`) changes that default; it is not a tool
parameter.

### Candidate rows carry the verified selector values

For the shared lookups (`SyntaxTargetResolver`, `NameTargetLookup`, `UsageTargetResolver`, `TypeNameLookup`, and the
declaration and symbol rows of `SnippetSymbolLocator`), an Ambiguous or NotFound refusal already says how to narrow, so a
gap is visible in the response:

- Each row holds `[JsonIgnore] Selections`: alternative `CandidateSelection` values (`ContainerName`, `Name`,
  `ContextSnippet`, `PreferredTarget`, `SymbolKind`, `LineNumber`, `FilePath`), each checked to pick exactly that row.
- `CandidateCallRenderer` (`RoslynSentinel.Rendering`) takes the first alternative whose values the calling tool has
  parameters for and writes the row's `call`, built from the original arguments.
- When no alternative fits, the row has `selects: false` and `call` is a `ReadFile` of its lines. That is the sign of a
  selector gap: either the tool lacks a parameter or no value tells the declarations apart.

On the wire a row has `symbol`, `kind`, `location`, `call`, and when they apply `selects`, `counted` and `projectNames`
(`filePath` and `line` are still written too; `RoslynSentinel.Common/Lookup/AmbiguousCandidate.cs`).

## Usage

To close a gap:

1. Add the optional parameter to the one tool that bit. Never sweep the surface.
2. Expose a parameter the service already takes before writing new matching.
3. For an overload, accept the signature inside the tool's name parameter; do not add a separate `signature` parameter.
   Add the tool to `SignatureNameTools` in `CandidateCallRenderer`, or its retry calls will not offer signatures.
4. Name a container parameter `containerName`. If the tool has a name parameter and is not in
   `TargetNameParameters.All`, add it, or its rows cannot render a retry by name.
5. Add a test and regenerate the tool-surface goldens.

## Gotchas

- A lean-core tool pays schema characters. The budget is `AdvancedTotalBudget` in
  `RoslynSentinel.Tests.Server/ClaudeLeanSchemaBudgetTests.cs`; the measured headroom is in the local,
  git-ignored `.roslynsentinel/schema-sizes/claude-lean-Advanced.txt`.
- A retry call written into an error must name only parameters that tool has.

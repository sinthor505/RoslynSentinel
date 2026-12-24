# What lineBefore/lineAfter still do, tool by tool - OPEN

**Status:** OPEN 2026-12-14. Owner: a leftover of earlier tool behaviour that needs further review and design per
tool. Parked by the owner for a later design session; nothing decided.

**Measured 2026-12-14:** data for the per-tool design is in [finding_ambiguous_refusals_in_practice_and_widening_coverage](../findings/closed/finding_ambiguous_refusals_in_practice_and_widening_coverage.md): a server-widened anchor (<=5 lines, usually one side) or member scope resolves 99.85% of snippet ambiguity in this repo; lineBefore/lineAfter misuse was seen in eval models only (13 refused, 18 on ReplaceSnippet), never in Claude sessions. Start from it; do not re-measure.

## Summary

34 tool methods (including batch item types) take `lineBefore`/`lineAfter`. They mean the single line directly
above or below the `contextSnippet` match, outside it, matched as a substring; a value with a newline is rejected
(`Engines.Core/SnippetMatching/SnippetSelectors.cs:57-65,96-104,141-152`). Their one unique use is telling
identical matches apart by a neighbouring line.

## Why it matters

They cost schema size and keep a second resolution rule beside multi-line snippets.

## What is known

Read from source 2026-12-14, nothing run.

| Tools | Snippet identifies | Other selectors | Review verdict |
| --- | --- | --- | --- |
| `Member`, `SummaryComment`, `Inline`, `ChangeSignature`, `TypedMember` | declaration or container | `containerName` | remove |
| `ModifyModifier`, `ModifyAttribute`, `ModifyBaseType`, `ModifyEnum`, `Declaration`, `MethodSignature`, `ParameterEdit`, `ChangeAccessibility`, `ConstructorParameter`, batch edit items | declaration | target name only | add `containerName` first |
| `IntroduceParameterObject`, `GetCallGraph`, `ApplyMethodCodeTransform`, `ApplyClassCodeTransform` | declaration | name | remove |
| `FindReferences`, `Search`, `DeleteUnusedSymbol` | symbol | several | remove |
| `InspectSymbol`, `RenameSymbol`, `PreviewRenameImpact` | usage position | `docCommentId`/project or none | add `matchLine` first |
| `WrapRange`, `InvertAssignments` | text span | `startLine`/`endLine` | remove |
| `Introduce`, `InterpolateStringSafe`, foreach/switch analysis | expression or statement | none | add `matchLine` first |
| `ExtractLocalVariable`, `ExtractMethod`, `ExtractEventHandlers` | extraction range | none | add `matchLine` first, else keep |
| `ReplaceSnippet`, `SnippetEdit` | text to replace | `matchLine`, `withinMember` | remove (already hidden) |

Two defects whatever is decided:

- `ExtractMethod` and `ExtractLocalVariable` describe the anchors as "Line before/after contextSnippet", which they
  do not take (`ToolParams.cs:60-64`).
- The lean schema profile hides the anchors on the Extract tools, their only selector, while the refusal still tells
  callers to use them (`BasicRefactoringEngine.cs:877`).

On renaming: `lineBeforeSnippet`/`lineAfterSnippet` reads as "a snippet", and two Extract tools have no
`contextSnippet`; `lineBeforeText`/`lineAfterText` would read better if a rename is wanted.

A multi-line snippet touching two candidates is tracked separately (READY entry in TODO.md).

## What would resolve it

A design session that decides per tool: remove, replace with `containerName` or `matchLine`, or keep.
Command: `/plan-design docs/current/issues/issue_contextsnippet_anchor_parameters.md`

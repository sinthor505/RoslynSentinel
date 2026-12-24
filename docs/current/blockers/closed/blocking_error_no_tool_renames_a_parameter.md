# `RenameSymbol` cannot target a parameter, and no other tool renames one

**Status:** FIXED 2026-12-10. `RenameSymbol` now takes `filePath` + `contextSnippet` + `symbolName` (642a44bc, 9d90732d; engine 54f02c55..f9755746, 72c7ab6d). Root cause: it took only a doc-comment id, and Roslyn defines none for parameters or locals. Plan: [plan_parameter_rename.md](../../plans/closed/plan_parameter_rename.md).

## What was being attempted

Resolver plan 4 ([plan_resolver_reads_and_ratchet](../../plans/closed/plan_resolver_reads_and_ratchet.md), decisions Q35 and Q38)
renames the tool parameter `containingType` to `containerName`, so that every tool uses one term for "the type that holds the
member". The rename needs a semantic route that also updates named-argument call sites.

Calls tried on 2026-12-10, server build `96af5ee4`:

1. `Search(mode: symbol, query: "containingType", filePath: "RoslynSentinel.Tools.Basic\SymbolRelationshipTools.cs")`, to
   get an id for `RenameSymbol`.
2. `McpServerStatus(toolListing: all, toolNameFilter: "Parameter")`, then `McpToolsetControl(names: ["ParameterEdit"],
   enabled: true)` to read its schema, then disabled it again.
3. Read the `ChangeSignature` schema.
4. `InspectSymbol(filePath: "...\SymbolRelationshipTools.cs", contextSnippet: "containingType, includeTests: includeTests",
   aspect: info)` and `aspect: blastRadius`. The snippet is a parameter use in the body of `FindReferencesTool`.

## The exact symptom

Call 1 returns no match. Parameters are not in the symbol search, so its candidate list holds only `ContainingType`
properties and fields:

```
Symbol 'containingType' (any) was not found in 35 project(s), test projects included (declarations pinned to file
'RoslynSentinel.Tools.Basic\SymbolRelationshipTools.cs', candidates from these projects). 'containingType' is declared in:
  - ContainingType (property) in AmbiguousCandidate, RoslynSentinel.Common\AmbiguousCandidate.cs -> ...
```

`ChangeSignature` description (call 3):

```
Reorders, adds, or removes method parameters and updates all call sites solution-wide. ... Cannot change an existing
parameter's type or name.
```

`ParameterEdit` `action` enum (call 2): `add`, `remove`, `view`, `addParams`, `removeParams`. It has no rename action.

Call 4 resolves the parameter, but its response has no id that `RenameSymbol` could take:

```json
{"name":"containingType","kind":"Parameter","fullSignature":"string? containingType",
 "containingType":"RoslynSentinel.Tools.Basic.SymbolRelationshipTools","definedAtLine":74, ...}
```

`aspect: blastRadius` lists the parameter's uses, 3 sites in 2 projects, including the named arguments `containingType:
"First"` in `RoslynSentinel.Tests.Tools.Basic/FindReferencesToolContainingTypeTests.cs:68` and `:86`.

## Source trace

- `RenameSymbolTool` (`RoslynSentinel.Tools.Basic/RefactoringSignatureTools.cs:16-28`) has the required parameters
  `projectName`, `docCommentId` and `newName`. It has no `filePath` or `contextSnippet`.
- Roslyn's `DocumentationCommentId` covers types, members, namespaces and events only. Parameters and locals have no id, so
  no `docCommentId` can name them. That makes this a tool gap, not a caller mistake.
- The snippet route that `InspectSymbol` uses already resolves a parameter from a use inside a method body (call 4).

## What is and is not confirmed

- Confirmed (calls above): no active or gated tool renames a parameter. `InspectSymbol` resolves the parameter by snippet,
  and its blast radius includes named-argument uses.
- Not confirmed: that Roslyn's renamer, given the `IParameterSymbol`, updates named arguments in every project, including
  test projects. Its documented behaviour says it does.

Measured scope for the plan 4 rename, at `03b6d314`:
- `containingType` is a parameter on 5 tools (`Search`, `LocateSymbol`, `FindReferences`, `GetFileOutline`, `QualifyCrefs`)
  and on the `WorkspaceTools` facade. `SummaryComment` names the same idea `containingTypeName`.
- 43 named-argument uses in 17 test files.
- 24 quoted uses in 11 C# files.
- Both tool-surface golden catalogs, in `Tests.Harness` and `Tests.ModelEval`.

## Why this matters

- Without a semantic route, the rename becomes about 60 hand edits driven by compile errors (CS1739). CLAUDE.md's tool-gap
  rule forbids that kind of brute force.
- Every later parameter rename hits the same wall. One example is plan 4 Q25's suggestion to rename `lineBefore` on
  `ReplaceSnippet` (to `anchorLine`).
- Locals have the same gap.

## Suggested direction (not implemented)

- Give `RenameSymbol` an alternative target: `filePath` plus `contextSnippet` (with the usual `lineBefore`/`lineAfter`),
  resolved through the same snippet locator `InspectSymbol` uses.
- Exactly one of `docCommentId` and `filePath`+`contextSnippet` is required.
- `projectName` becomes optional with the snippet route, since the file names the project.
- Pass the resolved `ISymbol` to Roslyn's `Renamer`, so a parameter rename also updates named arguments and a local rename
  stays inside its method.
- Tests:
  - rename a parameter that has named-argument callers in another project;
  - rename a local;
  - a snippet that resolves to no symbol, or to several, is refused with candidates.
- Budget: the description change on a claude-lean tool is measured against `ClaudeLeanSchemaBudgetTests`.
- Unblocks plan 4's rename step (Q35, Q38, Q39).

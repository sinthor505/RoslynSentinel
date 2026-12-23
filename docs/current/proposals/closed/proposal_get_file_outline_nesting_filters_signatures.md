# GetFileOutline: nest members under their type, add scope filters, add an optional signature detail level

**Status:** IMPLEMENTED 2026-11-29. Plan: plans/closed/plan_get_file_outline_nesting_filters_signatures.md (supersedes this doc's savings estimate, delegate row and open questions).

## Motivation

`GetFileOutline` returns one flat row per declaration: `kind`, `name`, `container`, `startLine`,
`endLine` (`RoslynSentinel.Common/OutlineItem.cs:4`, built in
`RoslynSentinel.Tools.Basic/WorkspaceReadNavigationService.cs:557-644`). The tool takes only `filePath`
(`RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs:39-48`).

The question that started this was whether a `detailLevel: simple | detailed` switch would cut the size
on large files. It would not help much: the rows are already bare (no signatures, modifiers or bodies),
and the only field worth dropping in a "simple" mode is the line range, which is what the agent's
next call (`ReadFile` range, `GetMethodSource`, an edit anchor) needs. The outline has three real
problems instead:

1. **Repeated container text.** Measured on `WorkspaceReadNavigationService.cs` (2,315 lines) on
   2026-11-28: 68 rows, about 6.5 KB. 59 of the 68 rows repeat `"container":"WorkspaceReadNavigationService",`
   (about 42 of a typical about 113-character row). Estimate: about 35-40% of the payload is that
   repeated string. (This is an estimate from one file; slice 1 measures it properly.)
2. **No way to scope.** For a large multi-type file, or when only the methods matter, the caller gets
   everything and has to filter by reading.
3. **Overloads look identical.** Two overloads of one method differ only by line range, because no
   row carries a parameter list. A caller that wants "the overload taking a string" has to read the
   source to find out which is which.

## Proposal

Three slices, each shippable alone. Order by value: 1, 2, 3.

### Slice 1 - Nest members under their declaring type

The response groups members under their type instead of a flat list with `container` on every row.
Sketch:

```json
{
  "envelope": { ... },
  "namespace": "RoslynSentinel.Tools.Basic",
  "types": [
    { "kind": "class", "name": "WorkspaceReadNavigationService", "startLine": 49, "endLine": 2314,
      "members": [
        { "kind": "field",  "name": "_logger",        "startLine": 52,  "endLine": 52 },
        { "kind": "method", "name": "GetFileOutline", "startLine": 457, "endLine": 524 }
      ] }
  ]
}
```

- Nested types appear in their own `types` row with a `container` (the outer type), not inside
  `members`, so every row stays shallow and the pager sees one flat list of types.
- Enum members keep their `Enum.Member` name (the reason is at `WorkspaceReadNavigationService.cs:612`:
  the model never has to retype the member alone).
- A file with several namespaces (rare) puts `namespace` on each type row instead of at the top.
- `ListAll` keeps the flat walk: it calls `ExtractOutlineEntries` directly and returns
  `SolutionSymbolEntry` rows (`RoslynSentinel.Common/SolutionSymbolEntry.cs:4`). The nested view is
  built from the flat list inside `GetFileOutline` only.
- DTOs: per the dto-conventions skill, reuse `OutlineItem` for the member rows if it can drop
  `Container` for them (it is serialized only by this tool and wrapped by `SolutionSymbolEntry`, which
  copies fields rather than nesting the type). The type row needs a new element type (an `OutlineItem`
  plus `Members`); its `NEW-DTO:` justification goes in the implementing brief.

### Slice 2 - Optional scope filters

Two optional parameters, both default to "everything":

- `containingType` (string): outline only that type and its members. Same name and meaning as the
  `Search` parameter. Accepts a simple name or `Outer.Inner`; a simple name that matches several nested
  types returns all of them.
- `kind` (enum, same values as the outline's `kind` and `Search`'s declaration-kind modes: `class`,
  `method`, `property`, `field`, `constructor`, `enum member`, ...): only rows of that kind. With
  slice 1, the type row that holds a match is kept so its line range and name stay visible.

Zero matches is not an error. In that case the response names the types and the kinds present in the
file, per the not-found rule in CLAUDE.md (rule out the scope, name-shape, container and kind mistakes;
say what was searched; name the next call).

### Slice 3 - Signatures

Make overloads distinguishable and offer an API-shaped view:

- **Default:** a method or constructor whose name appears more than once in the same type gets a
  `signature` field, for example `GetFileOutline(ToolCallReason, string, CancellationToken)`. Other rows
  stay as they are. Overload ambiguity is fixed without the caller choosing anything.
- **Opt-in:** `detailLevel: "signatures"` adds `signature` to every method, constructor, property
  (`Type Name`), field and delegate row. The default value is `"standard"` (today's output plus the
  overload signatures). There is no leaner level than the default (see Alternatives).
- Signatures are built from syntax only (parameter type text and, in `signatures` mode, the return
  type), the same as the rest of the outline walk. That avoids a compilation.
  `BuildSignature` (`WorkspaceReadNavigationService.cs:1773`) is the full declaration that
  `GetMethodSource` uses, which is longer than an outline row needs; reuse it only if it can be
  configured down.

## Alternatives considered, not pursued

- **`detailLevel: simple` (names only).** Saves the line ranges and kinds, but the next call needs
  the line ranges, so a weak model makes an extra call to get back what was dropped. The real savings
  come from slice 1, with nothing lost.
- **Leave the rows flat and drop `container` when it equals the previous row's.** Shorter, but the
  meaning of a row then depends on the row before it. A weak model reading a paged slice, or one row
  out of context, would get it wrong.
- **Positional rows (arrays instead of objects).** The smallest option, but it moves the field
  meanings into the description and breaks the uniform camelCase DTO wire style.
- **A `kinds` list instead of one `kind`.** More flexible, but an array param is harder for weak
  models than one enum, and no concrete usage needs more than one kind at a time. Revisit if one shows
  up.

## Open questions

- **Paging a nested shape.** `SequencePager.ResolveSequence` pages arrays directly under
  `successData` (`docs/current/references/reference_tool_response_pipeline.md:78-80`). With slice 1
  the paged list is `types`; one very large class is a single element that cannot be cut, so it would go
  out as an oversize unit. Does `Paging.RecordsPaths` accept a nested path (`types[*].members`), or does
  this need a `[ResultRecords]`/pager change? Check before slice 1 is planned.
- **Wire break vs addition.** Replacing `symbols` with `namespace` + `types` changes tool output. Are
  any eval assertions, PlanStepRunner step sets, prompts or agent docs keyed on `symbols` or on
  `container`? (Known in-repo consumer: `ComprehensiveToolTests.cs:193`.) If any are, either migrate
  them in the same slice or add `types` beside `symbols` for one slice first.
- **What the signature carries.** Parameter types only, or also names, `params`/`ref`/`out`, generic
  type parameters and (in `signatures` mode) `static`/`async`? Default: parameter types plus
  `ref`/`out`/`params` and generic arity, which is enough to tell overloads apart.
- **Is the opt-in `signatures` level worth a parameter**, or is the automatic overload signature
  enough? Decide after slice 3's default ships and a run shows whether callers still read source just
  to see member types.

## Cost / risk

- Touches `WorkspaceReadNavigationService.GetFileOutline` and a new grouping step after
  `ExtractOutlineItems`; the tool wrapper in `WorkspaceReadNavigationTools.cs` (new optional params);
  the non-tool delegator `WorkspaceTools.GetFileOutlineTool` (`WorkspaceTools.cs:331`) signature;
  `FileOutlineResult` and one new element DTO in `RoslynSentinel.Common`.
- Slice 1 changes the response shape, so the wire-break question above has to be settled first. A
  changed tool schema needs a fresh chat session after the server restart.
- Slices 2 and 3 only add things and change nothing for a caller that passes no new parameter.
- Tests: the enum-only-file regression (`ComprehensiveToolTests.GetFileOutline_EnumOnlyFile_ListsTheEnumAndItsMembers`)
  has to keep passing in the new shape. Add cases for overloads, nested types, file-scoped vs block
  namespace, multi-namespace files, filter zero-match text and paging a large class.

## Related

- `docs/current/references/reference_tool_response_pipeline.md` - paging and `[ResultRecords]`.
- `.claude/skills/dto-conventions/SKILL.md` - reuse-first and `NEW-DTO:` rules for the new element type.
- `ListAll` (`WorkspaceReadNavigationService.cs:646`) - shares the outline walk; must keep its flat output.

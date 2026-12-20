# `ReplaceSnippet` deleting a line with `newContent: ""` doubles the next line's indentation

**Status:** FIXED 2026-12-20 (`ad65e01c0`).

## Resolution

Reproduced by test for the single and batch paths (`oldContent: "Pending,\n"`, `newContent: ""`). Root cause
as traced below. Fix: `WidenDeletionToLineStart` in `WorkspaceFileEditService.cs` widens an empty-replacement
match that ends with a line break back to the line start when only whitespace precedes it. Test:
`ReplaceSnippet_DeleteLineByUnindentedTextWithLineBreak_LeavesNextLineIndentAsync`. Not changed: the two
shapes without a trailing line break still leave a blank line. The sections below are the pre-fix trace.

## What was being attempted

Deleting assert lines in `RoslynSentinel.Tests.Engines.Basic/SemanticReplaceEngineTests.cs` with
`ReplaceSnippet` and `newContent: ""` (worktree `plan_member_and_semantic_edits_typed_facts`). The
implementer reported 32 lines repaired by hand through the tools; commit `e6922dac9` holds the repaired
result. Work was not blocked. The exact call arguments and run id were not captured.

## The exact symptom

There is no error text: the call succeeds, so this is a silent wrong write (whitespace only; the file
still compiles). The implementer's report, verbatim:

```
ReplaceSnippet: deleting a whole line with newContent "" leaves the next line with doubled indentation
```

## Source trace

The exact matchers return a span that is only the characters of `oldContent`, and nothing on the
deletion path widens it to whole lines.

1. `RoslynSentinel.Engines.Core/SnippetMatching/SnippetStages.cs`: `FindOrdinalStage` (lines 21-32)
   returns `IndexOf(oldContent)` with length `oldContent.Length`; `FindLineEndingStage` (lines 41-66)
   returns the raw regex match. An `oldContent` with no leading indentation therefore starts after the
   file line's indentation.
2. `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs`: `ResolveEditMatch`
   (lines 1063-1133) tries those two tiers first and returns their span unchanged. `ReplaceSnippet`
   splices `TextChange(match.Start..match.Length, newContent)` (line 1661).
3. `RoslynSentinel.Engines.Core/SnippetMatching/NewContentIndenter.cs`: `ReindentAsync` runs next, but
   the inserted span of `""` is empty and `EligibleLines` skips it (`if (span.Start >= end) continue;`).
   It only ever adjusts lines that start inside inserted text, so the following line is never repaired.

Result for `oldContent = "Assert.A();\n"` (no leading indent, trailing line break) with `newContent = ""`,
`.` standing for a space:

```
before: ........Assert.A();
        ........Assert.B();
after:  ................Assert.B();
```

The deleted line's indentation stays and joins the next line's own.

By shape, derived from the code above:

| `oldContent` | Span matched | Result of `newContent: ""` |
| --- | --- | --- |
| no leading indent, with trailing line break | exact tiers, mid-line start | next line's indentation doubled (this defect) |
| no leading indent, no trailing line break | exact tiers, mid-line start | whitespace-only line left behind |
| full leading indent, no trailing line break | exact tiers, line start | empty line left behind |
| full leading indent, with trailing line break | exact tiers, line start | clean deletion |
| wrong indentation (matches only looser) | token equivalence | clean deletion when a trailing line break is present |

The last row: `SnippetTokenEquivalence.TryAccept` (`SnippetTokenEquivalence.cs`) moves the start back to
the line start when only whitespace precedes the match, and extends the end over the line break when the
snippet ends with one. So a snippet with slightly wrong indentation can delete cleanly while the
unindented one, an exact substring, does not.

The same match-then-splice calls are in `ReplaceSnippetBatch` (`WorkspaceFileEditService.cs` lines 2185
and 2247-2248), so batch items are expected to behave the same.

## What is and is not confirmed

Confirmed by reading code: the span boundaries of the exact tiers, the splice of that span, and that the
indent pass does nothing for empty `newContent`.

Not confirmed:
- Which `oldContent` shape the implementer sent. The table's first row is the only shape in the code that
  produces the reported doubling, so it is the inferred trigger.
- The table rows and the batch behaviour have not been executed.
- The count of 32 repaired lines is the implementer's report; the diff of `e6922dac9` was not inspected.
- The running server reported `isServerBinaryStale: true` during this trace; the source read is the
  worktree's, not necessarily the binary that made the write.

Test coverage: no test found that checks whitespace after a deletion. The closest one,
`ReplaceSnippet_BatchExplicitEmptyNewContent_AppliesPureDeletionAsync`
(`RoslynSentinel.Tests.Tools.Basic/ReplaceSnippetBatchTests.cs:293`), deletes `Pending,` and asserts only
that the text is gone. `RoslynSentinel.Tests/NewContentIndenterTests.cs` showed no empty-insertion case.
This comes from pattern searches, not a read of every `ReplaceSnippet` test.

## Why this matters

The call reports success, the file compiles, and the indent note stays silent (zero lines adjusted), so
nothing tells the caller that a line it did not name was changed. `newContent: ""` is the documented way
to delete (the tool's own refusal says "pass an empty string for a pure deletion"), and omitting the
leading indentation from `oldContent` is otherwise harmless. A caller sees the damage only by reading the
file or diff afterwards.

## Suggested direction (not implemented)

When `newContent` is empty and the matched span includes a line break, with only whitespace before the
span on its first line, extend the span back to that line start before splicing (the convention
`SnippetTokenEquivalence.TryAccept` already uses), in all `ReplaceSnippet` paths; add a test that asserts
the exact resulting text. Whether the two no-line-break shapes should also remove the leftover blank line
is a separate choice.

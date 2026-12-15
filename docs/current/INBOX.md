# INBOX - untriaged issues

Rules: (1) append one line the moment an issue is noticed, before continuing:
`- YYYY-MM-DD HH:mm <symptom> - <evidence: file:line, quoted error, run/turn id> - <code TODO location, or "no code spot">`;
(2) append only - never edit or reorder another line, so concurrent sessions do not collide; (3) an issue with
a code location also gets its inline `// TODO:` (CLAUDE.md, Deferred issues) - the code stays the source of truth,
this line is the pointer; (4) do not judge size or cause when adding - triage does that; (5) `todo-review` and
`todo-punchlist` triage every line: move it to [TODO.md](./TODO.md) (with a doc if it needs design), fix it, or
close it with a reason in [CLOSED.md](./CLOSED.md), then delete the line here. Code TODO markers are listed in
[todo_markers.md](../generated/todo_markers.md) (regenerate with `pwsh -NoProfile -File scripts/Get-TodoMarkers.ps1`).

## Untriaged
- 2026-12-15 18:30 LocateSymbol substring-retry hint and hidden-test count ignore fileGlob, so counts can include declarations outside the glob - RoslynSentinel.Services.Basic/Navigation/SymbolNavigationService.cs LocateSymbol (fileGlob filter) - TODO at that filter
- 2026-12-15 19:40 FileNotFoundMessage.Build overloads are superseded by Compose and stay [Obsolete] (~111 CS0618 warnings) until plan Step 41 removes them - RoslynSentinel.Common/NotFound/FileNotFoundMessage.cs Compose - TODO at Compose (covered by plan_shared_text_builders_typed_facts Step 41)

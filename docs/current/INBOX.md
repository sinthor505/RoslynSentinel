# INBOX - untriaged issues

Rules: (1) append one line the moment an issue is noticed, before continuing:
`- YYYY-MM-DD HH:mm <symptom> - <evidence: file:line, quoted error, run/turn id> - <code TODO location, or "no code spot">`;
(2) append only - never edit or reorder another line, so concurrent sessions do not collide; (3) an issue with
a code location also gets its inline `// TODO` (CLAUDE.md, Deferred issues) - the code stays the source of truth,
this line is the pointer; (4) do not judge size or cause when adding - triage does that; (5) `todo-review` and
`todo-punchlist` triage every line: move it to [TODO.md](./TODO.md) (with a doc if it needs design), fix it, or
close it with a reason in [CLOSED.md](./CLOSED.md), then delete the line here. Code TODO markers are listed in
[todo_markers.md](../generated/todo_markers.md) (regenerate with `pwsh -NoProfile -File scripts/Get-TodoMarkers.ps1`).

## Untriaged
- 2026-11-30 00:23 TypeConsumers has no downward-move analysis (a type moving to a project the declaring project references needs the type's outbound project dependencies plus the mirror of in-project propagation) - plans/plan_type_consumers_tool.md decision D7/D10, no known caller - no code spot
- 2026-11-30 01:00 Offload re-scan (Find-OffloadedResults.ps1 -Since '2026-11-26 17:22', 278 runs) found 1 error-only failure cut at or under 40,960 chars: ReplaceRange 16,438 chars (kind fit, errorOnly) at run 20261127-010531-733 turn 3; non-detached offloads at or under 19,200: 0 - scratch offload-scans\20261130-005315\summary.txt - no code spot

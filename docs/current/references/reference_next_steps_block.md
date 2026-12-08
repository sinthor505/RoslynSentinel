# Reference: how a session ends - next-step commands, progress tables and full plan names

**Status:** CURRENT 2026-12-08. Owner requirements of 2026-12-08.

## Purpose

The owner tracks work across many chats and must not have to switch between them to see where things
stand. Consult this when a session finishes or stops a piece of work, suggests a follow-up (including
"in a fresh chat"), or names a part of a plan.

## How it works

### Full names (every message and question dialog)

The reader may see only that one message or dialog, so a part of a plan is never a bare "step 6" or "P2".
Name the plan, each level down to the part, and a short title:
"layering roadmap, Phase 4.1e step 6 plan 2 (status, warnings, findings)". The same applies to the
numbered steps of the plan being run when that plan is part of a larger one.

### Next steps (end of the message)

- Every follow-up that is applicable now, in recommended order, each with one line of why.
- A follow-up a skill covers is the exact command to paste into a fresh chat. It is self-contained: the
  doc path, and the part when the doc has several. Use only skills in the current skill list.
- A manual action (restart a server, register a task) is listed as an action for the owner.
- Work that is blocked stays in the progress table, not here. Nothing to do: say so.

| Follow-up | Command |
| --- | --- |
| Design a plan or a part of one | `/plan-design <part name> of <doc path>` |
| Run an approved plan | `/implement-plan <plan path> [present or away] [batched or direct]` |
| Settle TODO.md items | `/todo-review` |
| Work through ready TODO.md items | `/todo-punchlist` |
| Fix inline TODO comments | `/todo-markers` |
| Continue a wrapped-up session | `Resume from handoff <sid8>` |

### Progress tables (when the work is part of a larger plan)

One table per level, from the current work up to the top master plan, columns `Item | State | Effort`:

- **State:** `done`, `**next**`, `in progress`, `partial`, `open`, `open, after <full name>`, `deferred`,
  `dropped`. Name what an open item waits for in full.
- **Effort:** S, M, L or DS (`plan-writer` skill, section 3a); `U` when nothing estimates it. Do not guess.
- Done rows may be collapsed into one.

### Where the tables live

- A plan or proposal that is part of a larger one has a `**Part of:**` line under its Status line, linking
  the parent. Follow these links upwards to find the levels.
- Each parent holds a `## Progress` table. The session that changes a part's state (approves, starts,
  closes or reorders it) updates the table in the same commit. Chat tables are copied from these, not
  reconstructed from prose.

## Usage

```markdown
**Next steps**
1. `/plan-design step 6 plan 2 (status, warnings, findings) of docs/current/proposals/proposal_x.md` - next in the owner's order.

**Phase 4.1e (result envelope)**
| Item | State | Effort |
| --- | --- | --- |
| Phase 4.1e step 6 plan 2: status, warnings, findings | **next**, not designed | U |
| Phase 4.1e step 7: services return DTOs | open, after Phase 4.1e step 6 plan 2 and Phase 4.3 | L |
```

## Gotchas

- A parent with no `## Progress` table: add one from its current content, and say so in the report.
- An effort given for a group of steps is not split between them; the parts without their own are `U`.

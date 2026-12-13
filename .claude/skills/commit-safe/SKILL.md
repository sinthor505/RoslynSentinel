# .claude/skills/commit-safe/SKILL.md
---
name: commit-safe
description: Commit only this session's changes, safely, alongside peer sessions
---
1. Run git status and list the files this session edited.
2. Stage only those files. For shared files (TODO.md, CLOSED.md), stage only your own hunks.
3. State test status in the message: full-pass, partial (which), or not-run.
4. Commit. Then report any unstaged peer files you left behind.
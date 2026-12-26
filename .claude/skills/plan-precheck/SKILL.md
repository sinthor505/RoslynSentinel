---
name: plan-precheck
description: Run the five-reviewer readiness panel on an existing draft plan without a design session - merge the findings, fix what needs no owner decision and list the remaining owner questions, but never approve the plan. Use for a plan written outside plan-design, or when the user says "precheck <plan>". For a draft that plan-design is still working on, use plan-design.
---

# Plan precheck

Run phase 8 ("Readiness gate: the review panel"), steps a to h, of `.claude/skills/plan-design/SKILL.md` on the plan at
$ARGUMENTS. That phase, the agents it names and `docs/current/references/reference_plan_review_panel.md` hold all the
rules; add none here.

Differences from a design session:
- Stop after phase 8. Do not run phase 9: no `APPROVED` status, no `Readiness (plan-design)` Decision entry, no commit.
- Where phase 8 sends a finding to phase 3 as a question, put it in the plan's "Risks and open decisions" instead.
- End by saying whether the gate would pass, and name `/plan-design <plan path>` as the way to settle the rest and approve.

# Reference: plan review panel - findings format and shared rules

**Status:** CURRENT 2026-12-26. Written with the panel agents.

## Purpose

The one definition of how the five plan reviewers report, read by each of them and by the `plan-design` skill
(phase 8), which merges their reports. The reviewers are `anchor-verifier`, `compile-prober`,
`tool-limits-prober`, `principles-checker` and `reuse-skeptic` in `.claude/agents/`.

## How it works

### Input

The caller gives: the plan path, the code root (the checkout to judge the plan against) and, on a rerun, the plan
diff and the reviewer's open finding IDs. Nothing else: no design reasoning, no other reviewer's findings.

### Findings format

One table, most severe first, then the two closing lines. No other prose.

| ID | Severity | Plan step | Evidence | Problem | Proposed fix | Decision |
| --- | --- | --- | --- | --- | --- | --- |
| `TL-1` | blocker | Step 2, "move X to Y" | `src/Foo.cs:120`; tool output quoted | what goes wrong, in one sentence | the exact plan text or call to use instead | none |

- **ID:** the reviewer's prefix (`AV`, `CP`, `TL`, `PC`, `RS`) and a number that stays fixed across reruns.
- **Severity:**
  - `blocker`: run as written, the step fails, is refused, does not compile, writes something wrong, or makes the
    implementer stop or guess;
  - `major`: the step succeeds, but breaks a documented rule, leaves a behaviour untested or causes certain rework;
  - `minor`: wrong text, count or name that misleads nobody for long.
- **Plan step:** the step heading, or the section (`Decision`, `Tests`, `Anchors`).
- **Evidence:** `file:line` read in this run, plus the quoted compiler error or tool refusal when there is one. For a
  rule: the rule document and its line. A finding without evidence is not reported.
- **Decision:** `none` when the plan's own goals or the repo rules settle the fix; otherwise `owner:` and the choice in
  one phrase. "Ask, or decide and report?" in `reference_askuserquestion_conventions.md` decides which.

Closing lines:
- `Checked:` what was checked and is clean, with counts.
- `Not checked:` what was skipped and why. A skipped check is never reported as clean.

### Rules for every reviewer

- Report only what your brief covers. Something serious outside it: one line under `Not checked`.
- An unlikely edge case, or one in an Advanced or Experimental tool, is not a finding (CLAUDE.md, Mission).
- A problem that disappears when an earlier step or a named prerequisite plan lands is not a finding; say so once under
  `Checked`.
- Never edit the plan or the repo. Scratch output goes under `<scratch root>\plan_panel_<slug>\`.
- On a rerun: mark each open finding `fixed` or `not fixed`, then report new findings in the changed text only.

## Gotchas

- Plans carry no line numbers, so cite plan text by step and quoted phrase, and source by `file:line`.
- Validated 2026-12-26 on the draft of `plan_pwm_test_double_real_hub` (712123da8, code at 42c455de7) against its real
  reviews: of 16 applicable findings the first run found 8 in full and 4 in part; after the briefs were sharpened, both runs
  together found 13 in full and 3 in part. The second figure was measured on the plan the briefs were tuned on.
- `anchor-verifier` needs Sonnet: on Haiku it skipped the closed-list check twice and reported plans in `closed/` as missing.
- Runs vary: a rerun of the same reviewer lost one finding it had made before, so keep open findings across rounds.

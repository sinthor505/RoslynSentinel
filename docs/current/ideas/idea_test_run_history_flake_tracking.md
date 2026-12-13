# Idea: keep test run records longer and use them to track flaky tests

**Status:** NOT DESIGNED 2026-12-12. Raised by the owner while designing saved RunTest run files.

## What happened

The Build/RunTest result plan ([plan_build_runtest_result_dtos.md](../plans/closed/plan_build_runtest_result_dtos.md), D19, D20)
saves each RunTest run under `.roslynsentinel/testruns/` and prunes old runs after server startup. The owner noted that
keeping results for longer would allow flake tracking, and asked for it as a separate plan.

## The actual gap

The server keeps no history of test outcomes, so a test that fails intermittently looks like a new failure each time.

## Possible fixes (not decided)

- Keep more run folders (a longer retention setting): simplest, but disk grows with full console logs.
- Append one compact line per test outcome to a history file that the sweep does not prune: small, needs its own format.
- Report on a failed result that the test also passed or failed in recent runs: the useful surface, needs the history.

## Owner input (2026-12-12)

- RunTest could report each failed test's past results, for example runs recorded, times failed, last passed.
- Report facts, not a "flaky" verdict: an earlier failure may have been a real break. A commit hash does not show
  uncommitted edits, so telling the two apart needs design.
- Counting "failed N of M" needs which runs ran the test; re-reading a week of full result files is likely too slow, so
  a compact per-run outcome index is one option.
- Retention starts at 7 days (plan D21); the plan stamps each run with time, commit, scope, suite and filter (D22).
- A query tool over saved results (for example `SearchTestResults`: by name, class, outcome, run; returns full message,
  stack and output) belongs here, where questions span runs. It could also read raw TRX instead of the plan's own files.
  Costs to weigh: claude-lean schema budget headroom was 194 characters on 2026-12-12 (RunTest's schema is about
  3,000), and TRX is about 23 MB per full run against 4-5 MB.

## Related

- plan_build_runtest_result_dtos.md

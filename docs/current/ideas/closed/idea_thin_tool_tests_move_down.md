# Idea: Thin the tool-level tests and move the deeper ones to engine or service tests

**Status:** SUPERSEDED (closed in the 2026-12-24 doc cleanup). Phase 5.2b, which this idea waited for, was folded into tool boundary plan 4 ([plan_tool_tests_to_services](../../plans/closed/plan_tool_tests_to_services.md)); the classified test classes are already in `Tests.Services.Basic`, and the follow-ups are TODO.md lines.

Earlier status: NOT DESIGNED 2026-12-05. Deferred from `plan_test_workspace_fake_migration_remainder` (D5, D6 not built, D10).

## What happened
The heavy `Tests.Tools.Basic` fixtures load a solution from disk to test tools that mostly forward to a service. A
read-only classification of 133 tests (CreateFileDeleteFile, SearchMode, SemanticFindReplace) found 25 already covered
by a lower test, 43 movable down and 64 that stay at tool level without an MSBuild load. Per-test lists:
[finding_test_suite_degradation_under_load](../../findings/closed/finding_test_suite_degradation_under_load.md), section "Heavy
tool test classification".

## The actual gap
Tool-level fixtures carry engine-level coverage, so each case pays for a workspace and sometimes a disk load.

## Possible fixes (not decided)
- Remove the disk loads, then move the movable tests to engine or service tests (the owner's D5). Delete a covered test
  only where the lower test asserts everything it does (D6). The load-time share was never measured, and the project's
  wall time is set by the RunTest, Build and git fixtures, so expect lower CPU load more than a shorter run.
- Leave it to roadmap Phase 5.2b (move `*Service` tests into their own projects), which has no plan yet.

## Related
[plan_test_workspace_fake_migration_remainder](../../plans/closed/plan_test_workspace_fake_migration_remainder.md),
[plan_roadmap_layering_and_project_splits](../../plans/plan_roadmap_layering_and_project_splits.md).

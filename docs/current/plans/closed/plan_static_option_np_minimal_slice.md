# Plan: free McpToolsetControlTests from [NonParallelizable], correct the stale validator-cache NP comments, and mark the EolResolverTests race

**Status:** IMPLEMENTED 2026-12-05. 0519238a, b8e439b7. Verified at e56ea4e6: three Tests.Server fast runs with 0 failures and serialSec 60.9 / 59.2 / 57.1 (target <= 65, baseline 77.2); full suite 13,158 passed, 0 failed, 179 skipped.

## Problem

Tests.Server still runs one test at a time for most of its wall time. In a fast run at e8a0e6af it was 98.1 s wall,
77.2 s at concurrency <= 1, and only NP fixtures from 26 s to 98 s (D9-baseline). The largest of them,
McpToolsetControlTests (17.1 s), changes no static at all (D15). Its NP comment, and six others, cite a shared
validator schema cache that is not shared (D17). Separately, EolResolverTests changes the static EolPolicyOptions
while running in parallel (INBOX.md 2026-12-04 00:10; TODO at EolResolverTests.cs:5): a latent race with any parallel
reader.

The wider fix (a per-async-context settings overlay that frees about 48 more fixtures) was designed in this
plan-design session and parked as proposals/proposal_scoped_static_options_overlay.md (D23).

## Decision

- D23 (2026-12-04, owner, Q23 = A): build only this minimal slice now; the overlay design (questions Q1-Q22 of this
  session) moves to proposals/proposal_scoped_static_options_overlay.md, status PROPOSED. Why: after
  plan_test_workspace_fake_migration Step 9b, the overlay's upper bound is about 55 s of Server serial time plus about
  14 s in Battery.Basic; the minimal slice gets 17 s with no production change.
- D8 (2026-12-04): no sequencing with plan_test_workspace_fake_migration Step 9b; it is done (bf49909d, 73bb7324).
- D9-baseline (2026-12-04, probe): Tests.Server fast run at e8a0e6af,
  c:\tmp\rs-testtrees\_results\e8a0e6af-20261204-104841-852 (1210/1244 passed, 34 skipped, 0 failed);
  `scripts/Get-TestRunTimings.ps1 -Run e8a0e6af-20261204-104841-852 -View Projects` gives wall 98.1 s, serialSec
  77.2 s; `-View Fixtures` gives McpToolsetControlTests 73 tests, 17.1 s, offsets 55.7-72.8 s, all in the serial tail.
- D15 (2026-12-04, investigation): McpToolsetControlTests writes no process-wide static: no SchemaOptions,
  ToolCallEchoOptions, StartupSettings, Environment or ToolCallHint write in the file. ApplyStartupToolsets
  (RoslynSentinel.Server.Advanced/ServerStartupHelpers.cs:173) writes only per-host ToolsetService and
  TabToolsetStateStore instances. It reads SchemaOptions through host construction. AddRoslynSentinelTools* internals
  were not read, but many parallel Server host fixtures already call them, so a static write there would already
  race. Safe to drop NP under the 2b67ce1f rule (every SchemaOptions writer stays NP).
- D17 (2026-12-04, investigation): ToolArgumentValidator.SchemaCacheBySnapshot is a ConditionalWeakTable keyed by
  ToolSurfaceSnapshot instance (RoslynSentinel.Server.Advanced/ToolArgumentValidator.cs:16), bypassed for Version 0
  and ToolSurfaceSnapshot.Empty; each ToolSurfaceController owns its snapshot. The real shared state is SchemaOptions.
- D7 (2026-12-04, from Q23 = A): fix the EolResolverTests race with [NonParallelizable] and a why-comment, not a scope
  (the scope needs the parked overlay).
- D19 (implementer default): comments state the real shared state; no other wording changes.
- Readiness (plan-design): independent review clean at fa6e43fa (2026-12-04, explore-tier2 sonnet, after one fix
  round; 7 findings fixed: 5 extra ResetStatics comments, unique McpToolsetControlTests anchor, RunTest for
  RoslynSentinel.Tests.Engines.Basic, docs-commit precondition, sourced 65 s target, S0 tier, lane lines).

Grounding, probes D2/D3 and investigations D16/D22 from this session are recorded in the proposal.

## Execution rules

Run mode: Direct - two S slices on disjoint projects, no supervision needed.

| Step | Operations | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | 1 (one ReplaceSnippet batch) | 7 | 14 | 0 | 1 (RoslynSentinel.Tests.Server) | S0: operations<=1, files<=8, callsites<=25, projects<=2 | implementer-sweep |
| 2 | - | 1 | 1 | 0 | 1 (RoslynSentinel.Tests.Engines.Basic, folder RoslynSentinel.Tests.Basic) | D0: files<=3, edits<=10 | implementer |

Steps 1 and 2 touch disjoint projects and can run as a pair; the dispatcher builds once after both.

Overlap (2026-12-04): roslynsentinel-15's plan_test_workspace_fake_migration_remainder.md (design only) swaps
LoopLatchTests, McpServerStatusWireSizeTests and ServerStatusSettingsTests to FakeWorkspaceManager. None of them is in
this plan's files. Baseline pin: D9-baseline (commit e8a0e6af).

Precondition: this plan and proposals/proposal_scoped_static_options_overlay.md are committed before Step 2's commit
(Step 2's comment cites the proposal path).

Verification (dispatcher, after the last commit):
- three Tests.Server fast worktree runs:
  `pwsh -NoProfile -File scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees -Ref <last commit> -Suite fast -Projects RoslynSentinel.Tests.Server`;
- one `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Engines.Basic, filter: "FullyQualifiedName~EolResolverTests|FullyQualifiedName~EolFileWriterTests")`.
  Not the worktree script: it cannot find that project today (INBOX.md 2026-12-04, TODO at
  scripts/Invoke-WorktreeTests.ps1:251; the folder is RoslynSentinel.Tests.Basic, the csproj RoslynSentinel.Tests.Engines.Basic).

## Steps

### Step 1 - Drop NP from McpToolsetControlTests and correct the validator-cache comments

- Files: RoslynSentinel.Tests.Server/McpToolsetControlTests.cs, RoslynSentinel.Tests.Server/ActiveToolSurfaceLiveTests.cs,
  RoslynSentinel.Tests.Server/HiddenParametersParityTests.cs, RoslynSentinel.Tests.Server/ToolSchemaPatchPipelineTests.cs,
  RoslynSentinel.Tests.Server/ToolSurfaceControllerTests.cs, RoslynSentinel.Tests.Server/ToolSurfaceControllerWiringTests.cs,
  RoslynSentinel.Tests.Server/ToolSurfaceParameterTests.cs (7 files, 14 edits)
- Depends on: none
- Effect: text-neutral (test attributes and comments only).
- Lane: implementer-sweep, tier S0.
- Change: one `ReplaceSnippet(action: apply)` call with `batchEdits` (14 edits):
  - McpToolsetControlTests.cs, two edits:
    - delete the two header comment lines 7-8,
      `// [NonParallelizable]: the e2e cases share process-wide statics (ToolArgumentValidator.SchemaCacheBySnapshot,`
      and `// SchemaOptions), and one case reads them while another host is starting.`;
    - delete the class attribute at line 29, anchored on the unique two-line text `[TestFixture]` + newline +
      `[NonParallelizable]` (lines 28-29), keeping `[TestFixture]`. The bare text `[NonParallelizable]` also occurs in
      the line 7 comment, so never anchor on it alone.
  - In each of ActiveToolSurfaceLiveTests.cs:14, HiddenParametersParityTests.cs:22, ToolSchemaPatchPipelineTests.cs:21,
    ToolSurfaceControllerTests.cs:17, ToolSurfaceControllerWiringTests.cs:17, ToolSurfaceParameterTests.cs:25, replace
    the line
    `[NonParallelizable] // mutates the process-wide SchemaOptions (HiddenParameters) and the validator schema cache (ToolArgumentValidator.SchemaCacheBySnapshot)`
    with
    `[NonParallelizable] // mutates the process-wide SchemaOptions (HiddenParameters)`.
  - HiddenParametersParityTests.cs:36 (in ResetStatics): replace
    `// Same reset as ToolSchemaPatchPipelineTests: profile and explicit hidden list, hidden-name registry, validator schema cache.`
    with
    `// Same reset as ToolSchemaPatchPipelineTests: profile and explicit hidden list, hidden-name registry.`
  - In each ResetStatics of ActiveToolSurfaceLiveTests.cs:31, ToolSchemaPatchPipelineTests.cs:43,
    ToolSurfaceControllerTests.cs:32, ToolSurfaceControllerWiringTests.cs:34, ToolSurfaceParameterTests.cs:40, replace
    `// Process-static: the profile and explicit hidden list, the hidden-name registry, and the validator's schema cache.`
    with
    `// Process-static: the profile and explicit hidden list, and the hidden-name registry.`
  Re-read each site first (ReadFile, small ranges); line numbers are from 2026-12-04.
- Done when: Build 0 errors; `Search(mode: text, query: "SchemaCacheBySnapshot|validator's schema cache|validator schema cache", includeTests: true)`
  returns only RoslynSentinel.Server.Advanced/ToolArgumentValidator.cs.
- Defaults: touch no other attribute or comment; if a line no longer matches the quoted text, RESCOPE with the
  current text.
- Effort: S
- Done: 0519238a

### Step 2 - Mark the EolResolverTests race

- Files: RoslynSentinel.Tests.Basic/EolResolverTests.cs
- Depends on: none (pairs with Step 1)
- Effect: text-neutral (test attribute and comment only).
- Lane: implementer, tier D0.
- Change: one `ReplaceSnippet(action: apply)` replacing the line above `public class EolResolverTests`:
  `// TODO Mutates static EolPolicyOptions via Configure in a parallel (non-NP) fixture; races any concurrent reader of EolPolicyOptions.Mode. Fix with a scoped override or [NonParallelizable].`
  with
  `[NonParallelizable] // mutates the process-wide EolPolicyOptions via Configure (readers: EolFileWriter, EolPrePass, ServerStatusTools); a scoped override is proposed in proposals/proposal_scoped_static_options_overlay.md`
- Done when: Build 0 errors; `Search(mode: text, query: "TODO", fileGlob: "RoslynSentinel.Tests.Basic/EolResolverTests.cs", includeTests: true)` returns nothing.
- Defaults: touch nothing else in the file.
- Effort: S
- Dispatcher, after the commit: append one INBOX.md line marking the 2026-12-04 00:10 EolResolverTests line resolved
  (commit hash), per the INBOX append-only rule.
- Done: b8e439b7

## Tests

No new tests: both steps change attributes and comments only. Behaviour checks, run by the dispatcher:

| Test / run | Covers | Fixture | Pass criterion |
| --- | --- | --- | --- |
| Tests.Server fast run x3 (all of McpToolsetControlTests, 73 tests) | McpToolsetControlTests is safe in parallel (D15) | existing in-process hosts | 0 failed in each run (34 skipped as at D9-baseline) |
| `Get-TestRunTimings.ps1 -Run <run> -View Projects` on one of those runs | the gain | - | Tests.Server serialSec <= 65 s: D9-baseline 77.2 s minus McpToolsetControlTests' 17.1 s gives 60.1 s, plus a 5 s noise margin (an assumption, not measured); McpToolsetControlTests firstOffsetSec before the run's tailStartSec in `-View Fixtures` |
| RunTest on RoslynSentinel.Tests.Engines.Basic, filter EolResolverTests, EolFileWriterTests | Step 2 compiles and both fixtures pass | existing | 0 failed |

## Out of scope

- The settings overlay and the about 48 fixtures it would free: proposals/proposal_scoped_static_options_overlay.md.
- Every other NP fixture (process-state, timing, OutOfProcess, reload/debounce, serial assemblies).
- The same stale "ToolArgumentValidator caches are process-static" wording in Tests.ModelEval comments
  (EvalToolSchemaVisibilityTests.cs:15, RunTestOnFixtureTests.cs:20, StopAdherenceControlRunTestTests.cs:21,
  WideningGateMessageTests.cs:20): that assembly runs serially, so the comments cost nothing; left for the overlay work.
- Fixing scripts/Invoke-WorktreeTests.ps1 project discovery (INBOX.md 2026-12-04; needs an owner decision on the
  folder/csproj naming).

## Risks and open decisions

- If a McpToolsetControlTests test fails only in the parallel runs, restore its `[NonParallelizable]` with a why-comment
  naming the failure, and record it in INBOX.md. Exception: a solution-load timeout is not fixed with NP
  (docs/current/references/reference_known_failing_tests.md, D5); these hosts load no solution, so none is expected.

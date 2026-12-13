# Plan: Move the Build/RunTest area into its own production project

**Status:** IMPLEMENTED 2026-12-13. 4f0e890d, ef44c78f, b4a24724, 16288df5, f84d7d32, dc6cdb90, 72e751eb, c410751b, docs 7acaf1e7.

**Part of:** [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md), Phase 4.3.

## Problem

The Build and RunTest logic is 17 files (3,559 lines) inside `RoslynSentinel.Engines.Basic`, which does several unrelated jobs. It should be its own
project, `RoslynSentinel.Engines.BuildTest` (owner goal 2026-11-26: one job per project). Origin:
[proposal_isolate_heavy_test_areas_by_project.md](../../proposals/proposal_isolate_heavy_test_areas_by_project.md), Area 2; route:
[reference_splitting_functionality_out_of_common.md](../../references/reference_splitting_functionality_out_of_common.md).

The heavy Build/RunTest fixtures already have their own test project, `RoslynSentinel.Tests.Tools.Basic.BuildRunTest` (dbd42f71), and the test-run
policy ([plan_session_test_run_policy.md](../plan_session_test_run_policy.md), D2) runs it at `suite: full` only when the area changed. Five
`OutOfProcess` area fixtures still sit in other projects, so under D2 an area change runs them only in the nightly.

### Facts (grounding and probe, 2026-12-12)

The whole route was rehearsed on a throwaway worktree at e8044386 (removed afterwards): `MoveMember`, `CreateProject`, one `MoveFile` call for 19
files, `ChangeNamespace` (65 files, 588 references), one `MoveFile` call for the 5 fixtures, `ChangeNamespace` of the test folder, `MoveType` for 2
of the 5 `Common` types. Result: full build 40 projects, 0 errors; area project 166 tests, 157 passed, 2 skipped, 7 failed (all
`BuildIsolationTests.DotnetSpawningCallers_...` path cases); 542 ratchet and wiring tests, 2 failed (`BareFileWriteRatchetTests`,
`ArchitectureDocFreshnessTests`). Probe findings, each written into its step:

- `MoveMember` needs the static target class to exist, and rewrites the fully qualified call at `RoslynSentinel.Tests/TestSolutionFixture.cs:193` to
  a bare name with no `using` (INBOX 2026-12-12 22:50).
- A `MoveFile` set is refused while any staying file uses a moving type (here the three DI registrations).
- Consumers that reach a moving type only transitively fail the move's gate; 13 projects need a direct `ProjectReference`.
- Missing grants: `Common` and `Git` to the new project; `Git` to `BuildRunTest`. A missing `Common` grant shows as CS0122 on
  `FallbackGitReader.GetStatus` ("is currently public"); do not change that member.
- `BuildRunTest` lacks the global `using RoslynSentinel.Tests.Support.Basic` that `Tests.Tools.Basic` has.

Baseline reference: nightly `b67a83ac-20261212-060002-29552`: `BuildRunTest` 99 tests, 123.2 s wall; full run 15,042 tests, 1,059.5 s.

## Decision

Dated entries; later entries do not override earlier ones unless they say so.

- **2026-11-26, constraint (owner):** no new functionality goes into Common for lack of a home.
- **2026-11-26, goal (owner):** focused single-responsibility projects; the new project owns the whole build/test-run responsibility.
- **2026-11-26, mechanics (owner):** file moves, project wiring, a namespace rename; no redesign, no new seams unless a compile edge forces one. A
  build/test DTO moves with the area when only mechanical fixes are needed.
- **2026-11-26, Q3 names (owner):** `RoslynSentinel.Engines.BuildTest` (the test-project name is superseded by M1).
- **2026-11-26, Q5 namespace (owner):** keep the old namespaces during the moves; one rename step afterwards.
- **2026-11-26, Q7 tests that move (owner):** only the `OutOfProcess` fixtures whose subject is the area, tool-level ones included. In-process area
  tests stay and gain a reference.
- **2026-11-26, Q8 (owner):** `RepoPathWorktreeTests` moves to the area test project.
- **2026-11-26, Q9 (owner):** `MoveMember` moves the MSBuild pin members from `BuildIsolation` to a new static class `MsBuildPins` in Engines.Basic,
  before the project move.
- **2026-11-26, Q10 (owner):** the owner is present during the run.
- **2026-11-26, Q29 (owner):** one production project and one test project for Build and RunTest.
- **2026-12-12, resumed as roadmap Phase 4.3 (planner).** The first draft's rename and hint-extraction work (Q2, Q6, Q30, Q33-Q38) is done elsewhere.
- **2026-12-12, order against Phase 4.0b (owner):** the 4.0b Common namespace sweep runs after this move.
- **2026-12-12, M1 (owner; reopens Q3's test name):** `RoslynSentinel.Tests.Tools.Basic.BuildRunTest` stays as the area test project.
- **2026-12-12, M2 (owner):** `RepoPathWorktreeTests` and `BuildDiagnosticsAttributionFindingsTests` move to the area test project, an approved
  exception to the Phase 5.2b rule (service tests in `*Service` test projects).
- **2026-12-12, M3 (owner):** this move runs before `plan_concurrent_runtest_solution_scope.md` and the Build/RunTest `TODO.md` lines.
- **Readiness (plan-design): independent review clean at 9a8e4819** (2026-12-12; one blocker and six fixes applied, then re-checked).

Implementer defaults (planner):
- Q9 covers both `RemoveInheritedMsBuildPins` overloads, `MsBuildPinnedVariables` and `DisableNodeReuseVariable`; leaving the constant behind would
  make Engines.Basic reference the new project.
- `BuildResultProjector` moves. The hint, detail and `TestRunFileStore` types move with the engines that own them.
- `BuildNotRunException`, `TestRunNotRunException`, `TestOutcome`, `TestResultsFilter`, `TestSuite` move and take the new namespace.
  `ToolTimedOutException`, `NoProjectsException`, `BuildResult`, `BuildVerifyLevel`, `TestRunRetentionOptions`, `ChildProcessCapture` stay.
- DI: new `AddRoslynSentinelEnginesBuildTest()`, called from `AddRoslynSentinelToolServicesBasic`.

## Current design

Built: `Engines.BuildTest` (19 moved files plus 5 `Common` types) above `Engines.Basic`; `MsBuildPins` in `Engines.Basic`; 5 fixtures into
`BuildRunTest`. Left out: tool, service, renderer and `CallArgs` code; any wire or schema change. Checklist exceptions: M2 only.

Simplest alternative (checklist item 7): leave the five build/test types in `Common` and skip step 3. Rejected: the owner's DTO rule moves them when
the fix is mechanical. The split was rehearsed for two of the five and their move not at all; step 6 leaves a type in `Common` if it is not.

## Execution rules

Run mode: Batched (`implement-plan` allows Direct only for up to 4 steps without a senior). Batch A = steps 1-4 (preparation), batch B = steps 5-8
(the moves), each with one orchestrator that dispatches `implementer-senior` serially; step 9 is the main session's. Nothing pairs: one loaded
solution, serial edits.

- Implementer briefs ask for the edits and `Build` only. Every `RunTest` line in a "Done when" is run by the orchestrator.

- One commit per step at `Build(level: fullBuildThrowaway)` 0 errors, with a `Plan: plan_isolate_build_test_area_into_own_project` trailer; the last
  carries `Closes:`.
- Before step 2: `ListAgents`, then `HOLD` on the files of the move set and the five fixtures to any session editing them; `RELEASE` after step 8.
- `CreateProject`, `ChangeNamespace` and `MoveType` are gated: `McpToolsetControl(names: [...], enabled: true)` first.
- After any `.csproj` or `.slnx` edit: `LoadSolution(forceReload: true)`.
- Every `MoveFile` uses `namespaceHandling: keep` and runs once with `dryRun: true` first. A refusal that the step's Defaults do not cover is a
  RESCOPE.
- Undo a bad step with `UndoChange(changeId)`, not by hand.

| Step | Files | Edits / call sites | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 | 0 | 0 | 4 test projects | orchestrator |
| 2 | 12 | 1 `MoveMember` (18 sites) + 3 small edits | 5 | implementer-senior |
| 3 | 7 | 5 `MoveType` | 1 | implementer-senior |
| 4 | 3 | 3 | 2 | implementer-senior |
| 5 | about 19 | project + 13 references + 4 grant/using items | 16 | implementer-senior |
| 6 | 24 moved + 5 test files | 1 `MoveFile` + ratchet lists | 4 | implementer-senior |
| 7 | about 65 | 2 `ChangeNamespace` | 10 | implementer-senior |
| 8 | 6 | 1 `MoveFile`, 1 `ChangeNamespace`, 1 new file | 4 | implementer-senior |
| 9 | docs | - | - | main session |

## Tests

No new tests: the change is a mechanical move and existing tests cover the behaviour. Pass criterion everywhere: 0 failures.

| Behaviour | Test (existing) | Layer | Asserts |
| --- | --- | --- | --- |
| Child `dotnet` processes still strip the MSBuild pins | `BuildIsolationTests`, `RunTestMsBuildPinStripTests` | engine | environment entries; listed callers name `MsBuildPins` |
| Hosts still resolve the Build engines | `ToolClassRegistrationTests`, `ToolClassRegistrationAdvancedTests` | server | provider validates on build |
| Area fixtures all run with the area | counts rule (step 8) | - | summed test count unchanged |
| Ratchets still cover the moved code | `BareFileWriteRatchetTests`, `ErrorPolicyKindRatchetTests`, `OperationResultCodeSweepTests`, `FactRendererCoverageTests`, `TestNamespaceRatchetTests`, `IntentSelectionBanTests`, `ArchitectureDocFreshnessTests` | - | existing assertions |

## Steps

Paths are relative to the repo root. "Area project" is `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`.

### Step 1 - Baseline counts
- Files: none (the numbers go into this step's text).
- Depends on: none
- Effect: text-neutral.
- Change: at the start commit run, one at a time, `RunTest(scope: project, suite: full)` on the area project, `RoslynSentinel.Tests.Tools.Basic`,
  `RoslynSentinel.Tests.Engines.Basic` and `RoslynSentinel.Tests.Services.Basic`; record commit, total, passed, skipped and wall per project here.
- Done when: the four rows are recorded and each run has 0 failures.
- Defaults: a failure is re-run alone once; if it still fails, stop and report it before any move.
- Effort: S
- Recorded 2026-12-12 (`RunTest(scope: project, suite: full)`, 0 failures in each run):

  | Project | Commit | Total | Passed | Skipped | Wall (s) |
  | --- | --- | --- | --- | --- | --- |
  | `RoslynSentinel.Tests.Tools.Basic.BuildRunTest` | 77622e45 | 102 | 102 | 0 | 194.7 |
  | `RoslynSentinel.Tests.Tools.Basic` | 77622e45 | 1,776 | 1,775 | 1 | 79.2 |
  | `RoslynSentinel.Tests.Engines.Basic` | 77622e45 | 3,607 | 3,603 | 4 | 67.7 |
  | `RoslynSentinel.Tests.Services.Basic` | 77622e45 | 437 | 437 | 0 | 49.1 |
  | Sum (step 8 compares against this) | 77622e45 | 5,922 | 5,917 | 5 | 390.7 |
- Done: 4f0e890d

### Step 2 - MSBuild pins into `MsBuildPins`
- Done: ef44c78f
- Files: `RoslynSentinel.Engines.Basic/MsBuildPins.cs` (new), `BuildIsolation.cs`, `RoslynSentinel.Tests/TestSolutionFixture.cs`,
  `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/BuildIsolationTests.cs`; the other call sites are rewritten by the tool.
- Depends on: 1
- Effect: text-neutral.
- Change:
  1. `CreateFile` `MsBuildPins.cs`: `using System.Diagnostics;`, namespace `RoslynSentinel.Engines.Basic`, empty `public static class MsBuildPins`.
  2. `UsingDirective(add, RoslynSentinel.Engines.Basic)` on `TestSolutionFixture.cs`.
  3. `MoveMember(sourceFilePath: RoslynSentinel.Engines.Basic/BuildIsolation.cs, sourceClassName: BuildIsolation, targetClassName: MsBuildPins, memberNames: ["MsBuildPinnedVariables",
     "DisableNodeReuseVariable", "RemoveInheritedMsBuildPins(ProcessStartInfo)", "RemoveInheritedMsBuildPins(IDictionary<string, string?>)"])`.
  4. In `BuildIsolationTests.cs` (source-text test, about `:91-107`) change the expected string `BuildIsolation.RemoveInheritedMsBuildPins(` to
     `MsBuildPins.RemoveInheritedMsBuildPins(`, and `BuildIsolation.MsBuildPinnedVariables` in the failure message below it to
     `MsBuildPins.MsBuildPinnedVariables`.
- Done when: `Build` 0 errors; `RunTest(scope: project, scopeName: <area project>, suite: full, filter: "FullyQualifiedName~BuildIsolationTests")`
  passes.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: S

### Step 3 - Split the five `Common` types into their own files
- Done: b4a24724
- Files: `RoslynSentinel.Common/ToolException.cs`, `ToolEnums.cs`; new `BuildNotRunException.cs`, `TestRunNotRunException.cs`, `TestOutcome.cs`,
  `TestResultsFilter.cs`, `TestSuite.cs`.
- Depends on: none
- Effect: text-neutral.
- Change: five `MoveType(destination: ownFile)` calls, one per type. The tool also re-wraps a few one-line properties in the source file (whitespace
  only; INBOX 2026-12-12 22:19).
- Done when: `Build` 0 errors; `Git(diff)` of the two source files shows only removals and whitespace.
- Defaults: keep the tool's formatting.
- Effort: S

### Step 4 - DI registration of the three engines
- Done: 16288df5
- Files: `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBuildTest.cs` (new), `EngineServiceCollectionExtensionsBasic.cs`,
  `RoslynSentinel.Tools.Basic/ToolServiceCollectionExtensionsBasic.cs`.
- Depends on: 1
- Effect: text-neutral.
- Change:
  - New file: `using RoslynSentinel.Engines.Basic;`, namespace `Microsoft.Extensions.DependencyInjection`, a one-line summary, and
    `public static class EngineServiceCollectionExtensionsBuildTest` with
    `public static IServiceCollection AddRoslynSentinelEnginesBuildTest(this IServiceCollection services)` that calls `AddSingleton<BuildEngine>()`,
    `AddSingleton<TestRunEngine>()`, `AddSingleton<TestInstanceLauncher>()` and returns `services`.
  - Remove those three registrations from `AddRoslynSentinelEnginesBasic` (about `:42,75,76`).
  - In `AddRoslynSentinelToolServicesBasic`, after `services.TryAddSingleton(WriteToolAdviceHelper.WithAllToolsExposed());`, call
    `services.AddRoslynSentinelEnginesBuildTest();`.
  - All three in one `ReplaceSnippet` `batchEdits` call after the new file.
- Done when: `Build` 0 errors; `RunTest(scope: project, suite: fast)` on `RoslynSentinel.Tests.Tools.Basic`,
  `RoslynSentinel.Tests.Tools.Advanced`, `RoslynSentinel.Tests.Server` and `RoslynSentinel.Tests.Harness` passes.
- Defaults: a test host that fails to resolve one of the three engines gets an `AddRoslynSentinelEnginesBuildTest()` call, listed in the report.
- Effort: S

### Step 5 - Create `Engines.BuildTest` and wire it
- Done: f84d7d32
- Files: `RoslynSentinel.Engines.BuildTest/RoslynSentinel.Engines.BuildTest.csproj` (new), `RoslynSentinel.slnx`, the consumer `.csproj` files below.
- Depends on: 4
- Effect: text-neutral.
- Change:
  - `CreateProject(projectName: RoslynSentinel.Engines.BuildTest, projectType: classlib)`, then `DeleteFile` its `Class1.cs`.
  - Replace the template csproj: copy the `PropertyGroup` of `RoslynSentinel.Engines.Basic.csproj` (`net10.0`, `ImplicitUsings`, `Nullable`,
    `EnforceIntentSelection`, `Configurations`); `PackageReference System.Management 11.0.0`; `ProjectReference` to `Common`, `Git`, `Engines.Core`,
    `Engines.Basic`; `Using` for `RoslynSentinel.Common`, `RoslynSentinel.Common.Utilities`, `RoslynSentinel.Engines.Basic`;
    `InternalsVisibleTo` for `RoslynSentinel.Tests.Tools.Basic`, `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`, `RoslynSentinel.Tests.Engines.Basic`.
  - `RoslynSentinel.slnx`: give the new project the `DebugVisualStudio|*` -> `Debug` mapping its `Engines.Core` entry has.
  - Add a `ProjectReference` to it in: `Services.Basic`, `Tools.Basic`, `Rendering`, `Server.Advanced`, `Tests`, `Tests.Support.Basic`,
    `Tests.Engines.Basic`, `Tests.Server`, `Tests.Services.Basic`, `Tests.Tools.Basic`, `Tests.Tools.Basic.BuildRunTest`, `Tests.Tools.Advanced`,
    `Tests.Asyncify` (all `RoslynSentinel.` prefixed).
  - `InternalsVisibleTo`: `RoslynSentinel.Common.csproj` -> `RoslynSentinel.Engines.BuildTest`; `RoslynSentinel.Git.csproj` ->
    `RoslynSentinel.Engines.BuildTest` and `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`.
  - `BuildRunTest.csproj`: `<Using Include="RoslynSentinel.Tests.Support.Basic" />`.
  - Regenerate the architecture docs: `pwsh -NoProfile -File scripts/Generate-ArchitectureMap.ps1`.
- Done when: `LoadSolution(forceReload: true)` loads; `Build` 0 errors.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: S

### Step 6 - Move the production files
- Done: dc6cdb90
- Files: from `RoslynSentinel.Engines.Basic/`: `TestInstanceLauncher`, `TestRunEngine`, `BuildIsolation`, `BuildEngine`, `KillOnCloseJob`,
  `TestRunFileStore`, `TestRunResultProjector`, `TestSuiteFilter`, `BuildGate`, `TestInstanceModels`, `BuildGateBusyException`, `TestRunHint`,
  `TestInstanceHint`, `TestRunOutcome`, `BuildHint`, `BuildGateLease`, `GateBusyDetail`, `EngineServiceCollectionExtensionsBuildTest` (all `.cs`);
  `RoslynSentinel.Common/BuildModel/BuildResultProjector.cs`; the five files of step 3. Destination: the root of `RoslynSentinel.Engines.BuildTest/`,
  same file names.
- Depends on: 2, 3, 5
- Effect: text-neutral.
- Change: one `MoveFile` call with all 24 pairs, dry run first. In the same commit:
  `RoslynSentinel.Tests.Engines.Basic/BareFileWriteRatchetTests.cs` (3 path keys, about `:53,55,57`); in `BuildIsolationTests.cs` the three
  `TestCase` paths for `TestRunEngine.cs`, `BuildEngine.cs` and `TestInstanceLauncher.cs` (about `:91`, `:92`, `:94`) ->
  `RoslynSentinel.Engines.BuildTest/...` (the `SolutionRestore.cs` case stays in `Engines.Basic`); add the new project to
  `ErrorPolicyKindRatchetTests.ScannedProjects`, and its assembly to the lists in `OperationResultCodeSweepTests` (about `:16-32`) and
  `FactRendererCoverageTests` (about `:16-24`).
- Done when: `Build` 0 errors; `RunTest(scope: solution, suite: fast, filter:
  "FullyQualifiedName~Ratchet|FullyQualifiedName~CodeSweep|FullyQualifiedName~Coverage|FullyQualifiedName~Freshness|FullyQualifiedName~IntentSelectionBan")`
  passes (regenerate the docs first if `ArchitectureDocFreshnessTests` reports them stale), and
  `RunTest(scope: project, scopeName: <area project>, suite: full, filter: "FullyQualifiedName~BuildIsolationTests")` passes.
- Defaults: if the dry run refuses one of the five step 3 types because a `Common` file uses it, that type stays in `Common`, reported. A project
  that fails only for a missing reference to the new project gets the direct `ProjectReference`, reported.
- Effort: M

### Step 7 - Rename to the new namespace
- Done: 72e751eb
- Files: `RoslynSentinel.Engines.BuildTest/` and every file referencing it (65 files in the probe, before the five step 3 types).
- Depends on: 6
- Effect: text-neutral.
- Change: `ChangeNamespace(filePath: "RoslynSentinel.Engines.BuildTest", newNamespace: "RoslynSentinel.Engines.BuildTest")`, dry run first; then
  `ChangeNamespace` on the single file `EngineServiceCollectionExtensionsBuildTest.cs` back to `Microsoft.Extensions.DependencyInjection`.
- Done when: `Build` 0 errors; `Search(mode: text, query: "Engines\.Basic\.(Build|TestRun|TestInstance|TestSuite|TestCase|KillOnClose|GateBusy)\w*", includeTests: true)`
  returns nothing (`MsBuildPins` and `TestProjectDetector` stay and do not match).
- Defaults: the DI extension keeps namespace `Microsoft.Extensions.DependencyInjection`.
- Effort: S

### Step 8 - Move the five fixtures
- Done: c410751b (summed total 5,922 / 5,917 passed / 5 skipped, equal to step 1)
- Files: `RoslynSentinel.Tests.Tools.Basic/TestInstanceLauncherTests.cs`; `RoslynSentinel.Tests.Engines.Basic/KillOnCloseJobTests.cs`,
  `TestInstanceLauncherGitStampTests.cs`; `RoslynSentinel.Tests.Services.Basic/RepoPathWorktreeTests.cs`,
  `BuildDiagnosticsAttributionFindingsTests.cs`; new `LeakDetectorSetUp.cs` in the area project.
- Depends on: 7
- Effect: text-neutral.
- Change: one `MoveFile` call with the five pairs (dry run first) into the area project root; then
  `ChangeNamespace(filePath: "RoslynSentinel.Tests.Tools.Basic.BuildRunTest", newNamespace: "RoslynSentinel.Tests.Tools.Basic.BuildRunTest")`;
  then add `LeakDetectorSetUp.cs`: a global-namespace `[SetUpFixture]` deriving `RoslynSentinel.Tests.WorkingDirectoryLeakDetector`, as
  `RoslynSentinel.Tests.Git/LeakDetectorSetUp.cs` does, without that project's `RepoQueryProvider` install.
- Done when: `Build` 0 errors; `RunTest(scope: project, suite: full)` on the area project, `Tests.Tools.Basic`, `Tests.Engines.Basic` and
  `Tests.Services.Basic` passes, and the summed total equals step 1's sum.
- Defaults: moved fixtures keep their own parallelism attributes; no assembly-level attribute is added. If the leak detector makes an existing
  fixture fail, delete the new file, add an INBOX line and report.
- Effort: S

### Step 9 - Docs and close
- Done: 7acaf1e7 and the closing commit. Full build 0 errors; worktree fast run on 7acaf1e7 0 failures in 9 projects; area project full
  166 tests, 0 failures; live `Build(quickBuild)` and filtered `RunTest` pass on server build 72e751eb (same server source).
- Files: `docs/current/references/reference_architecture_map.md`, `reference_autonomous_run_conventions.md`,
  `reference_splitting_functionality_out_of_common.md`, `docs/generated/`, the roadmap, `plan_concurrent_runtest_solution_scope.md`, this plan.
- Depends on: 8
- Effect: text-neutral.
- Change:
  - Architecture map: the new project in the Layers table.
  - "Which tests to run": the Build/RunTest area line becomes `RoslynSentinel.Engines.BuildTest`, `MsBuildPins` (`Engines.Basic`) and
    `ChildProcessCapture` (`Common`) -> the area project.
  - `proposal_isolate_heavy_test_areas_by_project.md`: Progress row "Area 2" -> done with the commit hashes, and one note in its Area 2 section that
    the pin helper went to `MsBuildPins` and `TestProjectDetector` stayed, both in `Engines.Basic`, not `Common`.
  - Roadmap Appendix line on `BuildToolResultShapeTests`: record it as not borne out (its tests use `quickBuild` only; grounding 2026-12-12).
  - Splitting reference, Gotchas: `MoveMember` with a fully qualified call site; register-before-move for DI; wire transitive consumers first; the
    misleading CS0122 on a missing grant.
  - Concurrent RunTest plan: one Status-line note that its `Engines.Basic` anchors are now in `Engines.BuildTest`.
  - Roadmap: Phase 4.3 section, Progress row and Status (re-read first and tell the peer session that owns the 4.0b parts).
  - `Build(level: fullBuildThrowaway)`; on the final commit
    `scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot <scratch root>\wt-buildtest-close -Ref <commit> -Suite fast -Projects` with the test projects
    covering a changed production project (`RoslynSentinel.Tests`, `RoslynSentinel.Tests.Engines.Basic`, `RoslynSentinel.Tests.Server`,
    `RoslynSentinel.Tests.Services.Basic`, `RoslynSentinel.Tests.Tools.Basic`, `RoslynSentinel.Tests.Tools.Advanced`,
    `RoslynSentinel.Tests.Asyncify`, `RoslynSentinel.Tests.Harness`, `RoslynSentinel.Tests.Git`; the `Git.csproj` edit only adds grants, so the Git
    area gets no `full` run), and
    `RunTest(scope: project, scopeName: <area project>, suite: full)`; `scripts/Test-GuidanceHygiene.ps1`;
    then restart this session's server and check one `Build(level: quickBuild)` and one filtered `RunTest` on the new binary.
  - `SendMessage` the sessions holding RunTest plans that the files moved; `RELEASE` the holds.
- Done when: 0 errors, 0 failures, both live calls succeed, the plan is moved to `plans/closed/` with its commit hashes.
- Defaults: the nightly after the close is the solution-wide full run; no other solution-wide `suite: full` run.
- Effort: S

## Out of scope

- Area 3 (PersistentWorkspaceManager test-side work) and affected-test selection ([plan_runtest_affected_selection.md](../plan_runtest_affected_selection.md)).
- Any tool class split, new tool, wire text, DTO property or tool schema change.
- Splitting Build and RunTest into separate projects (Q29).
- Pre-existing `TODO` markers in the moved files (they move with them).

## Risks and open decisions

- Not rehearsed: `MoveType` for three of the five types and moving the five split files in the set (step 6 has the fallback); the leak detector in
  step 8 (fallback there).
- The rehearsal ran only filtered and area tests; step 4 and step 8 run whole projects, and the nightly covers the rest.

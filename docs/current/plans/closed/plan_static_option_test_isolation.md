# Plan: let schema and echo test fixtures run in parallel, and fail the build's tests on an unguarded process-wide write

**Status:** IMPLEMENTED 2026-12-05. 2adb7438, e5e189c4, 1189b2bc, 13fd4fb2, ff86f4a3, 822ad21e, 65adc94c, 4c83e86f, 88de7e76, bda94f35, af851b71, df8e5aa0, 4171ba29. Target met.

## Problem

Tests.Server runs about 63 s of its fast run one test at a time. Much of that is fixtures marked
`[NonParallelizable]` only because they change process-wide settings, and nothing stops a new write without the
attribute. Source: [proposal_scoped_static_options_overlay.md](../../proposals/proposal_scoped_static_options_overlay.md)
(its overlay mechanism is not built; see D1).

## Decision

- D0 (2026-12-05, owner): do it now. Goal: those fixtures run in parallel and the silent race ends. Non-goal: any
  production behaviour change when a test overrides nothing.
- D1 (2026-12-05, owner, Q1 = B): DI or a plain parameter for the cheap settings; no overlay, no new AsyncLocal. Why:
  most of the serial time for the least risk, and it removes shared state instead of adding a mechanism.
- D2 (2026-12-05, owner, Q15 = A): narrows D1 to schema profile/hidden parameters and echo. Wire path and full-suite
  staleness free no fixture; the loop latch frees 0.3 s.
- D3 (2026-12-05, owner, Q14 = No): error policy is out.
- D4 (2026-12-05, owner, Q17): split SchemaHiddenParametersTests and SchemaLeanProfileTests.
- D5 (2026-12-05, owner, Q3 = A): success wording: "The 11 fully freed fixtures and the movable tests of the 2 split
  ones run in parallel. Every other `[NonParallelizable]` fixture in Tests.Server keeps it. Tests.Server serial time
  drops by a threshold, with 0 failures across repeated runs." Replaces D0's wider wording.
- D6 (2026-12-05, owner, Q4 = yes): fixtures whose subject is `Configure` or env resolution stay serial.
- D7 (2026-12-05, owner, Q2 = A): a source-scan ratchet test fails on a process-wide write in a parallel test assembly
  outside `[NonParallelizable]`; pattern rules plus a short member list; deliberate exceptions in an allowlist with a
  reason. It does not see writes through shared helpers or by production code during a test.
- D8 (2026-12-05, owner, Q18 = A): every write the guard finds today is resolved here; no baseline file.
- D9 (2026-12-05, owner, Q9 = A): one plan: baseline, guard, schema, echo.
- D10 (2026-12-05, owner, Q11 = A): success is the median Tests.Server fast-run serial time of 3 runs dropping by at
  least 20 s against a 3-run baseline at the start commit, 0 failures. Wall time is reported and does not decide.
- D11 (2026-12-05, probe, Q19): NUnit 5.0.0 / adapter 6.4.0 honours a method-level `[NonParallelizable]` inside a
  parallel fixture (assembly `ParallelScope.Fixtures`, `LevelOfParallelism(8)`, six busy fixtures: the two marked
  methods saw 1 running test, a control saw more; 29/29 passed).
  `dotnet test <scratch root>\plan_design_static_np_method\Probe.csproj`.
- D12 (2026-12-05, owner, Q20 = A): the scan helpers the guard needs move to a shared test helper used by the guard
  and TestPlacementRatchetTests only.
- D13 (2026-12-05, owner, Q21 = A): target missed: keep the changes, report per-fixture timings, mark it missed. A
  moved fixture that proves flaky goes back to `[NonParallelizable]` with a why-comment, then re-measure.
- D14 (2026-12-05, owner, Q22 = A): fix test-project discovery in the worktree runner as part of this plan (Step 2),
  so the guard runs in the nightly. Failures it newly exposes are logged to INBOX.md, not fixed here.
- D15 (2026-12-05, probe, Q23): the HaltStamp first-keys test depends on test order. Run alone it fails
  (`RunTest`, project RoslynSentinel.Tests.Server, filter
  `FullyQualifiedName~HaltStampFilterTests.UnrecoverableTripped_AllowedCall_IsStampedWithUnrecoverableKind`: 0/1,
  HaltStampFilterTests.cs:204), because the first echo-stamped response in a process gets an extra
  `ReplaceSnippetLimits` key (ToolCallEcho.cs:112-125). Running the echo fixtures in parallel would expose it, so
  Step 14 makes the test consume that first response itself (implementer default; test-only).
- D16 (2026-12-05, implementer defaults, Q24-Q39): readiness review round 1 findings 2-9 and 11-18 applied as text
  fixes to the steps. Included: Step 2 also fixes the same folder-name assumption in Get-TestRunTimings.ps1; no hold
  on other plans, Step 15 corrects the test count for foreign commits instead.
- Readiness (plan-design): independent review clean at d6573c14 (2026-12-05, three rounds).

Simplest alternative considered: only add the guard (Steps 3, 4, 6). It ends the silent race but frees no fixture,
which is half of D0.

## Grounding (HEAD adc235a5, rechecked at d6573c14; nothing built or run unless said)

- Timings, nightly adc235a5-20261205-060002-53368: Tests.Server 1244 tests, serial 62.9 s, wall 83.9 s. The 11 freed
  fixtures sum to 27.4 s of test time, the movable tests of the split ones about 5 s. Earlier fast runs at e56ea4e6:
  serial 60.9 / 59.2 / 57.1 s. That nightly is also the probe record for the Step 1 runner command.
- A host can register its own `ParameterSurface` before the TryAdd at ServiceRegistrationExtensionsBasic.cs:444;
  existing tests already do. `ParameterSurface(ToolParameterSurfaceOptions)` is its only constructor.
- Echo is read once, in `AddToolCallEchoFilter(IMcpRequestFilterBuilder)` (ServiceRegistrationExtensionsBasic.cs).
  The three echo fixtures turn it on in SetUp and off in TearDown only.
- Parallel assemblies: Tests, Engines.Basic, Engines.Advanced, Asyncify, Server, Tools.Basic, Tools.Advanced, Git,
  Git.ProcessState, Battery.Basic, Battery.Advanced. About 345 covered write lines, 20 uncovered.
- `OrientationBreakerOptions.TripThreshold` is read only at PersistentWorkspaceManager.cs:388 and
  FakeWorkspaceManager.cs:33.
- scripts/Invoke-WorktreeTests.ps1:251-257 skips folders whose csproj name differs from the folder name;
  `Get-TestProjectDirs` (scripts/Get-TestRunTimings.ps1:220-227) has the same assumption.
- Pre-existing, unchanged: the `ToolCallHint` fallback captures schema statics on first build (ToolCallHint.cs:49-66).
- No schema or description change, so no schema-budget delta.

## Execution rules

Run mode: Batched - 15 steps across several lanes.

- Build 0 errors before each commit; 0-failure baseline; commit per step, trailer `Plan: plan_static_option_test_isolation`.
- Line numbers are from adc235a5: re-read each site before editing.
- Overlap: plan_git_hints_onto_fact_channel.md is APPROVED and adds Tests.Server tests; a session titled "Git tests
  wall time split and parallel plan" was designing in the same area on 2026-12-05 (not reachable). Do not run this
  plan while either is mid-implementation. Baseline pin: the start commit (Step 1), which is HEAD at run start.
- No step changes a signature that has callers outside its own files (Steps 5 and 7 add optional or new members).

"Call sites" counts callers to edit outside the file that declares the changed member; in-file ones are in Edits.

| Step | Files | Edits | Call sites | Projects | Tier | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 0 | 0 | 0 | - | - | dispatcher |
| 2 | 2 (scripts) | 2 | 0 | - | D0 | implementer |
| 3 | 2 | 6 | 0 | 1 | D0 | implementer |
| 4 | 7 | 7 | 0 | 3 | S2 | implementer-sweep |
| 5 | 2 | 4 | 1 | 2 | D0 | implementer |
| 6 | 2 (1 new, 1 doc) | new file | 0 | 1 | - | implementer-senior |
| 7 | 2 | 4 | 0 | 2 | D0 | implementer |
| 8 | 3 | 12 | 0 | 1 | D1 | implementer |
| 9 | 3 | about 18 | 0 | 1 | - | implementer-senior |
| 10 | 2 | about 15 | 0 | 1 | - | implementer-senior |
| 11 | 2 (1 new) | about 20 | 0 | 1 | - | implementer-senior |
| 12 | 2 (1 new) | about 25 | 0 | 1 | - | implementer-senior |
| 13 | 3 (2 new) | 1 plus new files | 0 | 2 | D0 | implementer |
| 14 | 3 | 13 | 0 | 1 | D1 | implementer |
| 15 | 0 | 0 | 0 | - | - | dispatcher |

Pairs (disjoint files; the dispatcher builds once): 3+4, 5+7, 8+9, 11+12.

## Steps

### Step 1 - Baseline

- Done: no commit; baseline at afacedad: median serial 64.0 s, wall 84.4 s
- Files: none. Depends on: none. Effect: none. Lane: dispatcher. Effort: S
- Change: three runs at HEAD of
  `pwsh -NoProfile -File scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees -Ref <HEAD hash at run start> -Suite fast -Projects RoslynSentinel.Tests.Server`;
  record in the tracker that hash, each run folder the runner prints, serialSec and wallSec
  (`pwsh -NoProfile -File scripts/Get-TestRunTimings.ps1 -Run <that run folder> -View Projects`) and the
  passed/skipped counts.
- Done when: three runs with 0 failures and their numbers recorded.
- Defaults: a failing run is re-run once; a repeat failure is a blocker, not a baseline.

### Step 2 - Find test projects whose csproj name differs from the folder (D14)

- Done: 2adb7438
- Files: scripts/Invoke-WorktreeTests.ps1, scripts/Get-TestRunTimings.ps1. Depends on: none. Lane: implementer.
  Effort: S
- Effect: behaviour-changing: the worktree runner and nightly start running Tests.Engines.Basic, Tests.Engines.Advanced
  and, per the existing default-exclusion rules, Tests.Tools.Basic.BuildRunTest.
- Change: in Invoke-WorktreeTests.ps1 (:254-257) take the `*.csproj` inside each `RoslynSentinel.Tests*` folder
  instead of building the name from the folder; keep the Support filter; remove the TODO at :251-253. In
  `Get-TestProjectDirs`, when no folder has the project's name, return the folder that holds `<Project>.csproj`.
- Done when (the dispatcher, after the step is committed):
  `pwsh -NoProfile -File scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees -Ref HEAD -Projects RoslynSentinel.Tests.Engines.Basic -Suite fast`
  produces a TRX for it, and `Get-TestRunTimings.ps1 -Run <run folder> -View Projects` shows a Ratchet count above 0.
- Defaults: failures this newly exposes are appended to INBOX.md, not fixed. A folder with two csproj files is a RESCOPE.

### Step 3 - Shared source-scan helper

- Done: e5e189c4
- Files: RoslynSentinel.Tests.Basic/TestSourceScan.cs (new), RoslynSentinel.Tests.Basic/TestPlacementRatchetTests.cs.
- Depends on: none. Effect: text-neutral. Lane: implementer. Effort: S
- Change: `CreateFile` an `internal static class TestSourceScan` (namespace `RoslynSentinel.Tests.Engines.Basic`) with
  `EnumerateCsFiles(string repo, string projectDir)`, `ParseFile(string path)`,
  `AttributeNames(SyntaxList<AttributeListSyntax> lists)` and `ShortName(string qualifiedName)`, bodies unchanged and
  access `internal`; remove those four members from TestPlacementRatchetTests and add
  `using static RoslynSentinel.Tests.Engines.Basic.TestSourceScan;`. `IsTestClass`, which sits between them, stays.
- Done when: Build 0 errors; the dispatcher runs `TestPlacementRatchetTests`.
- Defaults: touch no other ratchet.

### Step 4 - Resolve the existing unguarded writes

- Done: 1189b2bc
- Files and edits (line numbers are the write sites):
  - RoslynSentinel.Tests.Battery.Basic/OrientationBreakerTests.cs (:34): class `[NonParallelizable]`.
  - RoslynSentinel.Tests.Tools.Basic/LaunchBuildMarkerTests.cs (:9,12): class `[NonParallelizable]`.
  - RoslynSentinel.Tests.Tools.Basic/ChildProcessCaptureTests.cs (:307): method `[NonParallelizable]` on
    `RunAsync_Request_Environment_SetsAndRemovesVariables`.
  - RoslynSentinel.Tests/FakeWorkspaceManagerAccessTests.cs (:91): method `[NonParallelizable]` on
    `ReadOnly_WithAuditEnvironmentVariable_AppendsTestNameToAuditFile`.
  - RoslynSentinel.Tests/ParameterSurfaceTests.cs (:11) and ToolCallHintTests.cs (:15): class `[NonParallelizable]`.
  - RoslynSentinel.Tests/ReadEnvelopeBuilderTests.cs (:9-26): remove the `SetUp` and `TearDown` methods and the three
    `_original*` fields; the teardown writes `ReadEnvelopeThresholds` values that no test changes.
- Depends on: none. Effect: text-neutral (tests only). Lane: implementer-sweep. Effort: S
- Change: `ReplaceSnippet` batch for the attributes, each with `// writes <member>`; `Member(operation: remove)` or a
  snippet for the ReadEnvelope members.
- Done when: Build 0 errors.
- Defaults: if a test sets a `ReadEnvelopeThresholds` value after all, mark the class instead of removing the reset.

### Step 5 - Orientation threshold without a static write

- Done: 13fd4fb2
- Files: RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs, RoslynSentinel.Tests.Server/OrientationBreakerFilterTests.cs.
- Depends on: none. Effect: text-neutral. Lane: implementer. Effort: S
- Change: `public FakeWorkspaceManager(WorkspaceAccess access)` gains `int? orientationBreakerThreshold = null`
  (null = `OrientationBreakerOptions.TripThreshold`), and the breaker field (:33) is assigned in the constructor. The
  fixture registers `new FakeWorkspaceManager(WorkspaceAccess.ReadWrite, orientationBreakerThreshold: 3)` at :61 and
  drops the `Configure` call (:47) with its comment.
- Done when: Build 0 errors; the dispatcher runs `OrientationBreakerFilterTests` (7 tests).
- Defaults: `ReadOnly()`/`ReadWrite()` are unchanged. OrientationBreakerTests (Step 4) still does not reset its
  threshold; leave that.

### Step 6 - The guard

- Done: ff86f4a3
- Files: RoslynSentinel.Tests.Basic/ProcessStateWriteRatchetTests.cs (new),
  docs/current/references/reference_nunit5_test_conventions.md (a short "process-wide writes" paragraph).
- Depends on: 3, 4, 5. Effect: a new failing test on an unguarded write. Lane: implementer-senior. Effort: M
- Change: `[Category("Ratchet")]` fixture with these rules, defined once in that file:
  - Scanned: every `RoslynSentinel.Tests*` folder with an `[assembly: Parallelizable` attribute, including files
    linked by `<Compile Include>` (Tests.Git.ProcessState.csproj:55-58).
  - Write kinds. Invocations: `Configure*` on a type ending in `Options` (an invocation, not a `.Configured` read),
    `StartupSettings.Configure*`, `Environment.SetEnvironmentVariable`, `ToolCallTranscript.UseTestHostDefaults`,
    `LaunchBuildMarker.ResetEnvelopeWarningForTests`, `FileMoveMemory.Shared.Record`/`Clear`. Assignments (`=`, `??=`,
    `+=`): `StartupSettings.EnvironmentReader`/`EnvironmentNames`, `ChangedContentOptions.InlineOnApply`,
    `ToolCallHint.Current`, `ModelAgentRunner.ThinkingDefault`, `RepoQueryProvider.Current`,
    `SolutionRestore.AmbientRestore`, `ReadEnvelopeThresholds.*`.
  - Covered when `[NonParallelizable]` or `[Parallelizable(ParallelScope.None)]` is on the class, an outer class or a
    base class in the same project; or, for a write inside a test method, on that method. Setup, teardown, helper and
    `[SetUpFixture]` writes need the class.
  - NEW-DTOs, all `internal sealed record`, because no existing type carries these and tuples are not allowed:
    `ScanSource(string Path, string Text)` (input, so self-tests need no files);
    `ProcessStateWrite(string File, int Line, string Member, string Write, string Fixture, bool Covered)` (`Member` is
    the enclosing member, `Write` the written API or member, `File` repo-relative);
    `AllowedWrite(string File, string Member, string Write, string Reason)`.
  - Scan signature: `internal static IReadOnlyList<ProcessStateWrite> Scan(IReadOnlyList<ScanSource> assemblySources)`
    takes one assembly's sources and returns every write, or nothing when no source has
    `[assembly: Parallelizable`.
  - Allowlist entries (file / member / write, reason):
    - RoslynSentinel.Tests.Git/GitCommitSeamParityTests.cs / `SpawnedGitCommandsAsync` /
      `Environment.SetEnvironmentVariable` (`GIT_TRACE2_EVENT`: stray trace lines are filtered by GUID directory).
    - RoslynSentinel.Tests/TestHostAmbientDefaults.cs / `Apply` / `ToolCallTranscript.UseTestHostDefaults`, and a
      second entry for `SolutionRestore.AmbientRestore` (assembly setup, before any test).
    - RoslynSentinel.Tests.Git/LeakDetectorSetUp.cs and RoslynSentinel.Tests.Tools.Basic/LeakDetectorSetUp.cs /
      `InstallRepoQueryProvider` / `RepoQueryProvider.Current` (one-time `??=`).
  - Tests: the nine `ProcessStateWriteRatchetTests` rows in "Tests".
- Done when: Build 0 errors; the dispatcher runs the fixture green.
- Defaults: a hit not covered by Step 4/5 or the allowlist is a RESCOPE with the list, not a new allowlist entry. No
  baseline file. Reuse `TestSourceScan` and `RepoRootLocator.Find`.

### Step 7 - Static-free surface factory

- Done: 822ad21e
- Files: RoslynSentinel.Common/ToolSurface/ParameterRules.cs, RoslynSentinel.Tests/ParameterSurfaceTests.cs.
- Depends on: 4 (same test file). Effect: text-neutral. Lane: implementer. Effort: S
- Change: on `ToolParameterSurfaceOptions` add
  `public static ToolParameterSurfaceOptions From(SchemaProfile profile, IReadOnlyCollection<string> hiddenParameters)`
  holding today's body of `FromStartup()`; `FromStartup()` returns
  `From(SchemaOptions.Profile, SchemaOptions.HiddenParameters)`. Move the two origin literals into
  `public const string LeanProfileOrigin` and `HideListOrigin` on the same record. Add
  `From_LeanAndHidden_BuildsBothRuleLayers`, which asserts the origins through the constants. This is an extraction in
  the type's own file, not new logic in Common.
- Done when: Build 0 errors; the dispatcher runs `ParameterSurfaceTests`.
- Defaults: no existing signature changes and no caller of any `FromStartup` overload is edited.

### Steps 8-10, common change

In each fixture: register `new ParameterSurface(ToolParameterSurfaceOptions.From(<profile>, <hidden>))` (table below)
as a singleton on the host's `ServiceCollection` before the tool registration; remove every `SchemaOptions.Configure`
call and the reset helper that only served it; remove `[NonParallelizable]` and its comment. A host helper that took
startup args takes the hidden names instead (profile Full): `IReadOnlyCollection<string>? hiddenParameters = null`,
except `RunHostAsync`, where a required parameter follows, so it takes a required
`IReadOnlyCollection<string> hiddenParameters`. A helper with no args that needs a hidden name gains the optional
form. Assertions and test counts do not change. Effect:
text-neutral (tests only). Done when: Build 0 errors; the dispatcher runs the step's fixtures. Defaults: a test that
turns out to test `Configure` or env resolution is a RESCOPE.

| Fixture | Helper change | Surface value |
| --- | --- | --- |
| ActiveToolSurfaceLiveTests | none (`BuildHost()`) | Full, none |
| TestCategoryToolSchemaTests | none | Full, none |
| ToolSurfaceControllerWiringTests | none (`BuildHost(string mode)`) | Full, none |
| ToolSchemaPatchPipelineTests | `BuildHost(string[]? startupArgs, ...)` takes hidden names | Full, none; `RemovedDefaultPatch_IsNotApplied`: `["validateOnApply"]` |
| ToolSurfaceCacheTests | `RunHostAsync<T>(string[] startupArgs, ...)` takes hidden names; `HideValidateOnApply` becomes `validateOnApply` | per caller: that name or none; `BuildClaudeLeanHost`: Full, none |
| ToolSurfaceControllerTests | `BuildHarness()` gains the parameter | Full, none; the :178 test: `["validateOnApply"]` |
| ToolSurfaceParameterTests | `BuildHarness(ParameterSurface?)` already takes it | :165 Lean, none; :180 Full `["validateOnAply"]` (the misspelling is deliberate); :193 Full `["validateOnApply"]`; :202 Full, none |

### Step 8 - Reset-only fixtures

- Done: 65adc94c
- Files: RoslynSentinel.Tests.Server/ActiveToolSurfaceLiveTests.cs (register at :46),
  TestCategoryToolSchemaTests.cs (:39), ToolSurfaceControllerWiringTests.cs (:49).
- Depends on: 6, 7. Lane: implementer. Effort: S

### Step 9 - Pipeline, cache and controller fixtures

- Done: 4c83e86f
- Files: RoslynSentinel.Tests.Server/ToolSchemaPatchPipelineTests.cs (:60), ToolSurfaceCacheTests.cs (:62, :120; a
  different surface per host), ToolSurfaceControllerTests.cs (:66; the :178 write becomes a per-harness surface).
- Depends on: 6, 7. Lane: implementer-senior. Effort: S

### Step 10 - Parameter and parity fixtures

- Done: 88de7e76
- Files: RoslynSentinel.Tests.Server/ToolSurfaceParameterTests.cs (:81), HiddenParametersParityTests.cs (:90/:94, both
  flavors).
- Depends on: 6, 7. Lane: implementer-senior. Effort: M
- Extra: `BuildParityHost(bool advanced, string[] modes, Action<IServiceCollection>? customize)` gains a
  `ParameterSurface` parameter registered before the tool registration. Each parity case keeps its raw argv and parses
  it without `Configure`:
  `SchemaOptions.ProfileSetting.Read(StartupArgs.Parse(args), _ => null).Value`, and the same with
  `HiddenParametersSetting`. The expected set (:118) comes from that profile and list
  (`SchemaOptions.LeanHiddenParameters` plus the list when Lean), not `SchemaOptions.EffectiveHiddenParameters()`.
  ToolSurfaceParameterTests :173 asserts the lean origin: use `ToolParameterSurfaceOptions.LeanProfileOrigin`. A
  `BuildHarness()` call that passes no surface registers Full with no hidden names.

### Step 11 - Split SchemaHiddenParametersTests

- Done: bda94f35
- Files: RoslynSentinel.Tests.Server/SchemaHiddenParametersTests.cs, SchemaHiddenParametersConfigureTests.cs (new).
- Depends on: 6, 7. Effect: text-neutral. Lane: implementer-senior. Effort: M
- Change: `CreateFile` a `[NonParallelizable]` class with the 3 `Configure_*` tests, the `HideParamsEnvVar` constant
  and the SetUp/TearDown static reset (they need no host helper), then remove them from the original with
  `Member(operation: remove)`. Then remove `[NonParallelizable]` and its comment, `SetUp`, `TearDown` and
  `ResetStatics` from the original. There, the host helpers take a profile and hidden names in place of
  `string[] startupArgs` and pre-register the surface: `ListInputSchemasAsync` and `ListInputSchemasWithSnapshotAsync`
  take `(SchemaProfile profile, params string[] hiddenParameters)`; `WithClientAsync` and `CallReplaceSnippetAsync`
  have parameters after it, so they take `SchemaProfile profile, string[] hiddenParameters` (no `params`).
  `--hide-params=a,b` becomes `"a", "b"`; the lean union test passes Lean, `"validateOnApply", "dryRun"`.
  `LeanProfileWithHideParams_...` builds its expectation with `From`; drop the static assert in
  `NoHideParams_ValidateOnApplyFalse_IsNotRefused`. `ParseHiddenParameters_*` stays (pure).
- Done when: Build 0 errors; both classes run green; 23 tests in total.

### Step 12 - Split SchemaLeanProfileTests

- Done: af851b71
- Files: RoslynSentinel.Tests.Server/SchemaLeanProfileTests.cs, SchemaLeanProfileConfigureTests.cs (new).
- Depends on: 6, 7. Effect: text-neutral plus one new test. Lane: implementer-senior. Effort: M
- Change:
  - Original: `WithClientAsync`, `ListInputSchemasAsync` and `ListInputSchemasWithSnapshotAsync` take
    `SchemaProfile? profile` in place of `string[] startupArgs`; non-null pre-registers a surface with no hidden names,
    null registers none. Tests pass Lean or Full; drop the `SchemaOptions.Profile` asserts.
  - `ListInputSchemasAsync`, `SchemasFor`, `TopLevelProperties` and `LeanHidden` become `internal static`; the new
    class uses them through `using static`, so no helper is copied. `FakeWorkspaceManager` stays registered through
    `AddWorkspaceRoles` (real-manager ratchet).
  - New `[NonParallelizable]` class (`CreateFile`, then `Member(operation: remove)` on the original):
    `Default_WithoutFlag_IsFull` and every `Configure_*` test (13 cases) with the SetUp/TearDown static reset;
    `Default_WithoutFlag_IsFull` calls `SchemaOptions.Configure([])` and `ListInputSchemasAsync(null)`.
  - Then remove `[NonParallelizable]` and its comment, `SetUp`, `TearDown` and `ResetStatics` from the original.
  - New test `StartupLeanFlag_NoPreRegisteredSurface_HidesLeanParameters` in the new class:
    `SchemaOptions.Configure(["--schema-profile=lean"])`, `ListInputSchemasAsync(null)`, then no schema of
    `ReplaceSnippet` has any `LeanHidden` name among its top-level properties.
- Done when: Build 0 errors; both classes run green; 30 tests in total.
- Defaults: the two tests passing null are the only path left from statics to served schema.

### Step 13 - Echo settings from DI

- Done: df8e5aa0
- Files: RoslynSentinel.Server.Advanced/ToolCallEchoSettings.cs (new),
  RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs,
  RoslynSentinel.Tests.Server/ToolCallEchoSettingsTests.cs (new).
- Depends on: 6. Effect: text-neutral for production (nothing registers the type). Lane: implementer. Effort: S
- Change: `public sealed record ToolCallEchoSettings(bool Enabled);` (NEW-DTO: a per-host override of a startup
  setting; `ToolCallEchoOptions` is static and cannot be registered). In `AddToolCallEchoFilter` replace the
  `ToolCallEchoOptions.Enabled` test with
  `context.Server.Services?.GetService<ToolCallEchoSettings>()?.Enabled ?? RoslynSentinel.Common.ToolCallEchoOptions.Enabled`
  (one dictionary lookup per tool call; accepted without a measurement). Add `RegisteredOn_StampsEcho_WithStaticOff`
  (host pattern of HaltStampFilterTests.StartHostAsync, fake manager).
- Done when: Build 0 errors; the new test and `ToolCallEchoFilterTests` run green.
- Defaults: production registers nothing; the new test asserts the echo property's presence, not key order.

### Step 14 - Free the three echo fixtures

- Done: 4171ba29
- Files: RoslynSentinel.Tests.Server/HaltStampFilterTests.cs (register at :91), RelativePathInputAuditTests.cs (:74),
  ToolArgumentCaseNormalizationTests.cs (:85).
- Depends on: 13. Effect: text-neutral. Lane: implementer. Effort: S
- Change: `services.AddSingleton(new ToolCallEchoSettings(true))`; remove both `ToolCallEchoOptions.Configure` calls
  and `[NonParallelizable]` with its comment. In `UnrecoverableTripped_AllowedCall_IsStampedWithUnrecoverableKind`
  call `CallHealthAsync(_client)` once before tripping the breaker, with a comment: the first echo-stamped response in
  a process carries an extra key (D15).
- Done when: Build 0 errors; the dispatcher runs the three fixtures (27 tests) and then that one test alone, green.
- Defaults: touch no assertion; no production change for the extra key.

### Step 15 - Verify and measure

- Done: met. Median of 3 Tests.Server fast runs, afacedad -> 8d50cfb7: serial 64.0 -> 22.3 s (22.4, 22.3, 21.3), wall
  84.4 -> 57.1 s; summed test time rose from about 340 to about 570 s. Tests 1244 -> 1246 (plus 2, no foreign commits),
  0 failures. RunTest on Tests, Tools.Basic, Battery.Basic, Engines.Basic: 0 failures. Full suite at ff86f4a3: 0 failures.
  The guard finds 12 parallel assemblies (the extra one is Tests.Integration, not in the solution build).
- Files: this plan's status, docs/current/INBOX.md. Depends on: 2-14. Effect: none. Lane: dispatcher. Effort: S
- Change: the Step 1 command three times at the last commit; `RunTest(scope: "project")` on
  RoslynSentinel.Tests, Tests.Tools.Basic, Tests.Battery.Basic and Tests.Engines.Basic;
  `Search(mode: text, query: "SchemaOptions.Configure", includeTests: true)`; close the two 2026-12-05 INBOX entries
  on unguarded writes (OrientationBreakerOptions; "more process-wide writes") and the HaltStamp one.
- Done when: the Search shows no hit in a converted fixture and the outcome is recorded by this table.

| Outcome | Action |
| --- | --- |
| Median serial drop >= 20 s, 0 failures | met: close the plan |
| Drop < 20 s, 0 failures | target missed: keep changes, report per-fixture timings, close with that status |
| A moved fixture fails only in parallel | restore its `[NonParallelizable]` with a why-comment, INBOX line, re-measure once |
| Any other failure | blocker per the usual workflow |

Server test count must equal the baseline plus 2, plus any tests that commits outside this plan added to Tests.Server
since the start commit (`Git(operation: log)`; name them in the report).

- Defaults: foreign commits are reported with the timings; they do not change the 20 s threshold.

## Tests

| Test (class.method) | Behaviour | Fixture | Asserts / pass |
| --- | --- | --- | --- |
| ProcessStateWriteRatchetTests.ParallelAssemblies_HaveNoUnguardedWrites | D7, D8 | source scan | no uncovered, unallowed write |
| .Scan_FlagsWriteInUnmarkedFixture | D7 | source string | one uncovered record, member and fixture |
| .Scan_AcceptsMethodAttributeForWriteInTestBody | D11 | source string | no uncovered record |
| .Scan_RequiresClassAttributeForSetupOrHelperWrite | D7 | source string | one uncovered record |
| .Scan_HonoursNestedAndBaseClassAttributes | D7 | source strings | no uncovered record |
| .Scan_SeesNullCoalescingAssignment | D7 | source string | one uncovered record |
| .Scan_SkipsAssemblyWithoutParallelizable | D7 | source strings | empty result |
| .Allowlist_EveryEntryStillMatchesAWrite | D8 | source scan | no stale entry |
| .Scan_IsNotVacuous | D7 | source scan | parallel assemblies and covered writes both found |
| ParameterSurfaceTests.From_LeanAndHidden_BuildsBothRuleLayers | D2 | pure | rule parameter, tool, source, origin |
| SchemaLeanProfileConfigureTests.StartupLeanFlag_NoPreRegisteredSurface_HidesLeanParameters | D2 | in-process host | properties absent from schema |
| ToolCallEchoSettingsTests.RegisteredOn_StampsEcho_WithStaticOff | D2 | in-process host, fake manager | echo property present |
| TestPlacementRatchetTests (existing) | D12 | source scan | unchanged, green |
| Step 2 Done-when (no unit test: runner script) | D14 | worktree run | TRX produced |
| HaltStampFilterTests.UnrecoverableTripped_AllowedCall_... alone | D15 | existing | green |
| Converted and moved tests | D2, D4 | existing | assertions unchanged |

No out-of-process test and no real workspace is added.

## Out of scope

- The AsyncLocal overlay, error policy, wire path, loop latch, full-suite staleness and every other setting (D1-D3).
- Migrating other ratchets to `TestSourceScan`.
- Fixing failures Step 2 newly exposes.
- The production `ReplaceSnippetLimits` first-response behaviour (D15).

## Risks and open decisions

- Step 2 adds test projects to the nightly; their failures, if any, are unknown until then (D14).
- Host-heavy fixtures running in parallel may be slower or hit timeouts (not measured); D13 covers it.
- Test seconds moved (about 32) is not a promise of wall or serial seconds saved.

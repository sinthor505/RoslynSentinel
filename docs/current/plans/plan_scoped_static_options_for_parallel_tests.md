# Plan: scoped (per-async-context) overrides for StartupSetting<T> and the static option classes, so their test fixtures drop [NonParallelizable]

**Status:** DRAFT 2026-12-04. plan-design phase 4: 15 of 23 questions open (Q23 scope first).

## Problem

About 60 `[NonParallelizable]` test fixtures exist because they change process-wide state:
- static option classes (`ToolCallEchoOptions`, `SchemaOptions`, `ErrorPolicyOptions`, `InlineBudgetOptions`,
  `LoopLatchOptions`, `ChangedContentOptions`, `AgentOperatingModeOptions`, `EolPolicyOptions`);
- the `StartupSetting<T>` / `StartupSettings.EnvironmentReader` pipeline and real process env vars
  (`Environment.SetEnvironmentVariable`, e.g. `ROSLYNSENTINEL_RESULT_MARSHALLER`);
- `ToolCallHint.Current`.

NUnit runs a `[NonParallelizable]` fixture with nothing else running, so these fixtures make up most of the time a
project spends running one test at a time.

Evidence (nightly full run 6fb63306, 2026-12-03, `scripts/Get-TestRunTimings.ps1 -Run 6fb63306 -View Projects|Fixtures`):
Tests.Server ran only NP fixtures from 33.9 s to 253 s (231.9 s at concurrency <= 1). STALE since: commits bf49909d and
73bb7324 (2026-12-04, plan_test_workspace_fake_migration Step 9b) moved the Server host fixtures to in-memory solutions
(the echo group about 105 s -> 41 s per that plan's pilot notes). A fresh baseline is Q9.

Source: the 2026-12-04 review of all 270 NP sites (session b8c074d9; memory entry project_nonparallelizable_reduction).
NP count is 159 at 2026-12-04 17:33 (large result largeresult_20261204T173315Z_fd7d39d838724f609d29a4d65868456a.json).

What "it worked" means (owner-confirmed 2026-12-04):
- Tests.Server's one-test-at-a-time stretch drops to a target set in phase 6 (Q9).
- Every targeted fixture drops `[NonParallelizable]`, except fixtures that test the global `Configure` path itself.
- 3 fast runs plus 1 full run show no new failures.
- No behaviour change for the running server: with no scope active, values come from the global, as today.

### Grounding (2026-12-04, explore-tier2 sonnet; traced unless marked hypothesis)

- `StartupSetting<T>.Value => Current().Value` (StartupSetting.cs:293). Startup kind: `_applied ?? default`; Live and
  External kinds re-read `StartupSettings.EnvironmentReader` on every access unless a flag was applied (:416-428).
  `EffectiveText` and `Source` also go through `Current()`. `Value` has 66 call sites in 6 projects.
- `StartupSettings.EnvironmentReader` / `EnvironmentNames` are settable static `Func`s (StartupSettings.cs:30,32);
  `LastReport` is written only by `ConfigureAll`. About 14 production readers of `EnvironmentReader`.
- State outside any StartupSetting: `ErrorPolicyOptions.Mode`/`PolicyFilePath`, `SchemaOptions.HiddenParameters`
  (written by PostConfigure), `AgentOperatingModeOptions._latched`, `ChangedContentOptions.InlineOnApply` (plain static
  setter), `ToolSurfaceSettings._resolved` (Server.Advanced/ToolSurfaceArgs.cs:11), `StartupSettings.LastReport`,
  `ToolCallHint.Current` (`_override` + `_fallback`).
- Hot-path readers (per call / per result / per write): ToolCallEchoOptions, InlineBudgetOptions, LoopLatchOptions,
  ChangedContentOptions, AgentOperatingModeOptions, EolPolicyOptions, ResultMarshallerOptions, WirePathOptions.
- Precedent: `NotFoundInventoryOptions.cs:23-53`, `LiftRenamesOptions.cs:19-39`, `NearMissOptions.cs:23-24,45-64`:
  `static readonly AsyncLocal<bool?> Override`, `Enabled => Override.Value ?? Setting.Value`, `OverrideForCurrentContext`
  returns a LIFO `OverrideScope` restoring `previous`. About 77 uses in 13 test files, all `using var` in test bodies,
  none through an in-process host. No generic override type exists. `NearMissRecorder.cs:19-23` holds a mutable object
  in an AsyncLocal so child flows share it.
- In-process host (Server fixtures, e.g. HaltStampFilterTests.cs:84-111): `WithStreamServerTransport` over a Pipe,
  `host.RunAsync()` un-awaited. The SDK dispatches stream-transport handlers inline on the read loop
  (McpSessionHandler.cs:223-232), whose ExecutionContext is the one at `host.RunAsync()` (the hosting link is a
  hypothesis). So a value set before `host.RunAsync()` reaches handlers; a value set after does not.
  ToolCallEchoFilterTests sets the echo flag after the host starts (:111) and flips it mid-test (:169,:203).
- NUnit 5.0: an AsyncLocal written in an async [SetUp] does not reach the test body; sync [SetUp] behaviour unproven
  (hypothesis). Assemblies use `Parallelizable(ParallelScope.Fixtures)`.
- Sizes: nothing touched is over 1500 lines (StartupSetting.cs 445, StartupSettings.cs 474, ToolCallHint 321). All
  touched classes are in RoslynSentinel.Common except ToolSurfaceSettings. A new type goes in `Common/Configuration/`
  with a family namespace (CommonFamilyNamespaceRatchetTests; EnvVarDeclarationGuardTests allows env reads only under
  Common/Configuration/ and Git/).
- Invariant kept by 2b67ce1f: reader-only fixtures dropped NP because every mutator stays NP. This plan must not leave a
  mutator unscoped and parallel (the EolResolverTests race, TODO at EolResolverTests.cs:5, INBOX.md:63).
- Inventory: Appendix A (61 rows; 48 candidate, 13 test the global path).

## Decision

- D8 (2026-12-04): Q8 settled, no sequencing needed. plan_test_workspace_fake_migration Step 9b is done (bf49909d,
  73bb7324); its plan lists the static-option NP fixtures as out of scope for this plan.
- D15 (2026-12-04, investigation): McpToolsetControlTests is reader-only (no static write in the file or in
  ApplyStartupToolsets, ServerStartupHelpers.cs:173; AddRoslynSentinelTools* internals not checked). It can drop NP
  like the 2b67ce1f readers, without the overlay, provided every SchemaOptions mutator stays NP or scoped. Becomes an
  early text-neutral step.
- D17 (2026-12-04, investigation): the ToolArgumentValidator.SchemaCacheBySnapshot clause in NP comments is stale.
  The cache is a ConditionalWeakTable keyed by snapshot instance (ToolArgumentValidator.cs:16), bypassed for
  Version 0 / ToolSurfaceSnapshot.Empty, and each ToolSurfaceController owns its snapshot. The real shared state is
  SchemaOptions. Comments citing it: McpToolsetControlTests.cs:7, ActiveToolSurfaceLiveTests.cs:14,
  HiddenParametersParityTests.cs:22 (and :36), ToolSchemaPatchPipelineTests.cs:21, ToolSurfaceControllerTests.cs:17,
  ToolSurfaceControllerWiringTests.cs:17, ToolSurfaceParameterTests.cs:25. Fixed under Q19.
- D16 (2026-12-04, investigation): HaltStampFilterTests (NP :29) and RelativePathInputAuditTests (NP :27) are serial
  only for ToolCallEchoOptions. They use in-memory solutions and per-test GUID temp dirs, with no timing waits. The
  "timing or CPU" inference at plan_shorten_verification_loop.md:328-331 does not hold today.
- D22 (2026-12-04, investigation): every env var the target fixtures set is read in production through
  StartupSettings.EnvironmentReader. ResultMarshallerOptions (ResultMarshallerOptions.cs:31), WirePathOptions
  (WirePathOptions.cs:15) and ToolTelemetry.InstanceIdSetting (ToolTelemetry.cs:24) are Live settings, re-read through
  Current() (StartupSetting.cs:426). ROSLYNSENTINEL_HIDE_PARAMS (SchemaOptions.cs:25) is Startup, read by ConfigureAll
  (StartupSettings.cs:119). So a per-context env overlay inside EnvironmentReader covers the env-var fixtures (input
  to Q5).
- D2 (2026-12-04, probe): an AsyncLocal set before `host.RunAsync()` reaches the tool handler; one set after does not.
  A mutable holder object stored in an AsyncLocal before host start is shared: a change made after host start is
  seen by the next call. An async [SetUp] that sets the value and then starts the host: the handler sees it, the test
  body does not. Probe: <scratch root>\plan_design_scoped_static_options\probe (NUnit 5.0.0, ModelContextProtocol 2.4.0,
  Microsoft.Extensions.Hosting 10.0.0, StreamServerTransport over Pipe as in HaltStampFilterTests), 11/11 green,
  probe-results.txt. Lines: "set-before: value=before", "set-after: value=<null>", "shared-holder: first[shared=v1]
  second[shared=v2]", "async-SetUp-started host: handler[value=asyncSetUp] body[<null>]".
- D3 (2026-12-04, probe, same project): NUnit 5.0.0. A value set in a sync [SetUp] reaches the test body (sync and
  async) and [TearDown]. A sync [OneTimeSetUp] value reaches every test of the fixture. An async [SetUp] value does
  not reach the body. A value written in a test body does not leak into the next test of the fixture.
- D9-baseline (2026-12-04, probe): fresh Tests.Server fast run at e8a0e6af
  (c:\tmp\rs-testtrees\_results\e8a0e6af-20261204-104841-852, 1210/1244 passed, 34 skipped, 0 failed).
  `Get-TestRunTimings.ps1 -View Projects|Fixtures`: wall 98.1 s, 77.2 s at concurrency <= 1, NP-only stretch from
  26 s to 98 s. Largest NP fixtures: McpToolsetControlTests 17.1 s (D15: no overlay needed),
  HiddenParametersParityTests 14.9 s (SchemaOptions), SchemaHiddenParametersTests 3.8 s, AgentIdentityFilterTests
  3.2 s, SchemaLeanProfileTests 3.0 s, RelativePathInputAuditTests 2.8 s; about 25 more at 0.1-1.9 s each. The echo
  group, 75 s at 6fb63306, is now about 13 s in total (Step 9b). Outside Server, from full run 3b3b3b11: in-scope
  fixtures total 39.1 s testSec, mostly ScopedLedgerOperatingModeTests 13.7 s (Battery.Basic, whose serial time is
  14.3 s) and BuildIsolationTests (14.3 s for the class; only one method is NP). Upper bound of the gain: about 72 s
  of Server serial time (17 s of it without the overlay) plus about 14 s in Battery.Basic.

## Execution rules

Run mode: TBD.

## Steps

(not written yet)

## Out of scope

- Fixtures whose child processes inherit environment variables (the Git.ProcessState kind), timing-sensitive and
  OutOfProcess fixtures.
- The 15 Tools.Basic PersistentWorkspaceManager reload/debounce/fold fixtures (plan_test_workspace_fake_migration.md).
- Splitting ToolParameterAliasTests (77.6 s, one fixture, not NP).
- Turning on parallel runs in Tests.Harness, Tests.ModelEval, Tests.ErrorVariants.
- FileMoveMemory.Shared.

## Risks and open decisions

Owner decisions:
- Q23 Scope after D9-baseline: build the full overlay, a minimal slice, or park as a proposal? (Upstream of Q1-Q21.)
- Q1 Mechanism: AsyncLocal overlay (precedent) vs options injected through DI (SentinelHostOptions remarks).
- Q4 The 13 global-path fixtures (Appendix A, "YES") keep NP?
- Q5 Env-var fixtures: a per-context env overlay consulted by `StartupSettings.EnvironmentReader`, replacing
  `Environment.SetEnvironmentVariable` in tests?
- Q6 `LastReport`, `_applied`, `ToolSurfaceSettings._resolved` stay global (their fixtures are global-path rows)?
- Q7 Fix the EolResolverTests race in this plan?
- Q10 Non-StartupSetting statics (ErrorPolicyOptions.Mode/PolicyFilePath, SchemaOptions.HiddenParameters, AOM latch,
  ChangedContentOptions.InlineOnApply, ToolCallHint.Current): in the overlay, or their fixtures keep NP?
- Q11 Overlay shape: a mutable overlay object held in one AsyncLocal (changes after host start are seen) vs immutable
  LIFO scopes per setting (precedent).
- Q13 Migrate the 3 precedent classes onto the new overlay, or leave them?
- Q18 Inside a scope, what `StartupSetting<T>.Source` / `EffectiveText` report (McpServerStatus settings output).
- Q21 One plan, or split (e.g. ToolCallHint separately)?

Investigations:
(all settled: D15, D16, D17, D22)

Probes:
- Q9 Success target (baseline measured: D9-baseline); set after Q23.

Implementer defaults (stated in steps, no longer open once written):
- Q12 Where tests open the scope: before `host.RunAsync()` for host fixtures; `using var` in the body otherwise
  (final wording after Q3, Q11).
- Q14 Hot path: one extra AsyncLocal read per access; no benchmark, a one-line check in the step.
- Q19 Update stale "static, so tests must reset" comments, the AssemblyInfo comments, and
  reference_splitting_functionality_out_of_common.md:65 in the same steps.
- Q20 New type in Common/Configuration with a family namespace.

## Appendix A - inventory (grounding 2026-12-04; attribute lines at that date)

| # | Project | Class / method | Attr | Mutates | SetUp | Host hook | Global path |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | Basic | AgentOperatingModeOptionsTests | AgentOperatingModeOptionsTests.cs:6 | AOM.Configure x7; env ROSLYNSENTINEL_OPERATING_MODE | sync :11 | none | YES |
| 2 | Basic | AppliedChangeSummaryTests.RealApply_InlineOptionOn_KeepsChangedContent | AppliedChangeSummaryTests.cs:132 | ChangedContentOptions.InlineOnApply setter | sync :13 | none | no |
| 3 | Basic | AppliedChangeSummaryTests.DryRun_InlineOptionOn_KeepsChangedContent | AppliedChangeSummaryTests.cs:200 | same | same | none | no |
| 4 | Basic | CompilationWarmupOptionsTests | CompilationWarmupOptionsTests.cs:10 | Configure x5, ConfigureGroup x2, 3 env vars | sync :21 | none | YES |
| 5 | Basic | EolFileWriterTests | EolFileWriterTests.cs:7 | EolPolicyOptions.Configure x6 | sync :13 | none | no |
| 6 | Basic | ErrorPolicyOptionsTests | ErrorPolicyOptionsTests.cs:7 | ErrorPolicyOptions.Configure x14, ConfigureGroup, env MODE/FILE | sync :17 | none | YES |
| 7 | Basic | FullTestMarkerStoreTests | FullTestMarkerStoreTests.cs:13 | FullSuiteStalenessOptions.Configure x9; env AGE/RUNS; ToolCallHint.Current | sync :21 | none | no |
| 8 | Basic | FullSuiteStalenessOptionsTests | FullTestMarkerStoreTests.cs:341 | Configure, env | sync :347 | none | YES |
| 9 | Basic | IdleRestartOptionsTests | LatestBuildFileAndIdleRestartOptionsTests.cs:92 | Configure x8, env MINUTES/BUILDS_ROOT x5 | sync :101 | none | YES |
| 10 | Basic | NotFoundInventoryOptionsTests | NotFoundInventoryOptionsTests.cs:7 | Configure x11, ConfigureGroup, env, Override | sync :14 | none | YES |
| 11 | Basic | ScratchRootTests | ScratchRootTests.cs:7 | env scratch/results roots (Live) | sync :20 | none | YES |
| 12 | Basic | RepoRootLocatorTests | ScratchRootTests.cs:120 | env REPO_ROOT | sync :133 | none | YES |
| 13 | Basic | StartupSettingRegistryTests | StartupSettingRegistryTests.cs:73 | EnvironmentReader/Names, LastReport | sync :79 | none | YES |
| 14 | Basic | TestSuiteFilterTests | TestSuiteFilterTests.cs:12 | ToolCallHint.Current = catalog | sync :17 | none | no |
| 15 | Tests | ParameterSurfaceTests.FromStartup_LeanAndExplicit_HidesExactlyEffectiveHiddenParameters | ParameterSurfaceTests.cs:125 | SchemaOptions.Configure; obsolete ConfigureHiddenParameters | TearDown :7 | none | no |
| 16 | Tests | ParameterSurfaceTests.FromStartup_DottedEntry_ScopesToTool | ParameterSurfaceTests.cs:143 | same | same | none | no |
| 17 | Tests | ToolCallHintTests.FromLoadedAssemblies_UnderLeanProfile_MarksStrippedParametersHidden | ToolCallHintTests.cs:112 | SchemaOptions.Configure | TearDown :14 | none | no |
| 18 | Tests | ToolCallHintTests.Current_NoOverride_UsesFallbackAndNullClearsTestCatalog | ToolCallHintTests.cs:173 | ToolCallHint.Current set | TearDown :14 | none | no |
| 19 | Tests | ToolCallHintTests.CurrentOverloads_UseCurrentCatalog | ToolCallHintTests.cs:188 | same | same | none | no |
| 20 | BBasic | ScopedLedgerOperatingModeTests | ScopedLedgerOperatingModeTests.cs:16 | AOM.Configure x8 (real PWM) | sync :21 | none | no |
| 21 | TBasic | CompactResultDefaultTests | CompactResultDefaultTests.cs:28 | InlineOnApply x4 | TearDown :35 | none | no |
| 22 | TBasic | EnvelopeLargeResultPagingTests | EnvelopeLargeResultPagingTests.cs:24 | InlineBudgetOptions.Configure x2 | sync :37 | none | no |
| 23 | TBasic | McpServerStatusOperatingModeTests | McpServerStatusOperatingModeTests.cs:10 | AOM.Configure x6 | sync :15 | none | no |
| 24 | TBasic | MemberAddResultSizeTests | MemberAddResultSizeTests.cs:22 | InlineOnApply x1 | not checked | none | no |
| 25 | TBasic | MoveMemberToolMultiAgentRefusalTests | MoveMemberToolMultiAgentRefusalTests.cs:21 | AOM.Configure x5 | sync :43 | none | no |
| 26 | TBasic | ReadFileTests | ReadFileTests.cs:22 | InlineBudgetOptions.Configure x2 | sync :29 | none | no |
| 27 | TBasic | SequenceLargeResultPagingTests | SequenceLargeResultPagingTests.cs:24 | InlineBudgetOptions.Configure x2 | sync :42 | none | no |
| 28 | TBasic | BuildIsolationTests.ResolveInstanceId_UsesEnvironmentVariableWhenSetElseProcessId | BuildIsolationTests.cs:217 | real env InstanceIdEnvironmentVariable (Live) | n/a | none | no |
| 29 | Server | ActiveToolSurfaceLiveTests | ActiveToolSurfaceLiveTests.cs:14 | SchemaOptions.Configure([]) | sync :23 | built, not run | no |
| 30 | Server | AgentIdentityFilterTests | AgentIdentityFilterTests.cs:29 | ToolCallEchoOptions + AOM Configure | async :37 | SetUp :63/:70 | no |
| 31 | Server | ErrorPolicyFilterTests | ErrorPolicyFilterTests.cs:28 | ErrorPolicyOptions.Configure x4 | TearDown :41 | RunPipelineAsync :293/:299 | no |
| 32 | Server | ErrorPolicySymbolNotFoundPipelineTests | ErrorPolicySymbolNotFoundPipelineTests.cs:27 | ErrorPolicyOptions.Configure in StartHostAsync | async :37 | StartHostAsync :127/:135 | no |
| 33 | Server | GetFileOutlinePagingTests | GetFileOutlinePagingTests.cs:18 | real env RESULT_MARSHALLER (:38) | async :34 | SetUp :82/:89 | no |
| 34 | Server | HaltStampFilterTests | HaltStampFilterTests.cs:29 | ToolCallEchoOptions.Configure before host (:46) | async :43 | StartHostAsync :104/:111 | no |
| 35 | Server | HiddenParametersParityTests | HiddenParametersParityTests.cs:22 | SchemaOptions.Configure | sync :28 | none run | no |
| 36 | Server | LargeResultHelperBudgetTests | LargeResultHelperBudgetTests.cs:16 | InlineBudgetOptions.Configure x3 | TearDown :19 | none | no |
| 37 | Server | LargeResultOffloadFilterHandlerTests | LargeResultOffloadFilterHandlerTests.cs:15 | InlineBudgetOptions.Configure x2 | sync :27 | none | no |
| 38 | Server | LargeResultOffloadFilterTests | LargeResultOffloadFilterTests.cs:17 | real env RESULT_MARSHALLER | async :36 | SetUp :80/:87 | no |
| 39 | Server | LoopLatchTests | LoopLatchTests.cs:21 | LoopLatchOptions.Configure x9 | sync :26 | none | no |
| 40 | Server | McpServerStatusWireSizeTests | McpServerStatusWireSizeTests.cs:15 | StartupSettings.ConfigureAll (LastReport, Resolved) | sync :20 | none | YES |
| 41 | Server | McpToolsetControlTests | McpToolsetControlTests.cs:29 | no mutation found (Q15) | none | StartAsync :400/:426 | no |
| 42 | Server | RelativePathInputAuditTests | RelativePathInputAuditTests.cs:27 | ToolCallEchoOptions.Configure (:43) | async :40 | SetUp :88/:95 | no |
| 43 | Server | RenderSeamTests | RenderSeamTests.cs:32 | real env marshaller mode (:257) | none | CallProbeThroughServerAsync :231/:237 | no |
| 44 | Server | SchemaDataTagOptionTests | SchemaDataTagOptionTests.cs:21 | SchemaOptions.Configure x6 | TearDown :27 | ListInputSchemasAsync :55/:62 | no |
| 45 | Server | SchemaHiddenParametersTests | SchemaHiddenParametersTests.cs:22 | SchemaOptions x7 + real env HIDE_PARAMS x4 | sync :32 | helpers :65/:72, :111/:118 | no |
| 46 | Server | SchemaLeanProfileTests | SchemaLeanProfileTests.cs:24 | SchemaOptions x11, env x3, ConfigureGroup | sync :31 | helpers :64/:71, :110/:117 | no |
| 47 | Server | ServerStatusSettingsTests | ServerStatusSettingsTests.cs:35 | EnvironmentReader/Names, LastReport, ConfigureAll | sync :51 | none | YES |
| 48 | Server | TestCategoryToolSchemaTests | TestCategoryToolSchemaTests.cs:20 | SchemaOptions.Configure([]) (:27) | none | WithClientAsync :46/:53 | no |
| 49 | Server | ToolArgumentCaseNormalizationTests | ToolArgumentCaseNormalizationTests.cs:33 | ToolCallEchoOptions.Configure (:60) | async :57 | SetUp :105/:112 | no |
| 50 | Server | ToolCallEchoFilterTests | ToolCallEchoFilterTests.cs:34 | Echo Configure true after host start (:111); false mid-test (:169,:203); env marshaller=off | async :52 | SetUp :102/:109 | no |
| 51 | Server | ToolCallEchoOptionsTests (nested) | ToolCallEchoFilterTests.cs:450 | Configure and env ECHO_TOOL_ARGS | sync :456 | none | YES |
| 52 | Server | ToolResultMarshallerOnModeTests | ToolResultMarshallerOnModeTests.cs:22 | InlineBudgetOptions.Configure x2 | sync :30 | none | no |
| 53 | Server | ToolSchemaPatchPipelineTests | ToolSchemaPatchPipelineTests.cs:21 | SchemaOptions.Configure x2 | sync :35 | none | no |
| 54 | Server | ToolSurfaceArgsTests | ToolSurfaceArgsTests.cs:24 | ConfigureAll x3 (Resolved, LastReport) | TearDown :30 | ServedNamesAsync :184/:191 | YES |
| 55 | Server | ToolSurfaceCacheTests | ToolSurfaceCacheTests.cs:25 | SchemaOptions.Configure x2 | sync :34 | RunHostAsync :69/:76 | no |
| 56 | Server | ToolSurfaceControllerTests | ToolSurfaceControllerTests.cs:17 | SchemaOptions | sync :24 | none | no |
| 57 | Server | ToolSurfaceControllerWiringTests | ToolSurfaceControllerWiringTests.cs:17 | SchemaOptions | sync :26 | none | no |
| 58 | Server | ToolSurfaceParameterTests | ToolSurfaceParameterTests.cs:25 | SchemaOptions.Configure x5 | sync :32 | WithClientAsync :92/:99, :308/:316 | no |
| 59 | Server | ToolTelemetryFilterOrderTests.CallToolFilters_InOffMode_HaveNoErrorPolicyFilter | ToolTelemetryFilterOrderTests.cs:72 | ErrorPolicyOptions.Configure | none | none | no |
| 60 | Server | ToolTelemetryFilterOrderTests.CallToolFilters_InPointerMode_PutErrorPolicyDirectlyOutsideWorkspaceNotLoaded | ToolTelemetryFilterOrderTests.cs:92 | same | none | none | no |
| 61 | Server | WirePathRelativizeFilterTests | WirePathRelativizeFilterTests.cs:27 | real env marshaller=off (:46); real env RELATIVE_PATHS (:239-279) | async :42 | SetUp :88/:95 | no |

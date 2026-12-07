# Per-async-context settings overlay so static-option test fixtures can drop [NonParallelizable]

**Status:** IMPLEMENTED (goal only) 2026-12-05. Plan: plans/closed/plan_static_option_test_isolation.md. The plan took the goal, not
this design: the overlay is not built; DI or a parameter covers the schema and echo settings, and a ratchet test
covers the rest (plan D1, D2, D7). Earlier: parked 2026-12-04 after the minimal slice
(plans/closed/plan_static_option_np_minimal_slice.md).
Owner, 2026-12-07: PARKED in TODO.md; check this design during future `[NonParallelizable]` test reviews.

## Motivation

About 48 `[NonParallelizable]` fixtures exist only because they change process-wide settings: `StartupSetting<T>`
values, env vars read through `StartupSettings.EnvironmentReader`, or plain statics (`ErrorPolicyOptions.Mode`,
`SchemaOptions.HiddenParameters`, the `AgentOperatingModeOptions` latch, `ChangedContentOptions.InlineOnApply`,
`ToolCallHint.Current`). NUnit runs each one alone. Appendix A lists them.

Measured cost (2026-12-04):
- Tests.Server fast run at e8a0e6af (c:\tmp\rs-testtrees\_results\e8a0e6af-20261204-104841-852,
  `scripts/Get-TestRunTimings.ps1 -View Projects|Fixtures`): wall 98.1 s, 77.2 s at concurrency <= 1, NP-only from
  26 s to 98 s. McpToolsetControlTests (17.1 s) is freed by the minimal plan without this overlay. What remains:
  HiddenParametersParityTests 14.9 s (SchemaOptions), SchemaHiddenParametersTests 3.8 s, AgentIdentityFilterTests
  3.2 s, SchemaLeanProfileTests 3.0 s, RelativePathInputAuditTests 2.8 s, about 25 more at 0.1-1.9 s each. About
  55 s of Server serial time in total.
- Outside Server (full run 3b3b3b11): ScopedLedgerOperatingModeTests 13.7 s (nearly all of Battery.Basic's 14.3 s
  serial time); the other in-scope fixtures add up to a few seconds.
- The invariant cost: a fixture that only reads a static may run in parallel only while every writer of that static
  stays NP (the basis of 2b67ce1f). A writer added without the attribute races silently, as EolResolverTests did
  (INBOX.md 2026-12-04 00:10).

## Proposal

Not decided in detail; this is the design as far as plan-design took it (questions Q1, Q11, Q13 were recommended,
not answered).

### Mechanism (recommended: one mutable overlay in one AsyncLocal)

A named type in `RoslynSentinel.Common/Configuration/` (family namespace; CommonFamilyNamespaceRatchetTests), e.g.
`SettingsOverlay`:

```csharp
_overlay = SettingsOverlay.Begin();                        // before host.RunAsync(); disposed in TearDown
_overlay.Set(ToolCallEchoOptions.EnabledSetting, true);
_overlay.SetEnvironment("ROSLYNSENTINEL_RESULT_MARSHALLER", "on");
_overlay.Set(...);                                         // a later change is seen by the running host
```

- `StartupSetting<T>.Current()` (StartupSetting.cs:416-428) checks the overlay first, then the global. With no
  overlay active, behaviour is exactly as today. `Value` (66 call sites in 6 projects) is unchanged.
- The default `StartupSettings.EnvironmentReader` (StartupSettings.cs:30) consults the overlay's env entries first.
  Every env var the target fixtures set is read through it (verified below), so tests replace
  `Environment.SetEnvironmentVariable` with `SetEnvironment`.
- The plain statics (`ErrorPolicyOptions.Mode`/`PolicyFilePath`, `SchemaOptions.HiddenParameters`, the AOM latch,
  `ChangedContentOptions.InlineOnApply`, `ToolCallHint.Current`) read the overlay first too; each is one small edit.
- `Begin()` copies the parent overlay and `Dispose` restores the previous AsyncLocal value, so scopes nest.
- The store is thread-safe (a test can change it while a host handler reads it); a `ConcurrentDictionary` is the
  default (hypothesis: whether it is needed).
- Cost on the per-call readers (echo, loop latch, inline budget, marshaller, wire paths): one AsyncLocal read per
  access, independent of how many settings exist.
- Reuses the shape of `NotFoundInventoryOptions.cs:23-53`, `LiftRenamesOptions.cs:19-39`, `NearMissOptions.cs:23-64`
  (AsyncLocal override with a LIFO scope) and `NearMissRecorder.cs:19-23` (a mutable object shared through an
  AsyncLocal). Recommended with it: re-implement those 3 classes' `OverrideForCurrentContext` on the overlay, keeping
  their API (about 77 test uses in 13 files unchanged), so one mechanism remains.

### Where tests open it (verified by probe, D2/D3 below)

- Host fixtures: in the [SetUp] before `host.RunAsync()`, kept in a field for later changes.
- Other fixtures: a sync [SetUp] (reaches the body and TearDown) or `using var` in the body. Not an async [SetUp]
  when the body reads the setting directly.

### Fixtures that keep NP

The 13 "global path" rows in Appendix A: they test `Configure`, `ConfigureAll`, `LastReport` or env resolution itself.
`StartupSettings.LastReport`, `StartupSetting<T>._applied` and `ToolSurfaceSettings._resolved` stay global.

## Alternatives considered, not pursued

- Options injected through DI (SentinelHostOptions remarks, lines 30-36): the cleaner production design, but it
  changes the 66 `Value` call sites plus filters and engines built outside DI (L/DS) for a test-only goal.
- One immutable LIFO scope per setting (the precedent generalised): a change after the host has started is not seen
  (D2), so ToolCallEchoFilterTests (:111, :169, :203) needs a host per flip, and env vars need a second mechanism.
- Overlay for `StartupSetting<T>` and env only, without the plain statics: frees about 20 s but not
  HiddenParametersParityTests or the AgentOperatingModeOptions fixtures.

## Open questions

- Q10 Which plain statics to cover (all five recommended).
- Q18 What `StartupSetting<T>.Source` / `EffectiveText` report inside an overlay (McpServerStatus settings output).
- Q4 Confirm the 13 global-path fixtures keep NP.
- Definitions the owner has not confirmed: setting kinds (Startup fixed once applied; Live/External re-read env on
  every access), "global-path fixture", "scope never opened by production code".
- Re-ground first: roslynsentinel-15's plan_test_workspace_fake_migration_remainder.md swaps LoopLatchTests,
  McpServerStatusWireSizeTests and ServerStatusSettingsTests to FakeWorkspaceManager; Appendix A line numbers are from
  2026-12-04.

## Cost / risk

- Touches `StartupSetting.cs` (445 lines), `StartupSettings.cs` (474) and 5 small option classes in Common, plus a
  sweep of about 48 fixtures in Tests.Server, Tests.Tools.Basic, Tests, Tests.Basic and Tests.Battery.Basic. Nothing
  over 1500 lines.
- Common placement: justified because `StartupSetting<T>` lives in Common/Configuration and EnvVarDeclarationGuardTests
  allows env reads only under Common/Configuration/ and Git/.
- Risk: a fixture whose body reads a setting directly but opens the overlay in an async [SetUp] sees the global
  (D3); the step must say where each fixture opens it.

## Evidence (2026-12-04)

- D2 (probe): an AsyncLocal set before `host.RunAsync()` reaches the tool handler; one set after does not; a mutable
  holder stored before host start is shared, so a later change is seen; an async [SetUp] that sets the value and then
  starts the host: the handler sees it, the body does not. Probe project:
  `<scratch root>\plan_design_scoped_static_options\probe` (NUnit 5.0.0, ModelContextProtocol 2.4.0,
  Microsoft.Extensions.Hosting 10.0.0, StreamServerTransport over Pipe as in HaltStampFilterTests), 11/11 green.
- D3 (probe, same project): a sync [SetUp] value reaches the body (sync and async) and TearDown; a sync
  [OneTimeSetUp] value reaches every test of the fixture; an async [SetUp] value does not reach the body; a value
  written in a body does not leak into the next test.
- SDK trace: stream-transport handlers run inline on the read loop (McpSessionHandler.cs:223-232), whose
  ExecutionContext is the one at `host.RunAsync()`.
- D16: HaltStampFilterTests and RelativePathInputAuditTests are serial only for ToolCallEchoOptions (in-memory
  solutions, GUID temp dirs, no timing waits).
- D22: ResultMarshallerOptions (ResultMarshallerOptions.cs:31), WirePathOptions (WirePathOptions.cs:15) and
  ToolTelemetry.InstanceIdSetting (ToolTelemetry.cs:24) are Live settings re-read through `Current()`;
  ROSLYNSENTINEL_HIDE_PARAMS (SchemaOptions.cs:25) is Startup, read by ConfigureAll (StartupSettings.cs:119).

## Related

- plans/closed/plan_static_option_np_minimal_slice.md (the minimal slice; its Decision log has the full Q list).
- plans/plan_test_workspace_fake_migration.md, plans/plan_test_workspace_fake_migration_remainder.md.
- Memory: project_nonparallelizable_reduction.

## Appendix A - inventory (2026-12-04; attribute lines at that date)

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
| 41 | Server | McpToolsetControlTests | McpToolsetControlTests.cs:29 | none (reader-only; freed by the minimal plan) | none | StartAsync :400/:426 | no |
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

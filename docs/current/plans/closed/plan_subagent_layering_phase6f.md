# Plan: move the SubAgent feature into Services.SubAgent / Tools.SubAgent so nothing at or below Services.* references AgentLoop

**Status:** IMPLEMENTED 2026-12-25. Commits: 89f808886 (1), a3f4eeea5 (2), e155be210 (3), 89af30375 (4, red alone, fixed by the next), 2abfa9584 (4), ef3a6be30 (5), 8ee6a1fc2 (launch error text), 4de0ace6b (6), 9e27cab09 (7), 0f10bd429 (launcher fix found by Step 8), 0a1469061 (test generator fix found by Step 8). Step 8: `works`, both tools against Qwen3.5-9B on host 112u. Deviation: the hint renderer has one `SampleFacts` entry, because a fact without a `Key` property may only have one.

**Part of:** [roadmap: layering fix and project splits](../plan_roadmap_layering_and_project_splits.md), Phase 6, slice 6f.

## Problem

`RoslynSentinel.AgentLoop` is the eval harness, yet `Services.Advanced` (SubAgent runner) and `Tools.Advanced`
reference it, so the library layers depend on it and its namespace says `Common`. No runtime bug is known.
Source: [issue_agentloop_layering](../../issues/closed/issue_agentloop_layering.md).

## Original intent

Owner, 2026-12-23.

- **Goal:** the sub-agent logic (`SubAgent`, `SubAgentEval`) lives in `Services.SubAgent` / `Tools.SubAgent`. It runs
  the model loop through an interface it owns and `Tools.SubAgent` supplies the `AgentLoop` implementation, so nothing
  at or below `Services.*` references `AgentLoop` (owner, 2026-12-20).
- **Why:** `Services.*` is a library any .NET app should be able to use; today it pulls in the eval harness.
- **Hard requirements:**
  - No `Services.*` project references `AgentLoop`, directly or transitively.
  - The temporary ratchet allowlist entries for `AgentLoop` and the two sub-agent files are gone.
  - Both tools behave as today, except for the error output of the folded-in leftover below.
  - `Build` 0 errors and the affected tests pass.
- **In scope by owner decision:**
  - Rename namespace `RoslynSentinel.Common.AgentLoop` to `RoslynSentinel.AgentLoop`, as its own text-neutral step.
  - The sub-agent leftover of Phase 5: report the failed run's id and log folder as typed facts and drop the
    catch-all that puts a local path and exception text on the wire.
- **Non-goals:** a separate exe for the loop; the server stops shipping `AgentLoop`; any change in sub-agent run
  behaviour; evalqueue coordination (parked).
- **Parent target state:** [Target state](../plan_roadmap_layering_and_project_splits.md#target-state): engines and
  services are a library; references point one way.

## Decision

- 2026-12-23, intake (owner): goal and non-goals as in "Original intent".
- 2026-12-23, scope (owner): the namespace rename is included, because it finishes the source issue and no other
  roadmap slice clearly owns it.
- 2026-12-23, scope (owner): the Phase 5 sub-agent leftover is included, because it edits the same two service files.
- 2026-12-23, Q1 (owner): the MCP-speaking code (child server launcher, model loop adapter, child Build/RunTest
  calls) lives in its own project, `RoslynSentinel.SubAgent.Harness`, which `Tools.SubAgent` constructs and passes to
  the service. It meets the 2026-12-20 decision and keeps `Tools.*` thin.
- 2026-12-23, Q2 (owner): `Services.SubAgent` owns a session interface that the service drives, so the orchestration
  stays in Services and a fake can test a whole run without a model.
- 2026-12-23, Q3 (investigation): an escaped foreign exception already reaches the wire as code `Exception` with a
  sanitised first message line (`ToolErrorDetail`). A foreign exception cannot carry facts, so the service keeps one
  wrapper, `SubAgentLaunchException` with a `SubAgentRunFailedHint` fact, the sanitised message and no detail.
  `ResultMarshallerOptions.Mode` defaults to `On`, so the hint reaches the caller.
- 2026-12-23, Q4-Q10 (implementer defaults, shown to the owner, not reclassified): result DTOs move to
  `Services.SubAgent` and child JSON parsing to the harness; `SdkReferenceRatchetTests` stops scanning `AgentLoop`;
  `ErrorPolicyDocument` gets `RoslynSentinel.Common.ErrorPolicy`; the system prompts and the host table lookup leave
  Services; new records replace tuples and `AgentRunResult`; run after the two plans under Execution rules; the new
  projects join the ratchet and registration lists.
- 2026-12-23, design review (item 7): the smaller design (one new project, interface left in `Services.Advanced`) is
  rejected because the 6f goal names `Services.SubAgent` and `Tools.SubAgent`.
- 2026-12-23, Q11 (probe): `MoveFile(Services.Advanced/SubAgent -> Services.Core/SubAgentProbe,
  namespaceHandling: update, dryRun: true)` refused with `ValidationFailed`: the files do not compile at a
  destination lacking the SDK, `AgentLoop` and Git references. So decouple in place first, then move with
  `addProjectReferences: true`; package references are only reported, not added.
- 2026-12-23, Q12 (probe): `ChangeNamespace(filePath: RoslynSentinel.AgentLoop, newNamespace:
  RoslynSentinel.AgentLoop, dryRun: true)` returned `dry_run_ok`, 168 files, 1774 references, no new errors, 10 text
  mentions left (two in `scripts/`).
- 2026-12-24, Q13 (probe): `RoslynSentinel.Common.ErrorPolicy` already exists (`Common/ErrorPolicy/`), so
  `ErrorPolicyDocument.cs` joins it. `MoveFile(Common/AgentLoop/ErrorPolicyDocument.cs ->
  Common/ErrorPolicy/ErrorPolicyDocument.cs, namespaceHandling: update, dryRun: true)` returned `dry_run_ok`,
  8 files, 45 references, no new errors.
- 2026-12-24, Q14 (probe): `MoveType(SubAgentRunNaming.cs, SubAgentWorktreeStep, ownFile, dryRun: true)` returned
  `dry_run_ok`. `MoveType` is not on the default surface; it needs `McpToolsetControl`.
- 2026-12-24, Q15 (investigation): fact renderers are discovered by reflection in `AddRendering`, so a new renderer
  needs no registration edit; each renderer declares `SampleFacts`. `FakeWorkspaceManager` is already used by
  `Tests.Services.Advanced`.
- 2026-12-24, Q16 (probe): `MoveFile(AgentLoop/SubAgentEvalResult.cs -> Services.Advanced/SubAgent/,
  namespaceHandling: update, addProjectReferences: true, dryRun: true)` returned `dry_run_ok`: 5 files, 38 references,
  four test files rewritten, no new errors. It can move before its signature changes.
- 2026-12-24, Q17 (probe): the same call for `Common/Llm/SubAgentResult.cs` returned `dry_run_ok`: 6 files,
  14 references, all consumers at or above Services.
- 2026-12-24, review round 1 (implementer defaults):
  - The hint carries a log folder relative to the scratch root, never an absolute path.
  - The host check and the model-run body move into the harness; validation, caps and the load wait stay in Services.
  - `JsonInstruction` and `ApplyResponseFormat` stay in the service: they shape the user prompt, not the system prompt.
    This amends the "prompts leave Services" default in Q4-Q10.
  - The folder-wide `ChangeNamespace` also moves the files in `AgentLoop/` that declare `namespace
    RoslynSentinel.Common`; accepted, the issue's aim is that the harness stops saying `Common`.
  - Ratchet and project-list updates happen in the step that creates the project, so no commit is red.
- 2026-12-24, review round 2 (investigation): `Rendering` references `Tools.Advanced`, so it sees
  `Services.Advanced` until Step 5 adds the direct reference. The server registers every class of
  `DeclaredToolCatalog.AdvancedTypes`, so no server file calls a `ToolClasses` extension. `ToolErrorDetail` is in
  `Common`.
- 2026-12-24, Readiness (plan-design): independent review clean at e682e9f84 (three judgement rounds; anchors 64 match,
  6 probe rows skipped).

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Services.Advanced/SubAgent/SubAgentChildServerLauncher.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/SubAgent/SubAgentService.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/SubAgent/SubAgentEvalService.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/SubAgent/SubAgentModelRun.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/SubAgent/SubAgentRunNaming.cs` | exists |
| path | `RoslynSentinel.AgentLoop/SubAgentEvalResult.cs` | exists |
| path | `RoslynSentinel.Common/AgentLoop/ErrorPolicyDocument.cs` | exists |
| path | `RoslynSentinel.Common/Llm/SubAgentResult.cs` | exists |
| path | `RoslynSentinel.Tools.Advanced/SubAgentTools.cs` | exists |
| path | `RoslynSentinel.Tools.Advanced/SubAgentEvalTools.cs` | exists |
| path | `RoslynSentinel.Tools.Advanced/ToolServiceCollectionExtensionsAdvanced.cs` | exists |
| path | `RoslynSentinel.Rendering/RenderingServiceCollectionExtensions.cs` | exists |
| path | `RoslynSentinel.Server.Advanced/DeclaredToolCatalog.cs` | exists |
| path | `RoslynSentinel.Server.Advanced/ToolSurface/ToolSignatureCatalogReflection.cs` | exists |
| path | `RoslynSentinel.Common/Lifecycle/ServerBinaryStaleness.cs` | exists |
| path | `RoslynSentinel.Engines.BuildTest/TestInstanceLauncher.cs` | exists |
| path | `RoslynSentinel.Tests.Services.Advanced/RoslynSentinel.Tests.Services.Advanced.csproj` | exists |
| path | `RoslynSentinel.Tests.Harness/ResultStatusSubAgentEvalTests.cs` | exists |
| path | `RoslynSentinel.Tests.Harness/SubAgentEvalResultTests.cs` | exists |
| path | `RoslynSentinel.Tests.Harness/SubAgentOffloadedResultTests.cs` | exists |
| path | `RoslynSentinel.Tests.Harness/SubAgentRegistrationTests.cs` | exists |
| path | `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs` | exists |
| path | `RoslynSentinel.Tests.Server/FactRendererCoverageTests.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Advanced/ToolServiceFactoryCoverageTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/SdkReferenceRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/ProjectDirectionRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/FlavorReferenceRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/TestPlacementRatchetTests.cs` | exists |
| path | `docs/known-agentloop-references.txt` | exists |
| path | `docs/known-sdk-references-below-tools.txt` | exists |
| path | `scripts/Parse-AgentLog.ps1` | exists |
| path | `scripts/Find-TypoTokenStream.Tests.ps1` | exists |
| path | `scripts/server-source-paths.txt` | exists |
| path | `scripts/Generate-ArchitectureMap.ps1` | exists |
| path | `RoslynSentinel.Common/ErrorPolicy/ErrorPolicyDocument.cs` | absent, not git-ignored |
| path | `RoslynSentinel.Services.SubAgent/RoslynSentinel.Services.SubAgent.csproj` | absent, not git-ignored |
| path | `RoslynSentinel.SubAgent.Harness/RoslynSentinel.SubAgent.Harness.csproj` | absent, not git-ignored |
| path | `RoslynSentinel.Tools.SubAgent/RoslynSentinel.Tools.SubAgent.csproj` | absent, not git-ignored |
| type | `T:RoslynSentinel.Services.Advanced.SubAgent.SubAgentService` | exists |
| type | `T:RoslynSentinel.Services.Advanced.SubAgent.SubAgentEvalService` | exists |
| type | `T:RoslynSentinel.Services.Advanced.SubAgent.SubAgentModelRun` | exists |
| type | `T:RoslynSentinel.Services.Advanced.SubAgent.SubAgentRunNaming` | exists |
| type | `T:RoslynSentinel.Services.Advanced.SubAgent.SubAgentWorktreeStep` | exists |
| type | `T:RoslynSentinel.Services.Advanced.SubAgent.SubAgentLaunchException` | exists |
| type | `T:RoslynSentinel.Services.Advanced.SubAgent.SubAgentChildServerLauncher` | exists |
| type | `T:RoslynSentinel.Common.SubAgentEvalResult` | exists |
| type | `T:RoslynSentinel.Common.Llm.SubAgentResult` | exists |
| type | `T:RoslynSentinel.Common.EngineHints.IEngineHint` | exists |
| type | `FakeWorkspaceManager` | visible to RoslynSentinel.Tests.Services.Advanced |
| refs | `T:RoslynSentinel.Common.SubAgentEvalResult` | 8 |
| refs | `T:RoslynSentinel.Services.Advanced.SubAgent.SubAgentLaunchException` | 14 |
| snippet | `RoslynSentinel.Services.Advanced/SubAgent/SubAgentService.cs`: `catch (Exception ex) when (ex is not SentinelException)` | 1 match |
| snippet | `RoslynSentinel.Services.Advanced/SubAgent/SubAgentEvalService.cs`: `catch (Exception ex) when (ex is not SentinelException)` | 1 match |
| snippet | `RoslynSentinel.Rendering/RenderingServiceCollectionExtensions.cs`: `typeof(IFactRenderer).IsAssignableFrom` | 1 match |
| snippet | `docs/known-sdk-references-below-tools.txt`: `RoslynSentinel.AgentLoop/ModelAgentRunner.cs` | 1 match |
| snippet | `RoslynSentinel.Rendering/RoslynSentinel.Rendering.csproj`: `RoslynSentinel.Tools.Advanced.csproj` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsAdvanced.cs`: `DeclaredToolCatalog.Instance.AdvancedTypes` | 1 match |
| tool | `ChangeNamespace.newNamespace` | exists |
| tool | `MoveFile.addProjectReferences` | exists |
| tool | `MoveFile.namespaceHandling` | exists |
| tool | `MoveType.destination` | exists |
| tool | `CreateProject.projectName` | exists |
| tool | `CreateFile` | exists |
| probe | `ChangeNamespace` on the AgentLoop folder | Decision Q12 |
| probe | `MoveFile` of the SubAgent folder across projects | Decision Q11 |
| probe | `MoveFile` of `ErrorPolicyDocument.cs` | Decision Q13 |
| probe | `MoveType` of `SubAgentWorktreeStep` | Decision Q14 |
| probe | `MoveFile` of `SubAgentEvalResult.cs` | Decision Q16 |
| probe | `MoveFile` of `SubAgentResult.cs` | Decision Q17 |
| slice | `Step 2: 1 files, 1 edits` | within tier D1 |

## Execution rules

Run mode: Batched; six of the steps need `implementer-senior`.

- **Start condition:** `plan_service_tests_into_service_projects` has landed (1880c8dd0; it moved `SubAgentLaunchTests`
  and `SubAgentModelRunTests` to `Tests.Services.Advanced`). `plan_toolset_legacy_flag_removal` runs after this plan
  (owner, 2026-12-24: run this one regardless of the flag removal; move the tools as planned, do not delete them).
- Overlap: the drift/status/candidate extraction run edits `IWorkspaceManager.cs` and `FakeWorkspaceManager.cs`, which
  Steps 3 and 4 build and test against. Start once its changes to them are committed.
- Steps run one at a time: they edit the same files.
- Tool text rules: errors carry facts only, never raw exception text or local paths.
- The dispatcher enables `ChangeNamespace` (before Step 1) and `CreateProject`, `MoveType` (before Step 5) with
  `McpToolsetControl`.

Lanes edit; the dispatcher builds and runs tests. No two steps run as a pair. Tier limits apply to the `implementer`
lane only (tier 2: 3 files).

| Step | Files | Projects | Lane | Tier limit | Effort |
| --- | --- | --- | --- | --- | --- |
| 1 namespace rename | about 175 (tool-rewritten) | all consumers | implementer-senior | none | S |
| 2 contract skeleton | 1 | 1 | implementer | D1 | S |
| 3 harness in place | about 16 | 6 | implementer-senior | none | M |
| 4 failed-run fact and service tests | 7 | 3 | implementer-senior, test-writer | none | M |
| 5 Services.SubAgent and Harness projects | about 30 | 10 | implementer-senior | none | M |
| 6 Tools.SubAgent and registration | about 22 | 8 | implementer-senior | none | M |
| 7 docs and final check | about 4 | 0 | implementer-senior | none | S |
| 8 live smoke (out-of-run if no idle host) | 0 | 0 | dispatcher | none | S |

## Steps

Every step: **Done when** also means `Build` 0 errors. **Defaults:** lower-risk option on a tie; behaviour a step does
not specify is a RESCOPE.

### Step 1 - Rename the AgentLoop namespace
- Files: all `.cs` under `RoslynSentinel.AgentLoop`, their users (about 168), `ErrorPolicyDocument.cs`,
  `scripts/Parse-AgentLog.ps1`, `scripts/Find-TypoTokenStream.Tests.ps1`.
- Depends on: the start condition.
- Effect: text-neutral.
- Change:
  - `ChangeNamespace(filePath: "RoslynSentinel.AgentLoop", newNamespace: "RoslynSentinel.AgentLoop")`. This includes
    the files there that declare `namespace RoslynSentinel.Common`.
  - `MoveFile(moves: [RoslynSentinel.Common/AgentLoop/ErrorPolicyDocument.cs ->
    RoslynSentinel.Common/ErrorPolicy/ErrorPolicyDocument.cs], namespaceHandling: "update")`.
  - `Find-TypoTokenStream.Tests.ps1`: replace every old type name, including
    `RoslynSentinel.Common.LmStudioAgentClient`. `Parse-AgentLog.ps1`: update the two comments that call the old name
    current; its category regex already matches the new name.
- Done when: `Search(mode: text, query: "Common.AgentLoop", includeTests: true)` returns nothing except comments about
  old logs; `Grep` of `scripts/` for `RoslynSentinel\.Common\.(AgentLoop|LmStudioAgentClient)` returns only such
  comments.

### Step 2 - Contract skeleton
- Files: `RoslynSentinel.Services.Advanced/SubAgent/SubAgentContracts.cs` (new).
- Depends on: 1.
- Effect: text-neutral.
- Change: one `CreateFile` with:
  - `ISubAgentHarness`: `Task<SubAgentHostCheck> CheckHostAsync(string? hostAlias, string model, CancellationToken)`;
    `Task<ISubAgentSession> LaunchAsync(SubAgentLaunchRequest, CancellationToken)`.
  - `ISubAgentSession : IAsyncDisposable`: `string LogDirectory` (absolute); `string LogFolder` (relative to the
    scratch root, forward slashes); `Task<SubAgentRunOutcome> RunModelAsync(SubAgentModelRequest, CancellationToken)`;
    `IReadOnlyList<string> GetTouchedPaths()`; `Task<SubAgentVerification> VerifyAsync(CancellationToken)`.
  - `enum SubAgentPromptKind { GeneralTask, Coding }` (the harness owns the two system prompts).
  - `record SubAgentHostCheck(string BaseUrl, [property: JsonIgnore] ResultError? Error)`; the attribute is required by
    `OperationResultCodeSweepTests`.
  - `record SubAgentLaunchRequest(string SolutionPath, string RunId, string BaseBranch, string Model, bool DisposeWorktree)`.
  - `record SubAgentModelRequest(SubAgentPromptKind PromptKind, string UserPrompt, string Model, string BaseUrl,
    int MaxTokensPerTurn, int TurnCap, int WallClockCapMinutes)`. `UserPrompt` is the complete user message.
  - `record SubAgentRunOutcome(bool Converged, string StopReason, int TurnCount, string TranscriptPath,
    string FinalMessage, bool FinalMessageIsFromReasoning, string? RepeatedFailureSignature)`.
  - `record SubAgentVerification(bool BuildSucceeded, int BuildErrorCount, int TestPassedCount, int TestFailedCount,
    string? FirstFailedTestName, IReadOnlyList<string> Notes)`.
  - NEW-DTO: no Services-owned run request or result exists; `AgentRunResult` belongs to `AgentLoop`.
- Done when: `Build` 0 errors.

### Step 3 - Put the harness behind the interface, in place
- Files: `SubAgent/AgentLoopSubAgentHarness.cs` (new), `SubAgent/SubAgentSnapshotReader.cs` (new),
  `SubAgentEvalResult.cs`, `SubAgentService.cs`, `SubAgentEvalService.cs`, `SubAgentModelRun.cs`, `SubAgentTools.cs`,
  `SubAgentEvalTools.cs`, `ToolServiceCollectionExtensionsAdvanced.cs`, `SubAgentEvalResultTests`,
  `SubAgentOffloadedResultTests`, `ResultStatusSubAgentEvalTests`, `SubAgentModelRunTests`,
  `Tests.Server/ToolResultMarshallerOnModeTests.cs`, `docs/known-sdk-references-below-tools.txt`.
- Depends on: 2.
- Effect: text-neutral (same output, same prompts).
- Change, in this order:
  1. `MoveFile(RoslynSentinel.AgentLoop/SubAgentEvalResult.cs ->
     RoslynSentinel.Services.Advanced/SubAgent/SubAgentEvalResult.cs, namespaceHandling: "update",
     addProjectReferences: true)`. `Build(AgentRunResult, ...)` still compiles there.
  2. `AgentLoopSubAgentHarness(ILogger logger) : ISubAgentHarness`, with its session class. It takes:
     - `ResolveAndCheckHostAsync` and `HostCheckTimeout` from `SubAgentModelRun`, as `public static async
       Task<SubAgentHostCheck> ResolveAndCheckHostAsync(string? hostAlias, string model, CancellationToken,
       string? hostTablePath = null)`; `CheckHostAsync` calls it. The record deconstructs as `(baseUrl, error)`, so the
       tests change only the class name.
     - The body of `SubAgentModelRun.RunAsync` (`HttpClient`, log provider, client, runner). `UserPrompt` is passed
       unchanged; `Coding` maps to `AgentSystemPrompts.CodingAgent`, `GeneralTask` to the text of
       `SubAgentService.SystemPrompt`, which moves here.
     - The launcher call, `TryCallAsync`, the child `Build` / `RunTest` calls and `GetDirtyPaths`.
     - `LogFolder` = `TestRuns/<SubAgentRunNaming.RunsFolderName>/<runId>/<SubAgentWorktreeStep.FolderName>/Logs`.
  3. `public static class SubAgentSnapshotReader` takes the JSON reading out of `SubAgentEvalResult`:
     `static SubAgentVerification Read(string? buildResultJson, string? testResultJson)` (today's parsing and notes) and
     `static string? ResolveOffloadedResult(string? toolText, string allowedRoot)` with its private helpers.
     `VerifyAsync` calls `Read(build, null)`, runs `RunTest` only when that says the build succeeded, then returns
     `Read(build, test)`.
  4. In `SubAgentEvalResult`, `Build` is replaced by `static SubAgentEvalResult From(SubAgentRunOutcome outcome,
     SubAgentVerification verification, IReadOnlyList<string> touchedPaths)`; the excerpt logic stays.
  5. Both services take `ISubAgentHarness` in the constructor and send `UserPrompt` as `promptPreamble +
     ApplyResponseFormat(prompt)` (`SubAgent`) or `promptPreamble + prompt` (`SubAgentEval`). The eval service reads
     touched paths before `VerifyAsync`. `JsonInstruction` and `ApplyResponseFormat` stay in `SubAgentService`.
     The tool classes pass `new AgentLoopSubAgentHarness(logger)`.
  6. In `AddRoslynSentinelToolServicesAdvanced` add `services.TryAddSingleton<ISubAgentHarness>(sp => new
     AgentLoopSubAgentHarness(sp.GetRequiredService<ILogger<SubAgentTools>>()))`, so
     `ToolServiceFactoryCoverageTests` can build the services.
  - `SubAgentModelRun` keeps validation, defaults, `RepeatedFailureLimit`, `HostAliasDescription` and the load wait.
  - Tests that called `SubAgentEvalResult.Build(run, build, test, touched)` call `From(outcome,
    SubAgentSnapshotReader.Read(build, test), touched)` through one test helper; assertions do not change.
  - `known-sdk-references-below-tools.txt`: add the harness file, remove the eval service file.
- Done when: `Build` 0 errors; the dispatcher runs `SubAgentEvalResultTests`, `SubAgentOffloadedResultTests`,
  `ResultStatusSubAgentEvalTests`, `SubAgentModelRunTests`, `SubAgentLaunchTests`, `ToolResultMarshallerOnModeTests`,
  `ToolServiceFactoryCoverageTests` (Tools.Advanced) and `SdkReferenceRatchetTests`, all passing.

### Step 4 - Failed-run typed fact and service tests
- Files: `SubAgent/SubAgentRunFailedHint.cs` (new), `RoslynSentinel.Rendering/SubAgentRunFailedHintRenderer.cs` (new),
  both services, `SubAgentContracts.cs`, `Tests.Services.Advanced/FakeSubAgentHarness.cs` (new),
  `SubAgentServiceTests.cs` (new), `SubAgentEvalServiceTests.cs` (new). The test-writer takes the three test files after
  the production change builds.
- Depends on: 3.
- Effect: behaviour-changing: an unexpected failure returns `"<tool> failed unexpectedly (<Type>). Data: <cause>"`,
  no `structuredDetail`, and a hint with the run id and relative log folder.
- Change:
  - `record SubAgentRunFailedHint(string RunId, string? LogFolder) : IEngineHint`, one `FactRenderer` subclass with two
    `SampleFacts` entries (with and without a folder), rendering one `new ResponseHint(ResponseHintKind.Caveat, text)`
    that names the run id and, when not null, the log folder under the scratch root. `AddRendering` scans the assembly,
    so no registration edit.
  - In both `catch (Exception ex) when (ex is not SentinelException)` blocks throw
    `SubAgentLaunchException(FailureCode.Exception, ToolErrorDetail.ToErrorMessage(ex, "<tool name>"), detail: null,
    ex) { Facts = [new SubAgentRunFailedHint(runId, logFolder)] }`. `logFolder` is null until `LaunchAsync` returned.
    A `SubAgentLaunchException` from the harness passes through unchanged. Remove the two `// TODO:` lines.
  - Remove `LogDirectory` from `ISubAgentSession` if nothing reads it any more.
- Done when: the tests below and `FactRendererCoverageTests` pass.

| Test (service layer, fake harness) | Asserts |
| --- | --- |
| `SubAgentServiceTests.UnexpectedFailure_CarriesRunFact_AndNoDetail` | `ErrorCode` is `FailureCode.Exception`; one `SubAgentRunFailedHint` with the run id and the fake's `LogFolder`; `Detail` null; message equals `ToErrorMessage(ex, "SubAgent")` |
| `SubAgentServiceTests.LaunchThrows_FactHasNoLogFolder` | fact present, `LogFolder` null |
| `SubAgentServiceTests.Success_MapsOutcomeToResult` | each `SubAgentResult` field equals the outcome; session disposed |
| `SubAgentServiceTests.HostCheckFails_NothingIsLaunched` | launch count 0 |
| `SubAgentServiceTests.EmptyOrReasoningFinalMessage_AddsCaution` | one `otherData` item with `FindingSeverity.Caution` |
| `SubAgentEvalServiceTests.TouchedPaths_AreReadBeforeVerify` | fake's call order |
| `SubAgentEvalServiceTests.Result_CombinesOutcomeAndVerification` | counts, `TouchedPaths`, `Code` |
| `SubAgentEvalServiceTests.RunThrows_SessionIsDisposed` | disposed flag, run fact present |

Fixture: `FakeWorkspaceManager.ReadWrite()` with a loaded solution path. No process, git or model is started.

### Step 5 - Create Services.SubAgent and SubAgent.Harness and move the code
- Depends on: 4.
- Effect: text-neutral.
- Projects: create each with `CreateProject`, edit its `.csproj` (copy the settings of
  `RoslynSentinel.Services.Advanced.csproj`, including `EnforceIntentSelection`; see
  `reference_splitting_functionality_out_of_common.md`), add package references before the move, `DeleteFile` the
  template `Class1.cs`, then `LoadSolution(forceReload: true)`.
  - `RoslynSentinel.Services.SubAgent` receives: `SubAgentContracts.cs`, `SubAgentService.cs`,
    `SubAgentEvalService.cs`, `SubAgentModelRun.cs`, `SubAgentRunNaming.cs` (with `SubAgentLaunchException`),
    `SubAgentEvalResult.cs`, `Common/Llm/SubAgentResult.cs`, `SubAgentRunFailedHint.cs`.
  - `RoslynSentinel.SubAgent.Harness` receives: `AgentLoopSubAgentHarness.cs`, `SubAgentSnapshotReader.cs`,
    `SubAgentChildServerLauncher.cs`, `SubAgentWorktreeStep.cs` (first split out with `MoveType`). References
    `Services.SubAgent`, `AgentLoop`, `Common`, `Git`, `Engines.Core` (`SolutionRestore`); packages
    `ModelContextProtocol` 2.5.0 and `Microsoft.Extensions.Logging` 11.0.1.
- Move: `MoveFile(namespaceHandling: "update", addProjectReferences: true)`, dry run first.
- References:
  - `Services.Advanced` drops `AgentLoop`, and the `ModelContextProtocol` package if nothing else uses it.
  - `Tools.Advanced` gets temporary references to both new projects (removed in Step 6).
  - `Rendering` references `Services.SubAgent`.
  - Test projects holding SubAgent tests (`Tests.Services.Advanced`, `Tests.Harness`, `Tests.Tools.Advanced`,
    `Tests.Server`) get the references `MoveFile` reports.
- Lists and baselines, same step:
  - `ProjectDirectionRatchetTests` (`Services.SubAgent` 3, `SubAgent.Harness` 4);
    `FlavorReferenceRatchetTests` and `TestPlacementRatchetTests` (add both beside `Services.Advanced`).
  - `OperationResultCodeSweepTests` root assembly list: add both.
  - Server-source lists, add the harness (its name matches no existing prefix): `ServerBinaryStaleness`
    `SourcePathPrefixes`, `scripts/server-source-paths.txt`, both lists in `TestInstanceLauncher.cs`, and
    `TestInstanceLauncherTests`.
  - Ratchet project predicates: add the harness to `FirstMatch`, `Whitespace`, `BroadCatchFamilyFilter`,
    `EnvelopeReference`, `TransportFieldSetter`, `ToolCallContextReference` and `IntentSelectionBan` wherever
    `Services.Advanced` is scanned. Not to `SdkReference`, `AgentLoopReference` or `ServiceToolName`.
  - `known-agentloop-references.txt`: remove the `Services.Advanced` line.
    `known-sdk-references-below-tools.txt`: remove the launcher and harness lines (the harness is not scanned).
    Other baselines keyed by path or assembly: update as their ratchet tests report.
  - Regenerate `docs/generated/*` with `scripts/Generate-ArchitectureMap.ps1`.
- Done when: `Build` 0 errors; `Services.Advanced.csproj` has no `AgentLoop` reference; the dispatcher runs
  `Tests.Ratchets`, `Tests.Harness`, `Tests.Services.Advanced`, `Tests.Tools.Advanced`,
  `OperationResultCodeSweepTests`, `FactRendererCoverageTests` and `TestInstanceLauncherTests`, all passing.

### Step 6 - Create Tools.SubAgent and register it
- Files: new `RoslynSentinel.Tools.SubAgent.csproj` (created as in Step 5), `SubAgentTools.cs`,
  `SubAgentEvalTools.cs`, `SubAgentToolText.cs` (new), `ToolServiceCollectionExtensionsSubAgent.cs` (new),
  `ToolServiceCollectionExtensionsAdvanced.cs`, `Server.Advanced.csproj`, `DeclaredToolCatalog.cs` (anchor type),
  `ToolSignatureCatalogReflection.cs` (assembly list), `Tools.Advanced.csproj`, the ratchet and sweep lists, and the
  tests below.
- Depends on: 5.
- Effect: text-neutral (tool names, schemas and toolset files unchanged; descriptions keep their literal numbers).
- Change:
  - References: `Common`, `Tools.Core`, `Services.Core`, `Services.SubAgent`, `SubAgent.Harness`, the MCP package;
    global usings `ModelContextProtocol.Protocol` and `ModelContextProtocol.Server`. `Server.Advanced` references it.
  - Move the two tool classes with `MoveFile(namespaceHandling: "update", addProjectReferences: true)`.
  - `HostAliasDescription` moves from `SubAgentModelRun` to `internal static class SubAgentToolText`, one definition.
  - Server registration: add the new assembly to the advanced set in `DeclaredToolCatalog`; the server registers
    every class of `AdvancedTypes`.
  - `AddRoslynSentinelToolClassesSubAgent` is for test containers only, as the Advanced one is. It registers the two
    tool classes and the harness; those two lines and the Step 3 harness registration move out of
    `ToolServiceCollectionExtensionsAdvanced`. `TestToolsAdvanced.ToolContainer` (which
    `TestServicesAdvanced.Create<T>` builds from) and `RoleInjectionAdvancedTests` call it;
    `Tests.Support.Advanced` references `Tools.SubAgent`.
  - `ToolServiceFactoryCoverageTests` scans both the `Tools.Advanced` and `Tools.SubAgent` assemblies.
  - `Tools.Advanced` drops the `AgentLoop` reference and the two temporary references.
  - `ProjectDirectionRatchetTests` (`Tools.SubAgent` 4), `FlavorReferenceRatchetTests`, `TestPlacementRatchetTests`,
    `ErrorPolicyKindRatchetTests`, `OperationResultCodeSweepTests`: add the project wherever `Tools.Advanced` is listed.
  - Last, after every reference change: regenerate `docs/generated/*` with `scripts/Generate-ArchitectureMap.ps1`.
- Tests to update (some name a SubAgent type to mean the `Tools.Advanced` assembly: use another `Tools.Advanced` type
  and add the new assembly where the test means every tool): `ModelEvalToolSurfacesTests`,
  `ChainEvalToolSurfaceLeanTests`, `ClaudeLeanModeTests`, `McpToolsetControlTests`, `SentinelToolFactoryParityTests`,
  `StartupToolsetRestoreTests`, `ToolClassRegistrationAdvancedTests`, `ToolServiceFactoryCoverageTests`,
  `RoleInjectionAdvancedTests`, `SubAgentRegistrationTests`, `CallArgsCatalogTests` if it lists assemblies.
- Done when: `Build` 0 errors including `Tests.ModelEval`; the dispatcher runs `Tests.Ratchets`, `Tests.Harness`,
  `Tests.Tools.Advanced` and `Tests.Server` (registration and schema tests pass with no golden change).

### Step 7 - Docs and final check
- Files: `docs/generated/*`, `docs/current/references/reference_architecture_map.md`,
  `docs/current/issues/issue_agentloop_layering.md`, `SdkReferenceRatchetTests.cs`.
- Depends on: 6.
- Effect: text-neutral.
- Change: drop `RoslynSentinel.AgentLoop` from `SdkReferenceRatchetTests.IsScannedProject` and its baseline lines;
  regenerate `docs/generated/*` once more; add the three projects to the architecture map.
- Done when: `known-agentloop-references.txt` has no entry and no SubAgent entry is left in
  `known-sdk-references-below-tools.txt`; `Tests.Ratchets` and `ArchitectureDocFreshnessTests` pass; no
  `NotImplementedException` in the moved files.

### Step 8 - Live smoke (out-of-run if no host is idle)
- Depends on: 7, a committed build and a restarted server.
- Change: one `SubAgent` call and one `SubAgentEval` call with a trivial prompt against an idle host.
- Outcome classes: `works` (both return a result with a transcript path); `launch-failed` (file a blocker);
  `no-host` (leave for the owner).

## Out of scope

- A separate process for the agent loop.
- Evalqueue coordination for `SubAgent` / `SubAgentEval` (parked in TODO.md).

## Risks and open decisions

- Unverified: which further project references `MoveFile` reports for the new projects (they do not exist yet). Steps 5
  and 6 dry-run first; a needed reference from `Services.SubAgent` to `Services.Advanced` or `Tools.*` is a RESCOPE.

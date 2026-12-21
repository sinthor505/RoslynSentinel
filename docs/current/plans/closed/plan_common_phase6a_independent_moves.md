# Plan: Common Phase 6a - the moves out of Common that depend on nothing else

**Status:** IMPLEMENTED 2026-12-21. Steps 1-18, commits 0f85758a7..f18b7b910 (per-step hashes under each step). No wire or golden change.

**Part of:** [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md), Phase 6 ("Rest of Common"), slice 6a.

## Problem
`RoslynSentinel.Common` still holds code that belongs to one user or one higher layer. Phase 6 of the roadmap
empties it; slice 6a is the part that needs neither the `ToolCallContext` split (slice 6b) nor the tool-surface
move. Measured 2026-12-20:

- `RoslynSentinel.Common/SentinelCallToolResult.cs` (698 lines) declares seven types: `ServerBuildInfo`,
  `FailureCode`, `IErrorItemsEnvelope`, the envelope record `SentinelCallToolResult<TSuccess>`, `ResultError`,
  `LargeResultInfo`, `ToolOptionsResult`. Phase 6d moves the delivery types up while the neutral contract
  (`FailureCode`, `ResultError`) stays in Common; one file blocks both.
- Hosting families in Common: `Lifecycle` (12 files), `Telemetry` (4), `ChildProcess` (2), `Locking` (1). Most have a
  single server-side user.
- DTO families `Migration` (3 files), `Data` (5), `BuildModel` (2) are used by one feature each, mostly Asyncify.
  `docs/current/proposals/proposal_dto_ownership_role_lineage.md` and the TODO.md item that cites it are BLOCKED on
  this.
- `IKnownToolClassNames` (`Common/IKnownToolClassNames.cs`) has no reader: its only holder, `TestInstanceLauncher`,
  assigns it to a field that is never read (TODO.md "stage G P4").
- `ToolScope` (`ToolEnums.cs`) names a tool concept, not what it is (file / project / solution scope of a build or
  test), and four batch-item DTOs in `Common/ToolVocabulary` are used by Services.Basic and Tools.Basic only.
- 59 files declare the plain root namespace (baseline `docs/known-common-root-namespace-files.txt`, ratchet
  `CommonFamilyNamespaceRatchetTests`).

## Original intent
(Owner; only the owner changes this section.)

- Goal: take every Phase 6 move that has no prerequisite out of Common now, in small compile-green slices, using
  the call-site-updating tools. Split `SentinelCallToolResult.cs` so 6d can move the delivery types without
  touching the contract. Move hosting families and DTO families to their users, deciding each target from the
  actual consumers. Delete `IKnownToolClassNames`. Rename `ToolScope` and move the four `ToolVocabulary`
  batch-item DTOs (owner decision Q7 = A2 below).
- Non-goals: the `ToolCallContext` split (plan 6b), moving the delivery types themselves (6d), moving the
  tool-surface families (`ToolSurface`, attributes), splitting enums by target home, the `AgentLoop` namespace
  rename (owner Q5 = B moves the SubAgent feature to `Services.SubAgent` / `Tools.SubAgent` later).
- Hard requirements: layering stays one-way (`Common <- Git <- Engines.* <- Services.* <- Tools.* <- Rendering <-
  Server.*`); Basic and Advanced never reference each other; every commit compiles green; wire text is
  unchanged except where a step lists it.
- Aim: the root-namespace baseline shrinks; unblock the DTO ownership proposal as far as the data allows.
- Parent target state: Common holds only what two or more layers genuinely share, each in a sub-namespace for its
  target home ([roadmap](../plan_roadmap_layering_and_project_splits.md), Phase 6).
- Interim parts: `ResultContract.cs` (contract plus the delivery types that cannot move yet) stays in the root
  namespace until the 6d work; `ToolTelemetry`, `ServerActivityTracker`, `ServerBinaryStaleness`,
  `ServerInstanceIdentity`, `StoppedByScriptMarker`, `RuntimeStateRetention`, `ServerBuildInfo` stay in Common with a
  `// TODO:` each until their other users move (6b/6d).

## Decision
Owner decisions (2026-12-20, recorded as given):

- **Q9 = design 6a and 6b now; the rest of Phase 6 stays TODO items with a sketch.**
- **Q7 = A2: "keep in Common; rename ToolScope; later split enums by target home."** So: (a) rename the enum
  `ToolScope` to `ScopeLevel` with one `RenameSymbol` (member names `file`/`project`/`solution` are the wire
  values; the type name is not on the wire) and fix the tool-naming doc comments in `ToolEnums.cs`; (b) move the
  four `ToolVocabulary` batch-item DTOs (`SnippetEdit`, `ModifierEdit`, `AttributeEdit`, `BaseTypeEdit`) to
  Services.Basic. `ToolOption`, `ToolOptionTag` and `SupportsBatching` STAY untouched: the owner says they are
  intended metadata / documentation about tools. The later enum split by home and the attribute readers
  (`McpToolSchemaPatcher` etc.) are not in this plan (6d / later TODO).
- **6a.1 = C:** split the other way: the SDK delivery type moves to a new file under a sub-namespace, the result
  contract stays. (Matches the dispatcher decision D1 below.)
- **6a.2 = B:** make `StartupSetting<T>.Reset()` public (base abstract and override) instead of granting
  `InternalsVisibleTo` Common -> Server.Advanced.
- **6a.3 = A:** defer the `BuildModel` move; the TODO.md item is written at finalization by the dispatcher.
- **6a.4 = B:** do not make the five `LaunchBuildMarker` members public; add `InternalsVisibleTo` from
  `Server.Advanced` to the test project(s) that need them (the usual practice here for test projects), as an explicit
  csproj edit, not through `MoveFile(addInternalsVisibleTo)`. Does not change 6a.2.
- **Original intent:** the owner accepted both rewordings ("every commit compiles green" and the "Interim parts" bullet
  about `ResultContract.cs`).
- Out of scope per owner Q5 = B: the `AgentLoop` namespace rename.
- Slices 0-1 of [plan_tool_tests_to_services.md](plan_tool_tests_to_services.md) gate 6d only.

Dispatcher decision (2026-12-20):

- **D1. The result-contract split goes the other way, so the root-namespace baseline does not grow.** Rename
  `SentinelCallToolResult.cs` to `ResultContract.cs` (`MoveFile keep`), move the envelope
  `SentinelCallToolResult<T>` into its own file under a Common sub-namespace (`MoveType`, then `MoveFile update`),
  and swap the one baseline line. `ResultError` and `FailureCode` stay where they are (envelope: 544 references in
  152 files by `Search`, 572 in 16 projects by `blastRadius`; the contract is named in 520+ files).
- **D2. All four delivery types take the holding sub-namespace.** `LargeResultInfo`, `ServerBuildInfo` and
  `IErrorItemsEnvelope` move to `Common/Envelope/` with the envelope (code kept in Common takes a sub-namespace), so 6d
  does not have to split the contract file. `ResultContract.cs` then holds only `FailureCode` and `ResultError`; this
  overtakes the "plus the delivery types that cannot move yet" wording of the accepted Interim bullet, which only the
  owner edits.
- **Order: 6a runs before 6b.** Step 15 adds five files to `Common/CallGuards`, which 6b carves up and anchors at 10
  files, so the two are not independent. This supersedes the earlier "6a has no dependency and can run in parallel
  with 6b" wording; the 6b plan records the same order.

Design decisions (2026-12-20, from the measured consumers; each a default the owner can overturn):

1. **Delivery types, per the type-home table** of [plan_tool_boundary_design.md](../plan_tool_boundary_design.md):
   `ToolOptionsResult` moves to `Tools.Core` now (all users are above it). `SentinelCallToolResult<T>`,
   `LargeResultInfo`, `ServerBuildInfo` and `IErrorItemsEnvelope` go to `Common/Envelope/` (existing folder, namespace
   `RoslynSentinel.Common.Envelope`), a holding sub-namespace. Their final homes are 6d territory: `Server.Advanced`
   for the first three (`ServerBuildInfo` is used by Common `ToolTelemetry` and `ServerBinaryStaleness`,
   `LargeResultInfo` by the envelope), `Rendering` or `Server` for `IErrorItemsEnvelope` (the envelope in Common
   implements it, and Common cannot reference Rendering). Each gets a `// TODO:`.
2. **Lifecycle:** seven server-only files move to `RoslynSentinel.Server.Advanced/Lifecycle/`: `IdleRestartOptions`,
   `IdleRestartPolicy`, `IdleRestartState`, `LatestBuildFile`, `LaunchBuildMarker`, `ProcessExitScheduler`,
   `ResponseGatedProcessExit`. Five stay: `RuntimeStateRetention` (Common `ToolCallTranscript`, BuildTest,
   Services.Basic, PWM), `ServerActivityTracker` and `ServerBinaryStaleness` (PWM sets
   `ServerBinaryStaleness.LoadedSolutionDirectory` and calls `ServerActivityTracker.Shared.Touch()`; PWM references
   only Common), `ServerInstanceIdentity` (Common `ToolCallContext`, `EditEffect`, `EditEffectEvidence`),
   `StoppedByScriptMarker` (registered by `Engines.Basic`). Four test files move to `Tests.Server` first, and take
   `Tests.Server` namespaces (`TestNamespaceRatchetTests` has no baseline). `Reset()` becomes public (6a.2) and
   `Server.Advanced` gets its first `InternalsVisibleTo`, for `Tests.Server` only (6a.4): after Step 10 both test files
   that use the internal members are there.
3. **Telemetry:** only `ToolTelemetryFlusher` moves (to `Server.Advanced/Telemetry/`). `ToolTelemetry` and
   `ToolTelemetrySnapshot` stay (BuildTest and PlanStepRunner read instance-id constants; `ToolGuidanceCollector`
   feeds it and moves in 6d); `ResponseErrorCode` stays (AgentLoop `AgentTranscript` reads it).
4. **ChildProcess and Locking stay in Common**, no step: `ChildProcessCapture`/`ChildProcessRequest` are used by
   Common `FileIoHelper`, PWM, Engines.Basic, Engines.Core, BuildTest, Services.Advanced and PlanStepRunner;
   `FilePathLock` by Common `FileIoHelper`.
5. **Migration:** five types that Common and Engines.Core use (`BatchResultSummary`, `AsyncifyPhaseBreakdown`,
   `AsyncifyPhaseCount`, `FailureDetail`, `FailureSummary`) go to `Common/CallGuards/`; the Asyncify-only rest,
   `MigrationEnvelope.cs` and `FlagMigrationCandidateResult.cs` go to `Services.Advanced/Asyncify/`.
6. **Data:** only `CommentingResult` moves (to `Services.Advanced/Refactoring/`). `ChangedFile`, `DirectiveKind`,
   `EngineProgress`, `SolutionFolderItem` have Common or multi-layer users and stay in `Common.Data`.
7. **BuildModel is deferred (owner 6a.3 = A).** `BuildResult` is the type of `BuildVerification` on Common
   `WorkspaceManagement/WorkspaceHealthReport`, of Common `DiagnosticsSummaryResult` and of the `DiagnosticEngine`
   result; `DiagnosticInfo`/`DiagnosticReport` are used by Common `EditApplication`, `OperationLedger`, `Snippets`.
   So the DTO-lineage proposal is only partly unblocked by this plan.
8. **`IKnownToolClassNames` is deleted**, with `KnownToolClassNames`, its DI registration, the dead
   `TestInstanceLauncher` parameter and field, and the one test that only asserts the registration.
9. **Line-ending policy is excluded** from 6a although roadmap Phase 6 lists it with the hosting pieces: it belongs
   with the Common hub plan.

- **2026-12-20, Readiness (plan-design): independent review clean at 94b7f5eb6.**

Probe records (2026-12-20). All ran for real (not only `dryRun`) on a throwaway scratch-root worktree of HEAD
`10ec86d57` through a private playbook server; the shared server's workspace was never switched. After all routes
were applied the worktree built green and these runs passed: `Tests.Ratchets` 134 passed / 2 skipped, `Tests.Server`
(ratchet, schema, wire-golden and moved-area filter) 0 failed, `Tests.Harness` surface filter 103, `Tests.Asyncify`
165, `Tests.Battery.Basic` breakers 16, `AdvancedResultStatusTests` 34, `ResultStatusTests` 106. Script and responses:
`<scratch root>/probe-6a/`. A worktree loaded before it is restored gives false "new compiler errors" refusals:
build it first, then start a fresh server.

A second round the same day ran the revised routes of Steps 6-8, 12-16 on a new worktree of `94b7f5eb6`: build 0
errors; `Tests.Ratchets`, the `Tests.Server` golden, hint-rendering and moved-area filters, `Tests.Harness` surface (103),
`AdvancedResultStatusTests` (34) and `ResultStatusTests` (106) with 0 failures.

| Route (step) | Result |
| --- | --- |
| `ChangeSignature` removing the dead parameter (1) | REFUSED: "the body still uses it". Route: one `ReplaceSnippet` batch (applied) |
| `Member remove` of the test, two `DeleteFile` (1, 2) | applied |
| `ReplaceSnippet` of the 9 comment texts in Step 3 (3) | applied |
| `RenameSymbol` `ToolScope` -> `ScopeLevel` (4) | 62 files; residual 55 string literals, 31 non-source |
| `MoveFile update` of the four batch DTOs (5) | 40 files, 234 references |
| `MoveFile keep` rename to `ResultContract.cs`, then `MoveType` of the envelope (6) | applied |
| Three `MoveType`, then one `MoveFile update` of the four delivery types to `Common/Envelope` (7) | 152 files, 505 references. With the envelope alone, one test failed until the allowlist string in `OperationResultCodeSweepTests` changed; applied here in the same run |
| `MoveType` + `MoveFile update` of `ToolOptionsResult` to `Tools.Core` (8) | 2 files, 3 references |
| `MoveFile update` of `ToolTelemetryFlusher` (9) | 4 files, 25 references |
| `MoveFile update` of the four tests, one call per source namespace (10) | applied; `TestNamespaceRatchetTests` and `TestPlacementRatchetTests` pass |
| `MoveFile update` of the seven Lifecycle files with `Reset()` public and only that (12) | REFUSED: five internal members of `LaunchBuildMarker` used by tests |
| The same move with `InternalsVisibleTo` `Tests.Server` added to the `Server.Advanced` csproj first (11, 12) | 17 files, 130 references; build and ratchets pass; only that grant is needed |
| `MoveMember` of 12 tests after replacing 3 message literals with `FailureCountMessage(3, 2)` (13) | applied; message-text ratchet passes |
| `MoveAllTypesToFiles` on `BatchTypes.cs`, then `MoveFile keep` of the leftover to `BatchTargetInput.cs` (14) | 17 files; applied. A repo-relative forward-slash `target` is refused "not found"; the absolute path works |
| `MoveFile update` of the five shared types to `CallGuards` (15) | 15 files, 28 references |
| `MoveFile update` folder pair `Common/Migration` -> `Services.Advanced/Asyncify` (16) | REFUSED for two stale `using RoslynSentinel.Common.Migration;` lines; after removing them: 26 files, 102 references |
| `MoveFile update` of `CommentingResult` (17, after 13) | 4 files, 9 references |

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Common/SentinelCallToolResult.cs` | exists |
| path | `RoslynSentinel.Common/ResultContract.cs` | absent (new) |
| path | `RoslynSentinel.Common/Envelope` | exists |
| path | `RoslynSentinel.Common/Envelope/SentinelCallToolResult.cs` | absent (new) |
| path | `RoslynSentinel.Common/Envelope/LargeResultInfo.cs` | absent (new) |
| path | `RoslynSentinel.Common/Envelope/ServerBuildInfo.cs` | absent (new) |
| path | `RoslynSentinel.Common/Envelope/IErrorItemsEnvelope.cs` | absent (new) |
| path | `RoslynSentinel.Tools.Core/ToolOptionsResult.cs` | absent (new) |
| type | `RoslynSentinel.Common.FailureCode` | exists; public |
| type | `RoslynSentinel.Common.ResultError` | exists; public |
| type | `RoslynSentinel.Common.ServerBuildInfo` | exists; public |
| type | `RoslynSentinel.Common.LargeResultInfo` | exists; public |
| type | `RoslynSentinel.Common.ToolOptionsResult` | exists; public |
| type | `RoslynSentinel.Common.IErrorItemsEnvelope` | exists; public |
| snippet | `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs`: `RoslynSentinel.Common.SentinelCallToolResult` | 1 match |
| type | `RoslynSentinel.Common.IKnownToolClassNames` | exists |
| path | `RoslynSentinel.Server.Advanced/KnownToolClassNames.cs` | exists |
| snippet | `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`: `services.AddSingleton<IKnownToolClassNames, KnownToolClassNames>();` | 1 match |
| snippet | `RoslynSentinel.Engines.BuildTest/TestInstanceLauncher.cs`: `// TODO: IKnownToolClassNames has no reader since includeTools went; keep it for JSON toolsets P4, then remove.` | 1 match |
| type | `RoslynSentinel.Common.ToolScope` | exists; public |
| type | `RoslynSentinel.Common.ToolOptionAttribute` | exists |
| type | `RoslynSentinel.Common.ToolVocabulary.SnippetEdit` | exists; public |
| type | `RoslynSentinel.Common.ToolVocabulary.ModifierEdit` | exists; public |
| type | `RoslynSentinel.Common.ToolVocabulary.AttributeEdit` | exists; public |
| type | `RoslynSentinel.Common.ToolVocabulary.BaseTypeEdit` | exists; public |
| type | `RoslynSentinel.Common.Telemetry.ToolTelemetryFlusher` | exists |
| type | `RoslynSentinel.Common.Lifecycle.IdleRestartOptions` | exists |
| type | `RoslynSentinel.Common.Lifecycle.ResponseGatedProcessExit` | exists |
| type | `RoslynSentinel.Common.Lifecycle.LaunchBuildMarker` | exists |
| type | `RoslynSentinel.Common.Lifecycle.ServerActivityTracker` | exists |
| snippet | `RoslynSentinel.Common/Configuration/StartupSetting.cs`: `internal abstract void Reset();` | 1 match |
| snippet | `RoslynSentinel.Common/Configuration/StartupSetting.cs`: `internal override void Reset() => _applied = null;` | 1 match |
| snippet | `RoslynSentinel.Common/Lifecycle/LaunchBuildMarker.cs`: `internal static LaunchBuildResult? Parse(string json)` | 1 match |
| snippet | `RoslynSentinel.Common/Lifecycle/LaunchBuildMarker.cs`: `internal static LaunchBuildResult? Read(string workingDir)` | 1 match |
| snippet | `RoslynSentinel.Common/Lifecycle/LaunchBuildMarker.cs`: `internal static string? TakeEnvelopeWarning(LaunchBuildResult? outcome)` | 1 match |
| snippet | `RoslynSentinel.Common/Lifecycle/LaunchBuildMarker.cs`: `internal static void ResetEnvelopeWarningForTests()` | 1 match |
| snippet | `RoslynSentinel.Common/Lifecycle/LaunchBuildMarker.cs`: `internal const int MaxPullErrorLength = 300;` | 1 match |
| number | `(Get-Content RoslynSentinel.Server.Advanced/RoslynSentinel.Server.Advanced.csproj \| Where-Object { $_ -match 'InternalsVisibleTo' }).Count` | 0 |
| type | `RoslynSentinel.Common.Migration.BatchResultSummary` | exists; public |
| type | `RoslynSentinel.Common.Migration.BatchTargetInput` | exists; public |
| type | `RoslynSentinel.Common.Migration.AsyncifyLoopResult` | exists; public |
| type | `RoslynSentinel.Common.Migration.MigrationScanSummary` | exists |
| type | `RoslynSentinel.Common.Data.CommentingResult` | exists; public |
| type | `RoslynSentinel.Common.BuildModel.BuildResult` | exists; public |
| path | `RoslynSentinel.Server.Advanced/Lifecycle` | absent (new folder) |
| path | `RoslynSentinel.Server.Advanced/Telemetry` | absent (new folder) |
| path | `RoslynSentinel.Services.Basic/BatchItems` | absent (new folder) |
| path | `RoslynSentinel.Common/CallGuards/ICircuitBreaker.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/Asyncify` | exists |
| path | `RoslynSentinel.Services.Advanced/Refactoring` | exists |
| path | `RoslynSentinel.Tests.Engines.Advanced/AdvancedResultStatusTests.cs` | exists |
| path | `RoslynSentinel.Tests.Engines.Basic/ResultStatusTests.cs` | exists |
| path | `RoslynSentinel.Tests/LaunchBuildMarkerTests.cs` | exists |
| path | `RoslynSentinel.Tests/ResponseGatedProcessExitTests.cs` | exists |
| path | `RoslynSentinel.Tests.Common/IdleRestartPolicyTests.cs` | exists |
| path | `RoslynSentinel.Tests.Common/LatestBuildFileAndIdleRestartOptionsTests.cs` | exists |
| path | `RoslynSentinel.Tests.Server/LaunchBuildMarkerRestartHintTests.cs` | exists |
| snippet | `docs/known-common-root-namespace-files.txt`: `RoslynSentinel.Common/IKnownToolClassNames.cs` | 1 match |
| snippet | `docs/known-common-root-namespace-files.txt`: `RoslynSentinel.Common/SentinelCallToolResult.cs` | 1 match |
| snippet | `docs/known-services-namespace-users.txt`: `RoslynSentinel.Common/Lifecycle/LaunchBuildMarker.cs` | 1 match |
| snippet | `docs/known-engine-tool-names.txt`: `LaunchBuildMarker.cs \| 1` | 1 match |
| number | `(Get-Content docs/known-common-root-namespace-files.txt \| Where-Object { $_ -and $_ -notmatch '^#' }).Count` | 59 |
| number | `(Get-ChildItem RoslynSentinel.Common/Lifecycle -File).Count` | 12 |
| number | `(Get-ChildItem RoslynSentinel.Common/Telemetry -File).Count` | 4 |
| number | `(Get-ChildItem RoslynSentinel.Common/CallGuards -Filter *.cs).Count` | 10 |
| refs | `RoslynSentinel.Common.ToolScope` | 74 |
| refs | `RoslynSentinel.Common.ToolOptionsResult` | 12 |
| refs | `RoslynSentinel.Common.Migration.BatchResultSummary` | 60 |
| refs | `RoslynSentinel.Common.Data.CommentingResult` | 8 |
| refs | `RoslynSentinel.Common.Telemetry.ToolTelemetryFlusher` | 7 |
| refs | `RoslynSentinel.Common.Lifecycle.LaunchBuildMarker` | 2 |
| tool | `MoveFile.namespaceHandling` | parameter exists |
| tool | `MoveFile.addProjectReferences` | parameter exists |
| tool | `MoveType.destination` | parameter exists |
| tool | `MoveAllTypesToFiles.target` | parameter exists |
| tool | `MoveMember.dryRun` | parameter exists |
| tool | `RenameSymbol.docCommentId` | parameter exists |
| tool | `ReplaceSnippet.batchEdits` | parameter exists |
| slice | Step 1: 3 files, 5 edits | within tier D1 |
| slice | Step 2: 3 files, 3 edits | within tier D1 |
| slice | Step 3: 1 files, 9 edits | within tier D1 |
| slice | Step 4: 62 files, 1 operations, 251 call sites, 12 projects | within tier S3 |
| slice | Step 5: 40 files, 1 operations, 234 call sites, 7 projects | within tier S3 |
| slice | Step 6: 2 files, 2 operations, 1 projects | within tier S1 |
| slice | Step 8: 3 files, 2 operations, 3 call sites, 2 projects | within tier S1 |
| slice | Step 9: 5 files, 1 operations, 25 call sites, 3 projects | within tier S2 |
| slice | Step 10: 8 files, 1 operations, 3 projects | within tier S2 |
| slice | Step 11: 2 files, 3 edits | within tier D1 |
| slice | Step 12: 17 files, 1 operations, 130 call sites, 3 projects | within tier S3 |
| slice | Step 13: 2 files, 2 operations, 2 projects | within tier S1 |
| slice | Step 14: 17 files, 2 operations, 1 projects | within tier S2 |
| slice | Step 15: 15 files, 1 operations, 28 call sites, 5 projects | within tier S3 |
| slice | Step 16: 28 files, 2 operations, 102 call sites, 7 projects | within tier S3 |
| slice | Step 17: 4 files, 1 operations, 9 call sites, 4 projects | within tier S3 |
| probe | `ChangeSignature` on the `TestInstanceLauncher` constructor (Step 1) | probe record: Decision 2026-12-20 |
| probe | `RenameSymbol` `ToolScope` (Step 4) | probe record: Decision 2026-12-20 |
| probe | `MoveFile` routes of Steps 5-10, 12, 15-17 | probe record: Decision 2026-12-20 |
| probe | `MoveType`, `MoveMember`, `MoveAllTypesToFiles` (Steps 6, 8, 13, 14) | probe record: Decision 2026-12-20 |

## Execution rules
Run mode: Batched. Eighteen steps over many projects with ratchet and golden runs between slices; an orchestrator
per batch keeps the dispatcher out of the loop.

- **Run 6a before 6b** (Decision, "Order"). Do not dispatch any 6b step until this plan is closed.
- **Overlap with [plan_pwm_p3_workspace_kernel_and_lock_api.md](plan_pwm_p3_workspace_kernel_and_lock_api.md)
  (APPROVED).** Both edit `PersistentWorkspaceManager.cs` (here Step 16 removes a stale `using`), and its Step 3 also
  edits test files that Step 7 rewrites. Its Step 3 must not run while 6a does (check `ListAgents` and `Git status`).
  Whichever runs second re-reads those files; if P3 landed first, rerun `Verify-PlanAnchors.ps1`.
- **Baseline pin.** Plan HEAD is `94b7f5eb6`; the probes ran on `10ec86d57`, and the commits between them change only
  forwarder-retarget code, its tests and docs. The run records the commit it starts from; "0 failures" and every
  count in this plan are judged against that commit. If HEAD moved, rerun `Verify-PlanAnchors.ps1` first.
- One `Build` or `RunTest` at a time; implementers never run tests, the dispatcher does. One commit per step, except
  Steps 6 and 7 (one commit). Two implementing agents at most (shared bin/obj).
- Move tools update call sites; no hand edits of usings except where a step names them. `MoveType` and
  `MoveAllTypesToFiles` are gated: enable with `McpToolsetControl` at the start of Steps 6, 7, 8 and 14. A refused move
  names the cause: read it, do not retry with a shell edit; report `TOOL-GAP:`.
- After every step that moves a `.cs` file: `Build` 0 errors, then `Tests.Ratchets` (whole project; it includes the
  message-text ratchet). Steps 4, 5, 7 and 16 also run the schema and golden runs (`Tests.Server`
  `SchemaBudget|WireGolden|ArchitectureDocFreshness|OperationResultCodeSweep|TestCategory=Ratchet`, `Tests.Harness`
  `ToolSurface|ToolsetSurfaceParity|ToolManifest`, `Tests.ModelEval` `EvalToolSurfaceParity|EvalToolsetParity`).
- **Every new `// TODO:` marker gets one line in `docs/current/INBOX.md`, written by the step that adds it**
  (Steps 7, 9 and 12). A worktree run holds the lines in its tracker until landing.
- Peer sessions share the tree: `Search` a file for `TODO` and check `Git(status)` before editing; Steps 4, 5, 7 and 16
  run when no peer holds a dirty file in the set (move tools refuse on stale reads; follow `peer-coordination`).
- Tier limits (`.claude/implementer-tiers.json`: depth current tier 1, sweep current tier 3):

| Step | Files | Operations or edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 3 | 5 edits | - | 3 | D1 | implementer |
| 2 | 3 | 3 edits | - | 2 | D1 | implementer |
| 3 | 1 | 9 edits | - | 1 | D1 | implementer |
| 4 | 62 | 1 | 251 | 12 | S3 | implementer-sweep |
| 5 | 40 | 1 | 234 | 7 | S3 | implementer-sweep |
| 6 | 2 | 2 | 0 | 1 | S1 | implementer-sweep |
| 7 | 153 | 4 | 505 | 16 | over S3 (2 operations, 14 projects, 500 sites) | implementer-senior |
| 8 | 3 | 2 | 3 | 2 | S1 | implementer-sweep |
| 9 | 5 | 1 | 25 | 3 | S2 | implementer-sweep |
| 10 | 8 | 1 | - | 3 | S2 | implementer-sweep |
| 11 | 2 | 3 edits | - | 2 | D1 | implementer |
| 12 | 17 | 1 | 130 | 3 | S3 | implementer-sweep |
| 13 | 2 | 2 | - | 2 | S1 | implementer-sweep |
| 14 | 17 | 2 | 0 | 1 | S2 | implementer-sweep |
| 15 | 15 | 1 | 28 | 5 | S3 | implementer-sweep |
| 16 | 28 | 2 | 102 | 7 | S3 | implementer-sweep |
| 17 | 4 | 1 | 9 | 4 | S3 | implementer-sweep |
| 18 | docs | test runs | - | - | - | dispatcher |

## Steps

### Step 1 - Remove the consumers of `IKnownToolClassNames`
- Files: `RoslynSentinel.Engines.BuildTest/TestInstanceLauncher.cs`, `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`, `RoslynSentinel.Tests.Server/ToolSurfaceArgsTests.cs`.
- Depends on: none.
- Effect: text-neutral. Nothing reads the interface.
- Change: one `ReplaceSnippet` batch, four edits: delete the `// TODO: IKnownToolClassNames has no reader ...` comment with the `_knownToolClasses` field; delete `, IKnownToolClassNames? knownToolClasses = null` from the constructor; delete `_knownToolClasses = knownToolClasses;`; delete the `services.AddSingleton<IKnownToolClassNames, KnownToolClassNames>();` line (inside the `ClaudeLeanMode` branch). `ChangeSignature` is not usable while the body uses the parameter (probed). The four callers pass at most two arguments. Then `Member(operation: remove)` the test `ModeList_WithClaudeLean_RegistersToolsetControlDependencies`: it only asserted that registration.
- Done when: `Build` 0 errors; `Tests.Server` `FullyQualifiedName~ToolSurfaceArgsTests` passes with one test fewer; `Search` for `IKnownToolClassNames` finds only the interface, its implementation and docs.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: S.
- Done: 0f85758a74e8b8c0627fcaf0bd64621bc4c9e2e0

### Step 2 - Delete the interface and implementation, log the removal
- Files: `RoslynSentinel.Common/IKnownToolClassNames.cs`, `RoslynSentinel.Server.Advanced/KnownToolClassNames.cs` (both `DeleteFile`), `docs/known-common-root-namespace-files.txt`; the dispatcher writes `docs/current/references/reference_removed_code.md`.
- Depends on: Step 1 committed.
- Effect: text-neutral.
- Change: `DeleteFile` both files; remove the line `RoslynSentinel.Common/IKnownToolClassNames.cs` from the baseline. The **dispatcher** finds the last commit hash that still had the code (`Git(operation: log, count: 1)` after committing Step 1, before committing Step 2) and adds the entry `### IKnownToolClassNames and KnownToolClassNames` (format in the file's "How it works": Removed 2026-12-20 or the run date; Was; Did: exposed the claude-lean tool class names to `TestInstanceLauncher`; Why removed: no reader since `includeTools` went; Bring back if: a launcher option selects tool classes by name again; Last commit containing it) in the same commit. The dispatcher also closes the TODO.md "stage G P4" item and regenerates `docs/generated/todo_markers.md` with `scripts/Get-TodoMarkers.ps1`.
- Done when: `Build` 0 errors; `CommonFamilyNamespaceRatchetTests` passes (58 lines).
- Defaults: none.
- Effort: S.
- Done: e0178fe02acec9b41b68e15a0abe18094744be6b

### Step 3 - Remove tool names from the `ToolEnums.cs` comments
- Files: `RoslynSentinel.Common/ToolEnums.cs`.
- Depends on: none.
- Effect: text-neutral (comments only).
- Change: one `ReplaceSnippet` batch of these nine replacements (probed as written; `|` marks a line break in the file):

| Old text | New text |
| --- | --- |
| `/// Operations of the GitRemote tool: branch/remote/ref-management operations split out of the Git tool` \| `/// so the always-loaded Git schema stays small.` | `/// Branch, remote and ref-management operations, kept apart from the everyday git operations` \| `/// so the always-loaded schema stays small.` |
| `How ChangeSignature treats the old signature:` | `What happens to the old signature:` |
| `/// Which block WrapRange wraps a range in.` | `/// Which block a line range is wrapped in.` |
| `// Operations of the Declaration tool (claude-lean, declarations toolset); each delegates to the Service of the matching` \| `// original tool (modifier -> ModifyModifier, accessibility -> ChangeAccessibility, attribute -> ModifyAttribute,` \| `// baseType -> ModifyBaseType).` | `// Operations of a declaration edit: modifier, accessibility, attribute or baseType.` |
| `// Operations of the ParameterEdit tool (claude-lean, declarations toolset): method -> MethodSignature, constructor -> ConstructorParameter.` | `// Which kind of parameter list a parameter edit changes: a method's or a constructor's.` |
| `// The 'action' of the Declaration tool:` | `// The action of a declaration edit:` |
| `// impossible to pass one to ModifyModifier -> use ChangeAccessibility/AccessibilityLevel instead.` | `// impossible to pass one as a modifier; accessibility is set with AccessibilityLevel instead.` |
| `which constructor, using and` \| `/// summary tools share and which has no params actions.` | `which constructor, using-directive and` \| `/// summary edits share and which has no params actions.` |
| `never exposing a destructive git mode through this tool.` | `never exposing a destructive git mode.` |

- Done when: `Build` 0 errors; `Search(mode: text, fileGlob: "RoslynSentinel.Common/ToolEnums.cs", query: "//.*(GitRemote tool|Git tool|How ChangeSignature|WrapRange wraps|Declaration tool|ParameterEdit tool|ModifyModifier|ChangeAccessibility|ModifyAttribute|ModifyBaseType|MethodSignature|ConstructorParameter|claude-lean|constructor, using and|through this tool)")` has no matches.
- Defaults: none.
- Effort: S.
- Done: 2c3d47fc8b2195681d6f4991993f24a3459533dd

### Step 4 - Rename `ToolScope` to `ScopeLevel`
- Files: 62 files, one `RenameSymbol`.
- Depends on: Step 3 (same declaring file).
- Effect: text-neutral on the wire (schema and golden runs passed unchanged in the probe).
- Change: `RenameSymbol(docCommentId: "T:RoslynSentinel.Common.ToolScope", projectName: "RoslynSentinel.Common", newName: "ScopeLevel", dryRun: true)` (expect 62 files), then without `dryRun`. Leave the string literals (synthetic enum source in `BasicRefactoringTests` / `MemberRefactoringTests`) and closed docs; the dispatcher edits the two open docs that name it (`plan_runtest_affected_selection.md`, `proposal_datatag_chaining_contract.md`).
- Done when: `Build` 0 errors; `Search(mode: symbol, query: "ToolScope")` finds no enum; schema/golden runs pass.
- Defaults: a golden diff is a RESCOPE.
- Effort: M.
- Done: 4ad1ef38dbdb24e921bc21536a44eae7bf86d8f4

### Step 5 - Move the four batch-item DTOs to Services.Basic
- Files: `RoslynSentinel.Common/ToolVocabulary/{SnippetEdit,ModifierEdit,AttributeEdit,BaseTypeEdit}.cs` (40 files updated).
- Depends on: none.
- Effect: text-neutral; type names are unchanged.
- Change: `MoveFile(namespaceHandling: update, moves: [...])` with four pairs `{sourcePath: "RoslynSentinel.Common/ToolVocabulary/<Name>.cs", destinationPath: "RoslynSentinel.Services.Basic/BatchItems/<Name>.cs"}`, first with `dryRun: true` (expect 40 files, 234 references). New namespace `RoslynSentinel.Services.Basic.BatchItems`. No project reference is needed. `ToolOption`, `ToolOptionTag`, `SupportsBatching` are not touched.
- Done when: `Build` 0 errors; `Tests.Tools.Basic` `FullyQualifiedName~Declaration|FullyQualifiedName~EditSnippets`, `Tests.Services.Basic` and `Tests.Server` `FullyQualifiedName~SnippetHintReachesResponse` pass; schema/golden runs pass; `Common/ToolVocabulary` is empty.
- Defaults: a refusal naming a stale `using RoslynSentinel.Common.ToolVocabulary;`: remove that line (`UsingDirective`) and repeat; other refusals are `TOOL-GAP:`.
- Effort: M.
- Done: 4b4c5d9de9a9adcd243ea27b35ef215d13aa60df

### Step 6 - Split the envelope out of the result file (commit together with Step 7)
- Files: `RoslynSentinel.Common/SentinelCallToolResult.cs` -> `ResultContract.cs`, new `RoslynSentinel.Common/SentinelCallToolResult.cs`.
- Depends on: none.
- Effect: text-neutral (namespaces unchanged).
- Change: (1) `MoveFile(namespaceHandling: keep)` of `SentinelCallToolResult.cs` to `ResultContract.cs`; (2) `MoveType(filePath: "RoslynSentinel.Common/ResultContract.cs", typeName: "SentinelCallToolResult", destination: ownFile)`.
- Done when: `Build` 0 errors; `GetFileOutline` of the new `SentinelCallToolResult.cs` lists only the envelope record. **The root-namespace ratchet is red here by design**; run no ratchet and do not commit until Step 7.
- Defaults: none.
- Effort: S.
- Done: 99db340741a2106df5bdce509c923afc06a36764

### Step 7 - Move the four delivery types to `Common/Envelope`
- Files: `RoslynSentinel.Common/ResultContract.cs`, the envelope file from Step 6, three new files, about 150 files updated (usings), `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs`, `docs/known-common-root-namespace-files.txt`.
- Depends on: Step 6.
- Effect: text-neutral on the wire.
- Change: (1) `MoveType(filePath: "RoslynSentinel.Common/ResultContract.cs", destination: ownFile)` once each for `LargeResultInfo`, `ServerBuildInfo`, `IErrorItemsEnvelope`. (2) One `MoveFile(namespaceHandling: update, moves: [...])`, dry run first, moving `RoslynSentinel.Common/<Name>.cs` to `RoslynSentinel.Common/Envelope/<Name>.cs` for the three and `SentinelCallToolResult` (expect 152 files, 505 references; namespace `RoslynSentinel.Common.Envelope`). (3) In `OperationResultCodeSweepTests` change the allowlist string ``"RoslynSentinel.Common.SentinelCallToolResult`1.ErrorData"`` to ``"RoslynSentinel.Common.Envelope.SentinelCallToolResult`1.ErrorData"``. (4) In the baseline, replace the line `RoslynSentinel.Common/SentinelCallToolResult.cs` with `RoslynSentinel.Common/ResultContract.cs` (a swap; the count stays 58). (5) Add one `// TODO:` each on `LargeResultInfo`, `ServerBuildInfo` and the envelope record ("moves to Server.Advanced in Phase 6d"), on `IErrorItemsEnvelope` ("moves to Rendering or Server in Phase 6d") and on `FailureCode` ("moves to a Common sub-namespace in the 6d sweep"), with INBOX lines.
- Done when: `Build` 0 errors; `GetFileOutline` of `ResultContract.cs` lists `FailureCode`, `ResultError` and, until Step 8, `ToolOptionsResult`; then `Tests.Ratchets` and the `Tests.Server` golden filter pass (the first ratchet run after Step 6); one commit for Steps 6 and 7.
- Defaults: a refusal naming a user outside the set: fix only a stale `using`, otherwise `TOOL-GAP:`.
- Effort: M.
- Done: 99db340741a2106df5bdce509c923afc06a36764

### Step 8 - Move `ToolOptionsResult` to `Tools.Core`
- Files: `ResultContract.cs`, new `RoslynSentinel.Tools.Core/ToolOptionsResult.cs` (users `QualityTools`, `ScanTools`, `GenerationTools`, `CodeTransformCatalogues`, one test).
- Depends on: Step 7.
- Effect: text-neutral.
- Change: `MoveType(filePath: ResultContract.cs, typeName: "ToolOptionsResult", destination: ownFile)`, then `MoveFile(update)` of `RoslynSentinel.Common/ToolOptionsResult.cs` to `RoslynSentinel.Tools.Core/ToolOptionsResult.cs` (2 files, 3 references). Both in one dispatch; the root-namespace ratchet is green only after the second call.
- Done when: `Build` 0 errors; `Tests.Ratchets`, `Tests.Server` `FullyQualifiedName~ExperimentalMode` pass.
- Defaults: none.
- Effort: S.
- Done: ba5d44188a000deb4d6919cce1470238fed0b591

### Step 9 - Move `ToolTelemetryFlusher` to Server.Advanced
- Files: `RoslynSentinel.Common/Telemetry/ToolTelemetryFlusher.cs`; users `ToolTelemetryFlushService.cs`, `ServiceRegistrationExtensionsBasic.cs`, `Tests.Server/ToolTelemetryFlusherTests.cs`.
- Depends on: none.
- Effect: text-neutral.
- Change: `MoveFile(update, dryRun first)` to `RoslynSentinel.Server.Advanced/Telemetry/ToolTelemetryFlusher.cs` (4 files, 25 references). Add one `// TODO:` on each of `ToolTelemetry`, `ToolTelemetrySnapshot`, `ResponseErrorCode` with its reason from Decision 3, with INBOX lines.
- Done when: `Build` 0 errors; `Tests.Server` `FullyQualifiedName~ToolTelemetry` passes; `Common/Telemetry` holds 3 files.
- Defaults: none.
- Effort: S.
- Done: ad58d4e6d6a1c2794a91163d7e099da11e461518

### Step 10 - Move the four Lifecycle test files to `Tests.Server`
- Files: `RoslynSentinel.Tests/{LaunchBuildMarkerTests,ResponseGatedProcessExitTests}.cs`, `RoslynSentinel.Tests.Common/{IdleRestartPolicyTests,LatestBuildFileAndIdleRestartOptionsTests}.cs` -> `RoslynSentinel.Tests.Server/`.
- Depends on: none.
- Effect: text-neutral; the tests take the `RoslynSentinel.Tests.Server` namespace, so filters by full namespace change.
- Change: two `MoveFile(namespaceHandling: update, dryRun first)` calls, one per source namespace (the tool allows one namespace per call). Not `keep`: `TestNamespaceRatchetTests` requires the project namespace and has no baseline. The `known-long-message-pins.txt` keys are file names and do not change.
- Done when: `Build` 0 errors; `Tests.Server` `FullyQualifiedName~LaunchBuildMarker|FullyQualifiedName~ResponseGatedProcessExit|FullyQualifiedName~IdleRestart|FullyQualifiedName~LatestBuildFile` passes with the same test count as before (record it first); `Tests.Ratchets` passes.
- Defaults: none.
- Effort: S.
- Done: ed7b4f25fc442605eaf25ff61ae1cfd81ad59b9c (57 tests before and after)

### Step 11 - Prepare the Lifecycle move: `Reset()` public and the test grant (owner 6a.2 = B, 6a.4 = B)
- Files: `RoslynSentinel.Common/Configuration/StartupSetting.cs`, `RoslynSentinel.Server.Advanced/RoslynSentinel.Server.Advanced.csproj`.
- Depends on: none.
- Effect: text-neutral; `Reset()` becomes callable outside Common, and `Tests.Server` sees the internals of `Server.Advanced`.
- Change: (1) `ReplaceSnippet` batch: `internal abstract void Reset();` -> `public abstract void Reset();` and `internal override void Reset() => _applied = null;` -> `public override void Reset() => _applied = null;`, with a `<summary>` saying it discards the applied value and is meant for tests and post-configure rollback. (2) `Edit` the csproj, adding before `</Project>`: `<ItemGroup>`, then `<InternalsVisibleTo Include="RoslynSentinel.Tests.Server" />`, then `</ItemGroup>`, each on its own line.
- Done when: `Build` 0 errors.
- Defaults: no member is widened and no other project is granted. The existing comments in `Server.Advanced` that say it "has no InternalsVisibleTo for its tests" become stale; the dispatcher writes one INBOX line for them instead of sweeping.
- Effort: S.
- Done: ed337cc7c59321732263043f7e93444555f256e9

### Step 12 - Move seven Lifecycle files to `Server.Advanced/Lifecycle`
- Files: `IdleRestartOptions.cs`, `IdleRestartPolicy.cs`, `IdleRestartState.cs`, `LatestBuildFile.cs`, `LaunchBuildMarker.cs`, `ProcessExitScheduler.cs`, `ResponseGatedProcessExit.cs`; `docs/known-services-namespace-users.txt`.
- Depends on: Steps 10 and 11.
- Effect: text-neutral. `LaunchBuildMarker.ResetEnvelopeWarningForTests` keeps its name (named in `ProcessStateWriteRatchetTests`).
- Change: (1) `MoveFile(namespaceHandling: update, dryRun first)` of the seven files to `RoslynSentinel.Server.Advanced/Lifecycle/`, **without** `addInternalsVisibleTo`: the grant from Step 11 is enough, and the flag missed test grants in another rehearsal (INBOX.md, 2026-12-20). Expect 17 files, 130 references. (2) Remove the `LaunchBuildMarker.cs` line from `docs/known-services-namespace-users.txt`. (3) Add one `// TODO:` on each of the five staying files with its reason from Decision 2, with INBOX lines.
- Done when: `Build` 0 errors; Step 10's filtered run passes with the same count; `Tests.Ratchets` passes; `Common/Lifecycle` holds 5 files.
- Defaults: if the dry run names an inaccessible member, stop and report the names; do not widen it.
- Effort: M.
- Done: c4eaff605f810da3a7b5335b37a3e6128b202888

### Step 13 - Move the Advanced-only status tests to the Advanced test project
- Files: `RoslynSentinel.Tests.Engines.Basic/ResultStatusTests.cs`, `RoslynSentinel.Tests.Engines.Advanced/AdvancedResultStatusTests.cs`.
- Depends on: none.
- Effect: text-neutral. Basic test projects must not reference Advanced; these tests use Advanced-only result types.
- Change: first, in the three `*_PartialFailure_IsPartialSuccessAndNotAnError` tests of `AsyncifyLoopResult`, `BridgeAsyncMethodsResult` and `UpliftCallersResult`, replace `Assert.That(result.Message, Is.EqualTo("2 of 5 failed"));` with `Assert.That(result.Message, Is.EqualTo(ResultStatusExtensions.FailureCountMessage(3, 2)));` (`ReplaceSnippet` with `withinMember`). The data is 3 succeeded and 2 failed, so a `Message` that passed the counts swapped would read "3 of 5 failed" and still fail the test; the ratchet does not count an `EqualTo` whose argument is not a string literal. This keeps the destination file at its message-text baseline of 4: **do not raise `known-long-message-pins.txt`**. Then `MoveMember(sourceClassName: ResultStatusTests, targetClassName: AdvancedResultStatusTests)` with these 12 (dry run first): `AsyncifyLoopResult_Success_IsSuccessWithNoMessage`, `AsyncifyLoopResult_PartialFailure_IsPartialSuccessAndNotAnError`, `AsyncifyLoopResult_AllFailed_IsAllItemsFailed`, `CommentingResult_FailureCode_DrivesStatusAndCode`, `BatchSummaryAndCommentingResult_ComputedStatusMembers_AreJsonIgnored`, `BridgeAsyncMethodsResult_Success_IsSuccessWithNoMessage`, `BridgeAsyncMethodsResult_PartialFailure_IsPartialSuccessAndNotAnError`, `BridgeAsyncMethodsResult_AllFailed_IsAllItemsFailed`, `UpliftCallersResult_Success_IsSuccessWithNoMessage`, `UpliftCallersResult_PartialFailure_IsPartialSuccessAndNotAnError`, `UpliftCallersResult_AllFailed_IsAllItemsFailed`, `BatchAggregates_ComputedStatusMembers_AreJsonIgnored`.
- Done when: `Build` 0 errors; `AdvancedResultStatusTests` passes with 34 tests, `ResultStatusTests` with 106; `Tests.Ratchets` passes (a decrease warning for `ResultStatusTests.cs` is expected; lower its pin).
- Defaults: none.
- Effort: S.
- Done: 229946568bfa949f6f1aab3a2cd9e68c98bce55d (34 and 106 tests)

### Step 14 - Split `BatchTypes.cs` into one type per file
- Files: `RoslynSentinel.Common/Migration/BatchTypes.cs` and 16 new files beside it.
- Depends on: none.
- Effect: text-neutral (namespace unchanged).
- Change: (1) `MoveAllTypesToFiles(scope: file, target: <absolute path of BatchTypes.cs>)`, dry run first. A repo-relative forward-slash `target` is refused "not found"; pass the absolute path. (2) `MoveFile(namespaceHandling: keep)` of the leftover `BatchTypes.cs`, which now holds only `BatchTargetInput`, to `BatchTargetInput.cs`.
- Done when: `Build` 0 errors; `Common/Migration` holds 19 files and no `BatchTypes.cs`; `Tests.Ratchets` passes.
- Defaults: none.
- Effort: S.
- Done: c5c5e73624e93c63e6715543633d9f89e26a8679

### Step 15 - Move the five shared types to `Common/CallGuards`
- Files: `BatchResultSummary.cs`, `AsyncifyPhaseBreakdown.cs`, `AsyncifyPhaseCount.cs`, `FailureDetail.cs`, `FailureSummary.cs` (about 20 files updated).
- Depends on: Step 14.
- Effect: text-neutral.
- Change: `MoveFile(update, dryRun first)` of the five from `Common/Migration/` to `Common/CallGuards/`, namespace `RoslynSentinel.Common.CallGuards` (15 files, 28 references). `DirectiveKind` stays in `Data`.
- Done when: `Build` 0 errors; `Tests.Battery.Basic` `FullyQualifiedName~Breaker` passes; `Tests.Ratchets` passes.
- Defaults: none.
- Effort: S.
- Done: 20a4caf35106b3e05ed532826186f44c27d79769

### Step 16 - Move the Asyncify-only migration DTOs to `Services.Advanced/Asyncify`
- Files: the whole remaining `RoslynSentinel.Common/Migration` folder (14 files, 12 others updated); two stale usings in `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs` and `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`.
- Depends on: Steps 13 and 15.
- Effect: text-neutral.
- Change: (1) remove `using RoslynSentinel.Common.Migration;` from those two files (`ReplaceSnippet` batch or `UsingDirective`; they compile without it after Step 15). (2) `MoveFile(namespaceHandling: update, moves: [{sourcePath: "RoslynSentinel.Common/Migration", destinationPath: "RoslynSentinel.Services.Advanced/Asyncify"}])`, dry run first (26 files, 102 references). No project reference was needed; leave `addProjectReferences` false (it cannot be limited to test projects).
- Done when: `Build` 0 errors; `Tests.Asyncify` passes; `Tests.Server` `FullyQualifiedName~RefusalRetryCallRendering|FullyQualifiedName~ServiceHintRendering` and the golden filter pass.
- Defaults: a refusal naming a missing reference in a test project: add that `ProjectReference` to that test csproj by hand and repeat; a refusal naming a Basic-flavour project is a design error, report it.
- Effort: M.
- Done: 41854f3b77fe76ac6141aa3c2629774d6dd66eda

### Step 17 - Move `CommentingResult` to `Services.Advanced/Refactoring`
- Files: `RoslynSentinel.Common/Data/CommentingResult.cs`; users `CommentingService`, `CommentingTools`, `AdvancedResultStatusTests`.
- Depends on: Step 13.
- Effect: text-neutral.
- Change: `MoveFile(update, dryRun first)` to `RoslynSentinel.Services.Advanced/Refactoring/CommentingResult.cs` (4 files, 9 references). `ChangedFile`, `DirectiveKind`, `EngineProgress`, `SolutionFolderItem` stay.
- Done when: `Build` 0 errors; `Tests.Engines.Advanced` and `Tests.Tools.Advanced` `FullyQualifiedName~Comment` pass.
- Defaults: none.
- Effort: S.
- Done: 59ac90931b8875cca084eb96d72bb55ffd1e51ec (`Tests.Tools.Advanced` has no `~Comment` test in the current tree; ran `ToolServiceFactoryCoverage` there and the `Tests.Server` rendering and registration tests instead)

### Step 18 - Docs sync and final verification (dispatcher)
- Files: `docs/current/references/reference_architecture_map.md` (the line naming `Common/Lifecycle/ResponseGatedProcessExit.cs`), `reference_common_family_map.md` (rows this plan touches only), `docs/generated/todo_markers.md` and `architecture_*.md` (regenerate if changed), the path in the header comment of `scripts/Get-ToolResultFormatArmTable.ps1`.
- Depends on: Steps 1-17.
- Effect: text-neutral.
- Change: edit the docs; run `scripts/Get-TodoMarkers.ps1`; `Build` once (0 errors, compare warnings with `docs/known-build-warnings.*.txt`); `scripts/build.ps1 -Flavor Solution`; then the filtered runs of Execution rules one at a time. The dispatcher writes the TODO.md items (batch 2 run: left to the main session, not yet written): BuildModel move (owner 6a.3), the 6d sweep of `FailureCode`/`ResultError`, the enum split by home, the `ToolTelemetry`/`ServerBinaryStaleness`/`ServerActivityTracker` extraction, and tells plan 6b that 6a is closed. INBOX line for the `MoveAllTypesToFiles` forward-slash refusal.
- Done when: every Tests row passes; no Basic <-> Advanced reference.
- Defaults: none.
- Effort: S.
- Done: bf6f8ac73c44c8ef073a3817406583ed4880ce39 (fast suite over 16 test projects at that commit: 12999 passed, 78 skipped, 0 failed)

## Tests
This plan adds no tests: every step is a move, a rename or a deletion whose guards already exist. The ratchets are
the tests that decide; moved tests prove behaviour is unchanged by passing with the same counts.

| Name | Layer | Behaviour | Fixture | Asserts | Pass criterion | Justification if heavy |
| --- | --- | --- | --- | --- | --- | --- |
| `CommonFamilyNamespaceRatchetTests` (both) | `Tests.Ratchets` | root files equal the baseline; folder files declare the folder namespace | tree scan | set equality | green after Steps 2, 7 (58 lines), 8, 15; red between 6 and 7 by design | - |
| `LayeringRatchetTests`, `FlavorReferenceRatchetTests` | `Tests.Ratchets` | one-way layering; Basic never references Advanced | project refs | no new edge | green after every commit | - |
| `TestNamespaceRatchetTests`, `TestPlacementRatchetTests` | `Tests.Ratchets` | tests live and are named where their subject lives | tree scan | no offender | green after Steps 10, 13 | - |
| `MessageTextRatchetTests` | `Tests.Ratchets` | no new message-text pins | tree scan | per-file counts | green after Step 13 with no baseline raise | - |
| `ProcessStateWriteRatchetTests`, `EngineToolNameRatchetTests` | `Tests.Ratchets` | process-state writes and tool names | tree scan | allow-lists | green after Step 12 | - |
| `OperationResultCodeSweepTests.PublicTypes_HaveNoSerializedResultErrorMember` | `Tests.Server` | allowlisted envelope member | reflection | empty violations | green after Step 7 (string updated) | - |
| `ArchitectureDocFreshnessTests` | `Tests.Server` | generated architecture docs match | generated docs | text equality | green after Steps 5, 12, 16 | - |
| Schema/golden: `SchemaBudget`, `WireGolden`, `ToolSurface`, `ToolsetSurfaceParity`, `ToolManifest`, `EvalToolSurfaceParity`, `EvalToolsetParity` | `Tests.Server`, `Tests.Harness`, `Tests.ModelEval` | tool surface and wire bytes unchanged | emitted schema, goldens | goldens | unchanged after Steps 4, 5, 7, 16 | - |
| `ToolSurfaceArgsTests` | `Tests.Server` | mode-list arguments | host fixture | existing | one test fewer after Step 1, green | - |
| `IdleRestartPolicyTests`, `LatestBuildFileAndIdleRestartOptionsTests`, `LaunchBuildMarkerTests`, `LaunchBuildMarkerRestartHintTests`, `ResponseGatedProcessExitTests`, `ToolTelemetryFlusherTests` | `Tests.Server` | moved production types behave as before | existing | existing | same counts as before Step 10, green after Steps 9, 10, 12 | - |
| `AdvancedResultStatusTests`, `ResultStatusTests` | `Tests.Engines.Advanced`, `.Basic` | result status mapping | existing | existing | 34 and 106 tests, green after Step 13 | - |
| Area filters: `Tests.Asyncify` (full), `Tests.Tools.Basic` declaration/snippet, `Tests.Services.Basic`, `Tests.Battery.Basic` breakers, `Comment` tests | per project | moved DTO users still work | existing | existing | green after Steps 5, 15, 16, 17 | - |

## Out of scope
- Plan 6b (ToolCallContext split) and 6d (moving the envelope, `LargeResultInfo`, `ServerBuildInfo`,
  `IErrorItemsEnvelope` from `Common/Envelope` to their final homes; the `FailureCode`/`ResultError` namespace sweep; the tool-surface families; the
  enum split by target home; readers of `ToolOption`, `ToolOptionTag`, `SupportsBatching`).
- `BuildModel` (owner 6a.3 = A).
- Line-ending policy (belongs with the Common hub plan).
- `ChildProcess` and `Locking`; `ToolTelemetry`, `ToolTelemetrySnapshot`, `ResponseErrorCode`; the five Lifecycle files
  that stay; `ChangedFile`, `DirectiveKind`, `EngineProgress`, `SolutionFolderItem`.
- Renaming the `AgentLoop` namespace (owner Q5 = B).
- Edits to TODO.md, INBOX.md, the roadmap and other docs except where a step names them.

## Risks and open decisions
Open decisions: none.

Flagged:

- **Peer-session collisions.** Steps 4, 5, 7, 16 rewrite 40-152 files; peers with dirty files in that set make the
  tool refuse. Run when `Git(status)` shows no overlap or ask the owning peer to `COMMIT`.
- **Probe coverage.** Each probe round ran its routes in one worktree without commits between them; `Tests.Tools.Basic`,
  `Tests.Services.Basic`, `Tests.Tools.Advanced` and `Tests.ModelEval` filters were not run there.
- **Edge cases left to later:** a refusal naming a stale `using` is fixed by removing that line; a name collision on
  `ScopeLevel` did not occur; stale mentions of `ToolScope` in closed docs are history.
- **Wire / text / golden changes:** none; schema and golden runs passed unchanged in the probe.

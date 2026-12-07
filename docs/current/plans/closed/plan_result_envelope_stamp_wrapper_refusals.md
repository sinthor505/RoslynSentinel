# Plan: Result envelope steps 2-4 - central workspaceVersion, tool-method wrapper pilot, refusals with a code (roadmap Phase 4.1e)

**Status:** IMPLEMENTED 2026-12-07. 0215609c, e80fa634, 892dbf36, 6879ebe0, f9f8ade5, d8cfbba9, 353a2e42, d132b8f0,
2cca79da, b4c12525. Full suite on b4c12525: 2 failures, neither from this plan (a message-text ratchet failure from
6dc204f3, awaiting the owner, and a file-lock flake that passed alone).

## Problem

Steps 2, 3 and 4 of section 5 (D60) of
[proposal_result_envelope_ownership_and_flat_wire.md](../../proposals/proposal_result_envelope_ownership_and_flat_wire.md).
Steps 0 and 1 are built ([plan_result_envelope_goldens_and_failures_as_success.md](plan_result_envelope_goldens_and_failures_as_success.md)).

- Proposal step 2: `workspaceVersion` is stamped by hand on some paths only; `launchWarning` is consumed when an envelope
  is built, not when it is sent.
- Proposal step 3: services build envelopes themselves. A shared tool-method wrapper is piloted on
  `TypePlacementService`.
- Proposal step 4: three refusals return plain text with no error code.

Goal: one owner for the three transport fields, a proven wrapper that proposal step 7 can repeat, and a code on every
refusal. "It worked": build green, 0 failing tests, and the goldens change only where a step lists it.

Non-goals (step numbers of the proposal): other `isError` rules (5), other transport fields (6), other services (7), the
typed pipeline and `data` slot (8), breaker or loop-latch behaviour.

"Step n" below means a step of this plan; "proposal step n" means section 5 of the proposal.

## Decision

- 2026-12-06, Q1 (owner, A): one plan for proposal steps 2, 3 and 4, with the goal and non-goals above.
- 2026-12-07, Q2 (owner, A): one new call filter, outside the loop latch and argument validation, appends
  `workspaceVersion`, `launchWarning` and `isServerBinaryStale` to the end of every JSON object body without parsing it.
  The three envelope properties are removed. Changes row 2 of section 5 of the proposal. The halt and stale-workspace
  stamps stay as they are.
- 2026-12-07, Q3 and Q15 (investigation): only `Asyncify`, `AsyncifyLoop`, `BulkComment` and `AnalyzerRules` are
  task-eligible (`TaskEnabledToolsHelper.cs:18`). By a source read of SDK tag v2.4.1 (not run), their polled result is the
  output of the full filter chain (`McpTasksBuilderExtensions.cs:192-194, 253-268`), so it carries the stamped fields.
- 2026-12-07, Q16 (owner, A): the wrapper is a static helper, `ToolCall.RunAsync(toolName, logger, () => service call)`;
  the tool class gains a logger.
- 2026-12-07, Q5 (owner lean "Tools.Core, otherwise Services.Core"; taken as Tools.Core): the wrapper goes into a new
  project `RoslynSentinel.Tools.Core`, referencing `Common` and `Services.Core`, referenced by the other `Tools.*`
  projects. Why: only tools can call it, and it is a home for later layering splits (tool-only types such as `ToolParams`
  and the `Produces`/`Consumes` attributes sit in `Common` today; moving them is not in this plan).
- 2026-12-07, Q6 (owner, A): add `Ok`/`Fail`, used by the wrapper; nothing is marked `[Obsolete]`.
- 2026-12-07, Q9 (owner, A; settles item 75 of the proposal): two only-fall ratchets, error-code checks against a string
  literal and production uses of `ToolErrorCode.Exception`; no printed totals.
- 2026-12-07, Q17 (D65 of the proposal): an envelope-reference ratchet counts references to `SentinelCallToolResult` per
  production file in `Services.*` and `Engines.*`, only falling.
- 2026-12-07, Q18 (probe, scratch solution under `<scratch>\plan_design_envelope_steps2_4\probe_q18`): write the new
  `.csproj` and the solution entry as text, `LoadSolution(forceReload: true)`, then `CreateFile` with content;
  `Build(quickBuild)` compiled both projects with 0 errors.
- 2026-12-07, Q19 (investigation): counting rules and baselines of the three ratchets, in Step 10.
- 2026-12-07, Q10 (owner, A): new constant `ToolErrorCode.OrientationRequired` for the orientation-breaker refusal.
- 2026-12-07, Q11 (owner, A): `BreakerFilters.BuildErrorResult` serializes with the relaxed profile
  (`SentinelToolFactory.WireSerializerOptions`); configuration-halt and loop-latch bodies change escaping with it.
  `CallToolFailureHandler` keeps its profile, left as a TODO.
- 2026-12-07, Q12 (owner, A, after examples): the harness failure signature is not changed; refusals group by tool, code
  and file like other coded errors. Eval runs before and after are not strictly comparable on repeated-failure stops, and
  `Get-SlipCounts.ps1` and `Get-ToolResultFormatArmTable.ps1` start counting validation rejections as `InvalidArgument`.
- 2026-12-07, implementer defaults (spelled out in the steps): Q4, Q7, Q8, Q13, Q14, Q20.
- 2026-12-07, design review (checklist items 1-7): pass. 1: no tuples or new DTOs. 2: the three stamped key names have one
  definition in the stamp class (the PowerShell hook reading `isServerBinaryStale` cannot share it). 3: reuses
  `ToolErrorMapper` and `BuildErrorResult`; the `HaltStamp` parse-and-rewrite is rejected for per-call cost. 4: filter in
  `Server.Advanced`, wrapper in `Tools.Core`, `Ok`/`Fail` in `Common` (D26 of the proposal), classes over 1500 lines only
  lose lines. 5: a new transport field is one edit in the filter, a new refusal one call; the hot path adds one string
  copy per response and no parse. 6: refusals carry typed codes. 7: simplest everywhere except `Tools.Core` (owner, Q5).
- 2026-12-07, no eval: section 7 of the proposal asks for one only with the status rules (proposal step 5) and the wire
  swap.
- 2026-12-07, Readiness (plan-design): independent review clean at f9a18ead (second round verdict "ready", its three nits
  fixed). Nothing was built or run in the review.
- 2026-12-07, run start (owner): Batched mode, owner away. Staleness check at 61d1c037: only guidance and docs commits
  since f9a18ead.

## Execution rules

Run mode: Batched - 14 steps over six production projects and their tests. Batches: A = Steps 1-5A, B = Steps 6-10,
C = Steps 11-13.

- Every commit ends with `Build` (0 errors) and the named tests green. For a pair, the lanes run no tests; the dispatcher
  builds and tests once.
- One commit for Steps 2, 4, 5 and 5A together (between them responses lose `workspaceVersion`), and one for Steps 11
  and 12.
- A golden changes only in a step that lists it. Goldens are rewritten with `ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS` through
  `RunTest(environment: ...)`.
- D64 of the proposal: a text check that a step breaks becomes a check on the code or field.
- Baseline: 0 failing tests; the plan builds on `f9a18ead` (after the raw-exception-text and halt-wording fix
  `6dc204f3`). Re-check `Git status` and `ListAgents` before each batch.

| Step | Files | Edits or sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 1 new | new | Server.Advanced | D1 | implementer |
| 2 | 9 | about 29 sites | Services.Basic, Tests.Tools.Basic, Tests.Server | S3 | implementer-sweep |
| 3 | 1 new | new | Tests.Server | - | test-writer |
| 4 | 3 | 4 | Common | D1 | implementer |
| 5 | 3, 32 goldens | 5 | Server.Advanced, Tests.Server | D1 | implementer |
| 5A | 1 new | new | Tests.Server | - | test-writer |
| 6 | 6 non-C#, 1 generated doc | 6 | project files | - | dispatcher |
| 7 | 3 | 4 | Common, Services.Core, Tools.Core | D1 | implementer |
| 8 | 1 new | new | Tests.Tools.Basic | - | test-writer |
| 9 | 2 | 4 | Services.Basic, Tools.Basic | D1 | implementer |
| 10 | 4 new tests, 1, 3 new baselines, 1 generated doc | new + 1 | Tests.Basic, Tests.Harness | - | test-writer |
| 11 | 3 (plus INBOX.md) | 6 | Server.Advanced | D1 | implementer |
| 12 | 4, 8 goldens | 6 | Tests.Server | - | test-writer |
| 13 | docs, 2 comments | 2 | Server.Advanced | - | main session |

## Tests

| Test (class.method) | Behaviour | Fixture | Asserts, pass criterion |
| --- | --- | --- | --- |
| `TransportStampTests.Append_AddsWorkspaceVersionAtTheEnd` (new, Tests.Server) | Q2 | none | parsed last property is `workspaceVersion` with the given value; the earlier text is unchanged |
| `TransportStampTests.Append_AddsStaleAndWarningOnlyWhenSet` (new, cases) | Q2 | none | property present with the value, or absent for null |
| `TransportStampTests.Append_EmptyObject_IsValidJson` (new) | Q2 | none | parses; one property |
| `TransportStampTests.Append_LeavesNonObjectTextUnchanged` (new, cases: plain text, array, empty) | Q2 | none | same string returned |
| `WireGoldenTests.Responses_MatchTheGoldens` (existing) | Q2, Q11: every captured response carries the version | existing | equals the files |
| `ToolTelemetryFilterOrderTests` (existing pins, one new assert) | Q2: the stamp is outside the latch and validation | existing | `TransportStamp` directly before `LoopLatch`; counts 17 and 18 |
| `TransportStampFilterTests.WorkspaceVersion_FollowsTheWorkspace` (new, Tests.Server) | Q2: the filter reads the live version | `WireGoldenRig` with `FakeWorkspaceManager` (an apply raises the version) | the top-level `workspaceVersion` of a read after a write is higher than before it |
| `ToolCallTests.Success_WrapsTheDto` (new, Tests.Tools.Basic) | Q16, Q6 | none | `IsError` false, `SuccessData` is the DTO, `ErrorData` null |
| `ToolCallTests.ToolException_KeepsItsCode` (new) | Q16 | none | `IsError` true, `ErrorData.ErrorCode` is the exception's code |
| `ToolCallTests.UnexpectedException_IsException` (new) | Q16 | none | code `ToolErrorCode.Exception` |
| `ToolCallTests.Cancellation_IsRethrown` (new) | Q7 | none | `OperationCanceledException` thrown |
| `TypePlacementToolsTests` error cases (existing: unknown project for each tool, disallowed kind, empty list) | Q8 | existing | `ErrorCode` `InvalidArgument` or `NotFound`; pass before and after Step 9 |
| `WireGoldenTests` case `A.SuggestTypePlacement` (existing) | Step 9 changes no success wire | existing | unchanged |
| `EnvelopeReferenceRatchetTests`, `LiteralErrorCodeRatchetTests`, `ExceptionCodeUseRatchetTests` (new, Tests.Basic) | D65, Q9 | source files read from disk, like `MessageTextRatchetTests` | no file's count exceeds its baseline |
| `OrientationBreakerFilterTests`, `HaltStampFilterTests`, `ToolCallEchoFilterTests` (changed) | Q10, Q11, Q14 | existing | refusal body has `errorData.errorCode` `OrientationRequired`, `SessionHalted`, `InvalidArgument`; `isError` true |

No new test starts another process.

## Steps

### Step 1 - The stamp function
- Files: `RoslynSentinel.Server.Advanced/TransportStamp.cs` (new)
- Depends on: none
- Effect: text-neutral (no caller)
- Placement: `Server.Advanced`, beside `HaltStamp`; public because the project has no `InternalsVisibleTo` for its tests
  (as `BreakerFilters`)
- Change: `public static class TransportStamp` with `public const string WorkspaceVersionKey = "workspaceVersion"`,
  `ServerBinaryStaleKey = "isServerBinaryStale"`, `LaunchWarningKey = "launchWarning"`, and
  `public static string Append(string text, int? workspaceVersion, bool? isServerBinaryStale, string? launchWarning)`.
  When the text, ignoring surrounding white space, starts with `{` and ends with `}`, insert the non-null values as the
  last properties, in the order `isServerBinaryStale`, `launchWarning`, `workspaceVersion` (the version is always last),
  by string splicing (no JSON parse; the string value is escaped with
  `JsonSerializer.Serialize(value, SentinelToolFactory.WireSerializerOptions)`); an empty object gets no leading comma.
  Otherwise return the text unchanged. Also `public static bool CanStamp(string? text)` with the same shape test.
- Done when: `Build` 0 errors.
- Defaults: no other member; behaviour not listed is a RESCOPE.
- Lane: implementer
- Effort: S
- Done: 0215609c

### Step 2 - Delete the hand stamps
- Files: in `RoslynSentinel.Services.Basic`: `Refactoring/RefactoringStructuralService.cs` (6 sites),
  `FileEdits/WorkspaceFileEditService.cs` (5), `Navigation/WorkspaceReadNavigationService.cs` (5),
  `BuildTest/WorkspaceBuildTestService.cs` (3), `Refactoring/RefactoringExtractionDocsService.cs` (2),
  `Refactoring/RefactoringSignatureService.cs` (2), `Navigation/SymbolNavigationService.cs` (1);
  `RoslynSentinel.Tests.Tools.Basic/BatteryTwentyTests.cs`, `RoslynSentinel.Tests.Server/ToolResultMarshallerPassthroughTests.cs`
- Depends on: none. Pairs with: Step 3
- Effect: behaviour-changing until Step 5 (same commit)
- Change: delete the 24 `WorkspaceVersion = ...` initializers on `SentinelCallToolResult` objects
  (`Search(mode: references)` on the envelope property finds them). `RefactoringExtractionDocsService.cs` about line 150
  also passes a payload `workspaceVersion:` argument, which stays. Delete the version test in `BatteryTwentyTests`
  (about `:628-659`; Step 5A replaces it). Remove the two `WorkspaceVersion` initializers in the passthrough fixtures
  (`:163, 192`).
- Done when: `Build` 0 errors.
- Defaults: only envelope members; payload members of the same name stay. One `ReplaceSnippet` call with `batchEdits`
  per file; several target lines are identical or sit inside long initializers, so each edit carries enough surrounding
  text to be unique.
- Lane: implementer-sweep
- Effort: S
- Done: 892dbf36

### Step 3 - Tests of the stamp function
- Files: `RoslynSentinel.Tests.Server/TransportStampTests.cs` (new)
- Depends on: Step 1. Pairs with: Step 2
- Effect: tests only
- Change: the four `TransportStampTests` rows of the test table.
- Done when: `TransportStampTests` pass.
- Defaults: assert on parsed JSON, except the unchanged-prefix and unchanged-text checks. The dispatcher runs the tests.
- Lane: test-writer
- Effort: S
- Done: e80fa634

### Step 4 - Remove the three envelope properties
- Files: `RoslynSentinel.Common/SentinelCallToolResult.cs`, `RoslynSentinel.Common/Lifecycle/LaunchBuildMarker.cs`,
  `RoslynSentinel.Common/Lifecycle/ServerBinaryStaleness.cs`
- Depends on: Step 2
- Effect: behaviour-changing until Step 5 (same commit)
- Change: delete `WorkspaceVersion`, `IsServerBinaryStale` and `LaunchWarning` from the envelope record; correct the doc
  comments that name them (`LaunchBuildMarker.cs` about `:133`, `ServerBinaryStaleness.cs` about `:443`).
  `TakeEnvelopeWarning` and `EnvelopeFlag` stay public.
- Done when: `Build` 0 errors.
- Defaults: payload copies of `workspaceVersion` stay (proposal step 6).
- Lane: implementer
- Effort: S
- Done: 892dbf36

### Step 5 - Register the stamp filter and regenerate the goldens
- Files: `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`,
  `RoslynSentinel.Tests.Server/ToolTelemetryFilterOrderTests.cs`, `RoslynSentinel.Tests.Server/LoopLatchTests.cs`,
  goldens in `RoslynSentinel.Tests.Server/Resources/Golden/wire/`
- Depends on: Steps 1, 4
- Effect: behaviour-changing: every JSON response carries `workspaceVersion` as its last property
- Change: add `("TransportStamp", AddTransportStampFilter)` in `BuildCallToolFilterRegistrations` between
  `ToolTelemetry` and `LoopLatch` (`NearMissRecord`, when active, stays directly inside telemetry, so outside the stamp);
  update the method's doc comment. The filter calls `next`, then for the first `TextContentBlock`, only if
  `TransportStamp.CanStamp(text)`: `Append` with `IWorkspaceManager.WorkspaceVersion` (from `context.Server.Services`;
  null when not registered), `ServerBinaryStaleness.EnvelopeFlag` and `LaunchBuildMarker.TakeEnvelopeWarning()`. The
  warning is taken only for a stampable body, so it is not consumed and lost. Update the order and count pins
  (`ToolTelemetryFilterOrderTests` 16 to 17 and 17 to 18; `LoopLatchTests.cs` about `:356`), add the assert that
  `TransportStamp` sits directly before `LoopLatch`, and correct the test name and registration comment that call
  `LoopLatch` "fifth".
- Done when: `Build` 0 errors; the `RoslynSentinel.Tests.Server` project and the `Ratchet` category pass. The dispatcher
  checks the golden diff mechanically: after removing every `"workspaceVersion":<n>` property (and its comma) from the
  old and new text, the files are identical, with one allowance in `Big.*`: 21 fewer characters per page can move a page
  boundary, so size fields, `returned`, `nextOffset`, the hint text and the records at a page boundary may differ, as long
  as the old and new record sequences agree as far as both go.
- Defaults: the filter body is wrapped in try/catch with a debug line, as its neighbours are; it never fails a call. About
  32 goldens change; any other kind of difference is a RESCOPE.
- Lane: implementer; the dispatcher regenerates the goldens
- Effort: S
- Done: 892dbf36

### Step 5A - The filter writes the live version
- Files: `RoslynSentinel.Tests.Server/TransportStampFilterTests.cs` (new)
- Depends on: Step 5 (same commit)
- Effect: tests only
- Change: `WorkspaceVersion_FollowsTheWorkspace` on `WireGoldenRig` (`RoslynSentinel.Tests.Server/WireGoldens/`): a
  `ReadFile`, a successful `ReplaceSnippet`, a second `ReadFile`; the second top-level `workspaceVersion` is higher than
  the first.
- Done when: the test and the `Ratchet` category pass.
- Defaults: read the property from parsed JSON; the test supplies its own source files (`SmallFiles` is private to
  `WireGoldenTests`); the fixture follows `WireGoldenTests` where the rig needs process state, including
  `[NonParallelizable]` with its `// writes` comment.
- Lane: test-writer
- Effort: S
- Done: 892dbf36

### Step 6 - The `Tools.Core` project
- Files: `RoslynSentinel.Tools.Core/RoslynSentinel.Tools.Core.csproj` (new), `RoslynSentinel.slnx`,
  `RoslynSentinel.Tools.Basic/RoslynSentinel.Tools.Basic.csproj`,
  `RoslynSentinel.Tools.Advanced/RoslynSentinel.Tools.Advanced.csproj`,
  `RoslynSentinel.Tools.Experimental/RoslynSentinel.Tools.Experimental.csproj`,
  `RoslynSentinel.Server.Advanced/RoslynSentinel.Server.Advanced.csproj`, `docs/generated/architecture_projects.md`
- Depends on: none
- Effect: none
- Change: a class library modelled on `RoslynSentinel.Services.Core.csproj`, with `ProjectReference` to `Common` and
  `Services.Core`; a solution entry like the `Services.Core` one; a reference from each of the three `Tools.*` projects
  and from `Server.Advanced` (CLAUDE.md, Architecture: every new `Tools.*` project);
  `scripts/Generate-ArchitectureMap.ps1`. Then `LoadSolution(forceReload: true)`.
- Done when: `Build` 0 errors; `ArchitectureDocFreshnessTests` pass.
- Defaults: no `InternalsVisibleTo`. If `ILogger` does not resolve in Step 7, add the logging abstractions package
  reference the other projects use.
- Lane: dispatcher (no C# file)
- Effort: S
- Done: 6879ebe0

### Step 7 - Factories, mapper overload and wrapper
- Files: `RoslynSentinel.Common/SentinelCallToolResult.cs`, `RoslynSentinel.Services.Core/ToolErrorMapper.cs`,
  `RoslynSentinel.Tools.Core/ToolCall.cs` (new)
- Depends on: Steps 4, 6
- Effect: text-neutral (no caller)
- Placement: `Ok`/`Fail` attach to the envelope in `Common` (D26 of the proposal); the constant joins `ToolErrorCode`
- Change:
  - On `SentinelCallToolResult<T>` (about `:500`): `public static SentinelCallToolResult<T> Ok(T data)` (`IsError` false,
    `SuccessData`) and `public static SentinelCallToolResult<T> Fail(ResultError error)` (`IsError` true, `ErrorData`).
  - On `ToolErrorCode`: `OrientationRequired = "OrientationRequired"`, doc: browsing calls are required after repeated
    zero-match text searches.
  - `ToolErrorMapper`: add `public static ResultError ToResultError(Exception ex, string context)`; the existing overload
    delegates to it. It is `ToolErrorDetail.ToResultError(ex, context)` plus the exception's `Facts`, as today.
  - `public static class ToolCall` in namespace `RoslynSentinel.Tools.Core` with
    `public static async Task<SentinelCallToolResult<T>> RunAsync<T>(string toolName, ILogger logger, Func<Task<T>> call)`:
    returns `Ok` of the call's result; rethrows `OperationCanceledException`; for any other exception
    `logger.LogError(ex, "{Tool} failed", toolName)` and `Fail(ToolErrorMapper.ToResultError(ex, toolName))`.
- Done when: `Build` 0 errors.
- Defaults: no implicit conversions and no `[Obsolete]` (Q6); one overload of `RunAsync` only. `OrientationRequired`
  gets no `ResultStatus` mapping, so it reads as `Failed`.
- Lane: implementer
- Effort: S
- Done: f9f8ade5

### Step 8 - Tests of the wrapper
- Files: `RoslynSentinel.Tests.Tools.Basic/ToolCallTests.cs` (new)
- Depends on: Step 7
- Effect: tests only
- Change: the four `ToolCallTests` rows. The error paths of both tools are already covered by `TypePlacementToolsTests`
  (about `:39-124`); run that class unchanged here as the before state of Step 9.
- Done when: `ToolCallTests` and `TypePlacementToolsTests` pass.
- Defaults: no message-text asserts.
- Lane: test-writer
- Effort: S
- Done: d8cfbba9

### Step 9 - Convert `TypePlacementService`
- Files: `RoslynSentinel.Services.Basic/Refactoring/TypePlacementService.cs`, `RoslynSentinel.Tools.Basic/TypePlacementTools.cs`
- Depends on: Step 8
- Effect: behaviour-changing only in wording: the two argument errors gain the `"<tool> failed: "` prefix (D63)
- Change: `TypeConsumersAsync` returns `Task<TypeConsumersResult>` and `SuggestTypePlacementAsync` returns
  `Task<SuggestTypePlacementResult>`; the two returned `InvalidArgument` errors become
  `throw new ToolInvalidArgumentException(...)` with the same text; both try/catch blocks, the tool-name constants and the
  unused `_workspaceManager` and `_logger` constructor parameters go. `TypePlacementTools` takes
  `ILogger<TypePlacementTools>`, both methods return `Task<SentinelCallToolResult<T>>` through
  `ToolCall.RunAsync("TypeConsumers" | "SuggestTypePlacement", ...)`.
- Done when: `Build` 0 errors; `TypePlacementToolsTests`, `WireGoldenTests` and `ToolReturnShapeRatchetTests` pass.
- Defaults: DI resolves both classes by type, so no registration edit. A golden change is a RESCOPE. A generated doc that
  lists return types is regenerated. The wrapper logs argument errors at error level too, and the log line no longer
  names the project; both are accepted.
- Lane: implementer
- Effort: S
- Done: 353a2e42

### Step 10 - Three ratchets
- Files: `RoslynSentinel.Tests.Basic/EnvelopeReferenceRatchetTests.cs`, `LiteralErrorCodeRatchetTests.cs`,
  `ExceptionCodeUseRatchetTests.cs`, `SourceCountBaseline.cs` (all new), `RoslynSentinel.Tests.Harness/TestHarnessSettings.cs`,
  `docs/known-envelope-references.txt`, `docs/known-literal-error-codes.txt`, `docs/known-exception-code-uses.txt` (all new),
  `docs/generated/configuration.md`
- Depends on: Step 9
- Effect: tests only
- Change: modelled on `MessageTextRatchetTests` (parse the sources from disk, skip `bin`, `obj` and `Worktree`; baseline
  lines `<File.cs> | <count>`; growth fails, a decrease warns). `SourceCountBaseline` holds the shared read, compare and
  write; one update switch `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES`, declared in `TestHarnessSettings`.
  - Envelope references: identifier tokens named `SentinelCallToolResult` (not trivia) in `RoslynSentinel.Services.*` and
    `RoslynSentinel.Engines.*`. About 600 in 21 files.
  - Literal codes, test projects: `Assert.That(actual, Is.EqualTo(literal))` or `Is.Not.EqualTo(literal)` where `actual`
    ends in `ErrorCode`, `Code`, `FirstErrorCode`, `["errorCode"]`, `GetProperty("errorCode")` or `ErrorCodeOf(...)`
    (after unwrapping `!`, `?.`, `.ToString()`, `.GetValue<string>()`) and the literal matches `^[A-Z][A-Za-z]+$`; plus a
    literal code argument of `ErrorAssert.Is`. About 57 in 26 files. The failure message says to use a `ToolErrorCode`
    constant, adding one if the code has none.
  - `ToolErrorCode.Exception`: member-access expressions outside test projects (not comments or crefs). About 83 in 46
    files.
  - Each ratchet class also has scanner self-tests on synthetic source (a case that counts and a case that does not, as
    `MessageTextRatchetTests.Scan_*`), and asserts that the real scan found files, so a scanner that matches nothing
    cannot pass.
  - Baselines are written by running the three classes with `RunTest(environment:)` setting the update switch to `1`;
    `configuration.md` is regenerated with `scripts/Generate-ArchitectureMap.ps1`.
- Done when: `Build` 0 errors; the three ratchets, `EnvVarDeclarationGuardTests`, `ConfigurationReferenceFreshnessTests`
  and the `Ratchet` category pass.
- Defaults: the ratchets carry the same category as `MessageTextRatchetTests`. The counts above are text estimates; the
  baseline is what the test measures. `MessageTextRatchetTests` is not moved onto `SourceCountBaseline` (leave a TODO).
- Lane: test-writer
- Effort: M
- Done: d132b8f0

### Step 11 - Refusals become envelopes
- Files: `RoslynSentinel.Server.Advanced/BreakerFilters.cs`,
  `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`,
  `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs`, `docs/current/INBOX.md`
- Depends on: Steps 5, 7
- Effect: behaviour-changing: three refusals are JSON error envelopes with a code
- Change:
  - `BuildErrorResult` builds its envelope with `SentinelCallToolResult<object>.Fail(error)` and serializes with
    `SentinelToolFactory.WireSerializerOptions`.
  - Unrecoverable breaker: `return BuildErrorResult(new ResultError(ToolErrorCode.SessionHalted, <the same message
    expression>))`.
  - Orientation breaker (`AddOrientationBreakerFilter`): the same with `ToolErrorCode.OrientationRequired`.
  - Argument validation (`AddArgumentValidationFilter`): `var rejection = BreakerFilters.BuildErrorResult(new
    ResultError(ToolErrorCode.InvalidArgument, validationError));`; `AppendAliasNotes` stays as it is (Q13).
  - Correct the comments at the `LoopLatch` and `HaltStamp` registrations that describe plain-text rejections.
  - `CallToolFailureHandler.cs` about `:91`: `// TODO: serialize with WireSerializerOptions like BuildErrorResult (apostrophes
    are escaped here)`, plus the matching INBOX line.
- Done when: `Build` 0 errors. Committed together with Step 12.
- Defaults: message texts are unchanged; breaker conditions are unchanged.
- Lane: implementer
- Effort: S
- Done: 2cca79da

### Step 12 - Refusal tests and goldens
- Files: `RoslynSentinel.Tests.Server/ToolCallEchoFilterTests.cs` (about `:185-209`),
  `RoslynSentinel.Tests.Server/HaltStampFilterTests.cs` (about `:226, 296`),
  `RoslynSentinel.Tests.Server/ToolArgumentCaseNormalizationTests.cs` (`RejectionMessage`, about `:53`),
  `RoslynSentinel.Tests.Server/OrientationBreakerFilterTests.cs`, 8 goldens:
  `A.ArgValidation.missingFilePath`, `A.ArgValidation.missingMode`, `Halt.SearchRefused`, `Halt.ReplaceSnippetRefused`,
  `Echo.Halt.SearchRefused`, `Orient.refusedSearch`, `Orient.refusedGetMethodSource`, `Config.SearchRefused`
- Depends on: Step 11
- Effect: tests only
- Change: read the message from `errorData.message` and assert `errorData.errorCode` against the `ToolErrorCode`
  constant. In `ToolCallEchoFilterTests` (about `:195-208`, which asserts the keys `{toolCall, message}` and the verbatim
  message) assert instead the code, and that the echoed body without `toolCall` deep-equals the un-echoed body (the
  plain-text wrap path stays covered at about `:286`), and rename that test
  (`ArgumentValidationRejection_IsWrapped_MessageVerbatim_...`, about `:182`) to match. In `OrientationBreakerFilterTests` parse the refusal body of one
  case and assert `OrientationRequired`. Regenerate the goldens.
- Done when: `Build` 0 errors; the `RoslynSentinel.Tests.Server` project and the `Ratchet` category pass; exactly those 8
  goldens change.
- Defaults: `SchemaLeanProfileTests`, `ToolParameterAliasTests` and `TestCategoryToolSchemaTests` are expected to pass;
  if one fails it reads `errorData.message`.
- Lane: test-writer
- Effort: S
- Done: 2cca79da

### Step 13 - Docs and acceptance
- Files: `docs/current/references/reference_tool_response_pipeline.md` (filter order, who stamps the transport fields,
  refusal bodies), `docs/current/references/reference_architecture_map.md` (about `:28`, `Tools.Core`), the proposal
  (section 5: steps 2-4 done, row 2 as built by Q2, `Tools.Core`; item 75 settled); comments about plain-text refusals in
  `RoslynSentinel.Server.Advanced/LoopLatchFilter.cs` (`ReadFailure` doc) and `ToolTelemetryRecorder` (`ExtractErrorCode`
  doc)
- Depends on: Steps 10, 12
- Effect: none
- Change: update the docs and comments, run the full suite, restart the server.
- Done when: the full suite has 0 failures; after the restart `lastLaunch.servedSha` is the committed HEAD and a live
  `ReadFile` response ends with `workspaceVersion`.
- Defaults: no eval.
- Lane: main session
- Effort: S
- Done: b4c12525; server serving e4055edf (includes it), live `ReadFile` ends with `workspaceVersion`.

## Out of scope

The non-goals above. Moving tool-only types from `Common` into `Tools.Core`. Adding `Tools.Core` to the project lists of
`LayeringRatchetTests` and `ErrorPolicyKindRatchetTests`. The failure handler's escaping (TODO in Step 11). The existing
namespace `RoslynSentinel.Tools.Core.CallArgs` declared in `Common/ToolSurface/CallArgs/`, which now shares its prefix
with the new project.

## Risks and open decisions

No open design questions. Deferred to the owner (found in the run, not caused by it):

- `MessageTextRatchetTests.LongMessagePins_NeverExceedTheBaseline` fails on 3 checks in
  `RoslynSentinel.Tests.Basic/ToolErrorDetailTests.cs` (from 6dc204f3). Recommendation: mark that test
  `[Category("MessageTextSubject")]`, since the sanitised message text is what it tests.
- `LiteralErrorCodeRatchetTests` does not unwrap `GetString()` (Step 10's list omits it), so 2 checks go uncounted
  (TODO in the code). Recommendation: add it and refresh that baseline.

- `LaunchWarning` and `isServerBinaryStale` are null in the goldens and the test host; `TransportStampTests` covers their
  placement, and nothing tests the live sources through the filter.
- A page read through `GetLargeResult` now carries the version at the time of the page call; the stored envelope no longer
  holds the version of the original call. Nothing reads it.
- The Tasks path rests on a source read, not a test.

## Grounding (2026-12-06 and 2026-12-07; HEAD 9ab6243f, sizing at 6dc204f3)

- 24 hand stamps in 7 `Services.Basic` files; no production code reads the three envelope members or their serialized
  keys. `.claude/hooks/check-build-staleness.ps1:51, 56` reads `isServerBinaryStale` from the wire; the key is unchanged.
- Bodies built outside the marshaller and `CallToolFailureHandler`: `BreakerFilters.BuildErrorResult`, the three
  plain-text refusals, the offload backstop pointer (`LargeResultOffloadFilter.cs:251`), marshaller mode `off`.
- No existing shared wrapper; `Ok`/`Fail` did not exist. `TypePlacementService`'s callers are only `TypePlacementTools`;
  the existing test reads go through the tool methods.
- Tool classes use `ILogger<T>`; `TestTools` builds both classes through `ActivatorUtilities` with logging registered.
- `Get-UnknownParameterReport.ps1:154` still matches the refusal JSON (unanchored regex, literal apostrophes). Read, not run.

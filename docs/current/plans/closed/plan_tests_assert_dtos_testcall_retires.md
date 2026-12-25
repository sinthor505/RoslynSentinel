# Plan: tests assert on DTOs and `ResultError`, and `TestCall` retires

**Status:** IMPLEMENTED 2026-12-24: abfe71e07, e477c813c, a157b9b27..ed33e7f7d, 2a2342ac1, 8f008a56f..1778e3823, fae1d4aa5..c8a697b43.
All ten baseline projects ended with the expected counts and 0 failures; `TestCall` and the rewrite script are deleted.

**Part of:** [plan_tool_boundary_design.md](../plan_tool_boundary_design.md), Q7 (the assertion rewrite deferred on 2026-12-20).

## Problem
Tests call a service through `TestCall` (`RoslynSentinel.Tests.Support.Basic/TestCall.cs`), which rebuilds the tool
envelope, and then read `.SuccessData` / `.ErrorData`. Measured 2026-12-23: about 2,270 `TestCall.Run` calls in 250 files
(TODO.md count), `.ErrorData` 2,863 matches in 259 files, `.SuccessData` 1,220 in 193 files (text counts).
Background: [plan_tool_tests_to_services](plan_tool_tests_to_services.md).

## Original intent
Confirmed by the owner 2026-12-23.
- **Goal:** success tests read the DTO; failure tests get the `ResultError` from an expected-failure helper and check
  the error code (owner, 2026-12-24, replaces `await Assert.ThrowsAsync<...>`); `TestCall` is deleted. Envelope
  assertions stay only where the envelope is what is tested.
- **Owner ask:** determine the effort of the change and whether anything can make it easier.
- **Non-goals:** changing tool wire output; moving test files
  ([plan_service_tests_into_service_projects](../plan_service_tests_into_service_projects.md) covers that); the
  `SuccessData` to `Data` rename (tool boundary plan 5); new test coverage.
- **Hard requirements:** no test lost; 0 failures; no error assertion weaker than today; bulk done by a tool or script.
- **Aim:** `TestCall` fully gone (a few awkward files may stay with a `// TODO:`).
- **Why:** tests check the service contract, so envelope types can move and later wire changes do not touch thousands
  of test lines (proposed by the session, not corrected by the owner).
- **Success:** no `TestCall` reference, no test lost, 0 failures, every code checked today is still checked.
- **Parent target state:** boundary design: `Services.*` is the main test surface; tool tests check MCP correctness.

## Decision
- 2026-12-23 intake (owner): yes to the goal as stated; envelope assertions stay only where the envelope is what is
  tested. This reopens the 2026-12-20 decision to keep `TestCall` and the assertions (made because the rewrite needs a
  complex one-off tool and risks weaker assertions).
- 2026-12-23 grounding: no service or engine returns the tool envelope; failures are thrown and mapped by
  `ToolErrorMapper.ToResultError` (`Services.Core`), which adds `Facts`, `Trace` and `TargetNotFoundHint`. Payload-borne
  failures (`IOperationResult` with `IsError`) do not throw. No existing tool does the rewrite.
- 2026-12-23 probe (scratch `plan_design_tests_dtos\classify.ps1`, syntax only): 2,265 `TestCall.Run` sites in 248
  files. Mechanical 1,689 (75%): 1,008 success, 681 failure. By hand 576 in 121 files. Failure sites read `ErrorCode`
  494, `Message` 447, `Facts` 116, `StructuredDetail` 50, `Detail` 8.
- 2026-12-24 Q1 (owner): failure tests use a helper that runs the call, maps the exception as a tool would and returns
  the `ResultError`, instead of `Assert.ThrowsAsync<type>`. Why: every current check keeps the same value and a script
  can write it. The owner accepts the change to the stated goal.
- 2026-12-24 Q2 (owner): full rewrite; `TestCall` is deleted.
- 2026-12-24 Q3 (owner, not as recommended): this rewrite runs before
  `plan_service_tests_into_service_projects.md`. Consequence: that approved plan is re-checked against the rewritten
  files (it wraps some calls in `TestCall.Run`).
- 2026-12-24 Q4 (owner): `TestCallTests.cs` is deleted with `TestCall`; the one exception to "no test lost". The new
  helper gets its own tests.
- 2026-12-24 Q6 (investigation, HEAD 5b08a8a79): no `TestCall.Run` site wraps a method that itself returns
  `SentinelCallToolResult<T>` (17 such methods; multi-line regex over the test projects, 0 matches). So every envelope a
  `TestCall` site reads was built by `TestCall`, and all go, Git tool tests included. Envelope tests (about 40 files
  calling those methods, `ToolCallTests`, the wire and marshaller tests) do not use `TestCall` and are not touched.
- 2026-12-24 Q10 (default, revised after the readiness review): a success site's `IsError` assert becomes
  `Assert.That(dto.IsError, Is.False)`; where the compiler says the type has no `IsError` property (CS1061, which also
  covers `object` results and default interface members) it becomes `Assert.That(ServiceError.IsError(dto), Is.False)`.
  It is never deleted: the envelope check also failed on a null payload.
- 2026-12-24 Q11 (default): a test that null-tests the error (`ErrorData?.X`, `ErrorData == null || ...`, `is null`)
  with no `IsError` assert accepts either outcome. The script skips it; by hand it uses `ServiceError.CaptureAsync`.
- 2026-12-24 Q12 (default): envelope members on a hand site map as `Facts` to `dto.Facts` or `error.Facts`; `Code` or
  `ErrorCode` to `dto.Code` (returned payload) or `error.ErrorCode` (thrown); `Message` to `error.Message`; `Hints` to
  `dto.ResponseHints`. `HasMoreData` and `Detached` on a `TestCall` envelope are always false or empty, so those
  asserts are vacuous: delete them. So is `SuccessData, Is.Null` on a thrown failure (the throw proves there is no
  payload). A success site's `IsError` assert follows Q10.
- 2026-12-24 tool route probe: `scripts/rewrite-testcall.ps1 -Project RoslynSentinel.Tests.Services.Basic -ReportDir
  <scratch> -RepoRoot <throwaway worktree at 479ccd86a>` (it restores, starts a private server and writes each file
  with `WriteFile`). Baseline `RunTest(repoPath, scope: project, suite: full)` 1970/1970. Rewrite, 16 minutes: 146 files
  written, 0 rejected; 692 success and 470 failure sites; 8 local wrapper methods converted with 53 callers, 9 left;
  296 sites in 67 files skipped (107 result passed on, 99 not assigned to a local, 43 other envelope member, 16 mixed,
  16 odd `IsError`, 15 either-outcome). After it: compile clean, 1969/1970. The one failure was an either-outcome test
  written `ErrorData == null || ...`; the skip rule now covers that form (checked on snippets, not by a third run). Two
  `UndoChange*` tests first failed with "the workspace is stale" and passed on the rerun.
- 2026-12-24 route probe after the review fixes (same command, throwaway worktree at 78056b922): 146 files written,
  0 rejected; 692 success and 471 failure sites; 295 skipped (107 result passed on, 99 not a local, 43 envelope member,
  17 either-outcome, 16 odd `IsError`, 13 mixed); 165 `IsError` asserts kept on the DTO, 515 through
  `ServiceError.IsError`; 464 asserts removed, none whose subject is under `ErrorData` or `SuccessData`.
  `Tests.Services.Basic` 1970/1970, as the baseline at the same commit.
- 2026-12-24 Q7 (default): message text assertions are kept as they are (not weaker, not tightened).
- 2026-12-24 Q8 (default): casts stay where a method returns `object`; a payload-borne failure asserts on the DTO.
- 2026-12-24 Q9 (default): the script lists every assert it removes in `removed-<project>.csv`. It removes an assert
  only when the whole subject is `IsError`, or a null check of the error or payload itself; no removed row may read a
  member under `ErrorData` or `SuccessData`.
- 2026-12-24 Q13 (design review): the simplest alternative is to keep `TestCall`; Q2 ruled it out, and no small
  production change shrinks the rewrite.
- 2026-12-24 Q14 (default): a test that reads both payload and error of a red Build or RunTest catches the typed
  exception (`BuildFailedException`, `TestRunFailedException`) and reads `ex.Result`.
- 2026-12-24 queue order (from the overnight run coordinator session): runs after Phase 6c,
  `plan_result_root_on_named_dtos`, `plan_operation_success_contract`, `plan_apply_changes_result_outcome` and
  `plan_todo_marker_owner_decisions`; before `plan_service_tests_into_service_projects` (Q3).

- 2026-12-24 Readiness (plan-design): independent review clean at d90e51a84. Round 2 asked for two text edits (Q12,
  the `SuccessData, Is.Null` rule) and a script guard (only an `ErrorData` null check is removed; parse-checked, the
  rehearsal removed no other), all made, with no further round needed.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Tests.Support.Basic/TestCall.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/TestCallTests.cs` | exists |
| path | `RoslynSentinel.Services.Core/ToolErrorMapper.cs` | exists |
| path | `RoslynSentinel.Tools.Core/ToolCall.cs` | exists |
| path | `scripts/rewrite-testcall.ps1` | exists; not git-ignored |
| path | `RoslynSentinel.Tests.Support.Basic/ServiceError.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Tools.Basic/ServiceErrorTests.cs` | absent (new); not git-ignored |
| type | `ResultErrorException` | exists |
| type | `SentinelException` | exists |
| probe | rewrite script through a private server's `WriteFile` | probe record: Decision 2026-12-24 tool route probe |
| slice | Step 2: 2 files, 2 edits | within tier D2 |

## Execution rules
Run mode: Batched - the hand steps are many files and need an orchestrator.

- **Depends on (queue order):** Phase 6c, `plan_result_root_on_named_dtos`, `plan_operation_success_contract`,
  `plan_apply_changes_result_outcome` and `plan_todo_marker_owner_decisions` are landed before Step 1. This plan lands
  before `plan_service_tests_into_service_projects`. Those earlier plans move `Common` files and change payload types,
  so every step names types, resolves `using` directives against the tree it finds, and takes file lists from the
  script's skip list, not from this plan.
- **Writer slot:** the script rewrites test files in 10 projects. No other test edit is in flight while it runs.
- **Test projects** (10): `RoslynSentinel.Tests.Services.Basic`, `.Git`, `.Services.Advanced`, `.Tools.Basic`,
  `RoslynSentinel.Tests`, `RoslynSentinel.Tests.Server`, `.Asyncify`, `.Tools.Basic.BuildRunTest`, `.Tools.Advanced`,
  `.Engines.Advanced`. If `Search(mode: text, query: "TestCall.Run", includeTests)` finds another project, add it.
- **Tests:** one `RunTest` or `Build` at a time, `scope: project`, `suite: full` (several of these projects hold
  `OutOfProcess` fixtures).
- **Script runs** are dispatcher work, in the background (16 minutes for the largest project). It runs `dotnet restore`
  and a private server itself; do not run `Build` or `RunTest` beside it. Reports go under the scratch root.
- **Before a script run** `Git(status)` shows no uncommitted change under that project. After it, commit exactly the
  files in `written-<project>.txt`.
- **If `IOperationResult` no longer exists** when Step 2 runs, `ServiceError.IsError` is `payload is null`; say so in
  the step report. CS0618 warnings for it are expected while it exists.

| Step | Files | Sites (rehearsal or classify) | Lane |
| --- | --- | --- | --- |
| 1 | none | - | dispatcher |
| 2 | 2 | - | implementer |
| 3 | about 146 | about 1,160 | dispatcher (script) |
| 4 | about 100 | about 700 | dispatcher (script) |
| 5 | about 67 | about 300 | implementer-senior, batches |
| 6 | about 60 | about 290 | implementer-senior, batches |
| 7 | 3 deletes, 1 doc | - | implementer |
| 8 | 2 docs | - | dispatcher |

## Tests
`RoslynSentinel.Tests.Tools.Basic`, class `ServiceErrorTests` (new), in process, no fixture, structured asserts only.

| # | Test | Behaviour | Asserts |
| --- | --- | --- | --- |
| 1 | `ExpectAsync_ThrowingCall_ReturnsMappedError` | a thrown exception is mapped as a tool maps it | `ErrorCode` equals the code `ToolErrorMapper.ToResultError` gives for the same exception |
| 2 | `ExpectAsync_ResultErrorException_ReturnsItsError` | a finished error passes through | `Is.SameAs` the exception's error |
| 3 | `ExpectAsync_SucceedingCall_Throws` | an unexpected success fails the test | `InvalidOperationException` |
| 4 | `Expect_SyncThrowingCall_ReturnsMappedError` | synchronous overload | as test 1 |
| 5 | `ExpectAsync_Cancellation_Propagates` | cancellation is not an error result | `OperationCanceledException` |
| 6 | `CaptureAsync_SucceedingCall_ReturnsNull` | either-outcome tests | `Is.Null` |
| 7 | `IsError_NullAndFailingPayload_AreErrors_PlainPayloadIsNot` | the `object` result check | three `Is.True`/`Is.False` |

**Baseline:** Step 1. After the plan each project's total and passed counts equal it, except `Tests.Tools.Basic`, which
is baseline - 3 (`TestCallTests`) + 7.

## Steps

### Step 1 - Baseline
- Files: none.
- Depends on: none.
- Effect: none.
- Change: run `RunTest(scope: project, suite: full)` for each test project and record total, passed, failed, skipped
  and the commit in the tracker.
- Done when: 10 rows recorded.
- Defaults: a test that already fails is recorded and reported; it is not fixed here.
- Lane: dispatcher. Effort: S.

### Step 2 - The `ServiceError` helper and its tests
- Files: `RoslynSentinel.Tests.Support.Basic/ServiceError.cs` (new), `RoslynSentinel.Tests.Tools.Basic/ServiceErrorTests.cs` (new).
- Depends on: 1.
- Effect: text-neutral (no callers yet).
- Change: the helper, with `using` directives resolved against the tree:

```csharp
namespace RoslynSentinel.Tests.Support.Basic;

/// <summary>Reads a service call's failure as a tool would report it.</summary>
public static class ServiceError
{
    /// <summary>Runs a call that must fail and returns its mapped error.</summary>
    public static async Task<ResultError> ExpectAsync<T>(Func<Task<T>> call) =>
        await CaptureAsync(call) ?? throw Succeeded();

    /// <summary>Synchronous form of <see cref="ExpectAsync{T}"/>.</summary>
    public static ResultError Expect<T>(Func<T> call) =>
        ToolCall.Run("test", NullLogger.Instance, call).ErrorData ?? throw Succeeded();

    /// <summary>Runs a call that may succeed or fail: the mapped error, or null on success.</summary>
    public static async Task<ResultError?> CaptureAsync<T>(Func<Task<T>> call) =>
        (await ToolCall.RunAsync("test", NullLogger.Instance, call)).ErrorData;

    /// <summary>True when a returned payload is a failure: nothing returned, or a payload reporting its own error.</summary>
    public static bool IsError(object? payload) => payload is null or IOperationResult { IsError: true };

    private static InvalidOperationException Succeeded() => new("Expected the call to fail, but it succeeded.");
}
```

  and tests 1 to 7 from "Tests".
- Done when: `Build` 0 errors. Dispatcher: `Tests.Tools.Basic`, filter `FullyQualifiedName~ServiceErrorTests`, 7 pass.
- Defaults: unspecified behaviour is a RESCOPE, not an extra.
- Lane: implementer. Effort: S.

### Step 3 - Script rewrite of `Tests.Services.Basic`
- Files: the files the script writes (about 146).
- Depends on: 2.
- Effect: text-neutral (tests only).
- Change: `pwsh scripts/rewrite-testcall.ps1 -Project RoslynSentinel.Tests.Services.Basic -ReportDir <scratch>`; keep
  `skipped-<project>.csv` for Step 5. Commit the files in `written-<project>.txt`.
- Done when: every file in `rejected-<project>.csv` is added to the Step 5 list; no row in `removed-<project>.csv`
  has a `text` matching `^\w*Assert\.\w+\(\s*!?\s*\w+\s*\.\s*(ErrorData|SuccessData)!?\??\.` (the subject, not a
  message); `Build` 0 errors; the project's counts equal Step 1.
- Defaults: a test failing with "Expected the call to fail, but it succeeded" expected a failure that the service
  returns in its payload: call the service directly, assert `ServiceError.IsError(dto)` is true and keep the payload's
  code checks. Only when the test asserts no outcome at all, use `ServiceError.CaptureAsync`. A rejection that repeats
  one diagnostic across many files is a script fix first; a rejected file whose only diagnostics are CS1061 `IsError`
  means `Repair-Marked` in the script needs fixing. Do not hand-edit what the script can redo.
- Lane: dispatcher (script). Effort: M.

### Step 4 - Script rewrite of the other nine projects
- Files: the files the script writes (about 100).
- Depends on: 3.
- Effect: text-neutral (tests only).
- Change: as Step 3, one project at a time, one commit each. Only `Tests.Services.Basic` was rehearsed.
- Done when: for each project, the Step 3 conditions hold; all nine skip lists are kept for Step 6.
- Defaults: as Step 3.
- Lane: dispatcher (script). Effort: M.

### Step 5 - Hand edits in `Tests.Services.Basic`
- Files: every file in the Step 3 skip list and rejected list.
- Depends on: 3.
- Effect: text-neutral (tests only).
- Change: batches of at most 10 files or 60 sites, in file-name order, one commit per batch. By skip reason:
  - `escapes` (result passed on or returned): the receiving helper takes the DTO type, or `ResultError`, instead of the
    envelope. A helper used for both outcomes is split in two.
  - `not-a-local`: success reads `await service.Call(...)`; failure reads `await ServiceError.ExpectAsync(() => ...)`.
  - `envelope-member`: map by Decision Q12.
  - `mixed`, `odd-iserror`: decide the outcome the test expects from its asserts; keep every checked value. On a thrown
    failure delete `Assert.That(result.SuccessData, Is.Null)` (vacuous, Q12).
  - `either-outcome`: `var error = await ServiceError.CaptureAsync(() => ...)` and assert on `error`.
  - `conditional-on-result` (`result?.X`): the envelope was never null; map `X` as above and drop the `?` on the result.
  - `compound-iserror`: split the assert; each other condition stays, the `IsError` part follows Q10 (success) or
    becomes `ExpectAsync` (failure).
  - `unused`, `no-polarity`: call the service directly when the test goes on to check an effect of success; otherwise
    `ServiceError.CaptureAsync` and keep every checked value.
  - `success-block-or-method-group`: `TestCall.Run(service.Method)` becomes `await service.Method()`; a block lambda's
    statements move into the test.
  - `assert-not-a-statement`: rewrite the enclosing expression by hand; the check it made stays (Q10).
  - `other-side-use` (a success test reading the error, or a failure test reading the payload): on success the direct
    call not throwing replaces an error null check; a failure's payload is the returned DTO, or `ex.Result` (Q14).
  - a local wrapper method still returning the envelope: return the DTO, and convert its callers; split it when callers
    expect both outcomes.
  - a test that reads both the payload and the error of a red Build or RunTest:
    `var ex = await Assert.ThrowsAsync<BuildFailedException>(...)` (or `TestRunFailedException`), payload from
    `ex.Result`, code checks on `ServiceError.Expect<object>(() => throw ex).ErrorCode`.
- Done when: `Search` (regex `\bTestCall\b`, `includeTests`) finds nothing in the batch's files; `Build` 0 errors;
  after the last batch the project's counts equal Step 1.
- Defaults: never delete or loosen an assert except where Q12 calls it vacuous; a site that fits no rule is a RESCOPE.
- Lane: implementer-senior. Effort: L.

### Step 6 - Hand edits in the other nine projects
- Files: every file in the Step 4 skip and rejected lists (most in `Tests.Git`, then `Tests.Services.Advanced`).
- Depends on: 4, 5 (Step 5 settles the patterns).
- Effect: text-neutral (tests only).
- Change: as Step 5, batched within one project at a time.
- Done when: `Search` (regex `\bTestCall\b`, `includeTests`) finds only `TestCall.cs` and `TestCallTests.cs`; `Build` 0 errors;
  each project's counts equal Step 1.
- Defaults: as Step 5.
- Lane: implementer-senior. Effort: L.

### Step 7 - Delete `TestCall` and the script
- Files: delete `RoslynSentinel.Tests.Support.Basic/TestCall.cs`, `RoslynSentinel.Tests.Tools.Basic/TestCallTests.cs`,
  `scripts/rewrite-testcall.ps1` (with `DeleteFile`, never a shell delete; if it refuses the `.ps1`, report that);
  `docs/current/references/reference_removed_code.md`.
- Depends on: 6.
- Effect: text-neutral.
- Change: delete the three files and log them.
- Done when: `Search` for `\bTestCall\b` (regex) and for `testcall-rewrite` in test projects finds nothing; `Build` 0 errors;
  `Tests.Tools.Basic` is Step 1 - 3 + 7.
- Defaults: if a file could not be converted, keep `TestCall`, mark the file `// TODO:`, add an INBOX line and report it.
- Lane: implementer. Effort: S.

### Step 8 - Re-check the test move plan
- Files: `docs/current/plans/plan_service_tests_into_service_projects.md`,
  `docs/current/plans/plan_tool_boundary_design.md`, `docs/current/TODO.md`.
- Depends on: 7.
- Effect: none.
- Change: in the first plan, replace each instruction that wraps a call in `TestCall.Run` with the direct call or
  `ServiceError.ExpectAsync`, and drop its "not retiring `TestCall`" non-goal. In the boundary design, state at each
  `TestCall` or `ThrowsAsync` mention that this plan replaced it with `ServiceError`. Close this plan's TODO.md entry.
- Done when: `Grep` for `\bTestCall\b` in the two plans finds only history.
- Defaults: change nothing else in that plan.
- Lane: dispatcher. Effort: S.

## Out of scope
See "Original intent" non-goals.

## Risks and open decisions
No open questions.

Risks:
- Only `Tests.Services.Basic` was rehearsed; another project may hit a rewrite rule that needs a script fix (Step 4).
- The counts above are from before the earlier plans in the queue; they change what the script finds, not the rules.

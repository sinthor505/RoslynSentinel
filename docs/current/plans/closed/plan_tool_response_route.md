# Plan: One server route builds every tool response; tools may return the plain result

**Status:** IMPLEMENTED 2026-12-17. Steps 1-6 in a12831608, 962da28f7, 3f9c45c07, cb0b0f38b, 2eeb20013 (extra slice: plain returns wrapped with the marshaller off), dccdc62a0, be20ff99e; verification run be20ff99 all passed (266 s). The 1,000-call timing sample of Step 6 was skipped (no harness; the spike measured it, no threshold). Wire differences beyond the Decision list: argument-binding failures take the route too; `solutionRoot` is stamped only when a path was shortened.

**Part of:** [plan_tool_boundary_design.md](../plan_tool_boundary_design.md), plan 1 of 4 (response route, tool migration, tests to
services, layout flip); Phase 5.4 of [the roadmap](../plan_roadmap_layering_and_project_splits.md).

## Problem

A tool method catches its own failures (`ToolCall.RunAsync`) and returns `SentinelCallToolResult<T>`. Exceptions that escape the tool
method (SDK argument binding, unknown tool, unwrapped bodies) reach `CallToolFailureHandler` outermost and skip `LargeResultOffload` and
`WirePathRelativize`, so an escaped error body is neither path-shortened nor size-limited (D57 of the envelope proposal asked for one
route; never built). The tool layer also owns the exception-to-error mapping and the hint lift, which the roadmap's Target state puts in
`Server`. Spike evidence (2026-12-17, scratch `plan_design_tool_boundary_design\wt`, branch `spike/tool-boundary`; see the Decision log of
the design plan): a `DelegatingAIFunction` in `SentinelToolFactory.Create` catches, maps and marshals errors through the same marshaller
as results; a tool returning its plain DTO gives byte-identical wire output.

## Original intent

Goal: a thrown error and a returned result travel one route (path shortening, size limit, stamps, hints), and a tool may return its plain
result. Non-goals: converting more than the two pilot tools (plan 2), moving types between projects (Phase 6), the layout flip (plan 4).
Hard requirements: no new envelope key; no output schema; a plain-return tool and an envelope-returning tool coexist with no flag;
`tools/list` unchanged. Parent target state: the roadmap's "How a result travels" (tool calls one service, Server builds the response).
Interim here: `IToolFailureMapper`, `ErrorRouteAIFunction` and `PlainReturn` in `Common` (namespace `RoslynSentinel.Common.Server`, named for
their target home; they move or are deleted when Phase 6 moves `SentinelToolFactory`; roadmap interim table row added in Step 5).
Simplest alternative (checklist 7): convert tools directly and keep `ToolCall` as the route, fixing escaped errors by reordering the failure
stage; rejected (owner Q1: tools must stop knowing the envelope), and the factory wrapper is the enabling change (about 250 lines).

## Decision

Settled in the design plan (owner, 2026-12-16/17): tools return the plain result or throw; the factory wrapper builds every response; no
marker, detection at run time by value; interim `IToolFailureMapper`; test call sites wrap in `TestCall` (plan 2), assertions are rewritten
in plan 3. Defaults chosen by the designer (listed, not asked):
- A value is wrapped unless it is already an envelope (`IErrorItemsEnvelope`), a `CallToolResult`, a `ContentBlock` or an `AIContent`;
  `null` passes through. The declared return type does not matter (83 tools declare `object` or `string` payloads, two of them
  `string`: `ExternalFileDrift` and `PreviewMoveFileToNamespaceFolder`, which today return a string payload inside the envelope). The spike
  excluded declared `object`/`string`; this plan drops that exclusion, so a plain `string` is wrapped as success data (every tool
  response is an envelope). `ToolResultMarshaller.Passthrough` (`Common/ToolResultMarshaller.cs`, ~:605-611) keeps passing strings through
  for values that reach it unwrapped; `Tests.Server/ToolResultMarshallerPassthroughTests.cs` rows that run a `string` fixture through the
  replicated factory change to expect the wrapped envelope (Step 3 Files).
- Error mapping has one definition: a static `ToolFailureMapping.Map(Exception, string toolName, ILogger?)` in `Server.Advanced`, used by
  `ToolFailureMapper` (the interface implementation) and by `CallToolFailureHandler.ToFailureResult` (its `JsonException` and
  log-and-map branches). A `ResultErrorException` maps to its carried `ResultError` unchanged, as `ToolCall.RunAsync` does (:25-28), which
  keeps converted tools wire-neutral; this changes the rare escaped carried error, which no longer gets `ToolErrorDetail.WithAttachedDetail`
  (listed). Other exceptions go through `ToolCall.LogFailure` then `ToolErrorMapper.ToResultError`; a `JsonException` becomes
  `InvalidArgument`. Cancellation is never mapped (rethrown). The wrapper is the innermost catch; `CallToolFailureHandler` stays the
  outermost for what escapes (argument binding, unknown tool, marshaller off).
- The wrapper acts only when `IToolResultMarshaller` and `IToolFailureMapper` both resolve. With `ROSLYNSENTINEL_RESULT_MARSHALLER=off`
  (a debug switch) exceptions keep escaping to `CallToolFailureHandler`; plain values are still wrapped.
- The spike's test-only `ErrorRouteEnabled` switch is not carried over.
- Wire differences, listed: thrown errors gain path shortening and offload; a thrown `NotFound` gains top-level `solutionRoot` (as a
  returned one has); the `Search` label prefix (`ToolCall.ErrorLabel`) is gone for plain-return tools. `ToolCall` itself is unchanged.
- 2026-12-17, Readiness (plan-design): independent review clean at c327e36d3 (three rounds; round-1 blocker on the string passthrough test fixed).
- 2026-12-17, staleness review at e82d4b50f: still valid; global usings are gone, so `ServiceRegistrationExtensionsBasic.cs` and
  `SentinelToolFactory.cs` need `using RoslynSentinel.Common.Server;`, `ComprehensiveToolTests.cs` needs
  `using RoslynSentinel.Tests.Support.Basic;`. A few line anchors drifted by 2-8 lines (`ComprehensiveToolTests` call now :166).

## Execution rules

Run mode: Batched. The factory is the hot path and the plan is short but sequential; one `implementer-senior` does Steps 1-2 and Step 4 in
foreground, `test-writer` does Step 3.
Overlap: no peer session or in-progress plan holds `SentinelToolFactory`, `CallToolFailureHandler` or `ToolCall` (grounded 2026-12-16;
`plan_unknown_parameter_rejection_reduction` edits the `ArgumentValidation` stage, not these files; recheck `ListAgents` at start).
Baseline pin: the 72 wire goldens in `Tests.Server/Resources/Golden/wire` at the commit the run starts from; `WireGoldenTests` must pass
unchanged. Hot path: the spike measured 1,000 in-process calls (`bench.txt`): hit path 2.13 vs 2.25 ms median, miss path +26 KB per call; no
threshold; Step 6 reruns a smaller sample and reports it.
Tests: the dispatcher runs them (implementers run `Build` only). `scripts/Invoke-WorktreeTests.ps1` tests a committed `-Ref`: commit
the step first, then run it with `-Ref <commit> -Projects <test projects of the filter> -Filter <classes> -WithRatchets`.
Build warnings: no unread constructor parameters (CS9113); compare with `docs/known-build-warnings.*.txt`.

| Step | Files | Edits | Call sites | Projects | Lane | Effort |
| --- | --- | --- | --- | --- | --- | --- |
| 1 skeleton | 4 new, 1 changed | 5 | 0 | 2 | implementer-senior | S |
| 2 bodies | 6 | 6 | 0 | 2 | implementer-senior | M |
| 3 tests | 3 + goldens if they change | 3 | 0 | 1 | test-writer | M |
| 4 pilot | 2 tool files, 6 test files (8 files) | 4 members + 52 call lines | 52 | 3 | implementer-senior | S |
| 5 guard, docs | 1 new test, baseline, 3 docs | 5 | 0 | 1 | test-writer + dispatcher | S |
| 6 verify | none | - | - | - | dispatcher | S |

## Steps

### Step 1 - Contract skeleton (text-neutral)
- Files: `RoslynSentinel.Common/IToolFailureMapper.cs` (new), `RoslynSentinel.Common/SentinelToolBoundary.cs` (new),
  `RoslynSentinel.Server.Advanced/ToolFailureMapper.cs` (new), `RoslynSentinel.Server.Advanced/ToolFailureMapping.cs` (new),
  `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs` (registration after `services.AddRendering();`, ~:97).
- Depends on: none
- Effect: text-neutral (new members with no callers).
- Change: one compile-green write per file (`CreateFile`; one `ReplaceSnippet` for the registration), bodies `throw new NotImplementedException(); // TODO: implement (Step 2)`:
  - `public interface IToolFailureMapper { ResultError Map(Exception exception, string toolName); }` (namespace `RoslynSentinel.Common.Server`, a sub-namespace named for its target home; the two types below use it too).
  - `public static class ToolFailureMapping { public static ResultError Map(Exception exception, string toolName, ILogger? logger); }` in `RoslynSentinel.Server.Advanced/ToolFailureMapping.cs` (new; the single mapping definition, a 5th file).
  - `internal sealed class ErrorRouteAIFunction : DelegatingAIFunction` with ctor `(AIFunction inner, string toolName, MethodInfo method, IServiceProvider? services, JsonSerializerOptions serializerOptions)` and `protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)`;
    `internal static class PlainReturn { internal static object? Wrap(object? value); }` (both in `SentinelToolBoundary.cs`).
  - `public sealed class ToolFailureMapper(ILogger<ToolFailureMapper> logger) : IToolFailureMapper`.
  - `services.AddSingleton<IToolFailureMapper, ToolFailureMapper>();`.
- Done when: `Build` 0 errors; the five files contain the skeleton.
- Defaults: signatures above are fixed; a needed change is a RESCOPE.
- Effort: S

### Step 2 - Bodies and factory edit points (behaviour-changing, no tool uses it yet)
- Files: `RoslynSentinel.Common/SentinelToolBoundary.cs`, `RoslynSentinel.Server.Advanced/ToolFailureMapper.cs`,
  `RoslynSentinel.Server.Advanced/ToolFailureMapping.cs`, `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs` (`ToFailureResult`
  :67-113: its `JsonException` and log-and-map branches call `ToolFailureMapping.Map`), `RoslynSentinel.Common/SentinelToolFactory.cs`;
  `IToolFailureMapper.cs` gets a TODO comment only (6 files; implementer-senior has no file limit).
- Depends on: Step 1
- Effect: a tool that returns a plain value is wrapped as success; an exception from any tool method goes through the marshaller (wire differences above). No existing tool changes shape (all return envelopes).
- Change:
  - `PlainReturn.Wrap`: value is `IErrorItemsEnvelope`, `CallToolResult`, `ContentBlock`, `AIContent` or null -> return as is; else `SentinelCallToolResult<object>.Ok(value)` with the hint lift exactly as `ToolCall.Succeed` (`Tools.Core/ToolCall.cs:92-106`): `IHasResponseHints { ResponseHints: { Count: > 0 } hints }` -> `result with { Hints = hints }`.
  - `ToolFailureMapper.Map`: per the Decision defaults.
  - `ErrorRouteAIFunction.InvokeCoreAsync`: call `inner`; rethrow `OperationCanceledException`; on any other exception, when `IToolResultMarshaller` and `IToolFailureMapper` resolve from `services`, build `SentinelCallToolResult<object>.Fail(mapper.Map(ex, toolName))` and return `marshaller.MarshalAsync(toolName, method, envelope, typeof(SentinelCallToolResult<object>), serializerOptions, ct)`; else rethrow.
  - `SentinelToolFactory.Create` (`:114-131`): wrap `function` in `ErrorRouteAIFunction` before `HookedToolNames[...]`. `CreateFunctionOptions` (`:138`): the `MarshalResult` closure applies `PlainReturn.Wrap(result)` first and passes `typeof(SentinelCallToolResult<object>)` when it wrapped. `MarshalResultAsync` (`:191`) is unchanged.
  - Move nothing; leave a `// TODO:` in `IToolFailureMapper.cs` naming Phase 6 (the factory move deletes the interface).
- Done when: `Build` 0 errors; `Search(mode: text, query: "NotImplementedException")` over the plan's files finds nothing; the dispatcher
  runs `WireGoldenTests`, `ResponseSlotTests`, `EditEffectNoteWiringTests`, `NotFoundEvidenceWiringTests` and
  `TargetNotFoundFallbackWireTests` (the 6 `ToFailureResult` callers). Thrown-error goldens (`A.Thrown.GoldenThrow`,
  `Echo.Thrown.GoldenThrow`, `Shape.A.Thrown.GoldenThrow`, `A.Thrown.RenderFactProbe`, `Tests.Server/Resources/Golden/wire`) are expected to
  stay byte-identical (the spike ran them); one that changes is regenerated only when the diff is a listed wire difference, else stop.
- Defaults: if `ToolCall.LogFailure` is not accessible from `Server.Advanced`, it is public static at `ToolCall.cs:119`; use it, do not copy it. Unspecified behaviour is a RESCOPE.
- Effort: M

### Step 3 - Route tests and parity test
- Files: `RoslynSentinel.Tests.Server/ToolResponseRouteTests.cs` (new), `RoslynSentinel.Tests.Server/SentinelToolFactoryParityTests.cs` (probe tools at ~:271-294),
  `RoslynSentinel.Tests.Server/ToolResultMarshallerPassthroughTests.cs` (the `string` fixture `PlainString` rows now expect the wrapped envelope;
  `FixtureCallToolResult` and `FixtureVoid` unchanged; also check the `string` rows of `ReplicaWithNoMarshallerRegistered_IsByteIdenticalToTheSdkDefault` in the same file), `Tests.Server/Resources/Golden/wire/*Thrown*` only if Step 2's check shows a listed difference.
- Depends on: Step 2 (pairs with Step 4: disjoint files; Step 4 does not change what Step 3 pins)
- Effect: tests only.
- Change: see the test table. In `SentinelToolFactoryParityTests` the three probe tools (`ParityStaticProbe.Echo`, `ParityInstanceProbe.Greet`, `ParityTaskProbe.Work`) change to return `SentinelCallToolResult<ParityProbeResult>` so the replica-versus-SDK comparison stays about SDK parity; plain-return behaviour is tested in the new class.
- Done when: `Build` 0 errors; the dispatcher's run of both classes is green.
- Defaults: new fixtures use the in-process rig pattern of `WireGoldenRig` (read its `StartAsync`); no out-of-process work.
- Effort: M

### Step 4 - Pilot: GetMethodSource and GetFileOutline return their DTO
- Files: `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs` (`GetMethodSourceTool` :52, `GetFileOutlineTool` :64), `RoslynSentinel.Tools.Basic/WorkspaceTools.cs` (delegators :334, :355), tests in `Tests.Tools.Basic`: `GetMethodSourceTests.cs` (43 call lines), `SequenceLargeResultPagingTests.cs` (:458, :485), `FileBareNameAutoResolveTests.cs` (:58, :68, :89), `FoldOnReadToolTests.cs` (:138), `FileNotFoundConsumerPathTests.cs` (:153, :162); `Tests.Tools.Advanced`: `ComprehensiveToolTests.cs` (:158). Total 52 call lines in 8 files.
- Depends on: Step 2
- Effect: behaviour-changing for these two tools only: the wire stays byte-identical for results (goldens), thrown errors take the new route.
- Change: `Task<SentinelCallToolResult<MethodSourceResult>>` -> `Task<MethodSourceResult>` and `Task<SentinelCallToolResult<FileOutlineResult>>` -> `Task<FileOutlineResult>`, body `=> _service.<Method>(...)` (drop `ToolCall.RunAsync(label, _logger, () => ...)`), delegators retyped the same; every test call `await x.GetMethodSourceTool(...)` becomes `await TestCall.Run(() => x.GetMethodSourceTool(...))` (`TestCall.Run<T>(Func<Task<T>>)` exists, `Tests.Support.Basic/TestCall.cs`); assertions unchanged.
- Done when: `Build` 0 errors for the solution; dispatcher runs `GetMethodSourceTests`, `SequenceLargeResultPagingTests`, `FileBareNameAutoResolveTests`, `FoldOnReadToolTests`, `FileNotFoundConsumerPathTests`, `ComprehensiveToolTests` green and `WireGoldenTests` unchanged.
- Defaults: a test that asserts the tool-name label in an unexpected-exception message (`TestCall` labels it "test") is reported, not rewritten.
- Effort: S

### Step 5 - Generated guard and docs
- Files: `RoslynSentinel.Tests.Server/ToolEnvelopeReturnRatchetTests.cs` (new, copy of the `ToolReturnShapeRatchetTests` pattern), `docs/known-envelope-returning-tools.txt` (new), `docs/current/references/reference_architecture_map.md`, `docs/current/references/reference_tool_response_pipeline.md`, `docs/current/plans/plan_roadmap_layering_and_project_splits.md` (interim table row).
- Depends on: Step 4
- Effect: text-neutral.
- Change: the test reflects over `[McpServerTool]` methods of `Tools.Basic`, `Tools.Advanced`, `Tools.Experimental`, fails on a new envelope-returning tool and on a stale baseline line; baseline regenerated with `ROSLYNSENTINEL_UPDATE_TOOL_ENVELOPE_BASELINE=1` running `Scan_MatchesBaseline` (never edited by hand). Docs: the architecture map line that says tools return `SentinelCallToolResult<T>` instead of throwing, the pipeline reference's "Path of one call", and a roadmap interim-table row: `IToolFailureMapper` in `Common` -> deleted with the `SentinelToolFactory` move (Phase 6).
- Done when: `Build` 0 errors; the ratchet test passes; the baseline lists every envelope-returning tool except the 2 pilots (generated by the test; no hand count).
- Defaults: baseline format = one `Class.Method` per line, sorted.
- Effort: S

### Step 6 - Verify (dispatcher)
- Files: none
- Depends on: Steps 3-5
- Change: `Build` solution; `Search(mode: text, query: "NotImplementedException")` over the plan's files must find nothing; commit, then `scripts/Invoke-WorktreeTests.ps1 -Ref <commit> -Projects Tests.Server,Tests.Tools.Basic,Tests.Tools.Advanced -Filter` over `ToolResponseRouteTests`, `SentinelToolFactoryParityTests`, `WireGoldenTests`, `McpTasksHarnessTests`, `McpTasksHarnessBulkCommentTests`, `TasksResponseSlotTests`, `ClaudeLeanSchemaBudgetTests`, `ToolReturnShapeRatchetTests`, `ToolEnvelopeReturnRatchetTests`, `ArchitectureDocFreshnessTests`, `CallToolFailureHandler`-using classes (`ResponseSlotTests`, `EditEffectNoteWiringTests`, `NotFoundEvidenceWiringTests`, `TargetNotFoundFallbackWireTests`), plus the Step 4 classes, with `-WithRatchets`; a 1,000-call timing sample of `GetMethodSource` (report median and p95 against the spike's `bench.txt`).
- Done when: 0 failures; the timing is reported (no threshold).
- Outcome classes: green | red (new failure: fix slice) | wire-differs (a golden changed: stop, report which key).
- Effort: S

## Test table

| Test (class.method, new unless noted) | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `ToolResponseRouteTests.Thrown_AbsolutePathInError_IsRelativized` | server | thrown error takes the relativize stage | in-process rig (like `WireGoldenRig`) | body does not contain the solution-root prefix; `errorCode` equals the thrown code | pass |
| `...Thrown_OversizedError_IsOffloaded` | server | thrown error takes offload | same | offloaded pointer fields present, body length below the inline limit | pass |
| `...Thrown_LiveTokenCancel_ReturnsCancelled` | server | cancellation unchanged | same | `errorCode == Cancelled` equal to the escaped-route result | pass |
| `...Thrown_JsonException_ReturnsInvalidArgument` | server | binding-style failure | same | `errorCode == InvalidArgument` | pass |
| `...Thrown_NotFound_CarriesSolutionRoot` | server | listed wire difference | same | top-level `solutionRoot` present | pass |
| `...PlainReturn_WireEqualsEnvelopeTwin` | server | wrapped success equals the envelope twin | twin probe tools | parsed JSON equal | pass |
| `...PlainReturn_HintsLifted` | server | `IHasResponseHints` -> `hints` | probe tool | `hints` equals the payload's | pass |
| `...PlainReturn_Oversized_PagesLikeEnvelope` | server | budget and paging apply | probe tool | same paging fields as twin | pass |
| `...ObjectDeclared_WrapsByValue`, `...EnvelopeAndCallToolResult_PassThrough` | server | run-time rule | probe tools | wrapped vs unchanged | pass |
| `...MarshallerOff_PlainWrapped_ErrorEscapes` | server | mode switch off | rig with no marshaller | success is an envelope; error handled by `CallToolFailureHandler` | pass |
| `...ToolsList_PlainReturnTool_SameSchemaNoOutputSchema` | server | no schema change | probe tool | no `outputSchema`; schema equals the twin's | pass |
| `...Thrown_ResultErrorException_PassesCarriedErrorUnchanged` | server | carried error maps unchanged (keeps converted tools wire-neutral) | probe tool | `errorCode` and error fields equal the carried error | pass |
| `...Thrown_MapperNotRegistered_Rethrows` | server | wrapper acts only with both services | rig without `IToolFailureMapper` | exception reaches `CallToolFailureHandler` result | pass |
| `...PlainReturn_Null_PassesThrough` | server | null unchanged | probe tool | result equals the SDK default | pass |
| `ToolResultMarshallerPassthroughTests` `string` rows (existing, changed) | server | string is now wrapped | existing | envelope with string data | pass |
| `SentinelToolFactoryParityTests` (existing, probes changed) | server | SDK parity | existing | existing `Is.EqualTo(sdk)` | pass |
| `WireGoldenTests`, `McpTasksHarness*`, `TasksResponseSlotTests`, `ClaudeLeanSchemaBudgetTests` (existing) | server | nothing regressed | existing | unchanged | pass |
| `ToolEnvelopeReturnRatchetTests.Scan_MatchesBaseline` | server | no new envelope-returning tool | reflection | baseline equal | pass |

Every row is at the server layer because the behaviour is the MCP route; no row tests an engine edge case. Heavy fixture justification: the
in-process pipe rig is the existing pattern; nothing runs `dotnet` or git. `MarshallerOff_PlainWrapped_ErrorEscapes` sets the static
`ResultMarshallerOptions.Mode`: mark it `[NonParallelizable]` and restore the mode in `TearDown`.

## Out of scope

Converting any other tool (plan 2); moving the envelope, marshaller or factory (Phase 6); deleting `ToolCall` (it still serves tools on the
envelope); the layout flip (plan 4).

## Risks and open decisions

- Hot path: measured on the spike only; Step 6 repeats a sample on the production version.
- `ToolCall.LogFailure` is public static in `Tools.Core`; `Server.Advanced` references `Tools.Core`. If the mapper later needs it elsewhere, extract it (not now).
- A task-enabled tool returning a plain value is untested (P5 covered envelope tools only); plan 2 converts those last, with a task test.
- Checked in review: `ToolResultMarshaller` uses `returnType` only in a log line (~:147-149); the runtime value drives `PagingHintsOf` (:227) and `SuccessDataTypeOf` (:589).

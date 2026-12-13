# Plan: A tool that rewrites envelope-returning service methods into domain returns and throws

**Status:** DRAFT 2026-12-13. plan-design phase 8: steps written, readiness review not run.

**Part of:** [Services.Advanced move](plan_move_advanced_services_into_services_advanced.md), its D6 prerequisite.

## Problem

Converting a service to domain results (move plan D1) means rewriting `return new SentinelCallToolResult<T>{...}` sites, the return type,
catch blocks and forwarding tool methods together. No tool does it (TODO.md TOOL-GAP 2026-12-13). `Tools.Advanced` has 320 sites;
`Services.Basic` and `Tools.Experimental` have the same rewrite ahead.

Grounding (2026-12-13, two `explore-tier2` passes, sonnet, at or after 3af3afca; nothing built):

- `replaceConstruction` emits only a factory call (`ConstructionReplacer.cs:297-399`); the compile gate rejects a half-converted method.
- Sites: 181 success, 59 catch blocks, 53 `new ResultError`, 24 `apply.Error`, 3 `ErrorData = error`.
- `ToolCall.RunAsync<T>(string toolName, ILogger logger, Func<Task<T>> call)` (`Tools.Core/ToolCall.cs`) rethrows
  `OperationCanceledException`, maps other exceptions with `toolName` as context, and needs `T` to equal the envelope's `T`.
- `ExtractClassWithForwarders` forwarders are `=> _field.XTool(args)` (`Engines.Basic/MoveMemberTextEdits.cs:267`).

## Decision

- **2026-12-13 (owner, move plan Q5 = A):** build the tool before the conversion.
- **2026-12-13 (owner, Q6 = A):** a separate on-demand tool, narrow to the envelope, converting one whole method at a time.
  `SemanticFindReplace` is not changed.
- **2026-12-13 (move plan D4):** a pass-through exception carries a finished `ResultError` to the wire unchanged.
- **Implementer defaults** (rarely used internal tool: anything unusual is refused with the reason):
  - Name `UnwrapResultEnvelope`, a method on `CodeTransformTools` (`Tools.Experimental`); engine `ResultUnwrapEngine` in
    `Engines.Advanced`. Off by default, so no claude-lean schema cost and no toolset or class-table edit.
  - The unit is one method: return type, returns, catch blocks and its forwarder change in one compile-gated edit, or it is refused.
  - Refused, not guessed: `.Ok`/`.Fail`, a returned existing envelope, `Task.FromResult` forms, synchronous methods, `Hints`,
    runtime-built or mixed catch labels, a payload typed `object` whose value is an envelope, a caller that is not a pure forwarder, and a
    `return` turned `throw` inside a `try` whose remaining catch would take it.
  - A `return` of a call to another method converted in the same run is kept, and such a caller is allowed (service helper methods).
  - A typed catch is converted to a carried throw, never deleted. A catch-all is deleted and its label becomes the `RunAsync` name; a
    method with none uses the method name without the `Tool` suffix. Deleting a catch-all makes cancellation rethrow instead of returning a
    `Cancelled` envelope and drops that site's log arguments; the tool's response says so.
  - This runs before `plan_shared_tool_execution_pipeline.md` (DRAFT, rewrites the same returns), which is re-grounded afterwards.

### Design review (checklist 1-7, 2026-12-13)

| Item | Result |
| --- | --- |
| 1 named types | pass: `ResultUnwrapPlan`, `ResultUnwrapRefusal`, `ResultUnwrapRefusalReason`, `ResultUnwrapResult` |
| 2 one definition | pass: envelope type and member names are constants in the engine; refusal reasons are an enum |
| 3 reuse | pass: `AppliedChangeSummary`, `ValidateAndApplyService`, `SymbolFinder`, `NameTargetLookup`, `DocumentLookup`; the `OutParamRefactoringEngine` helpers are private and are copied as patterns |
| 4 layering, size | justified: the new exception is in `Common/Errors` because the mapping kernel is there; `CodeTransformTools.cs` is 1,480 lines and gains one thin method |
| 5 blast radius | pass: `ToResultError` behaviour changes only for the new exception type |
| 6 structured | pass |
| 7 simplicity | the simplest version is hand edits (320 sites); no option beyond `methodNames`, `errorPolicy`, `dryRun`, `returnDiff` |

NEW-DTO: `ResultUnwrapRefusal` (Item, Engines.Advanced). Evaluated: `BatchEditFailure` - carries an `ErrorCode`, the same for every
refusal, so a test could only tell reasons apart by message text. `ResultUnwrapResult` (Result, Tools.Experimental): evaluated
`ExtractClassWithForwardersResult` - carries extraction warnings, not refusals. Wire impact: new tool output.

## Execution rules

Run mode: Direct. Few steps with one dependency chain; the main session dispatches and builds.

- `Build` 0 errors before every commit; one commit per step, `Plan: plan_envelope_unwrap_tool` trailer.
- The engine must not name `SentinelCallToolResult` as a C# identifier (no `typeof`/`nameof`): `EnvelopeReferenceRatchetTests` counts it
  in `Engines.*`. Match by metadata name string.
- A `ToolNotFoundException` written by the rewrite would need a missing-target kind (`ErrorPolicyKindRatchetTests`); the rewrite only
  writes the carried exception.

| Step | Files | Lane | Effort |
| --- | --- | --- | --- |
| 1 pass-through exception | 3 | implementer | S |
| 2 its tests | 3 | test-writer | S |
| 3 engine skeleton | 3 | implementer | S |
| 4 engine: returns, signature, forwarder | 1 | implementer-senior | M |
| 5 engine: catches and refusals | 1 | implementer-senior (same dispatch as 4) | M |
| 6 tool method and registration | 4 plus generated | implementer-senior | M |
| 7 engine and tool tests | 2 new | test-writer | M |
| 8 live check | 0 | main session | S |

## Steps

### Step 1 - Pass-through exception
- Files: `RoslynSentinel.Common/Errors/ResultErrorException.cs` (new), `RoslynSentinel.Common/ToolErrorDetail.cs`,
  `RoslynSentinel.Services.Core/ToolErrorMapper.cs`
- Depends on: none
- Effect: text-neutral (no thrower yet)
- Change: `public sealed class ResultErrorException : ToolException` in namespace `RoslynSentinel.Common.Errors`, constructor
  `(ResultError error)`, property `Error`, `ErrorCode => Error.ErrorCode`, base message `Error.Message`. `ToolErrorDetail.ToResultError`
  returns `Error` itself before any prefixing, and `ToErrorMessage` returns `Error.Message`. `ToolErrorMapper.ToResultError` returns early
  so `Facts` and `Trace` are not overwritten (the `with` near `:44`).
- Done when: `Build` 0 errors; `CommonFamilyNamespaceRatchetTests`, `LayeringRatchetTests` pass.
- Defaults: no other exception or mapper change.
- Effort: S

### Step 2 - Tests for the pass-through
- Files: `ToolErrorDetailTests` (`Tests.Engines.Basic`), `ToolErrorMapperFactsTests` (`Tests.Server`), `ToolCallTests`
  (`Tests.Tools.Basic`)
- Depends on: 1
- Effect: text-neutral
- Change: add `CarriedError_ReturnsSameInstance`, `CarriedError_KeepsFactsAndTrace`, `CarriedError_ReachesWireUnchanged`.
- Done when: the three classes pass.
- Defaults: assert on the `ResultError` instance and its fields, never on message text.
- Effort: S
- Pairs with: Step 3

### Step 3 - Engine skeleton
- Files: `RoslynSentinel.Engines.Advanced/ResultUnwrapEngine.cs` (new), `RoslynSentinel.Engines.Advanced/ResultUnwrapPlan.cs` (new),
  `RoslynSentinel.Engines.Advanced/EngineServiceCollectionExtensionsAdvanced.cs`
- Depends on: 1
- Effect: text-neutral
- Change: `record ResultUnwrapRefusal(string Method, ResultUnwrapRefusalReason Reason, int Line)`; enum `ResultUnwrapRefusalReason`
  (`ReturnShapeNotSupported`, `SynchronousMethod`, `CatchNotSupported`, `ThrowInsideRemainingCatch`, `EnvelopeInPayload`,
  `CallerNotForwarder`); `record ResultUnwrapPlan(IReadOnlyDictionary<FilePathWrapper,string> Changes, IReadOnlyList<string> Converted,
  IReadOnlyList<ResultUnwrapRefusal> Refused)`; `ResultUnwrapEngine.PlanAsync(FilePathWrapper filePath, string className,
  IReadOnlyList<string>? methodNames, CancellationToken cancellationToken = default)` returning `Task<ResultUnwrapPlan>`, body
  `throw new NotImplementedException(); // TODO: implement (Step 4)`; `AddSingleton<ResultUnwrapEngine>()` beside
  `OutParamRefactoringEngine` (`:51`). `methodNames` null means every method that returns the envelope.
- Done when: `Build` 0 errors.
- Defaults: constructor dependencies copy `OutParamRefactoringEngine`'s.
- Effort: S

### Step 4 - Engine: returns, signature, forwarder
- Files: `ResultUnwrapEngine.cs`
- Depends on: 3
- Effect: text-neutral (no caller yet)
- Change: for each selected method: return type `Task<SentinelCallToolResult<T>>` -> `Task<T>` (`WithReturnType`, pattern
  `OutParamRefactoringEngine.cs:292-300`); own returns only (skip lambdas and local functions), including target-typed `new()`:
  `IsError = false, SuccessData = x` -> `return x;`; `ErrorData = new ResultError(...)` or an error expression ->
  `throw new ResultErrorException(<expression>);`. Find callers with `SymbolFinder.FindReferencesAsync` (skip `cref`/`nameof`); rewrite
  `=> _field.XTool(args)` to `=> ToolCall.RunAsync("<label>", _logger, () => _field.XTool(args))` and add
  `using RoslynSentinel.Tools.Core;`. Line endings via `ResolveEolAsync`; picks via `ExactlyOne`.
- Done when: `Build` 0 errors; `EnvelopeReferenceRatchetTests` passes.
- Defaults: any other return shape refuses the method with `ReturnShapeNotSupported`.
- Effort: M

### Step 5 - Engine: catches and refusals
- Files: `ResultUnwrapEngine.cs`
- Depends on: 4
- Effect: text-neutral
- Change: apply the catch and refusal rules of the Decision entry, each mapped to its `ResultUnwrapRefusalReason`. Examples to read:
  `AdvancedRefactoringTools.cs:92-123`, `AsyncifyTools.cs:155`, `IntelligenceTools.cs:286-290`, `ScanTools.cs:74-94`, `:697`, `:845`.
- Done when: `Build` 0 errors; no `NotImplementedException` in the two new files.
- Defaults: a shape not named is refused.
- Effort: M

### Step 6 - Tool method and registration
- Files: `RoslynSentinel.Tools.Experimental/CodeTransformTools.cs`, a result DTO file beside it (new),
  `RoslynSentinel.Common/ErrorPolicy/ErrorPolicyIntentTable.cs`, `scripts/roslynsentinel-movedriver.ps1`, generated docs and goldens
- Depends on: 5
- Effect: behaviour-changing: a new tool, off by default.
- Change: inject `ResultUnwrapEngine`; `[McpServerTool(Name = "UnwrapResultEnvelope")]` with `filePath`, `className`, `methodNames?`,
  `errorPolicy` (same values and default as `ExtractClassWithForwarders`, `CoreRefactoringTools.cs:57`), `dryRun`, `returnDiff`; apply all
  files in one `ValidateAndApplyAsync` call; return `ResultUnwrapResult { AppliedChangeSummary Applied; IReadOnlyList<ResultUnwrapRefusal>
  Refused }`. Add the `ErrorPolicyIntentTable` row copied from the neighbouring `CodeTransformTools` rows. Add
  `UnwrapResultEnvelope = @{ DryRun = $true; Required = 'filePath', 'className' }` to `$script:MoveTools`. The dispatcher runs
  `scripts/Generate-ArchitectureMap.ps1` and regenerates `ToolSurfaceGolden` with `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1` (that run
  fails by design).
- Done when: `Build` 0 errors; `ErrorPolicyIntentTableTests`, `ArchitectureDocFreshnessTests`, `ToolSurfaceParityTests`,
  `ToolsetSurfaceParityTests`, `ToolReturnShapeRatchetTests` pass.
- Defaults: no `ToolsetCatalog` entry (it changes a claude-lean description).
- Effort: M

### Step 7 - Engine and tool tests
- Files: `RoslynSentinel.Tests.Engines.Advanced/ResultUnwrapEngineTests.cs` (new),
  `RoslynSentinel.Tests.Server/CodeTransformUnwrapTests.cs` (new)
- Depends on: 6
- Effect: text-neutral
- Change: fixtures copy `NewFeaturesTests.cs:20-50` (engine) and `CodeTransformMethodToPropertyTests.cs:40-100` (tool); the test sources
  declare stub envelope, `ResultError`, exception and `ToolCall` types.

| Test | Behaviour | Asserts |
| --- | --- | --- |
| `ResultUnwrapEngineTests.SuccessReturn_BecomesValueReturn` | success shape | converted source compiles; return type `Task<T>` |
| `.NewResultError_BecomesCarriedThrow` | literal error | throw of the carried exception |
| `.ApplyError_BecomesCarriedThrow` | passed-through error | same |
| `.CatchAll_IsDeletedAndLabelUsedByForwarder` | catch rule | no catch; forwarder label argument |
| `.TypedCatch_BecomesCarriedThrow` | catch rule | catch kept |
| `.UnsupportedMethod_IsRefused` (one case per reason) | refusals | `Reason`; method text unchanged |
| `CodeTransformUnwrapTests.Apply_ConvertsAndReportsRefusals` | tool | `Converted`/`Refused`; files changed |
| `CodeTransformUnwrapTests.DryRun_WritesNothing` | tool | status `dry_run_ok`; text unchanged |

- Done when: both classes pass.
- Defaults: no out-of-process test.
- Effort: M

### Step 8 - Live check
- Files: none
- Depends on: 6 committed, 7
- Effect: none
- Change: in a throwaway worktree, with a runner from `scripts/New-MoveScript.ps1`: `ExtractClassWithForwarders` on `CommentingTools`, then
  `UnwrapResultEnvelope` on the new service, then `Build`.
- Done when: one outcome is recorded: converted and builds; refused with its reason; or compile-rejected (a tool defect, fixed before this
  plan closes).
- Defaults: the worktree is removed afterwards.
- Effort: S

## Out of scope

- `SemanticFindReplace`, generic construction rewrites, `Services.Basic` and `Tools.Experimental` conversions.

## Risks and open decisions

- Test sources may need more stub types than listed (not verified how much the in-memory fixtures reference).
- Not verified: `MessageTextRatchetTests` and `ToolHintRatchetTests` rules for the new refusal texts.

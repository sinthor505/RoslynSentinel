# Reference: how a tool's return value becomes the response (result marshaller and call-tool filters)

**Status:** CURRENT 2026-12-13. One composed call-tool filter, the emit stage and typed reads added 2026-12-13 (envelope step 8, plan 2). Response slot and error-side `hints` added 2026-12-13 (envelope step 8, plan 1). Wire shape, `otherData`, not-found notes and bare offload pointers updated 2026-12-08 (envelope step 6, plan 2). Paging and count fields updated 2026-12-08 (envelope step 6, plan 1; the unfiltered full-suite run of that plan is pending). Transport stamp and refusal bodies updated 2026-12-07; budget, offload filter and hints sections updated for plan_inline_budget_classes; verified against source on this date; cites symbols, not line numbers (lines drift).

## Purpose

Read this before changing tool response shape, size or paging, `GetLargeResult`, a stamp on the response, or a
call-tool filter. Two mechanisms touch a response, and picking the wrong one is the usual mistake:

- **The result marshaller** (`Server.Advanced/Delivery/ToolResultMarshaller.cs`) runs once per call with the typed result, inside the
  SDK's tool invocation. It owns serialization, the size budget, offload and paging.
- **The call-tool stages** (`Server.Advanced/Response/`, ordered in `Server.Advanced/ServiceRegistrationExtensionsBasic.cs`
  and composed into one SDK call-tool filter) wrap the invocation and see the request and the serialized text; a few also
  read the typed envelope. They own validation, refusals, exception mapping, stamps and telemetry.

Tools and engines return DTOs. They do not measure, store or page a result, with one exception: tools that read
existing files from disk page their own content through `ContentBudget` (see "Disk-reading tools" below).

A tool method returns its plain result (`Task<T>`) and lets errors throw; `SentinelToolFactory`'s `ErrorRouteAIFunction` and
`PlainReturn` build the envelope (plan_tool_migration, 2026-12-18). Only the methods listed in
`docs/known-envelope-returning-tools.txt` still return `SentinelCallToolResult<T>` (the four `CodeTransformTools`, `EditSnippetsTools`,
`QualityTools.DescribeAdvancedToolOptionsTool`, `GetLargeResultTool`, the server-control tools); the
`ToolEnvelopeReturnRatchetTests` baseline may only shrink. A test reads the returned DTO directly; one that expects a failure wraps the call in
`ServiceError.ExpectAsync(() => ...)`, which returns the mapped `ResultError`, or in `Assert.ThrowsAsync` when the exception type matters.

## Disk-reading tools

`ReadFile` (whole file, line range, `memberName`), `Member(operation: view)` and `GetMethodSource` cut their own source
at a whole line (`Common/Paging/ContentBudget.cs`) and say where to continue. Nothing is stored: no `largeResult`, no
`resultId`; the caller continues with `ReadFile(startLine)`.

| Read | Continuation field |
| --- | --- |
| `ReadFile` whole file or range | `successData.nextStartLine` (pass `endLine` again for a range) |
| Member views | `successData.nextStartLine` |
| `GetMethodSource` | `successData.readScope.continuationOffset` |

When the first line of a read does not fit the budget, the read returns that line alone, sets
`successData.notice: "LineExceedsBudget"` with an `otherData` hint, and continues from the next line. The tool does not
cut inside the line: over the threshold the marshaller stores and pages it (the continuation field is left alone). With
no solution loaded there is no store, so `largeResult` has no `resultId` and the rest of that line is not retrievable.
The startup switch
`--disable-readfile-paging` / `ROSLYNSENTINEL_DISABLE_READFILE_PAGING` (`ReadFilePagingOptions`, off by default) makes
whole-file, range and no-solution `ReadFile` reads return everything, so the marshaller stores and pages an over-budget
one; member views and `GetMethodSource` ignore it.

## How it works

### Wire shape and `otherData`

- Success: `{"isError":false,"successData":{...,"otherData":[{"source","message","severity"}]},"hints":[...]}`.
- Failure: `{"isError":true,"errorData":{"errorCode","message",...,"otherData":[...]},"hints":[...]}`.
- A failure that carries a typed result (`SentinelException.CarriedResult`: a red Build or RunTest) sends that result as
  `successData` beside `errorData`. It is paged like any payload.
- The envelope has no `statusMessage`, `warningDetails` or `findings` key. Free-text notes are `OtherDataItem`s on the
  payload (`successData.otherData`) or the error (`errorData.otherData`), omitted when empty. `findings` inside a payload
  is that tool's own domain data.
- `otherData` is cuttable by `ResultPager` but is never chosen as the paged sequence and is not counted in `itemCount`.
- No new envelope key without an explicit owner decision (a key in the layering roadmap's "Target state" counts as decided); content with no clear home goes on the payload as `otherData`.
  `EnvelopeKeyRegistryTests` (`Tests.Server`) pins the envelope and stamp keys.

### Path of one call

```
request
  -> one call-tool filter: its stages, outermost first (list below); the loop latch, the argument validator or a
     breaker may refuse here
  -> SDK AIFunctionMcpServerTool -> the tool method returns a DTO, or throws
  -> factory wrapper (`ErrorRouteAIFunction`, innermost catch): a thrown error (not cancellation) is mapped by
     `IToolFailureMapper` and marshalled through the same marshaller; a returned value is wrapped by `PlainReturn`
     by its run-time value, not its declared type (an envelope, `CallToolResult`, `ContentBlock` or `AIContent` passes
     unchanged; null passes through); with `ROSLYNSENTINEL_RESULT_MARSHALLER=off` a plain value is still wrapped, and
     an exception escapes to `CallToolFailureHandler`
  -> MarshalResult hook: SentinelToolFactory.MarshalResultAsync -> ToolResultMarshaller.MarshalAsync
  -> a string, which the SDK emits verbatim as the text content
  -> stages unwind, innermost first: OrientationBreaker, WirePathRelativize, LargeResultOffload (backstop), Drift,
     WorkspaceNotLoaded (exception catch-all), ErrorPolicy (optional), ToolError, ArgumentValidation (alias notes),
     LoopLatch, WorkspaceStaleStamp, HaltStamp, TransportStamp (these three only record), NearMissRecord (optional),
     ToolTelemetry, ResponseEmit (writes what was recorded), ToolCallTranscript (logs only), ToolCallEcho
response
```

### The seam (`Server.Advanced/ToolSurface/SentinelToolFactory.cs`)

`McpToolSchemaPatcher.CreateSentinelTool` builds each tool through `SentinelToolFactory.Create` unless the mode is
`off`. The SDK does not expose `MarshalResult` on `McpServerToolCreateOptions`, so the factory creates the `AIFunction`
itself and replicates the SDK's private builders (member list and SDK line numbers in the class remarks). The tool is
still the SDK's own `AIFunctionMcpServerTool`. The hook gets the awaited value of a `Task<T>` method and the declared
`T`; for `Task<object>` the runtime type must come from the value. `SentinelToolFactory.IsHooked` says whether a tool
name was built this way.

`ROSLYNSENTINEL_RESULT_MARSHALLER` (`Server.Advanced/Delivery/ResultMarshallerOptions.cs`; environment variable only):

| Value | Effect |
| --- | --- |
| `on`, unset, or unrecognized | Factory plus marshaller; the marshaller owns the wire result |
| `passthrough` | Factory plus marshaller; text is byte-identical to the SDK's, nothing is cut |
| `off` | SDK's own tool creation; no `IToolResultMarshaller` registered |

### Marshaller decisions (`ToolResultMarshaller.MarshalAsync`, `FitAndStoreAsync`)

Budget (plan_inline_budget_classes): the budget covers the response body only, in chars of the marshaller's text.
Echo and stamps are added on top by outer stages and never counted, so a model sees the same body size with them on
or off. `LargeResultHelper` resolves it:

- Class: `ClassFor(method, errorOnly)` returns `InlineBudgetClass.Whole` for an error-only failure (`isError` true and no
  success data: `IErrorItemsEnvelope.HasSuccessData` in the marshaller, `IsErrorOnlyBody` on text in the filter) or for a
  method tagged `[InlineBudget(InlineBudgetClass.Whole)]` (today only `McpServerStatus`); otherwise `Default`. A Build or
  RunTest failure carries `successData` and stays `Default`, so its error list still pages.
- Budget: `BudgetChars(Default)` = `DefaultBudgetChars` = `InlineBudgetOptions.BudgetChars` (setting
  `--inline-budget-chars` / `ROSLYNSENTINEL_INLINE_BUDGET_CHARS`, default `StockBudgetChars` 15360, minimum 8192; a lower
  value is rejected, not clamped). `BudgetChars(Whole)` = max(`WholeFloorChars` 32768, 2 x default).
- Offload threshold: `OffloadThresholdChars(c)` = budget x `ToleranceFactor` (1.25): 19,200 and 40,960 at the stock
  default. A body within the threshold goes out whole; a body over it is cut to fill its class budget (not the threshold).
- Per-call slot: the marshaller writes the resolved threshold to `InlineBudgetSignal` (also in mode `passthrough`); the
  `LargeResultOffload` stage reads it after `next`.

In order:

0. Before this method, `RenderingResultMarshaller` (`RoslynSentinel.Rendering`, the registered `IToolResultMarshaller`) renders the
   envelope's `Facts`: `NextCall` entries into the envelope's `hints`, on success and error alike; `errorData.message`
   keeps only the error text. A thrown error takes the same path in `CallToolFailureHandler.ToFailureResult`.
1. `WithNotFoundNotes` adds any `NotFoundEvidence` items to a not-found error's `errorData.otherData`, through
   `IErrorItemsEnvelope.WithAddedErrorItems` (the `WorkspaceNotLoaded` stage below covers the thrown form).
2. `Passthrough`: `null`, `string`, `ContentBlock`, `AIContent`, `CallToolResult` and enumerables of the content types
   are returned unchanged and never cut. Anything else is serialized once with the tool's wire options, by default
   `SentinelToolFactory.WireSerializerOptions` (camelCase, nulls omitted), not `SharedJsonOptions`. The serialization
   goes through `EnvelopeWire.Serialize` (`Server.Advanced/Delivery/EnvelopeWire.cs`), as do the failure and refusal bodies
   (`ToFailureResult`, `BreakerFilters.BuildErrorResult`); it keeps the typed envelope on `ToolCallContext.Response`
   (last write wins; see "Response slot and typed reads" below).
3. Mode not `on`, or text within the class threshold: return the text.
4. Page already built by `GetLargeResult` (`Paging.AlreadyPaged`) and still over the `Default` threshold: one unit is larger than a page,
   so it goes out unchanged, logged, with `OversizeUnitSignal` raised. Never a second cut or a new `resultId`.
5. JSON root is not an object: return the full text (the offload filter handles it).
6. `SequencePager.ResolveSequence` finds the sequence, first match wins: the `[ResultRecords]` list if non-empty; a bare
   array or string `successData`; otherwise the larger of the longest string directly under `successData` (lines) and all
   non-empty arrays directly under it (records). A chosen list with a row too large to fit the page is replaced by the
   nested arrays of its rows (`<list>[i].<property>`, one level, order `Linear`; not done when what stays outside them is
   itself over budget). If a sequence is found, the response is the page at offset 0, and `largeResult` carries `returned`
   and `nextOffset`. `SequenceMessages.StripToolPaging` removes any envelope `hasMoreData` and `nextOffset` (data,
   `otherData` and hints are untouched), then the marshaller sets `hasMoreData: true`.
7. No sequence, or the parts outside it are over budget alone: `ResultPager.Fit` cuts arrays and strings at any depth and
   `largeResult.omitted[]` lists each cut (`path`, `returned`, `total`, `unit`, `inferred`). Nothing cuttable: full text.
   A cut response that is still over the threshold with its `largeResult` block (some part no cut can reach) is dropped
   and the full text is returned, so the offload filter stores the whole result and not an emptied copy.
8. Store failure: the cut result goes out with the reason in `largeResult.message` and no `resultId`.
9. Any exception: the original object is returned for the SDK to serialize, logged at error level, nothing tool-visible.

`largeResult` (`LargeResultInfo`, `resultType: "Envelope"`) is written as the first key of the response. A stored
result is addressed by `resultId` only: the pointer carries no file path and `GetLargeResult` takes none.

### Paging back (`GetLargeResult`, `Server.Advanced/ServerControl/LargeResultReader.cs`)

The tool is `LargeResultTools.GetLargeResultTool`, in the same folder.

An `Envelope` file (`LargeResultHelper.StoreEnvelopeAsync`) holds the full marshaller text plus the `Sequence` or
`Omitted` it was cut with, under `.roslynsentinel/largeresults/` (`RetentionDays`: 7). The file's contents select the reader:

| Stored | Reader | Cursor |
| --- | --- | --- |
| `Envelope` with `Sequence` | `PageSequence` -> `SequencePager.BuildPage` | `offset`/`limit` count units (records, or lines with overlong lines chunked) |
| `Envelope` without `Sequence` | `PageEnvelope` -> `ResultPager` | `path` plus `offset`/`limit` |
| Older `ResultWrapperType` values, including `Raw` | Legacy cases in `GetLargeResult` | Per type |

Both Envelope readers mark the page `AlreadyPaged` and fill `DefaultBudgetChars - PageSafetyMarginChars` (64), with no
tolerance. An omitted `limit` fills that budget; a given `limit` is an upper bound. The next-page call is a
`RetryInputsHint` in `EnvelopePageResult.Facts`, rendered into `hints` (none in marshaller mode `off`), not call text.

### Hints a tool can give

| Hint | Where | Use |
| --- | --- | --- |
| `[ResultRecords]` | Property on the `SuccessData` type | The default sequence would pick the wrong list. Today: `EnvelopePageResult.Items`, `BuildResult.Errors`, `TextSearchResult.Matches`, the `Types` list in `TypePlacementModels.cs` |
| `SentinelCallToolResult.Detach(name, list)` / `ToolCallContext.DetachCurrent` | Set on the result or the call context; never serialized | A payload that must be stored, not inline (apply `changedFiles`). Must be an array or string |
| `[InlineBudget(InlineBudgetClass.Whole)]` | Attribute on the `[McpServerTool]` method (`Common/Paging/InlineBudgetAttribute.cs`) | The caller needs the result in one piece (today `McpServerStatus`). Read through the method's `MethodInfo`; not honoured in marshaller mode `off` (no marshaller writes the signal), where only error-only failures get the `Whole` threshold |
| `SentinelCallToolResult.Hints` (`IReadOnlyList<ResponseHint>`: `kind`, `text`) | Set by the tool on the result it returns, or rendered from the envelope's `Facts`; serialized as top-level `hints`, null when empty | Typed advice for the caller, kept apart from `successData`. Kinds: `NextCall`, `DoNotRepeat`, `Caveat`. Set by RenameSymbol and the ReplaceSnippet rename lift (`DoNotRepeat`), and by a symbol zero hit and an options lookup with no table (`Caveat`) |

Navigation services report typed facts and never write a next step: `RetryTargetHint` (the caller's own call with the target corrected),
`SymbolListHint`, `ReadTargetHint` and `RetryInputsHint` (the caller's own call with some inputs set or removed). `Rendering` turns them into
`hints`, using `RenderContext.CallArguments` (the caller's original arguments) for the repeated call. Services no longer name tools;
An ambiguous bare file name is `Ambiguous` with an `AmbiguousPathHint` (name plus candidate paths, no input name):
its renderer repeats the call once per candidate, setting whichever argument (also inside a batch item) held the name.
`ServiceToolNameRatchetTests` keeps `ToolCallHint` and `ActiveToolSurface` uses in `Services.*` shrink-only (`docs/known-service-tool-names.txt`,
regenerated with `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`).

`hints` rides the envelope inline: the marshaller, `ResultPager`, `SequencePager` and `StripToolPaging` leave it alone, and it is
never paged or stored on the marshaller path. The `LargeResultOffloadFilter` backstop copies the body's root `hints`
into its pointer (the `LargeResultOffload` stage), so they stay inline there too.
`WirePathRewriter` skips the key `text`, so hint text is not path-relativized: never embed an absolute path in it. The envelope
has no `outputSchema`, so a new hint needs a server restart, not a `/mcp` reconnect.

### Paging and count fields (who writes what)

- Only the delivery layer (the marshaller) and `GetLargeResult` set the envelope's `Paging`, `NextOffset` and
  `HasMoreData`. `TransportFieldSetterRatchetTests` (`Tests.Ratchets`, baseline
  `docs/known-transport-field-setters.txt`) holds this for `Services.*`, `Engines.*` and `Tools.*`; it counts by member
  name, so the baseline also holds payload members of the same name.
- Top-level `hasMoreData` is omitted when false, and `nextOffset` when null. A ranged `ReadFile` or a capped list does not
  set the flag.
- `SentinelCallToolResult.Paging` (`PagingHints`, never serialized) holds only `AlreadyPaged`, set on a `GetLargeResult`
  page.
- The envelope has no `totalRecords` or `listSummary`. Counts are payload members: `summary` (`ListSummary`) on Search
  text and relationship results, `summary` on a capped `ListAll` or Search kind listing, `totalCandidates` and
  `nextOffset` on a `ScanAsyncMigrationCandidates` page. `LargeResultInfo.TotalRecords` and the `ListSummary` record
  type remain.

### `isError` and the error code

`isError:true` means the operation did not do what it exists to do. The envelope derives it
(`Tools.Core/Envelope/SentinelCallToolResult.cs`): `ErrorData is not null`, else the payload's `IOperationResult.IsError`, else the
flag the tool set. The payload outranks the flag. A result with neither payload nor error is an error (`UnknownError`).
New results implement `IOperationSuccess`, which has no status: a returned result succeeded and a failure throws, so only the
envelope knows `isError`. `IOperationResult` is the obsolete interim; its remaining implementers are the migration count.

- A response with `errorData` carries the code in `errorData.errorCode`. A failed response without `errorData` carries a
  top-level `errorCode` (the payload's `Code`, else `UnknownError`). The code is never sent twice. Readers use
  `Common/Telemetry/ResponseErrorCode.cs` (PowerShell: `Get-ResponseErrorCode`); an offload pointer keeps the code.
- Batch tools: nothing written is `AllItemsFailed`; some written and some failed is `PartialSuccess`, not an error; a
  `no_changes` item counts as not failed. A batch refused by the open mutation breaker throws `MutationBreakerOpen`.
- A red build, a failed test run and a non-converged sub-agent run are errors; a symbol search with zero hits is not. The
  Build and RunTest engines throw `BuildFailedException` and `TestRunFailedException`, which carry the full result.
- `OperationResultCodeSweepTests` (Tests.Server): every `IOperationResult` implementer declares its own `Code`, their number
  equals the migration constant exactly, no type implements both interfaces, and no payload has a serialized `ResultError`
  member (shrinking allowlist).

### Call-tool filter and stages

The host registers one SDK call-tool filter, `ResponsePipeline.Compose(stages)`. A stage is a `ResponseStage` (name plus
the SDK filter delegate); the first stage in the list is the outermost. The list is `BuildCallToolFilterRegistrations` in
`Server.Advanced/ServiceRegistrationExtensionsBasic.cs` (18 fixed stages, plus the optional `NearMissRecord` and
`ErrorPolicy`; current order: [call_tool_filters.md](../../generated/call_tool_filters.md)), pinned by `ToolTelemetryFilterOrderTests` via `CallToolFilterNames`. The stage classes are `RecordStages`,
`StampStages`, `GuardStages` and `OutcomeStages` in `Server.Advanced/Response/`; `LargeResultOffloadFilter` and
`BreakerFilters` create their own. A filter a test adds after the server's registration lands inside the pipeline.

#### Response slot and typed reads

`EnvelopeWire.Serialize` puts the typed envelope on `ToolCallContext.Current.Response` (marshaller, failure handler and
refusal bodies; in marshaller mode `off` only the last two), also on the tasks-extension path
(`TasksResponseSlotTests`). `ResponseRead.IsError` and `ResponseRead.ErrorCode` (`Response/ResponseRead.cs`) read the
failure flag and error code from it, and fall back to the body text when the slot is empty (for the code, also when the
envelope has none). Readers: `ToolError` and `OrientationBreaker` (flag; the breaker also reads the `ListAll` payload),
`ToolTelemetry` and `ErrorPolicy` (code). `LoopLatch`, `LargeResultOffload` and `WirePathRelativize` still work on the
text.

#### Stamps and the emit stage

`TransportStamp`, `HaltStamp` and `WorkspaceStaleStamp` read their state after `next` and only record it on the call's
`ResponseTransport` (`Response/ResponseTransport.cs`, one per call in `RequestContext.Items`). `ResponseEmit`, just inside
the transcript, writes it into the first text block: stale, then halt (each inserts at the front, so halt ends up first),
then the server values at the end. Every stage inside `ResponseEmit` (telemetry, near-miss record, latch and the rest)
therefore sees unstamped text. The echo is not recorded there; `ToolCallEcho` writes its own.

#### Wire shapes

`--wire-shape` / `ROSLYNSENTINEL_WIRE_SHAPE` (`default` or `single-data`; `WireShapeOptions`, a startup setting with no
per-call override) picks the shape.

- **Position.** `ResponseEmit` calls `WireShape.For(...).Apply` right after the stamps, so every stage inside it, and
  every server-side reader, sees default keys. The default shape has no transforms and does no parse. The call id and
  echo are added outside and are not renamed. The transcript records the shaped body.
- **`single-data`** (`Response/SingleDataWireShape.cs`): `successData` is `data`; `errorData` fields move to the top
  level (an offload pointer keeps them nested); a `GetLargeResult` page is flattened (no nested `envelope`, cursor keys
  at the top). Key names are in `Common/Envelope/WireShapeKeys.cs`.
- **Data paths.** A sentence that prints a data path calls `WirePaths.ToWire`; `GetLargeResult` maps its `path`
  argument back with `ToInternal`. Stored files and in-process paths keep the default form. A path compared in code is
  never mapped.
- **Client readers.** A reader that parses a response body first calls `WireShapeConverter.ToDefaultShape` (scripts:
  `ConvertFrom-WireShape` in `scripts/roslynsentinel-wireshape.ps1`; `WireShapeScriptKeysTests` pins its key block to
  the C# constants). It does not rebuild the page cursor or rewrite sentences.
- The sub-agent child server is always started with `--wire-shape=default`.
- Goldens: `Shape.<default golden name>` files mirror the default ones (`ShapedGoldenNames`, `WireGoldenTests`).

#### Stages, outermost first

1. `AgentIdentity` (`Server.Advanced/AgentIdentityCapture.cs`): strips `_agentId`/`_agentType`/`_sessionId` from the
   arguments, latches the operating mode and sets the ambient `ToolCallContext` (`Server.Advanced/Delivery/ToolCallContext.cs`), with the
   `filePath` and missing term of the tools in its `MissingTermArgument` map. Outermost so the echo and the argument
   validator never see the keys. Never refuses or throws; on failure the call runs with a null context.
2. `ToolCallEcho`: always assigns the call id to `ToolCallContext` (commit trailer, edit effects); stamps call id/tool/args
   onto the first text block (sees final content) only when `ToolCallEchoOptions.Enabled` (off by default; `--echo-tool-args=true`
   or `ROSLYNSENTINEL_ECHO_TOOL_ARGS=true`).
3. `ToolCallTranscript` (`Server.Advanced/ToolCallTranscriptRecorder.cs`, `Server.Advanced/Delivery/ToolCallTranscript.cs`; always on, one DI
   singleton per host): appends one JSONL line per call (`utc`, `tool`, `callId`, `agentId`, `arguments` as received, `isError`,
   `response` text with the stamps but without the echo, `durationMs`; nulls omitted) to `<scratch root>/call-transcripts/calls-<yyyyMMdd-HHmmss>-<pid>-<guid8>.jsonl`,
   created on the first call; older files are swept by age and count when the host starts (`RuntimeStateRetention.SweepLogs`). Third
   so it wraps argument validation, the breakers and ToolError (sees the corrected `IsError`) with the call id already assigned.
   Reads the response only to log it and returns the same result object; a write failure is swallowed (reported once via Debug).
4. `ResponseEmit` (`StampStages`): writes what stages 7-9 recorded (see "Stamps and the emit stage").
5. `ToolTelemetry` (`Server.Advanced/ToolTelemetryRecorder.cs`, `Server.Advanced/Telemetry/ToolTelemetry.cs`): counts every call per
   tool (success / error / error code / duration) for `McpServerStatus.toolTelemetry`. It wraps the
   argument-validation and breaker refusals and sees the `IsError` that the `ToolError` stage set; the code comes from
   `ResponseRead.ErrorCode`. Records after `next` returns, so a status call is counted only from the following call on.
6. `NearMissRecord` (`Server.Advanced/NearMissRecordFilter.cs`, optional, only while `NearMissRecorder.IsActive`): an
   evaluation aid that writes near-miss records into `result._meta.nearMissSubstitutions`.
7. `TransportStamp` (`Server.Advanced/TransportStamp.cs`): the one owner of `isServerBinaryStale`, `launchWarning`
   and `workspaceVersion`; the envelope record has no such properties and no tool or service sets them. `ResponseEmit`
   appends the non-null values as the last properties of the first text block by string splicing (no parse),
   `workspaceVersion` always last. Outside the loop latch and argument validation, so refusals and thrown errors carry them
   too. A body that is not a JSON
   object is left unchanged, and the launch warning is then not consumed. Never fails a call. The payload copies on
   `AppliedChangeSummary`, `ApplyChangesResult`, `QualifyCrefsSummary`, `TestCategoryAppliedSummary` and
   `McpServerStatusResult` are `[JsonIgnore]`, so they do not repeat it inside `successData`.
8. `HaltStamp` (`Server.Advanced/HaltStamp.cs`): while any breaker is tripped or the drift latch is set, the response gets
   four top-level properties at the front of its first text block: `isSessionHalted`, `sessionHaltKind`,
   `sessionHaltReason`, `sessionHaltRecovery`, so the model learns the recovery call without a discovery call. The
   single source of truth is `HaltInfo.From(...)` in `Server.Advanced/Response/HaltInfo.cs`. Four kinds, first match wins (the others
   show once it clears): `unrecoverable`, `externalDrift`, `orientation`, `mutation`. The property is named
   `isSessionHalted` for all four kinds, which overstates it for `orientation` and `mutation` (other tools still
   run); `sessionHaltKind` and the reason text carry the precision. State is read after `next` returns (so a breaker an
   inner stage just reset is not stamped). Outside the loop latch and argument validation, so their refusals carry it.
   Skipped for a call to `ExternalFileDrift` when the active kind is
   `externalDrift` (its own reply carries the state), and for any body that already contains an `isSessionHalted`
   key. For `mutation`, the recovery text names `ResetMutationBreaker` only if that tool is live right now: the
   stage asks the server's tool collection (`IOptions<McpServerOptions>` -> `ToolCollection.TryGetPrimitive`, the
   same collection `ToolsetService` mutates), which is correct for static modes, claude-lean and tools switched on
   by `McpToolsetControl`; failure to resolve counts as "not active" (recovery says to stop and report). A body that
   is not a JSON object (for example a plain-string return) is wrapped as
   `{"isSessionHalted":...,"message":"<original text>"}`. Any failure is swallowed (a diagnostic aid never breaks a
   call); nothing is stamped when nothing is tripped.
9. `WorkspaceStaleStamp` (`Server.Advanced/WorkspaceStaleStamp.cs`): while a workspace reload has failed and not yet
   succeeded, the response gets `workspaceStale`, `workspaceStaleReason`, `workspaceStaleRecovery` on its first text block
   (state read after `next`).
10. `LoopLatch` (`Server.Advanced/LoopLatchFilter.cs`, state `Server.Advanced/ToolLoopLatch.cs`, flag `--loop-latch`, off by
   default and then a pure pass-through): when the same tool fails the same way twice (same tool + `errorData.errorCode` + first
   diagnostic id for a compile-gate rejection; arguments not part of the key) with no successful call in between, refuses that
   tool's next call WITHOUT running it, for that caller agent id only (no id = one shared `default` key), as a `TargetIneligible`
   failure body whose message starts "{Tool} is DISABLED until another tool succeeds". Any successful call releases the agent's
   latch. Sits outside argument validation, so validation rejections count and the refusal precedes them.
   `McpServerStatus.loopLatch` lists latched tools per agent (only while the flag is on). Harness side: `ModelAgentRunner` records a
   refusal as a `latch` assist and stops with `AgentStopReason.LoopLatchIgnored` after the model calls the refused tool twice more.
11. `ArgumentValidation` (`Server.Advanced/ToolArgumentValidator.cs`): repairs parameter-name case,
    rejects unknown/missing parameters before the SDK binder runs. A rejection is a JSON failure envelope with
    `errorData.errorCode` `InvalidArgument` (built by `BreakerFilters.BuildErrorResult`, like the breaker refusals).
12. `ToolError` domain-failure sync: a failed envelope (`ResponseRead.IsError`; else response JSON with top-level
    `isError:true`) -> protocol-level `CallToolResult.IsError=true` (same name and polarity).
13. `ErrorPolicy` (`Server.Advanced/ErrorPolicyFilter.cs`, registered only when `ErrorPolicyOptions.Mode` is not `Off`,
   directly outside `WorkspaceNotLoaded`): on a not-found error result that `ErrorPolicyClassifier` (`Server.Advanced/Response/`) maps to a key, appends the
   operator's policy pointer (`Pointer` mode) or inline entry (`Inline` mode) as ONE trailing text block; the first block is never
   modified, and nothing is appended when the call's `ToolCallContext` has `HasEditEffectFact` set. It sits outside
   `LargeResultOffload` (stage 16), so the appended block is added after the offload step and is exempt from the offload budget by
   construction (the body budget never counts it). The mode and policy file are read once at startup, and the first
   tool call logs a warning for each Inline entry over `ErrorPolicyFilter.LongEntryThreshold` (1000) characters. A diagnostic aid:
   any failure leaves the result untouched.
14. `WorkspaceNotLoaded` exception catch-all (`CallToolFailureHandler`): an escaped exception becomes a structured
   failure body (`ToolErrorMapper.ToResultError`: `SolutionNotLoadedException` keeps its actionable message, a typed
   `SentinelException` keeps its code) with `IsError=true`; a client abort is rethrown. A thrown error never reaches the
   marshaller, so `ToFailureResult` adds the `NotFoundEvidence` items itself. A failure carrying a result
    (`CarriedResult`) is also path-relativized and passed through the offload backstop by the handler.
15. `Drift`: post-call drift diagnostic (`OutcomeStages.CreateDriftFilter`, `GetContentExternalFileChangesAsync`, log only).
16. `LargeResultOffload` (`Server.Advanced/LargeResultOffloadFilter.cs`; the logic is the public static
    `InvokeAsync`, unit-tested by `LargeResultOffloadFilterHandlerTests`): the backstop for text the marshaller did not cut
    (exception catch-all and refusal bodies, plain-string returns, marshaller mode off). Threshold: the
    `InlineBudgetSignal` value the marshaller wrote; with none, `OffloadThresholdChars(Default)`, raised to
    `OffloadThresholdChars(Whole)` when the body is error-only (`IsErrorOnlyBody`). A text block over it is stored as
    an `Envelope` file via `StoreEnvelopeAsync` (no omitted list, no sequence; `GetLargeResult` pages the largest array or
    string, inferred), and the caller gets an `OffloadPointerResult` (`Server.Advanced/Paging/OffloadPointerResult.cs`, serialized with
    `SentinelToolFactory.WireSerializerOptions`, null fields omitted) with a `resultId`. The pointer keeps what the caller
    cannot do without: `isError`, `changeId` (from `successData.changeId` or `successData.result.changeId`),
    `successData.status` as `status`, and the root `hints`. For an error-only body it also keeps `errorData.errorCode` and
    `errorData.message`, the message capped at `DefaultBudgetChars` with `errorMessageTotalChars` set when cut; another
    failed body keeps a top-level `errorCode`. A result the marshaller cut but could not bring within the threshold
    arrives here as its full text (step 7), so it is stored whole; the "Result marshaller miss" log flags it, and the
    pointer is small, so it cannot cycle. A body that is not JSON cannot be stored and goes
    out whole. Skips any response that raised `OversizeUnitSignal`, to avoid a re-offload loop. Two raisers: the marshaller
    (mode On, for an oversize-unit result it returns whole) and `PagingHints.ForAlreadyPagedPage()` (`Tools.Core/Envelope/PagingHints.cs`),
    the only producer of the `AlreadyPaged` mark, which the `GetLargeResult` page builders call while building the page.
    The second works in every mode (mode off registers no marshaller) and after a marshaller exception. The signal is per
    call (async-local, opened by this filter) and only raised on those paths, so no other tool's oversize response is
    skipped. There is no tool-name exemption. In mode On a hooked tool's over-threshold text logs "Result marshaller miss" at error level;
    otherwise (mode off, unhooked tool) it logs the "Large tool result" warning.
17. `WirePathRelativize`: when `WirePathOptions.Enabled`, rewrites solution-root absolute paths in JSON
    text bodies to relative ones (`WirePathRewriter.RewriteJsonText`, `Engines.Core/Support/`).
18. `OrientationBreaker` (automatic breaker): while tripped, refuses all but a few orienting tools; a failed call or an
    empty `ListAll` does not reset it.
19. `UnrecoverableBreaker`: refuses every tool that is not
    marked `[UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]` on its method
    (`Tools.Core/CallGuards/UnrecoverableBreakerAttribute.cs`, resolved by `UnrecoverableBreakerPolicy.IsAllowed` via reflection).
    Absent attribute = refused. Currently 8 names are allowed: `ReadFile`, `ListAll`, `ListSolutionItems`,
    `GetFileOutline`, `GetOperationDetail`, `GetWorkspaceHealth`, `ExternalFileDrift`, `Git`. A tool name declared by
    both a facade (`WorkspaceTools`) and its own class needs the attribute on both. Both refusals are JSON failure
    envelopes: `OrientationRequired` from the orientation breaker, `SessionHalted` from the unrecoverable breaker.
20. `ConfigurationHalt` (`BreakerFilters`): refuses calls while the startup configuration report is `Halted`.

### Stored results and detached payloads

- Every stored result is an `Envelope` file; `GetLargeResult` reads nothing else. A file written by an older server
  returns a structured `NotFound` ("written by an older server version"); repeat the original call.
- RunTest detaches nothing: it saves each run under `<solution root>/.roslynsentinel/testruns/<runId>/`
  (`TestRunFileStore`; swept by `RuntimeStateRetention.SweepTestRuns`) and returns the paths in `successData.runFiles`
  and each failed row's `detailFile`.
- Apply tools (`changedFiles`) hand the marshaller a detached payload: `Detach(name, list)` on
  the `SentinelCallToolResult`, or `ToolCallContext` (`ValidateAndApplyHelper.DetachChangedFiles`). It is stored as its
  own `Envelope` before the budget check and reached with `GetLargeResult(resultId, path: "successData.<name>")`. The
  payload must be an array or string and is dropped in `off`/`passthrough` mode. Build has no side store: it returns
  every error and the marshaller pages `errors`. When the remainder plus its `largeResult` block is within the threshold,
  that is the whole response and `largeResult.message` says "The result is complete" with the stored size in characters;
  otherwise the remainder is paged or cut as usual and the "Stored, not inline" text is appended to that pointer's message.
  `ReplaceSnippet`, `CreateFile`, `WriteFile`, `DeleteFile` and `ApplyDiff`
  return their own small result and detach nothing (pinned by `WholeFileApplyResultShapeTests`).
  The advice to read an applied edit back is a `ReadTargetHint` fact of `AppliedChangeSummary` (only when one file is
  affected; several are named by `affectedFiles`), rendered into `hints`; the `note` carries facts only.
- `ResidualMentionSummarizer` also writes an `Envelope`, outside the marshaller (its `detailResultId`). The call that pages each
  non-empty bucket is a `StoredMentionsHint` fact (`Services.Basic/Refactoring/`), rendered into `hints` by
  `StoredMentionsHintRenderer` (`Rendering`).
- `ResultPager.Fit` and `SequencePager` are both live; retiring `Fit`, `omitted` and `path` is a proposal slice
  ([proposal_sequence_pager.md](../proposals/proposal_sequence_pager.md)), not done.

## Usage

| I want to... | Do this |
| --- | --- |
| Return a result that can be large | Return the whole DTO; add a hint only if the default sequence picks wrongly |
| Change what a page or pointer says | `SequencePager`, `SequenceMessages`, `ToolResultMarshaller.PageSequenceAsync`, `LargeResultHints` (`Tools.Core/Hints/`) |
| Decide using the typed result | The marshaller; in a stage, `ResponseRead` or `ToolCallContext.Current.Response` (keep a text fallback) |
| Add a stamp or other text-level change | A stage in `BuildCallToolFilterRegistrations` (mind the order); the halt, stale and server stamps go through `ResponseTransport` and `ResponseEmit`. Outer additions are on top of the body budget, never counted |
| Change the size budget | Per deployment: `--inline-budget-chars`. Per tool: `[InlineBudget]`. Shape: `LargeResultHelper` (`ToleranceFactor`, `WholeFloorChars`); `GetLargeResult` pages use the same accessors |
| Rule the marshaller out while debugging | Run a test instance with `ROSLYNSENTINEL_RESULT_MARSHALLER=off` |
| Upgrade the MCP SDK | Re-diff the replicated members against the new tag; `SentinelToolFactoryParityTests` is the guard |

Tests, one `RunTest` at a time:

| Area | Fixtures |
| --- | --- |
| Marshaller | `ToolResultMarshallerOnModeTests`, `ToolResultMarshallerPassthroughTests`, `ToolResultMarshallerDetachedTests` (`Tests.Server`) |
| Factory | `SentinelToolFactoryParityTests` (`Tests.Server`) |
| Pagers | `SequencePagerTests`, `ResultPagerTests` (`Tests.Server`) |
| Filters | `LargeResultOffloadFilterTests`, `LargeResultOffloadFilterHandlerTests`, `ToolTelemetryFilterOrderTests`, `ToolCallTranscriptTests` (`Tests.Server`) |
| Stage pipeline, emit and typed reads | `ResponsePipelineTests`, `ResponseTransportTests`, `ResponseReadTests`, `ResponseSlotTests`, `TasksResponseSlotTests` (`Tests.Server`) |
| Budget | `LargeResultHelperBudgetTests`, `McpServerStatusWireSizeTests` (`Tests.Server`) |
| `GetLargeResult` | `SequenceLargeResultPagingTests`, `EnvelopeLargeResultPagingTests`, `GetLargeResultTests`, `LargeResultHintsTests` (`Tests.Server`) |
| Readers of stored results | `SubAgentOffloadedResultTests` (`Tests.Harness`) |
| A model following the pointer | `LargeResultPagingAgentTests` (`Tests.ModelEval.Live`; run with `modeleval-runner`) |

**Wire goldens.** `WireGoldenTests` (`Tests.Server`) compares complete responses, through the real filters and marshaller,
with the files in `RoslynSentinel.Tests.Server/Resources/Golden/wire/` (one per case, message text included). After an
intended change, rewrite them by running that fixture with `ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS` set
(`RunTest(environment: ...)`); the run writes the files and then fails on purpose. Review the diff.

## Gotchas

- **A page's self-description is rewritten, the stored result's is not.** `SequenceMessages.MarkPartialPage` (both the
  marshaller and `GetLargeResult`) sets `successData.readScope.isComplete: false` and, for a line sequence, narrows
  `returnedFromLine`/`returnedToLine` and `startLine`/`endLine` to the page. With a chunked overlong line the end line is
  dropped, and the start line too after the first page. `lineCount`/`totalLines` stay totals. A `ResultPager.Fit` cut is
  marked by `SequenceMessages.MarkFitCut`: `isComplete: false`, and the line range narrowed when a `source` string was cut
  (a member view's `memberStartLine`/`memberEndLine` stay the member's extent; its `returnedStartLine`/
  `returnedEndLine`, present only when the source is cut, are narrowed instead).
- **Text the marshaller never saw is not fitted.** That covers stage-built bodies and pass-through return kinds. Exception
  bodies come from the `WorkspaceNotLoaded` stage, outside the offload stage, so nothing measures them
  (except one with a carried result, stage 14).
- **What outer stages add is not measured.** The echo (about 2.3K) and the stamps (a few hundred chars each) run outside
  the offload filter and are added on top of the body budget by design. "Result marshaller miss" in the server log
  means a hooked tool's body reached the filter over its threshold: a pager is wrong, or an error message is huge.
- **`[InlineBudget]` needs the marshaller.** In mode `off` no signal is written, so a tagged tool's non-error result
  between the two thresholds is offloaded; error-only failures still get `Whole` through the body's `isError`.
- **The stored text is the marshaller's, not the final wire text:** no echo or stamps, and paths not yet relativized.
  Pages are relativized on their way out like any other response. A page carries the `workspaceVersion` of the
  `GetLargeResult` call, not of the original call.
- **Two offload paths still exist.** The marshaller returns the fitted envelope with a `largeResult` block; the backstop
  replaces the body with an `OffloadPointerResult` (`offloaded: true`). Both store an `Envelope` file.
- **`sizeBytes` in the pointer is UTF-8 bytes**, while the budget is chars. Do not compare the two.
- **Domain totals are not offload facts.** A cap or native paging is reported in the payload (`summary`, `nextOffset`,
  `totalItems`), not on the envelope. On a cut result, `largeResult` is the source for what was cut.
- **Serialize with the wire options.** Measuring or storing with `SharedJsonOptions` gives different text (PascalCase, indented).
- **Changing any of this needs a restart.** See [reference_live_server_freshness.md](reference_live_server_freshness.md);
  the switch is also read when tools are built, so test a mode on a fresh instance.

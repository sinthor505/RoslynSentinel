# Plan: wire shapes, a selectable single-data layout and its client reader (Phase 4.1e step 8, plan 3 of 3)

**Status:** IMPLEMENTED 2026-12-14. `7abfacf8`, `5d1db68e`, `bb37d855`, `836696de`, `07c6cdab`, `99a650b8`,
`4cc5cefa`, `8785d9e7`, `692a83d0`, `0a79b9d4`, `99846d74`, `b2b6ebe1`, `e1fb0ad8`.

## Wire changes

- Default shape: no bytes change. New setting `--wire-shape` / `ROSLYNSENTINEL_WIRE_SHAPE` (`default`, `single-data`).
- `single-data`: `successData` is `data`; `errorData` fields move to the top level; `largeResult.omitted[].path` reads
  `data.x`; every JSON object body is rewritten in compact form.
- `single-data`, `GetLargeResult` pages: stored envelope and cursor keys move to the top level (path pages give
  `data.items` or `data.text`); a last page shows `hasMoreData:false` and no `nextOffset`; the stored `otherData` is
  added after the fetch's own.
- `single-data` edges: an offload pointer keeps `errorData` nested; outside page flattening an existing top-level key is
  never overwritten (a body already holding `data` keeps `successData`).
- `single-data` sentences print `data.x` (errors: `message`, `detail`); `GetLargeResult` maps the caller's `path` back.
  The sub-agent child server always starts with `--wire-shape=default`.

**Part of:** [proposal_result_envelope_ownership_and_flat_wire.md](../../proposals/proposal_result_envelope_ownership_and_flat_wire.md),
Phase 4.1e step 8.

## Problem

Plan 1 ([plan_result_envelope_step8.md](plan_result_envelope_step8.md), S8-D7, S8-D8, S8-D10, S8-D16, S8-D19)
left the last part of the response module to this plan: shape transforms that change the wire keys per server process,
and a client wire reader. Background:
[proposal_typed_response_pipeline_wire_writer.md](../../proposals/closed/proposal_typed_response_pipeline_wire_writer.md).

Goal:
- One late shape step over the finished body (Q3).
- A shape is a C# class listing transforms, selected by `--wire-shape` / `ROSLYNSENTINEL_WIRE_SHAPE` through a per-call
  resolver. Today's shape is the empty list and stays the default.
- A first non-default shape, single `data` (Q2), and a client wire reader for it.

Non-goals: changing the default shape; tool, service or engine DTOs; merging relativize with offload;
per-`_agentType` selection; an eval; the envelope namespace move (S8-D17); AgentLoop placement (S8-D18).

It worked when today's bytes are unchanged under the default, and under the other shape the keys differ while offload
paths, `GetLargeResult` and in-repo readers still work.

## Decision

### Decision log

- 2026-12-13, Q1 (A, owner): design decisions are settled now; steps and anchors are written after plan 2
  ([plan_result_envelope_step8_typed_stages.md](plan_result_envelope_step8_typed_stages.md)) lands.
- 2026-12-13, Q2 (A, owner): the first non-default shape is the single `data` slot, selectable, not the default.
- 2026-12-13, Q3 (A, owner; reopens S8-D7): one shape step where plan 2 puts its emit stage, after every filter that
  reads keys. Relativize and offload are not changed or merged. Why: the size cut happens in the marshaller inside the
  tool call, and refusal and exception bodies skip both filters; a late step shapes every body and server-side readers
  keep today's keys. The default shape does no extra parse. The transcript records the shaped body.
- 2026-12-13, Q4 (A, owner): the per-call resolver on `ToolCallContext` supplies the data path prefix; each path builder
  asks it, and `GetLargeResult` maps `data.x` back to the stored path. No text replacement.
- 2026-12-13, Q5 (owner, neither offered option): under the `data` shape there is no nested envelope on the wire. The
  stored envelope's fields are lifted to the top level and the payload is `data.items`. The default shape is unchanged.
  Only sequence-paged results nest today (`LargeResultReader.cs`, `PageSequence`, `successData.envelope`); path-based
  pages already give `successData.items`.
- 2026-12-13, Q9 (A, owner; the reply said "q5 a", read as Q9 A because Q5 was settled): under the `data` shape the
  page cursor is flat at the top level for path-based and sequence pages. Item 13: this adds the top-level keys `path`,
  `offset`, `returned`, `total` and `unit` under that shape only.
- 2026-12-13, Q6 (owner, top-level error fields; reopens D44's "the `ResultError` body goes in `data`"): under the
  `data` shape, `data` holds only a result object. An error's `errorCode`, `message`, `detail` and `structuredDetail`
  are top-level keys. No marker: `data` present means a result object, absent with `isError:true` means error only.
  Why: no duplicate value, no discriminator key, and a body with both fits. Item 13: adds the top-level keys `message`,
  `detail` and `structuredDetail` under that shape only. An error's `otherData` joins the top-level `otherData`.
- 2026-12-13, Q7 (A, owner): the reader is a converter from a shaped body back to today's form, one C# function and one
  PowerShell function; each existing reader calls it first and is otherwise unchanged. D49's typed `WireFacts` is not
  built.
- 2026-12-13, Q8 (A, owner): the live C# readers and the eight scripts get it in this plan.

- 2026-12-14, Q10 (A, owner; item 2 exception): the PowerShell helper holds its own copy of the key names. Guard (owner's
  suggestion): a C# test reads the helper as text and compares its one key block with the C# constants, so a rename
  fails the normal suite. The script test still covers conversion behaviour.
- 2026-12-14, Readiness (plan-design): independent review clean at 0865a9d2 (two rounds; the first found three
  blockers in the step text, all fixed).

### Implementer defaults (owner may reclassify)

- The setting follows the `SchemaOptions` `StartupSetting.Enum` pattern (`SchemaOptions.cs:21`, `SettingScope.Server`);
  values `default` and `single-data`; the flag beats the env var.
- A lifted `GetLargeResult` page takes `isError`, `errorCode` and `hints` from the stored result; the protocol
  `IsError` stays the fetch's own. The page message goes to `otherData`.
- Structured path fields (`path`, `largeResult.omitted[].path`) are remapped by the transform; only sentences call the
  prefix helper. In-process paths and stored files keep today's form. Under `data`, `data.x` is `successData.x` and
  `message` is `errorData.message`.
- The shape call sits in `ResponseEmit`, right after `ResponseTransport.Apply` (`StampStages.cs:27`), so no order pin
  changes. `toolCall` and `ReplaceSnippetLimits` are added outside it and are not renamed.
- The converter treats a body with `isError` as shaped when it has `data`, or has `isError:true` with a top-level `message` and none of
  `successData`, `errorData`, `offloaded`. Every other body passes through. It does not rebuild the page cursor.
- The shape's new key names go in their own constants class in `Common.Envelope`, not in `WireKeys`
  (`EnvelopeKeyRegistryTests.cs:46-84` ties `WireKeys` to the default envelope's serialized keys).
- The resolver falls back to the startup setting when there is no `ToolCallContext`. An unknown setting value behaves
  like every other enum setting (configuration halt).
- `SubAgentChildServerLauncher` passes `--wire-shape=default` to its child server.
- New `Common` types go in `RoslynSentinel.Common.Envelope`.
- Shaped goldens are new cases in `WireGoldenRig`, which gains a shape parameter (a per-rig DI override, so no reset).

### Low-likelihood edges

- An offload pointer already has a top-level `message` (`OffloadPointerResult.cs:42`). On a pointer the shape leaves
  `errorData` as it is, with a `// TODO:`.

## Current design

Built: one late shape step (Q3) with the single `data` shape, a per-call path prefix (Q4), no nested envelope under
that shape (Q5), a flat page cursor (Q9), top-level error fields (Q6), a converter reader (Q7) in the live C# readers
and the scripts (Q8). Left out: the non-goals. Exceptions: Q10 (item 2). Still open: none.

## Execution rules

Run mode: Batched - twelve steps across four layers, several of them parallel.

- `Build` 0 errors before every commit; one commit per step; no push. Test baseline 0 failures. One `Build`/`RunTest` at
  a time; per project with a filter, never solution-wide.
- No tool description, parameter or schema change. Default wire bytes never change: no existing golden file is edited by
  any step.
- Anchors are from `5aa3c15f`; find each by symbol, not by line. No step edits
  `ServiceRegistrationExtensionsBasic.cs`.
- New C# types in `Common` are in namespace `RoslynSentinel.Common.Envelope`. Types in `Server.Advanced` that tests call
  are `public` (no `InternalsVisibleTo` there).
- Edits use `CreateFile`, `Member` and `ReplaceSnippet` only; no refactoring tool route is relied on.
- A lane's acceptance check is its `Build` (or, for a script, one test script exit). The other commands under "Done when"
  are run by the dispatcher.
- Tool routes (probe record): `ReplaceSnippet` and `Member` were probed by plan 1 (its Decision log, 2026-12-13);
  `CreateFile` is the ordinary new-file write plans 1 and 2 ran; the golden update variable was used by plan 2's run.
- Goldens are recorded as in plan 2: `RunTest(scope: project, scopeName: "RoslynSentinel.Tests.Server", environment:
  {"ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS": "1"}, filter: "FullyQualifiedName~WireGoldenTests")`, review, rerun without it.

Tier limits (`.claude/implementer-tiers.json`): `implementer` 3 files, 10 edits, 1 acceptance check; a bigger slice is
`implementer-senior`. No sweep step. Blast radius: `LargeResultHints.FetchCall` has 9 production call sites (unchanged
signature); `AgentIdentityCapture.Enter` gains an optional last parameter.

| Step | Files | Edits (about) | Depends on | Projects | Lane | Effort |
|---|---|---|---|---|---|---|
| 1 Default goldens | 3 + goldens | 8 | none | Tests.Server, Tests | test-writer | M |
| 2 Shape plumbing | 8 | 15 | none | Common, Server.Advanced, docs | implementer-senior | M |
| 3 Shapes and emit | 3 | 8 | 2 | Server.Advanced | implementer-senior | M |
| 4 Shape tests | 1 new | 6 | 3 | Tests.Server | test-writer | S |
| 5 Paths in sentences | 3 | 14 | 2 | Common, Tools.Basic | implementer-senior | M |
| 6 Converter | 1 new | 1 | 2 | Common | implementer | S |
| 7 C# readers | 3 | 3 | 6 | Common, AgentLoop | implementer | S |
| 8 Child stays default | 2 | 2 | 2 | Services.Advanced, Tests.Harness | implementer | S |
| 9 Shaped goldens and reader tests | 8 + goldens | 30 | 1, 3, 5, 7 | Tests.Server, Tests.Harness, Tests.Tools.Basic | test-writer | M |
| 10 Script helper | 3 new | 3 | 6 | scripts, Tests.Server | implementer | S |
| 11 Scripts call it | 9 | 20 | 10 | scripts | implementer-senior | M |
| 12 Docs and close | 6 docs | 8 | all | - | dispatcher | S |

Pairs (disjoint files; one `Build`/`RunTest` at a time): 1 with 2; 3 with 5; 6 with 8.

## Steps

`SA` = `RoslynSentinel.Server.Advanced/`. `CE` = `RoslynSentinel.Common/Envelope/`. `TS` = `RoslynSentinel.Tests.Server/`.

### Step 1 - Record the missing default goldens

- Files: `TS/WireGoldens/WireGoldenTests.cs`, `TS/WireGoldens/WireGoldenRig.cs`,
  `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs` (only if a trigger needs it), new golden files.
- Depends on: none.
- Effect: text-neutral (tests only).
- Change: add one case each for an offload pointer (`offloaded:true`), a body cut with `largeResult.omitted[]`, and a
  path-based `GetLargeResult` page. Add the names to `GoldenNames` in capture order.
- Done when: rerun without the update variable is green; existing golden files unchanged; each new file shows its
  behaviour.
- Defaults: a trigger that does not produce its behaviour in two attempts is dropped with a `// TODO:` and reported;
  Step 4's test then covers that body with a hand-written JSON input.
- Effort: M
- Done: `7abfacf8`

### Step 2 - Shape setting, keys, path mapping, per-call shape

- Files: new `CE/WireShapeOptions.cs`, `CE/WireShapeKeys.cs`, `CE/WirePaths.cs`, `SA/WireShapeSettings.cs`;
  `RoslynSentinel.Common/CallContext/ToolCallContext.cs`, `SA/AgentIdentityCapture.cs`, `SA/Response/RecordStages.cs`,
  `docs/generated/configuration.md` (regenerated).
- Depends on: none.
- Effect: text-neutral.
- Change:
  - `public enum WireShapeKind { Default, SingleData }` and `[StartupSettingGroup("Wire shape")] public static class
    WireShapeOptions`, after `SchemaOptions.cs:16-21,122-125`: `ShapeSetting =
    StartupSetting.Enum<WireShapeKind>("--wire-shape", "ROSLYNSENTINEL_WIRE_SHAPE", WireShapeKind.Default,
    <description>, SettingScope.Server)`, `Selected`, `Configure(string[] args)`.
  - `public static class WireShapeKeys`, `const string`: `Data`, `Detail`, `StructuredDetail`, `Path`, `Offset`,
    `Returned`, `Total`, `Unit`, `NextOffset`, `HasMoreData`, `Envelope`, `Offloaded`, `Omitted`, `Items`, `Text`
    (camelCase values). Existing `WireKeys` members are reused, not repeated.
  - `ToolCallContext`: `public WireShapeKind? WireShape { get; init; }`.
  - `public static class WirePaths`: `Current` (`ToolCallContext.Current?.WireShape ?? WireShapeOptions.Selected`),
    `ToWire(string path)` and `ToInternal(string path)` (use `Current`), each with an overload taking a
    `WireShapeKind` (the converter runs in client processes where `Current` is `Default`). `Default` returns the input.
    `SingleData` maps a leading segment followed by `.`, `[` or the end: `successData` is `data`;
    `errorData.message`, `errorData.detail`, `errorData.structuredDetail` are `message`, `detail`, `structuredDetail`.
    A comma-joined path list (a sequence page's `path`) is mapped entry by entry.
  - `public sealed record WireShapeSettings(WireShapeKind Shape);` in `SA` (NEW-DTO: the per-host override, the same
    job `ToolCallEchoSettings` does for echo; tests register it instead of setting a static).
  - `AgentIdentityCapture.Enter`: a last optional parameter `Func<WireShapeKind?>? wireShape = null`; set `WireShape =
    wireShape?.Invoke() ?? WireShapeOptions.Selected`. `CreateAgentIdentityFilter` passes the
    `GetService<WireShapeSettings>()?.Shape` lambda.
- Done when: `Build` 0 errors; `docs/generated/configuration.md` regenerated by `RunTest` on `Tests.ModelEval` with
  environment `ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1` and filter `FullyQualifiedName~ConfigurationReferenceFreshness`
  (not the script, which also rewrites other generated docs); `Tests.ModelEval` filter `FullyQualifiedName~ConfigurationReferenceFreshnessTests` green; project
  `RoslynSentinel.Tests.Server` green with no golden change.
- Defaults: the server needs no host edit (setting groups are found by reflection); if `--wire-shape` is not recognised
  at startup, stop and report.
- Effort: M
- Done: `5d1db68e`

### Step 3 - The two shapes and the emit call

- Files: new `SA/Response/WireShape.cs`, `SA/Response/SingleDataWireShape.cs`; `SA/Response/StampStages.cs`.
- Depends on: 2.
- Effect: behaviour-changing under `--wire-shape single-data` only.
- Change:
  - `public abstract class WireShape`: `static WireShape For(WireShapeKind kind)`, `abstract
    IReadOnlyList<Action<JsonObject, string?>> Transforms` (body, tool name), `void Apply(CallToolResult result, string?
    toolName)`.
    `Apply` does nothing, without parsing, when `Transforms` is empty or the first text block is not a JSON object;
    otherwise parse once, run the transforms in order, write with the serializer options `HaltStamp.Stamp` uses. The
    default shape is a nested class with no transforms.
  - `SingleDataWireShape`, in this order:
    1. Page flatten, only when the tool name is `GetLargeResult` and `successData` is an object with `unit` and
       `offset`. In this order:
       a. Detach the page object: remove the outer `successData` from the body.
       b. If the page has `envelope`, copy every property of it to the top level; an inner property replaces an outer one
          of the same name (the inner `successData`/`errorData` become top-level and steps 2-3 shape them).
       c. Write `path`, `offset`, `returned`, `total`, `unit`, `nextOffset`, `hasMoreData` from the page to the top,
          replacing the identical outer `nextOffset`/`hasMoreData`; append the page's `otherData` to the top `otherData`.
       d. A path page (no `envelope`) puts its `items` or `text` back as a new `successData` object.
    2. Rename `successData` to `data`, keeping its position. Any value (object, array, string) is kept as it is; only a
       page object emptied by step 1 is dropped.
    3. Unless the body has `offloaded`: move every `errorData` property to the top level (`otherData` appended) and
       remove `errorData`. On an offload pointer leave it, with a `// TODO:`.
    4. Apply `WirePaths.ToWire(path, WireShapeKind.SingleData)` to `largeResult.omitted[].path` and, on a flattened page,
       the top-level `path`. A shape never reads the ambient shape.
  - `CreateResponseEmitFilter`: after `ResponseTransport.From(context.Items).Apply(result)`, call
    `WireShape.For(WirePaths.Current).Apply(result, context.Params?.Name)` inside a try/catch that writes
    `Debug.WriteLine`, as `Apply` does.
  - Note: a path page's payload is `data.items`; a sequence page keeps the original tool's own list names under `data`.
- Done when: `Build` 0 errors; project `RoslynSentinel.Tests.Server` green with no golden change.
- Defaults: protocol `IsError` is not touched; `toolCall` and `ReplaceSnippetLimits` are added outside and stay as they
  are; outside page flattening, a transform never overwrites an existing top-level key: it keeps the existing one and
  says so in the step report.
- Effort: M
- Done: `bb37d855`

### Step 4 - Shape tests

- Files: new `TS/SingleDataShapeTests.cs`.
- Depends on: 3.
- Effect: text-neutral.
- Change: the `SingleDataShapeTests` rows of the test table, on hand-written JSON bodies through
  `Apply(result, toolName)`.
- Done when: `SingleDataShapeTests` green.
- Defaults: assert parsed keys and values, not strings; a mismatch with Step 3's rules is a finding, not a weaker assert.
- Effort: S
- Done: `836696de`

### Step 5 - Data paths in sentences and the inbound path

- Files: `RoslynSentinel.Common/LargeResultHints.cs`, `RoslynSentinel.Common/ToolResultMarshaller.cs`,
  `RoslynSentinel.Tools.Basic/LargeResultReader.cs`.
- Depends on: 2.
- Effect: behaviour-changing under `single-data` only.
- Change: `LargeResultHints.FetchCall` passes `path` through `WirePaths.ToWire` (covers its production callers). The
  marshaller cut summary (near `:375`) and the raw path sentences in `LargeResultReader` (ignored-path note near `:93`,
  available, effective and child paths near `:188-212`, `WarningFor` near `:273-274` (two uses of `effectivePath`),
  missing-path text near `:291-312` including the literal `successData.items[0].list` near `:298`) call `ToWire` on each
  path they print. `GetLargeResult` applies `WirePaths.ToInternal` to `path` before it forwards it. Internal comparisons
  and `EnvelopePageResult.Path` keep internal paths (Step 3 remaps the field).
- Done when: `Build` 0 errors; `RoslynSentinel.Tests.Server` green with no golden change;
  `Tests.Tools.Basic` filter `FullyQualifiedName~LargeResult` green.
- Defaults: under `Default` every mapping is the identity; a path compared in code is never mapped.
- Effort: M
- Done: `07c6cdab`

### Step 6 - The converter

- Files: new `CE/WireShapeConverter.cs`.
- Depends on: 2.
- Effect: text-neutral (no callers yet).
- Change: `public static class WireShapeConverter` with `public static string ToDefaultShape(string body)`. A body is
  shaped when it is a JSON object with `isError` and either has `data`, or has `isError:true`, a top-level `message` and
  none of `successData`, `errorData`, `offloaded`. Anything else, including non-JSON text and stored offload files
  (`{type, data, ...}` has no `isError`), is returned unchanged. Shaped: `data` becomes `successData`; when `message` is
  present, move `errorCode`, `message`, `detail`, `structuredDetail` and the top-level `otherData` into `errorData` (in
  the default shape an error body's `otherData` lives in `errorData`). Map each `largeResult.omitted[].path` back with
  `WirePaths.ToInternal(path, WireShapeKind.SingleData)`. Sentences and page cursor keys are left as they are.
- Done when: `Build` 0 errors.
- Defaults: never throw; on a parse failure return the input.
- Effort: S
- Done: `99a650b8`

### Step 7 - C# readers call the converter

- Files: `RoslynSentinel.Common/CallGuards/ToolLoopLatch.cs`, `RoslynSentinel.AgentLoop/LoopAssist.cs`,
  `RoslynSentinel.AgentLoop/SubAgentEvalResult.cs`.
- Depends on: 6.
- Effect: text-neutral for default bodies.
- Change: one `ReplaceSnippet` per reader, converting the body text with `WireShapeConverter.ToDefaultShape` before its
  first parse: `ToolLoopLatch.RefusalMessage`, `LoopAssist.ExtractErrorText` (near `:293`; its parsed node also feeds
  `PayloadFailureText.Read`, which needs no edit), `SubAgentEvalResult.TryReadSuccessData`. Text shown to the model is
  not converted.
- Done when: `Build` 0 errors; `Tests.Harness` filter
  `FullyQualifiedName~SubAgent|FullyQualifiedName~LoopAssist|FullyQualifiedName~LoopLatch` green; `Tests.Server` filter
  `FullyQualifiedName~LoopLatchTests|FullyQualifiedName~PayloadFailureTextTests` green.
- Defaults: a reader that receives a parsed node instead of text converts where the text is parsed; report it.
- Effort: S
- Done: `4cc5cefa`

### Step 8 - The sub-agent child server stays on the default shape

- Files: `RoslynSentinel.Services.Advanced/SubAgent/SubAgentChildServerLauncher.cs`,
  `RoslynSentinel.Tests.Harness/SubAgentLaunchTests.cs`.
- Depends on: 2.
- Effect: behaviour-changing only when the parent runs `single-data`.
- Change: `BuildServerArguments` adds `--wire-shape=default`; add the argument test (test table), in `Tests.Harness`.
- Done when: `Build` 0 errors; `Tests.Harness` filter `FullyQualifiedName~SubAgentLaunch` and `Tests.ModelEval` filter
  `FullyQualifiedName~KnownArgSets` green.
- Defaults: the flag beats an inherited env var, so no environment edit.
- Effort: S
- Done: `8785d9e7`

### Step 9 - Shaped goldens, round trip and reader tests

- Files: `TS/WireGoldens/WireGoldenRig.cs`, `TS/WireGoldens/WireGoldenTests.cs`, new `TS/WireShapeConverterTests.cs`,
  new `TS/WireShapeOptionsTests.cs`, new `TS/WirePathsTests.cs`, new
  `RoslynSentinel.Tests.Tools.Basic/GetLargeResultShapeTests.cs`, new `RoslynSentinel.Tests.Harness/WireShapeReaderTests.cs`,
  new cases in `RoslynSentinel.Tests.Harness/SubAgentEvalResultTests.cs`, golden files.
- Depends on: 1, 3, 5, 7.
- Effect: text-neutral.
- Change: `WireGoldenRig.StartAsync` gets `WireShapeKind? wireShape = null` and registers `WireShapeSettings` when set.
  Each shaped rig repeats its default rig's calls in order (`workspaceVersion` differs after a write).
  Record shaped goldens for: success, returned error, thrown error, one refusal, one halted call, a sequence page, a
  path page and, if Step 1 got them, an offload pointer and a cut body. A shaped golden is named `Shape.<name of the
  default golden it mirrors>`; list them in a second `ShapedGoldenNames` list, compared by the new test, and make
  `EveryGoldenFile_HasACase` check the folder against both lists together. Then the remaining rows of the test table.
- Done when: every named test green; existing golden files unchanged; each `Shape.` golden read and checked against
  Step 3's rules.
- Defaults: the round-trip test compares parsed JSON without key order; it skips the page goldens and the cut-body golden
  (their sentences and cursor are not converted back). A golden that contradicts a rule is a finding.
- Effort: M
- Done: `692a83d0`, `0a79b9d4`, `99846d74`

### Step 10 - PowerShell helper

- Files: new `scripts/roslynsentinel-wireshape.ps1`, new `scripts/roslynsentinel-wireshape.Tests.ps1`, new
  `TS/WireShapeScriptKeysTests.cs`.
- Depends on: 6.
- Effect: text-neutral.
- Change: the helper has one `$WireShapeKeys = @{ Name = 'value' }` block holding every key it reads or writes, and
  `ConvertFrom-WireShape` with Step 6's rules on a parsed object. The script test uses `Assert-That` as
  `EvalRunReader.Tests.ps1` does, on the `Shape.` and default golden files when present, else on inline samples. The C#
  test reads the helper as text, extracts that block and asserts each name and value equals the `WireKeys` or
  `WireShapeKeys` constant of the same name.
- Done when: `pwsh scripts/roslynsentinel-wireshape.Tests.ps1` exits 0; `WireShapeScriptKeysTests` green.
- Defaults: the C# test fails when the block is missing or empty.
- Effort: S
- Done: `b2b6ebe1`

### Step 11 - Scripts call the helper

- Files: `scripts/eval-review/EvalRunReader.ps1` (and its `.Tests.ps1`), `scripts/Find-OffloadedResults.ps1`,
  `scripts/Get-EditToolFriction.ps1`, `scripts/Get-NotFoundRecoveryReport.ps1`, `scripts/Get-SlipCounts.ps1`,
  `scripts/roslynsentinel-transcriptmetrics.ps1`, `scripts/roslynsentinel-movedriver.ps1`,
  `scripts/Measure-CompilationWarmup.ps1`.
- Depends on: 10.
- Effect: text-neutral for default transcripts.
- Change: each dot-sources the helper and calls `ConvertFrom-WireShape` at each place it parses a response body (several
  in `Get-SlipCounts.ps1`, `Find-OffloadedResults.ps1` and `roslynsentinel-transcriptmetrics.ps1`). The
  `successData\.(changedFiles|fullResults):0/` match in `Find-OffloadedResults.ps1` (near `:121`) also accepts `data.`.
  Add a shaped sample to `EvalRunReader.Tests.ps1`. `Get-ToolResultFormatArmTable.ps1` is covered through
  `roslynsentinel-transcriptmetrics.ps1`.
- Done when: `EvalRunReader.Tests.ps1`, `Get-SlipCounts.Tests.ps1` and `Get-RunDigest.Tests.ps1` exit 0; each other
  script runs once on an existing input with the same output before and after.
- Defaults: a script that needs a server run to exercise (`movedriver`, `Measure-CompilationWarmup`) is checked by a
  parse (`[scriptblock]::Create`) only; say so.
- Effort: M
- Done: `e1fb0ad8` (`movedriver` and `Measure-CompilationWarmup` parse-checked only)

### Step 12 - Docs and close

- Files: `docs/current/references/reference_tool_response_pipeline.md`, `reference_architecture_map.md`, the two
  proposals, `TODO.md`, this plan.
- Depends on: 1-11.
- Effect: docs.
- Change: describe the setting, the shape position, the path mapping and the converter; move the plan to `closed/`.
- Done when: `Status: IMPLEMENTED` with hashes; the TODO.md line is removed.
- Defaults: docs only.
- Effort: S

## Out of scope

- Changing the default shape; per-`_agentType` selection; an eval under `single-data`; merging relativize with offload;
  typed `WireFacts`; the envelope namespace move; AgentLoop placement.

## Design review (checklist items 1-7, 13)

1 named types: pass (`WireShape` = name plus ordered transforms; converter and prefix helper). 2 one definition: the
scripts hold key names as PowerShell literals beside `WireKeys` (Q10). 3 reuse: pass (`WireKeys`, `EnvelopeWire`, the
startup-setting pattern, `WireGoldenRig`, plan 2's emit position). 4 layering and size: pass (converter and prefix in
`Common.Envelope` because AgentLoop and the sentence builders see only `Common`; no file over 1500 lines). 5 blast
radius: pass with one prefix helper and transform-remapped path fields. 6 structured information: pass, no text
matching. 7 simplicity: simpler is a key rename with no prefix and no converter; rejected because shaped responses would
name `successData.x` and in-repo readers would misread. `--wire-shape` user: per-model shapes (owner). 13: recorded in
Q2, Q6, Q9.

## Test table

Baseline: the wire goldens at plan 2's close (52b31216), re-recorded if the legacy-deletion run changes bytes; 0 test
failures. Schema budget delta 0 (no tool description or parameter changes). No eval. Default goldens that do not exist
yet are recorded before any behaviour change: offload pointer, a cut with `omitted[]`, a path-based `GetLargeResult`
page. Script tests use the local `Assert-That` style of `EvalRunReader.Tests.ps1`, not Pester.

| Test (class.method) | Layer | Behaviour | Asserts / pass |
|---|---|---|---|
| `WireShapeOptionsTests.Configure_FlagBeatsEnv` (new) | server | Q2 setting | selected shape; unset gives default |
| `WireGoldenTests.Responses_MatchTheGoldens` (existing) | server | default unchanged | byte equality |
| `WireGoldenTests.SingleData_Responses_MatchTheGoldens` (new cases) | server | shaped success, error, refusal, halted, offloaded | byte equality |
| `SingleDataShapeTests.FailedResultObject_GoesToData` (new) | server | Q6 | `data`, top-level `errorCode`, no `message` |
| `SingleDataShapeTests.ErrorBody_FieldsMoveToTop` (new) | server | Q6 | no `data`; the error fields |
| `SingleDataShapeTests.SequencePage_IsFlattened` (new) | server | Q5, Q9 | no `envelope` key; cursor keys; `data` payload |
| `SingleDataShapeTests.StructuredPaths_UseDataPrefix` (new) | server | Q4 | `omitted[].path` starts `data.` |
| `GetLargeResultShapeTests.DataPath_PagesStoredResult` (new) | tool | Q4 | `data.x` returns the same items as `successData.x` |
| `SingleDataShapeTests.PathPage_IsFlattened` (new) | server | Q9 | top-level cursor; `data.items` only |
| `WirePathsTests.Mapping_RoundTrips` (new) | server | Q4 | leading `.`, `[`, end and comma lists map both ways; `Default` is identity |
| `WirePathsTests.FetchCall_UsesWirePath` (new) | server | Q4 sentences | the call built for `successData.items` names `data.items` |
| `WireShapeReaderTests.LatchRefusal_ShapedBody_IsDetected` (new) | harness | Q8 | same message as for the default body |
| `WireShapeReaderTests.ErrorText_ShapedBody_IsExtracted` (new; a payload-only failure with `data.detail` and no `message`) | harness | Q8 | same text as for the default body |
| `WireShapeConverterTests.ShapedGoldens_ConvertToDefaultKeys` (new) | common | Q7 | converted shaped golden equals the default golden, parsed; pages and the cut body excluded |
| `WireShapeConverterTests.DefaultGoldens_PassThroughUnchanged` (new) | common | Q7 detection | every default golden unchanged |
| `SubAgentEvalResultTests` (new cases) | harness | Q8 | same result as for the default body |
| `SubAgentChildServerLauncher` argument test (new) | service | child stays default | arguments hold `--wire-shape=default` |
| Script tests: converter, `EvalRunReader.Tests.ps1` shaped sample (new) | script | Q8 | same digest as for the default sample |

## Grounding (2026-12-13, explore-tier2 sonnet; source read, nothing built; before plan 2 landed)

Paths are relative to the repo.
- Budgeting and storing happen mainly in the marshaller inside the tool call (`ToolResultMarshaller.cs:340-400`);
  `LargeResultOffloadFilter` is the backstop. Relativize is a filter (`WirePathRewriter.cs:180-199`).
- `WorkspaceNotLoaded`, `LoopLatch` and `ArgumentValidation` sit outside both, so their bodies skip both.
- `GetLargeResult` returns a stored envelope nested under `successData.envelope` for sequence pages.
- Data paths are string values (`omitted[].path`, fetch sentences): `LargeResultHints.cs:13`, `ResultPager.cs:86,251`,
  `SequencePager.cs:88-122`, `ToolResultMarshaller.cs:321,393,507`, `AppliedChangeSummary.cs:219`,
  `ResidualMentionSummarizer.cs:43-87`, `LargeResultReader.cs:175,260,304`. `WirePathPrefix` (D56) is not built.
- Live client readers that break under `data`: `LoopAssist.cs:293`, `PayloadFailureText.cs:24`,
  `ToolLoopLatch.cs:204`, `SubAgentEvalResult.cs:183-263`.
- Scripts that break: `EvalRunReader.ps1:104`, `Find-OffloadedResults.ps1:67`, `Get-EditToolFriction.ps1:64`,
  `Get-NotFoundRecoveryReport.ps1:95`, `Get-SlipCounts.ps1:133`, `roslynsentinel-transcriptmetrics.ps1:207`,
  `roslynsentinel-movedriver.ps1:87`, `Measure-CompilationWarmup.ps1:172`.
- `WireKeys` has no `data`. `ErrorCode` is omitted when `ErrorData` exists, so a transform must hoist it.
  `OffloadPointerResult` has its own `errorData`. No shape, transform or reader type exists.
- No file in scope is over 1500 lines. No prior code attempt.
- Stale elsewhere: `AdminTools` does not read wire responses; `OutlineGrouper` owns no data path; `TODO.md:35-36` link
  the closed plan (fix at finalize).

### Re-grounding after plan 2 (HEAD `5aa3c15f`, explore-tier2 sonnet; nothing built)

- Stage order: `AgentIdentity`, `ToolCallEcho`, `ToolCallTranscript`, `ResponseEmit`, then the rest
  (`ServiceRegistrationExtensionsBasic.cs:314-358`, 537 lines). No reader outside `ResponseEmit` reads a renamed key.
- Relativize filter is now `OutcomeStages.cs:~140-189`. `ToolResultMarshaller.cs:507` is now `:511`.
  `PayloadFailureText.cs:35` is the break, not `:24`. `ToolLoopLatch.cs:206-214`.
- Path fields: `largeResult.omitted[].path` (`ToolResultMarshaller.cs:~393-535`), `successData.path` on a
  `GetLargeResult` page (`LargeResultReader.cs:100`, `~240`). Inbound `path` is taken at `LargeResultReader.cs:~177`.
- Sentences that do not go through `LargeResultHints.FetchCall` and need the prefix helper: the marshaller cut summary
  (`~375`), `LargeResultReader.cs:~93`, `188-212`, `291-312`.
- Setting pattern: `SchemaOptions.cs:21,28,122-125`; groups are found by reflection. Test hosts parse no args, so the
  golden rig takes a per-rig DI override.
- Launcher args: `SubAgentChildServerLauncher.cs:64-79`; tests `Tests.Harness/SubAgentLaunchTests.cs:254,271`.
- More script read sites: `Find-OffloadedResults.ps1:121,124`, `Get-NotFoundRecoveryReport.ps1:203`;
  `Get-ToolResultFormatArmTable.ps1` reads through `roslynsentinel-transcriptmetrics.ps1`.

## Overlap

- Plan 2 landed, Step 6 (transport and emit) included (peer note, 2026-12-14; close 52b31216,
  [plan](plan_result_envelope_step8_typed_stages.md)): filters are in `Server.Advanced/Response/` behind one
  composed SDK filter, `ResponseEmit` writes the stamps, serialization stays in the tool call, the latch still reads text.
  Nothing slipped to this plan.
- At approval the legacy toolset deletion run holds the writer slot and edits server registration and toolset files;
  no step here edits any of them. Start when the dispatcher holds the writer slot.
- Implementation is assigned to the session "result envelope step 8 p3 implementation" (peer note, 2026-12-14).

## Risks and open decisions

- The offload pointer, omitted-cut and path-page golden triggers have not been run (Step 1).
- Page flattening keys on the `GetLargeResult` tool name and `EnvelopePageResult` fields, read from source only.
- Under `single-data` the sentences of a cut body name `data.x`; the converter maps path fields back, not sentences.

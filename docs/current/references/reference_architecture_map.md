# Reference: RoslynSentinel architecture map (where things live, how a call flows)

**Status:** CURRENT 2026-10-09; the "Write chokepoint" order and the stale-read and session-halt/drift paragraphs were re-verified 2026-11-09 (plan_stale_read_guard_followups steps 1-9h, including the F7 cross-process write lock, fold-on-read and the lock-order rules in "Write chokepoint"). Verified against source on the first date; cites symbols, not line numbers (lines drift). Sections marked "not re-verified" were carried from older docs.

## Purpose

Read this before changing server source. It answers "which file owns X" and "what happens between
a tool call arriving and bytes landing on disk" so you do not have to search. It is an index of
pointers: open the cited file for detail, and trust the source over this doc if they disagree
(then fix this doc). Standing rules and gotchas live in CLAUDE.md; this is the map.

## How it works

### Layers and projects (one-way: Common <- Git <- Engines <- Services <- Tools <- Rendering <- Server)

The `Services` layer (layering proposal, D-Q49) sits between Engines and Tools: `RoslynSentinel.Services.Core` and `RoslynSentinel.Services.Basic` exist since Phase 4.1; `RoslynSentinel.Services.Advanced` holds the Advanced services and `RoslynSentinel.Services.SubAgent` the sub-agent logic.
The tool hint types are in `Tools.Core/Hints` (namespace `RoslynSentinel.Tools.Core.Hints`, moved by Phase 6e). A `using` of a
`Services` namespace in `Common`, `Git` or `Engines.*` is a violation that `LayeringRatchetTests` counts; `docs/known-services-namespace-users.txt` lists those
below-layer users and only shrinks (no entries since Phase 6e).

| Layer | Projects | Owns |
| --- | --- | --- |
| Common | `RoslynSentinel.Common` | Workspace interfaces (`IWorkspaceManager` and its narrower contracts), result types, filters' helpers; the git seam (`IRepoQuery`/`RepoQueryProvider`, `IRepoProbe`) that Common code calls instead of the git readers; the per-call ambient context in `CallContext/` (`OperationContext`: caller identity, operation name and id, not-found slots, edit effects, write state, changed files; the derived `ToolCallContext` with the delivery members `Arguments`, `Response` and the detached payloads is in `Server.Advanced/Delivery/`, and `ToolCallContextReferenceRatchetTests` holds that no lower layer names it); `CallGuards/` keeps the breaker contracts, halt facts and `LoopLatchRefusal` (the loop-latch refusal marker and body readers, which `AgentLoop` also reads). The hub-family files that stay here are listed with their holders in `docs/known-common-hub-stayers.txt`. 160 `.cs` files on 2026-12-25 (after Phase 6e), none in the root namespace. Four groups are interim: wire JSON knowledge (`Envelope/WireKeys`, `WirePaths`, `WireShape*`); the large-result store (`Paging/LargeResultHelper`, `OmittedPart`, `SequenceDescriptor`, `SequenceKind`, `PagingOrder`); text that lower layers throw (`Lookup/DocumentLookup`, `EditApplication/WriteRefusalText`, `ResultContract/ToolErrorDetail`); tool-surface names and child process (`ToolSurface/`, `ChildProcess/`) |
| Git | `RoslynSentinel.Git` | Git plumbing (`IGitReader` and its CLI/libgit2/fallback readers, `GitProcess`, hooks, commit routes, warmup), the Git engine `GitEngine` behind `IGitOperations` with its result DTOs and `GitHint` facts (`GitResult.Facts`; no tool names in the facts, `RoslynSentinel.Rendering/GitHintRenderer` turns them into next-call hints), `GitRootLocator` (finds the repository root or throws `GitFailedException`), the `Worktrees/` harness and the Git enums (`Vocabulary/`). Namespaces are `RoslynSentinel.Git` and, for the harness, `RoslynSentinel.Git.Worktrees`. The only `LibGit2Sharp` reference |
| Engines.Core | `Engines.Core` | The engine-layer foundation, sliced vertically (roadmap Q18, 2026-12-17): simple navigation (`SymbolNavigationEngine`, `UsageTargetResolver`, `SnippetSymbolLocator` and their result types), the outline files (`OutlineWalker`, `OutlineGrouper`, `OutlineKinds`, `OutlineDeclaration`, `OutlineItem`, `OutlineTypeItem`), the impact-analysis files (`ImpactAnalyzer`, `ConstructionSiteFinder`, `SkippedCallSite`, `ImpactReport`, `ReferenceInfo`), `SymbolSearchResult`, `TypeMembersResult`, `MemberSourceViewResult` and `ProjectDependencyReport` (all in `Navigation/`), not-found messages and shared support, plus logic both engine flavors use. One folder and one namespace per area: `CompilationWarmup/`, `Navigation/`, `NotFound/`, `Resolution/`, `SnippetMatching/`, `Support/` (`RoslynSentinel.Engines.Core.<Area>`), plus the hub-family folders moved from `Common` (phase 6c): `EditApplication/` (validate-then-apply wrapper, validation, edit result types), `LineEndings/` (EOL policy, resolver, writer), `OperationLedger/` (operation blobs, `ScopedOperationLedger`), `Snippets/` (diff and near-miss code), `WorkspaceManagement/` (`CompilationWarmupOptions`, `DriftHint`), `Lookup/` (with the symbol wire resolver), `NotFound/` (with the not-found text and hint facts); `Vocabulary/` holds the engine enums, and `Support/` also `WirePathRewriter` and `WirePathOptions`. References only `Common`. Admission (Q46 with Q18): foundation code, or engine logic that both engine flavors or an engine and a tool project use, with no MCP type, no tool name and no tool-surface check; other code with one flavor as its only user stays in that flavor; data types with users below the engines stay in `Common`. Tool-name strings in the lifted files and in snippet matching are a recorded temporary exception (Q18b) until the roadmap's engine-text work removes them |
| Engines.Core.Workspace | `Engines.Core.Workspace` | `PersistentWorkspaceManager` and the files only it uses (write lock, breakers, rate limiter, EOL pre-pass, watcher and reload helpers, state helpers `FileBaseline`, `DriftList`, `PendingFoldQueue`, `WorkspaceLoadTracker` and `PathKeys`, observed-hash ledger, `OpenerTrackingLedger` (scoped operation ledger, wraps `ScopedOperationLedger`), edit-effect seeder). References only `Common` (the interfaces stay there); `Engines.Basic` references it. Holds the MSBuild packages, which `Common` must not reference (`LayeringRatchetTests`) |
| Engines | `Engines.Basic`, `Engines.Advanced` | Roslyn analysis/refactoring logic. Target: no MCP types. Services and engines no longer build `SentinelCallToolResult` (ratchet baseline `docs/known-envelope-references.txt` is empty); No project below the tools builds `ToolCallHint` values (`docs/known-engine-tool-names.txt` is empty since Phase 6e); engines report typed facts ([proposal](../proposals/proposal_engines_report_facts_tool_layer_writes_text.md)) |
| Engines.BuildTest | `Engines.BuildTest` | The Build and RunTest area: `BuildEngine`, `TestRunEngine`, `BuildIsolation`/`BuildGate`, `TestInstanceLauncher` and their result types, registered by `AddRoslynSentinelEnginesBuildTest`. References `Common`, `Git` and `Engines.Core` only, no Basic project (`FlavorReferenceRatchetTests`); `MsBuildPins`, `SolutionRestore` and `TestProjectDetector` are in `Engines.Core` (`Support/`). Its slow tests are `Tests.Tools.Basic.BuildRunTest` |
| Engines.Analysis | `Engines.Analysis` | Investigation code: usage queries, type consumers, control and data flow, metrics (still empty), registered by `AddRoslynSentinelEnginesAnalysis`. References only `Common`, `Engines.Core` (`AreaEngineReferenceRatchetTests`). Tests: `Tests.Engines.Analysis` |
| Engines.Modernization | `Engines.Modernization` | Changes code to a newer idiom with the same behaviour (`SyntaxUpgradeEngine`, `BackgroundServiceModernizationEngine`, the switch/foreach pre-flight `PatternConversionAnalysisEngine`), registered by `AddRoslynSentinelEnginesModernization`. References only `Common`, `Engines.Core` (`AreaEngineReferenceRatchetTests`). Tests: `Tests.Engines.Modernization` |
| Engines.RoslynFeatures | `Engines.RoslynFeatures` | Trial home (plan D13, layering exception) of the Roslyn Features host adapter: MEF provider host, changed-solution converter, refactoring/code-fix/analyzer runner, ExtractInterface by reflected options; the only `Microsoft.CodeAnalysis.CSharp.Features` reference. References only `Common`; only `Tools.Experimental` and its test project reference it. Its contents are rehomed to proper layers if the trial passes (TODO.md) |
| Services | `Services.Core`, `Services.Basic`, `Services.Advanced`, `Services.SubAgent` | The tool-layer text and result building that engines must not own. `Services.Core -> Common, Engines.Core`: `ToolErrorMapper` (attaches exception facts to `ResultError.Facts`, renders nothing), the navigation services in `Navigation/` (`SymbolNavigationService`, `WorkspaceReadNavigationService` and their helpers, such as `SearchRetryProbe` and `MemberSourcePaging`) and their result types (beside the services and in `Data/`), and the service enums (`Vocabulary/`). `SearchService` and `SymbolRelationshipService` stay in `Services.Basic/Navigation`. `Services.Basic -> Services.Core, Engines.Basic`: the Basic `*Service` classes with their helpers (and, from phase 6c, `EditApplication/UndoLastOnlyGuard`, `Snippets/BatchFailureMessage`, `BatchSnippetMiss`, `ReplaceSnippetResult` and `WorkspaceManagement/DriftMessages`; `Services.Core` likewise holds `OperationLedger/OperationDetailResult`), one folder and namespace per area (`Refactoring`, `Navigation`, `FileEdits`, `GitOps`, `BuildTest`, `ProjectAdmin`, `Docs`). Engines report typed facts (`IEngineHint`, `IHasFacts` in `Common/EngineHints`); a service copies them onto its result or error, and `Rendering` turns them into sentences. `Services.Advanced -> Services.Core, Engines.Core, Engines.Advanced, Engines.Analysis, Git`: the Advanced `*Service` classes (areas `Asyncify`, `Scan`, `Refactoring`, `Generation`, `Analysis`), which return domain results or throw `ResultErrorException`. `Services.SubAgent -> Common`: the `SubAgent` and `SubAgentEval` services, their result records and run naming. The model loop, child server and worktree sit behind `ISubAgentHarness`/`ISubAgentSession` (`SubAgentContracts.cs`), which this project owns; a failed run is reported as the `SubAgentRunFailedHint` fact |
| Tools | `Tools.Core`, `Tools.Basic`, `Tools.Advanced`, `Tools.Experimental`, `Tools.SubAgent` | `[McpServerToolType]` classes; `Tools.Basic` also holds its DI registration file (its `*Service` classes are in `Services.Basic`, the Advanced ones in `Services.Advanced`), which also registers the `Services.Core` navigation services and the `Tools.Core` tool classes. The `Search` tool has its own class, `SearchTools` (`Tools.Basic`). `Tools.SubAgent -> Common, Tools.Core, Services.Core, Services.SubAgent, SubAgent.Harness` holds the `SubAgent` and `SubAgentEval` tool classes and constructs the harness. `Tools.Core` declares the navigation tool classes `SymbolNavigationTools` and `WorkspaceReadNavigationTools`, holds code shared by the other `Tools.*` projects (`ToolCall.RunAsync`) and references only `Common` and `Services.Core`; its `Hints/` folder holds `ToolCallHint`, `ToolSignatureCatalog`, `ToolParameterSpec`, `ToolGuidanceCollector` and `LargeResultHints`; its `Metadata/` folder holds the tool attributes (`Produces`, `Consumes`, `ExternalInputRequired`, `SupportsBatching`) and `DataTag`; its `CallArgs/` folder holds the call args of `WorkspaceReadNavigationTools` (`GetFileOutlineCallArgs`, `GetMethodSourceCallArgs`, `GetOperationDetailCallArgs`, `ListAllCallArgs`) and the server-control call args (`McpServerControlCallArgs` with the `McpServerControlOperation` enum, `McpServerStatusCallArgs`, `ResetMutationBreakerCallArgs`), which `Rendering` and the server need, plus the `IToolCallArgs`/`CallArg` contract; its `Envelope/` folder holds `SentinelCallToolResult`, `LargeResultInfo`, `IErrorItemsEnvelope`, `PagingHints`, `OversizeUnitSignal` and `DetachedPayloads`; its `CallGuards/` folder holds `UnrecoverableBreakerAttribute` and `UnrecoverableBreakerAccess` (the attribute that marks a tool as allowed during an unrecoverable halt; no MCP SDK use, the reflection over it is `UnrecoverableBreakerPolicy` in `Server.Advanced`) |
| Rendering | `Rendering` (`RoslynSentinel.Rendering`) | Turns typed facts into hints and sentences, between Tools and Server; references `Tools.Basic`, `Tools.Advanced`, `Services.SubAgent` and `Engines.BuildTest`. One `FactRenderer<TFact>` per fact type (`DocHintRenderer`, `ThreadSafetyHintRenderer`), `FactRenderDispatcher` (fact type -> renderer), `CallBuilder` (callable check and the one sentence form), `CandidateCallRenderer` and `CandidateRowRendering` (the ready retry call on each `AmbiguousCandidate` row), `RenderContext` (which also carries the found solution candidates for the not-loaded hint), `HintGaps` and `AddRendering()`. Renderers name tools through the `<Tool>CallArgs` types in `Tools.*` (contract: `Tools.Core/CallArgs/`, namespace `RoslynSentinel.Tools.Core.CallArgs`). It reads no ambient call context |
| Server | `Server.Advanced` (the only server project; the former `Server.Basic` was folded in) | Entry points, arg parsing, mode resolution, DI + request filters, and the server-control tools in `Server.Advanced/ServerControl/` (`ServerStatusTools` `McpServerStatus`, `McpToolSearchTools` `McpToolSearch`, `ToolsetControlTools` `McpToolsetControl`, `ServerControlTools` `McpServerControl`, `LargeResultTools` `GetLargeResult` with `LargeResultReader`), the opt-in loop latch (`ToolLoopLatch`, `LoopLatchAgentState`, `LoopLatchOptions`; the refusal text and the `ReadTools` list name tools) and `UnrecoverableBreakerPolicy` (computes the allowed-tool set by reflection over the MCP SDK tool attributes); result delivery (`Delivery/`: `ToolCallContext`, `ToolResultMarshaller`, `RenderingResultMarshaller`, `EnvelopeWire`, the call transcript; `Response/`: the response stages, `ErrorPolicyClassifier`, `ErrorPolicyIntentTable`, `HaltInfo`; `Llm/LmStudioClient`; `Telemetry/`: `ToolTelemetry`, `ToolTelemetrySnapshot`, `ToolTelemetryFlusher`; `Lifecycle/StoppedByScriptMarker`; `Paging/`: `ResultPager`, `SequencePager`, `OffloadPointerResult`) and the tool surface (`ToolSurface/`). No engine logic, and no tool that works on a solution |
| Harness | `AgentLoop` (`RoslynSentinel.AgentLoop`), `SubAgent.Harness` (`RoslynSentinel.SubAgent.Harness`), `Utilities.PlanStepRunner` | `AgentLoop`: the agent-loop harness (runner, transcript, `LmStudioAgentClient`, tool hosts, run archive); references only `Common`. `Utilities.PlanStepRunner`: plan-step runner exe; references only `Common`, `Git` (worktree harness) and `AgentLoop`. `SubAgent.Harness -> AgentLoop, Services.SubAgent, Common, Git, Engines.Core`: the `ISubAgentHarness` implementation (child server launcher, model loop, child `Build`/`RunTest` and their JSON reading, worktree step). Consumers of `AgentLoop`: `SubAgent.Harness`, `PlanStepRunner` and test projects, nothing at or below `Services.*` (`AgentLoopReferenceRatchetTests`); `LoopLatchRefusal` (the loop-latch refusal marker and body readers) and `ErrorPolicyDocument` stay in `Common` (server-side) |

Sibling projects cannot see each other (`Tools.Advanced` cannot reach `Tools.Basic`; `Engines.Basic`
cannot reach `Engines.Advanced`): shared helpers go one layer down. Advanced is additive, not a fork.
`Engines.Advanced`, `Services.Advanced`, `Services.SubAgent`, `SubAgent.Harness`, `Tools.Advanced`, `Tools.SubAgent`, `Tools.Experimental`, `Engines.BuildTest`, `Services.Core` and `Tools.Core` reference no Basic
project (`FlavorReferenceRatchetTests` in `Tests.Ratchets` fails if one does); a Basic engine member that Advanced still needs
(`ExtractMethodSafeAsync`) sits behind `IMethodExtractor` in `Engines.Core`, and the server registers Basic before Advanced. Meta-tools (tools that rewrite this repo's own conventions) go in `*.Meta` namespaces (none exist now). End state of every layer: "Target state" in
[plan_roadmap_layering_and_project_splits.md](../plans/plan_roadmap_layering_and_project_splits.md). Tests: `Tests`, `Tests.Engines.Core`, `Tests.Engines.Basic/Advanced`, `Tests.Common` (write pipeline, EOL, config, error types),
`Tests.Ratchets` (source scanners), `Tests.Services.Basic/Advanced` (service tests, held by `ServiceTestPlacementRatchetTests`), `Tests.Tools.Basic/Advanced/Experimental`, `Tests.Tools.Basic.BuildRunTest` (Build/RunTest, BuildTest engine), `Tests.Server`,
`Tests.Battery.Basic/Advanced`, `Tests.ModelEval` (scenarios, graders, offline tests), `Tests.ModelEval.ErrorVariants`
(error-variant replay pipeline), `Tests.ModelEval.Live` (every live-model fixture; excluded from the default
`Invoke-WorktreeTests.ps1` run), `Tests.Harness` (model-free harness tests: SubAgent tool, PlanStepRunner), `Tests.Asyncify`, `Tests.Git` (the Git OutOfProcess fixtures and Git tool-level tests; flat folder,
namespace `RoslynSentinel.Tests.Tools.Basic` kept), `Tests.Git.ProcessState` (the Git fixtures that mutate
process-wide state: env vars, libgit2 global config; own test process; four helper files linked from `Tests.Git`).

Tool-class shapes vary: some tools are a thin class over an `*Service` (e.g. `WorkspaceReadNavigationTools` ->
`WorkspaceReadNavigationService`; `RefactoringStructuralTools` -> `RefactoringStructuralService`;
`WholeFileWriteTools` -> `WholeFileWriteService`), others hold engines and the workspace manager directly
(e.g. `AsyncifyTools`).

### Startup flow (`Server.Advanced/ServerStdio.cs` `Startup`)

1. `ServerStartupHelpers.ParseArgs` -> modes, include/exclude tools, solution path.
2. `*Options.Configure(args)` for each static options class (`LlmOptions`, `ReplaceSnippetOptions`, ...).
3. `HandleListTools` (`--list-tools`, exits) and `HandleNoActiveTools` (exits with guidance).
4. Host build with `EnableValidateOnBuild`: a bad DI graph fails here, not at first tool call.
5. `AddRoslynSentinelEnginesBasic/Advanced` (engine singletons), then `AddMcpServer`, transport,
   then `AddRoslynSentinelToolsBasic/Advanced` (tool classes + request filters).
6. `SmokeResolveToolTypes`.
7. `PostStartupActions.Schedule` (both transports): the one place for work that must not delay the first answer.
   It registers the optional solution load now (status `Loading`, so early calls wait) and runs after
   `ApplicationStarted`: the load itself, the git backend warm-up and `ConsoleMode.WriteStartupDump`
   (`tool_list_<toolset>.json` and `tool_list_simple_<toolset>.json` in `ServerInstancePaths.Current.WorkingDir`).
8. `host.RunAsync()` starts the hosted services; `Server.Advanced/ToolSurfaceStartup.cs` takes the first
   tool-surface snapshot (`ToolSurfaceController.Refresh("startup")`), after `ApplyStartupToolsets`
   (`--additional-tools`). Test hosts share this step, not steps 1-7.

Other startup args (own parsers in `ServerStartupHelpers`, not `ParseArgs`): `--transport=stdio|http`,
`--port=N` (0 = OS-assigned; the HTTP host prints `listening: http://127.0.0.1:<port>/mcp`, not first on
stdout), `--bind=loopback|any` (default loopback), `--respawn=auto|none` (default: stdio auto, http none;
selects the `StopServer` text), `--log-dir`, and `--working-dir=<path>` (`Common/Paths/ServerInstancePaths`: logs,
`crash.log`, tool dumps, `stopped-by-script.marker`; default = the binary folder, marker in its parent).

### Tool registration: one place

The class: `[McpServerToolType]` with `[McpServerTool(Name = ...)]` methods, in a `Tools.*` project (server-control
tools: `Server.Advanced/ServerControl/`, namespace `DeclaredToolCatalog.ServerControlNamespace`). Nothing else
(a new `Tools.*` project also needs a `<ProjectReference>` from `Server.Advanced` and an anchor type in
`DeclaredToolCatalog`):
`DeclaredToolCatalog` (`Server.Advanced`) finds every such class in the `RoslynSentinel.Tools.*` assemblies and the
server assembly by reflection (`BasicTypes` = `Tools.Basic`, `Tools.Core` and the server-control namespace),
`AddRoslynSentinelToolsBasic`/`Advanced` register each as a singleton (so `ValidateOnBuild` checks its
dependencies) with one `ToolSurfaceStartupRequest` per flavor, and `ToolRegistry` (`Server.Advanced/ToolSurface/`) builds every
tool once through `CreateSentinelTool` (the schema-patch pipeline, see "Tool surface" below), ordered by tool name
(ordinal; this is the `tools/list` order).

The exposed surface is the registry filtered by one live name set, `ToolSurfaceFilter`. `ToolSurfaceStartupPopulation`
(an `IPostConfigureOptions<McpServerOptions>` singleton) adds the enabled tools to every `McpServerOptions` it sees,
on every options build (HTTP builds one per request or session), so a runtime change is visible on the next
`tools/list`. The collection is always created, empty when no tool is selected. The HTTP host
(`McpHttpTransportSetup`) then swaps in the singleton options' collection, so every session shares one live
collection and `initialize` clients get `tools/list_changed`.

**Toolsets are JSON files** (`Server.Advanced/ToolSurface/Shipped/*.json`, embedded; or `--toolset-file=<path>`): `tools`,
`exclude`, `extends`; entries are tool names, class names or `"*"`. `ToolsetResolver` computes the enabled names;
excluded names are locked (cannot be enabled at runtime). Startup flags: `--toolset=<shipped name>`,
`--toolset-file=<path>`, `--tools=<a,b>` (exactly one; resolution runs in `ToolSurfaceSettings.ResolveSurface`, a
failure halts the server to `McpServerStatus` only). Giving none of the three, or a removed startup flag, is
such a failure and names the replacement (`RemovedFlag` on `ToolSurfaceSettings`). `--additional-tools=<names>`
switches further tool, class or toolset names on at startup. `claude-lean` is `claude-lean.json`
(`McpToolsetControl` is listed there).
The subagent child (`subagent-child`), PlanStepRunner (`planstep-runner`), ModelEval (`eval-lean` plus additions
built in code, `Tests.Harness/ModelEvalSurface`) and test instance launches (`toolset`/`tools`) choose their
surface this way; no client filters a tool list.
At runtime `McpToolsetControl(names, enabled)` calls `ToolsetService` -> `ToolSurfaceController.ApplyNames`, the only
runtime writer of the collection; each entry is a tool, a class or a toolset name (in that precedence).
`docs/generated/toolsets/<name>.txt` lists each shipped toolset's resolved tools. To make a tool reachable in
claude-lean, add its name to `claude-lean.json` (always on) or leave it for `McpToolsetControl(names)`.

Ground truth for "does this tool exist / is it gated": `McpToolSearch(mode: showList)`.

### Tool surface (`Server.Advanced/ToolSurface/`)

Since 2026-12-23 (plan_sdk_free_below_tools) nothing at or below `Services.*` references the MCP SDK and `Common.csproj` has
no SDK package (ratchets `SdkReferenceRatchetTests`, `ProjectDirectionRatchetTests`, `AgentLoopReferenceRatchetTests`; allowlist
`docs/known-sdk-references-below-tools.txt`, empty since Phase 6f; `AgentLoop` and `SubAgent.Harness` are MCP clients and are not scanned). The SDK-bearing closure
(`SentinelToolFactory`, `SentinelToolBoundary`, `McpToolSchemaPatcher`, `ToolSignatureCatalogReflection`, `ToolsetService`,
`IToolFailureMapper`, `ToolRegistry`, `ToolSurfaceController`, `ToolSurfaceStartupPopulation`, `IToolSchemaPatch`,
`DefaultToolSchemaPatches`, `TextRewriteToolSchemaPatch`, `StrippedToolParameters`) lives in `Server.Advanced/ToolSurface/`.
The rest of the surface (`ActiveToolSurface`, `ToolSurfaceFilter`, `ToolsetResolver`, `ToolsetModels`, `ParameterRules`,
`ParameterSurface`, snapshot and startup request types, `Shipped/*.json` toolsets) followed on the same day (roadmap slice
6d); `HintGaps` is in `Rendering`, and only `ToolSurfaceNames` and `ToolSurfaceSource` stay in `Common/ToolSurface/`.
`ToolCallHint` is in `Tools.Core/Hints` (Phase 6e) and reaches the SDK-backed catalog through one static hook (`FallbackCatalogFactory`)
installed by `ToolSurfaceHooks.Install()` at tool registration; unset, it defaults to empty (tests outside `Tests.Server`
that need it install the hook or a fixture catalog). `McpProgressAdapter` lives in `Tools.Core`; services take
`IProgress<EngineProgress>`. `WireJson` (`Common/Envelope`) is the SDK-free wire serializer definition.

- `ToolSurfaceController` (DI singleton) builds an immutable, versioned `ToolSurfaceSnapshot` from the live
  `McpServerOptions.ToolCollection`: per tool its class, origin (`Startup` or `RuntimeToolset` plus the set),
  listed and hidden parameters, a schema fingerprint and the ordered patch names. It refreshes at startup
  (hosted service, above), on every `ToolCollection.Changed`, after a real apply (trigger `toolsApplied`), and
  lazily on first read. The version moves only when the fingerprint changes.
- Runtime switching: `ApplyNames` adds or removes the named tools in one deferred-`Changed` scope (one
  `tools/list_changed` per real call) through the `ToolSurfaceFilter`. A tool enabled beyond the filter's startup
  set has `RuntimeToolset` origin and is listed in `RuntimeToolNames`; its `ToolSet` is the toolset name the
  call asked for, if any (the attribution behind `exposedBy`). `ToolsetService.SetEnabled` (called by
  `McpToolsetControl`, `--additional-tools` and tab-state restore) delegates to it. Lock order is `_applyGate -> _lock`;
  `Refresh` never takes `_applyGate`.
- `McpServerStatus` reads it (`toolSurface.surfaceVersion/surfaceTrigger/schemaPatches`, tool counts) and so does
  `McpToolSearch` (per-tool `exposedBy`, hidden parameters):
  a tool counts as active only if it is in the live collection. Before the first snapshot it falls back to the
  declared-tool rule.
- Schema patches are `IToolSchemaPatch` implementations (`Name`, `Order`, `Apply`), resolved from DI as an
  ordered collection (Order, then Name). The defaults (`DefaultToolSchemaPatches.All`: ConsumesTags 100,
  BatchItemFields 200, ReplaceSnippetLimits 300, HiddenParameters 400) are registered as instances in
  `AddRoslynSentinelToolsBasic`; with none registered, or no service provider (`ToolSignatureCatalogReflection`),
  `CreateSentinelTool` applies the defaults, so "no patches" is not expressible.
- Parameter rules (`ParameterSurface.cs`, `ParameterRules.cs`) are a controller input: one `ParameterSurface`
  singleton per host (`TryAddSingleton(_ => ParameterSurface.FromStartup())` from `--schema-profile`/`--hide-params`,
  where a `Tool.param` entry hides that parameter on that tool only); a host or eval harness overrides it by
  registering its own first (`ModelEvalMcpEnvironment` registers a Harness-layer surface hiding `validateOnApply`).
  `HiddenParametersPatch` reads it through the services overload `IToolSchemaPatch.Apply(tool, method, services)`
  and records what it stripped per tool instance (`StrippedToolParameters`); the snapshot carries `Parameters`,
  `HiddenParameterGroups` (hidden names grouped by winning rule) and `UnmatchedHideRules`; the call-time validator
  accepts a hidden name by reading the snapshot row.
- Call-time readers: the validation filter captures one snapshot per call (`ToolSurfaceController.CurrentIfBuilt`;
  a version-0 snapshot counts as none) and passes it to every `ToolArgumentValidator` pass; the validator caches
  schemas per snapshot instance, so a toolset toggle or a second host in the same process never sees a stale
  schema and tests need no reset. `ToolCallHint` reads hidden parameters from its own catalog (`ToolSignatureCatalog`,
  built from the same patched schemas). There is no static hidden-name registry any more.
- `ActiveToolSurface` is bound to the live snapshot (`WithLiveSnapshot`), and `IsCallable` counts runtime-enabled
  toolset tools as callable (R8 fixed 2026-11-24, e622f7cb, b4661b98).
- Hint dead-end checks (roadmap Phase 5.0, [plan](../plans/closed/plan_dead_end_checks.md)): `FactRenderDispatcher` classifies a
  fact that renders zero hints as a surface gap or a missing hint (`IHintGapRecorder`, `McpServerStatus` `toolSurface.hintGaps`);
  `NextSteps.Pending` marks known gaps in renderers (`docs/generated/hint_gaps.md`); `SharedFactSurfaceCheck` runs at startup and on
  toolset change (`ToolSurfaceStartup`); `TargetNotFoundHint` (attached in `ToolErrorMapper`) is the generic not-found fallback.
- Not yet on the snapshot: the live per-host hint catalog and population of the collection by the controller (stage F); see
  [proposal_tool_surface_controller.md](../proposals/proposal_tool_surface_controller.md).
- Hand-kept tool lists: facts about tools beyond the method and `[McpServerTool]` live in separate tables, each with its own guard or none:
  `Server.Advanced/ToolSurface/Shipped/*.json` (toolsets), `ToolClassRegistry.OptInClasses`/`AlwaysOnToolClasses` (classes `*` skips / selected in every launch), `ErrorPolicyIntentTable`
  (lookup or edit),
  `SubAgentChildServerLauncher.ExcludedToolClasses`. What each stores, its readers and guards, and what reflection could derive instead:
  [finding_hand_kept_tool_classification_lists.md](../findings/closed/finding_hand_kept_tool_classification_lists.md).

### Request pipeline (`WithRequestFilters` in `AddRoslynSentinelToolsBasic`)

Every tool call runs through one SDK call-tool filter, `ResponsePipeline.Compose` over an ordered `ResponseStage` list
(`BuildCallToolFilterRegistrations` in `Server.Advanced/ServiceRegistrationExtensionsBasic.cs`, first is outermost: 18
fixed stages plus the optional NearMissRecord and ErrorPolicy; one is the opt-in `--loop-latch`,
`Server.Advanced/ToolLoopLatch.cs`; one is the always-on call transcript, `Server.Advanced/Delivery/ToolCallTranscript.cs`).
The stage classes are in `Server.Advanced/Response/`. The halt, workspace-stale and transport stamp stages only record on
`ResponseTransport`; the `ResponseEmit` stage, just inside the transcript, writes them into the text and then applies the
`--wire-shape` shape (`single-data` renames keys; client readers convert back with `Common/Envelope/WireShapeConverter.cs`).
Stages work on the
request and serialized text; `ResponseRead` also gives them the failure flag and error code from the typed envelope
(`ToolCallContext.Response`), with the text as fallback. Inside the stages, `ToolResultMarshaller` turns the typed result
into the response text at the SDK's `MarshalResult` hook, and owns the size budget, offload and paging. The stage list,
the marshaller's decisions and `GetLargeResult` paging are in
[reference_tool_response_pipeline.md](reference_tool_response_pipeline.md).

Hint sentences and candidate-row calls are rendered at two points only, both above the tools (`Common` and below leave the rows raw). Returned results (including caught and folded errors, whose facts
sit on `ResultError.Facts`): `RenderingResultMarshaller` wraps `ToolResultMarshaller`, adds `NextCall` entries to a success envelope's
`hints` (from its `IHasFacts.Facts` and from `OtherDataItem.Fact` of its `OtherData`), appends sentences to an error message and fills candidate rows. Thrown exceptions: `CallToolFailureHandler` (`RenderFacts`) appends them. Both pass
the `ActiveToolSurface` explicitly, so an uncallable tool yields no hint; mode `off` renders nothing. Check:
`FactRendererCoverageTests` (every fact type has exactly one renderer) and `RenderSeamTests`.

One outgoing-message filter sits beside them (`AddResponseGatedExitMessageFilter`, `WithMessageFilters` / `AddOutgoingFilter`, also in
`AddRoslynSentinelToolsBasic`, so both flavors and both transports get it): it sends every outgoing JSON-RPC message through the rest of the pipeline
and, when the message answers the request id that `McpServerControl(StopServer)` registered on `Server.Advanced/Lifecycle/ResponseGatedProcessExit.cs`, exits the process
~200 ms after the write (a 10 s fallback timer exits anyway if the response is never seen). The tool builds its whole response before registering,
and the blind-timer `ProcessExitScheduler` remains only for `IdleRestartMonitor`.

A tool may return its plain result or throw. `SentinelToolFactory`'s `ErrorRouteAIFunction` and `PlainReturn` build every
response: a thrown error is mapped by `IToolFailureMapper` (`ToolFailureMapping.Map`), and both paths go through the same
marshaller. Converted tools (all but the ones in `docs/known-envelope-returning-tools.txt`, 11 methods on 2026-12-18) return the
plain `Task<T>`; the rest still return `SentinelCallToolResult<T>` (`Tools.Core/Envelope/SentinelCallToolResult.cs`) with
`IsError=true`, which `ToolCall` (`Tools.Core/ToolCall.cs`) builds; see the CLAUDE.md rule on `ResultError`. Their tool classes still
build their service from engines in the constructor and hold an unused `_logger` (constructor-injection cleanup, INBOX).

### Workspace manager (`Engines.Core.Workspace/PersistentWorkspaceManager.cs`)

One singleton; `ISolutionProvider`, `IWorkspaceManager`, `IWorkspaceReader` all resolve to it
(`AddRoslynSentinelEnginesBasic`). It holds the in-memory `Solution`, a `DebouncedFileWatcher` (`_fileWatcher`, beside it in `Engines.Core.Workspace`: the
`FileSystemWatcher` set, filters, trailing-edge timer and the latched overflow/errored faults read through `TakeFaults`,
`RestoreFaults` and `HasPendingOverflow`; PWM gives it `AcceptWatcherEvent` and the coordinator's `OnDebounceElapsedAsync`; see
`reference_file_watcher_and_drift_detection.md` section 1), five state helpers beside it in `Engines.Core.Workspace` (`FileBaseline.cs`, `DriftList.cs`, `PendingFoldQueue.cs`, `WorkspaceLoadTracker.cs`, `PathKeys.cs`: `FileBaseline` holds the content hashes, the BOMs and the expected-write registry, `DriftList` is the drift list `ExternalFileDrift` shows, `PendingFoldQueue` holds the paths waiting for a fold, `WorkspaceLoadTracker` holds load state, the reload failure, the background-reload flag, the edge-gate lease and the fold sets (reached through `LoadTracking`, typed `IWorkspaceLoadTracking`; `EditAttributionState` holds the attribution ledger and edit-effect index, reached through `EditAttribution`, typed `IEditAttributionState`; it also owns the edit-attribution rules `FindForeignWritesSince`, `RecordAttributions` and `CommitEffects`; the guard methods live in `WriteChokepoint`), `PathKeys` is the shared path key; all are keyed by `FilePathWrapper`; `_sessionHalted` no longer exists), three role helpers beside it (`SolutionReader.cs`: the read side of the solution; `WorkspaceStartupMaintenance.cs`: startup maintenance; `DocumentFolder.cs`: fold-on-read, flush and the in-memory document updates, reading the watcher overflow through `() => _fileWatcher.HasPendingOverflow`; the PWM members of those names are forwarders), the kernel's lock-root state (`WorkspaceKernel.WriteLockRoot()` and the `TestSolutionRoot` seam; the kernel offers a swap primitive only), four loader-side helpers beside it (P6b; the PWM members of those names are forwarders): `SolutionLoader.cs` (the explicit load with its inline open, owner of `_workspaceLoadErrors` and the last requested solution path), `WorkspaceOpenAndSwap.cs` (`BeginOpen`/`OpenTicket` open ordering and pre-open hashes, `TrySwapInLocked` swapping into the kernel and discarding superseded opens, the watched roots, `OpenFreshWorkspaceAsync` returning `OpenedWorkspace`, the `OpenSolutionOverride` seam, the MSBuild properties), `StructuralBaselineRecorder.cs` (the content-hash baseline around a load or reload: capture before the open, record at the swap) and `ReloadCoordinator.cs` (the debounce handler, the background reload, the retry state and `RunPostWriteReloads`, which the write chokepoint calls; reached by tests through `ReloadCoordinatorForTest`), the write chokepoint (P7: `WriteChokepoint.cs`, see "Write chokepoint"; PWM keeps one-line forwarders `ApplyProposedChangesAsync` and `RetryFailedChangesAsync` and is 525 lines), the scoped operation ledger (held by `OpenerTrackingLedger`, reached through `OperationLedger`), the breakers (`Breakers`), the rate limiter (`RateLimiter`) and the observed-content
ledger (`ObservedContent`, held as `_observedLedger`) and the symbol resolver (`SymbolResolver`, reached through `Symbols`). Neither `PersistentWorkspaceManager` nor `IWorkspaceManager`
implements the role interfaces (`IManualCircuitBreaker`, `IAutomaticCircuitBreaker`, `IUnrecoverableBreaker`,
`IRateLimiter`, `IObservedContentLedger`, `IScopedOperationLedger`, `ISymbolResolver`): they expose accessors instead (`Breakers`, `RateLimiter`, `ObservedContent`, `OperationLedger`, `Symbols`), and `AddWorkspaceRoles`
(`Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`, `AccessorRoleTypes`) resolves those role types from
the accessors, not from the manager singleton. `Breakers` is a `WorkspaceBreakers` record (`Common/CallGuards/WorkspaceBreakers.cs`)
with `Manual`, `Orientation` and `Unrecoverable`.
Work that is not holding, loading, reading or writing the solution lives in three role objects: `WorkspaceDriftTracker`
(drift members and the watcher accept logic; accessor `Drift`, typed `IWorkspaceDrift`), `WorkspaceStatusReporter`
(status, health components, load errors; `Status`, typed `IWorkspaceStatusReporter`) and `SolutionCandidateSource`
(solutions a caller could load; `Candidates`, typed `ISolutionCandidateSource`). PWM implements none of those interfaces
(`AccessorRoleTypes` resolves them from the accessors), and every interface it does implement, apart from `IDisposable`,
carries `[WorkspaceView]` (`WorkspaceViewRatchetTests`).
`GetCurrentSolutionAsync` and `ResolveFromWire` wait up to 30 s while `SolutionLoadStatus` is `Loading`
(`NotLoaded`, `Loading`, `Loaded`, `Failed`); a load that exceeds its timeout (`LoadSolution(timeoutSeconds)`,
default 30) is cancelled and surfaces `SolutionLoadTimeout`. An explicit load of an existing path that does not open
surfaces `LoadFailed` (`SolutionLoadFailedException`); a path that does not exist surfaces `NotFound`.

**File-system seam and test double.** The workspace's disk access goes through `IFileSystem`
(`Engines.Core/WorkspaceManagement/IFileSystem.cs`; `DiskFileSystem` is the default, an optional last constructor
parameter of the manager replaces it). The test double `FakeWorkspaceManager` (`RoslynSentinel.Tests/Fakes/`) is the
real manager over `InMemoryFileSystem`, plus test controls. The disk calls left outside the seam in
`Engines.Core.Workspace` are listed in `docs/known-workspace-disk-access.txt`
(`Tests.Server/WorkspaceDiskAccessRatchetTests`). Services reach the same file system through `IFileSystemSource`
(implemented by the manager and the double; `workspaceManager.FileSystemOrDisk()`): `WholeFileWriteService` and
`WorkspaceFileEditService` use it for their file and folder calls. Still outside the seam there: their
`FileIoHelper.ReadAllTextIfExistsAsync` reads, and the operation blob read of `UndoChange` (deliberate, the blob is
written to the real disk).

### Write chokepoint

`PersistentWorkspaceManager.ApplyProposedChangesAsync` (interface `Common/WorkspaceManagement/IWorkspaceMutator.cs`) is a
one-line forwarder to `WriteChokepoint.ApplyAsync` (`Engines.Core.Workspace/WriteChokepoint.cs`, internal; P7). Every
`.cs` write must go through it, directly or via a caller that does. `ApplyCoreAsync` reads as the ordered guard list; each
guard is a named method that refuses by throwing an internal `WriteRefusedException`, caught once in `ApplyCoreAsync` and
rethrown as an `IWriteFailure` exception (`WriteRejectedException`); `BuildResult` throws the same way for a failed or
partial disk write, so a returned `ApplyChangesResult` means success. `RefuseIfConcurrentEdit` and
`RefuseIfForeignWriteBreaksBuildAsync` fail closed: a check that throws (other than cancellation) refuses with
`FailureCode.WriteGuardFailed` (`RefuseForGuardFailure`). Their catch blocks let `WriteRefusedException` through, so nothing inside
a guard may throw an `IWriteFailure` exception (the halt throws `SessionHaltedException`, which escapes). Order, by lock phase
(pinned by `WriteChokepointGuardOrderTests`):
- pre-lock: `ThrowIfHalted` (unrecoverable breaker, the only session halt; the old `_sessionHalted` latch no longer
  exists) -> `RefuseIfWorkspaceStale` (failed-reload refusal) -> `RefuseIfOpenerConflict` (`ScopedLedgerOwnedByOtherAgent`)
  -> `RefuseIfLedgerBlocks` (`ScopedLedgerBlocked`) -> `RefuseIfWriteDeleteOverlap` -> `RefuseIfCompileFailsAsync`
  (optional compile validation);
- kernel lock (`WorkspaceKernel.EnterWriteAsync`, returns a `WorkspaceWriteScope`): `RefuseIfConcurrentEdit` ->
  `RefuseIfForeignWriteBreaksBuildAsync` -> `AcquireOsLockOrRefuseAsync` (**cross-process write lock**,
  `CrossProcessWriteLock`, `WriteLockBusy` on timeout);
- OS lock: `CapturePreImagesAsync` -> `RefuseIfStaleReadAsync` (`StaleRead`) -> `RefuseIfFoldPendingAsync` (`FoldPending`)
  -> `ComputeContentsToWriteOrRefuse` (EOL pre-pass) -> `RecordBomState`;
- write: `ApplyDeletesAsync` -> `WriteFilesAsync` -> `RollbackAsync`;
- post-write (still under both locks): `RecordObservedState` (create-on-write of the writer's observed entry) ->
  `RecordWrite` (edit attribution and edit effects, the rules on `EditAttributionState`) -> `SyncInMemoryAsync` ->
  `BuildResult`;
- after release: the `finally` disposes the scope (releases the OS write lock, then the in-process lock) and calls
  `ReloadCoordinator.RunPostWriteReloads`.
`RetryFailedChangesAsync` and its `_failedChangesCache` live on `WriteChokepoint` too; a retry adds one guard under
both locks, after pre-image capture (`RefuseIfChangedSinceFailedWrite`: a cached file changed since the failure refuses the batch). The external-drift check that used
to follow the overlap check is gone: drift never refuses a write by itself.

**Lock-order and re-entrancy rules (read before changing the chokepoint, the debounce handler or a read-path fold).** There are two
locks: the in-process workspace write lock (a `SemaphoreSlim` owned by `WorkspaceKernel`, held through a `WorkspaceWriteScope`; `Engines.Core.Workspace/WorkspaceKernel.cs`) and the OS write lock (`WorkspaceWriteScope.AcquireOsLockAsync`), a `FileShare.None` `FileStream` on
`<solution root>/.roslynsentinel/write.lock` (`Engines.Core.Workspace/CrossProcessWriteLock.cs`, section 7 of `reference_file_watcher_and_drift_detection.md`).
- **(a) The workspace write lock first, then the OS lock; never the reverse.** Every acquirer takes them in that order (the chokepoint, the debounce
  fold, `SyncFileFromDiskIfStaleAsync`, `FlushPendingFoldsAsync`) and releases the OS lock before the in-process lock (scope disposal does both in that order). Taking the write lock while
  holding the OS lock deadlocks against a call that holds the write lock and waits for the OS lock: the waiter can only escape by
  timing out and refusing `WriteLockBusy`, and the lock holder never makes progress.
- **(b) The OS lock is NOT re-entrant, and it is taken only at entry points.** The `FileShare.None` open fails for a second acquire from the
  SAME process exactly as for another process, so a nested acquire waits out its timeout against itself and then refuses `WriteLockBusy`.
  The entry points are the chokepoint, the debounce fold, `SyncFileFromDiskIfStaleAsync` and `FlushPendingFoldsAsync`.
  `ApplyInMemoryDocumentUpdatesAsync` NEVER takes it: its callers (the chokepoint resync, the inline `FoldPending` fold, the debounce fold and the
  two read-path folds) already run under a write scope and own the decision. A new helper that is called from a region already holding the
  OS lock must not acquire it either.
- **(c) The OS lock is never held across compile validation or a full reload.** `ValidationEngine.ValidateChangesAsync` runs before the write lock is taken, and
  `RefuseIfForeignWriteBreaksBuildAsync` runs before the OS lock is taken. The debounce handler releases the OS lock right after the fold and takes
  none for a full MSBuild reload, and the chokepoint's background reload starts after release. A hold across either would block other
  processes' writers for seconds. The in-process lock is different: the debounce full reload holds the in-process write lock (its scope) across
  the MSBuild open; only the OS lock is not taken.
- Consequence to remember: the OS-lock wait (10 s chokepoint, 2 s debounce, 1 s fold-on-read) happens while the in-process write lock is held, so a
  foreign holder stalls this process's other write-lock users. `GetCurrentSolutionAsync` reads through `WorkspaceKernel.ReadAfterWritersAsync`, which waits for in-flight writers and logs a warning (`WorkspaceKernel.SlowReadWaitEvent`) when the wait is 250 ms or more. A null lock root (no on-disk solution and no `SetTestSolutionRoot`)
  takes no OS lock, which keeps `SetTestSolution` tests off the filesystem. Source comments restating (a)-(c) sit at the chokepoint
  acquire, the debounce fold, both read-path folds and in the `CrossProcessWriteLock` class summary; keep them in step with this list. The numbered step list (pre-image capture for
undo, EOL pre-pass, byte-identical skip, watcher-loop suppression via the `FileBaseline` expected-write registry, IOException
retry, optional rollback, in-memory resync) is in `docs/current/references/reference_code_file_write_paths.md`
(callers table re-verified 2026-10-04, EOL parts 2026-10-26), along with the sanctioned writes outside the chokepoint.

**EOL policy.** `--eol auto|crlf|lf` (`Engines.Core/LineEndings/EolPolicyOptions.cs`, static, set at each server entry point; default `auto`) feeds
`EolResolver.Resolve(mode, preImageText, editorConfigEol)` (`auto` = single-style pre-image, then `.editorconfig` `end_of_line` via
`EditorConfigEolReader`, then the platform; `.editorconfig` is not read under an explicit `crlf`/`lf`). The chokepoint converts the whole
file to that EOL (`EolWritePolicy`, `ComputeEolPrePass`) and refuses only if the final bytes are not uniform. Engines get the same value
from `IEolResolver.ResolveEol` / `ResolveEolAsync` (implemented by the workspace manager; `IWorkspaceMutator` and `IWorkspaceReader` extend
it) and pass it as `eol`; they never detect it from the source file. `EolFileWriter` covers the two workspace writes outside the chokepoint.
Guards: `BareFileWriteRatchetTests`, `NewlineLiteralRatchetTests`, `EolAuditRatchetTests` (all `Tests.Ratchets`).

Most tools reach it through the injected `Engines.Core/EditApplication/ValidateAndApplyService.ValidateAndApplyAsync` (compile validation via
`ValidationEngine`, collateral-change check, dry-run) rather than calling it raw. Direct callers as of 2026-10-04:
`WholeFileWriteService`, `WorkspaceFileEditService`, `ProjectManagementService`, `MsToolAugmentEngine`,
`AsyncBatchEngine`, `AsyncifyTools`, `CommentingTools`. Find the current set with
`FindReferences(symbolName: ApplyProposedChangesAsync, kind: callers)`.
Nothing compiler-enforced stops a new `File.WriteAllText`, but `Tests.Ratchets/BareFileWriteRatchetTests.cs` fails one in production code
outside `FileIoHelper` (allowlist of non-workspace writes); `Tests.Engines.Basic/WriteChokepointGuardrailTests.cs` and
`Tests.Common/EolChokepointConversionTests.cs` cover EOL/line-count behaviour of the shared path.

**Agent attribution and operating mode.** A `PreToolUse` hook (`.claude/settings.json`, matcher on the RoslynSentinel MCP tools)
runs `.claude/hooks/bin/agent-identity-hook.exe`, which adds `_agentId` (`main` outside a subagent), `_agentType` and
`_sessionId` to the call's arguments. The exe is a local build output: publish it with `scripts/publish-agent-identity-hook.ps1`;
a missing exe fails open, and the call runs with no identity. A new `_x` key must ship in this order, because a server that does
not strip it refuses every call as an unknown parameter and hook settings reach every session at once: commit the server side,
restart every window, confirm with `McpServerStatus`, and only then republish the helper.
`--operating-mode=auto|single-agent|multi-agent` (env `ROSLYNSENTINEL_OPERATING_MODE`, `Common/Configuration/AgentOperatingModeOptions.cs`)
fixes the mode for the process; `auto` latches on the first tool call, `MultiAgent` if it carried an agent id. `McpServerStatus`
reports `operatingMode`, `operatingModeSource` and `callerAgentId`. In `MultiAgent` the scoped operation ledger cannot open, so
`MoveMember` refuses unresolved call sites before writing. In `SingleAgent` a different known agent is refused while one is open.

The edit attribution ledger (`Common/OperationLedger/EditAttributionLedger.cs`, in memory, per server, last 8 writes per file; not the scoped
operation ledger) records who wrote each file. Inside the workspace write scope (before the OS write lock), after the refusals above, the chokepoint refuses with
`ConcurrentEditRefused` when a different known agent wrote a target after this call started (`WriteChokepoint.RefuseIfConcurrentEdit`, querying `EditAttributionState.FindForeignWritesSince`), or
wrote anywhere since the call started and re-running the compile gate now finds new errors (`RefuseIfForeignWriteBreaksBuildAsync`,
only for a call whose gate passed, `OperationContext.GatePassed`). `UndoChange` refuses over another agent's later write, using
`OperationItemRecord.AppliedByAgentId`. These refusals, `WriteLockBusy` and `ScopedLedgerOwnedByOtherAgent` name the other
agent in a typed `OtherAgentHint` fact (rendered by `Rendering/OtherAgentHintRenderer.cs`). `Common/OperationLedger/EditAttributionFindings.cs` adds last-writer `Findings` to `Build`,
compile-gate failures and `Git(status)`. `Common/NotFound/NotFoundEvidence.cs` adds them to not-found errors by searching
the operation blobs, which every window shares, and then Git. It also adds the zero-hit `Search` hint (`ForZeroHitSearch` /
`FindAcrossFiles`: a foreign write that removed the term in the last 60 minutes, or put it on disk under 15 s ago); text mode calls it
inside `SearchSolutionText`, the other modes through `AddZeroHitEvidence` in `SearchService.Search` (`reference_file_watcher_and_drift_detection.md`
section 9, including the modes it does not reach).

**Stale-read guard.** The observed-content ledger (`_observedHashes` in `ObservedHashLedger`, which `PersistentWorkspaceManager` holds as `_observedLedger`, interface
`Common/OperationLedger/IObservedContentLedger.cs`, hash `Common/ContentHash/ContentFingerprint.cs`) holds, per agent key and path, the hash of the file text
last returned to that agent by `ReadFile`, `GetMethodSource`, Search text mode, `GetFileOutline` or `InspectSymbol(info)` (which
records the DECLARING file; `ListAll` and `InspectSymbol(blastRadius)` record nothing). After pre-image capture and before the EOL
pre-pass, a call passing a `StaleReadPolicy` other than `None` is refused with the non-latching `StaleRead` code if a target's
entry differs from disk or memory. Opted in: the anchor and whole-file tools (`WriteFile`, `DeleteFile`, `ApplyDiff`,
`ApplyUnifiedDiff`, `ReplaceSnippet` single and batch) pass `RefuseIfObservedStale`; every engine tool goes through
`ValidateAndApplyService`, whose default is `RefuseIfObservedStaleQuiet` (no "not read first" finding); the direct callers
(`AsyncifyTools`, `AsyncBatchEngine`, `CommentingTools`, `MsToolAugmentEngine`, `DeleteUnusedSymbol`) pass `Quiet`. Exempt:
`UndoChange` (`exactRestore`) and `CreateFile`. `StaleReadPolicyRatchetTests` fails a production call site that does not name
`staleReadPolicy:` (presence, not value). A failed write throws an `IWriteFailure` exception (`Common/EditApplication/WriteFailureExceptions.cs`)
that carries the code (a refusal keeps its code; no code is `WriteFailed`). A successful write CREATES the writer's entry after the rollback decision, so a writer is protected
against later changes to files it wrote. Directly after the stale check, the `FoldPending` guard (every policy except
`exactRestore`) refuses a write once when a target's in-memory text lags its disk pre-image, folding that file inline; a
mismatch that persists after the fold proceeds with a Warning finding carrying `WorkspaceReloadHint` (renders `LoadSolution(forceReload: true)`). Detail:
`reference_file_watcher_and_drift_detection.md` section 5. Read side: `ReadFile` and `GetMethodSource` call
`FlushPendingFoldsAsync` then `SyncFileFromDiskIfStaleAsync` before reading, and Search text mode calls the flush, so a read does not record
text older than disk (fail-open when the OS lock is busy); `GetFileOutline`, `InspectSymbol`, `ListAll` and the other Search modes do not
(section 8 of the same doc).

**Session halt and drift.** The only session halt is the unrecoverable breaker (a separate throw at the top of the chokepoint;
no reset); the halt-stamp filter (pipeline item 5) shows it on every response. The drift latch `_sessionHalted` no longer exists,
so drift does not halt anything: `FileBaseline` holds the hashes and `DriftList` is the drift list, which is kept only for
`ExternalFileDrift(List/Status)` visibility, and a drifted file the writer read or edited is refused per agent with `StaleRead`.
`ExternalFileDrift(operation: Acknowledge)` (`Tools.Basic/AdminTools.cs`) only removes entries from that visibility list
(`ConfirmWithListedFiles` removes the named files, `ConfirmAll` all of them); it never gates a write. `LoadSolution` (any load)
calls `ClearExternalFileChanges()`, so a reload empties the list. `ExternalFileDrift` is allowed during a breaker halt and
returns a typed `ExternalFileDriftResult` (file lists, ledger entries, facts).

### Read chokepoint (partly built)

`Common/WorkspaceManagement/IWorkspaceReader.cs` defines the intended gate: every method takes a mandatory `ReadSource`
(`Committed` / `IncludeStaged`). Adoption is minimal: on 2026-10-03 the only consumer outside DI registration is
`CloneDetectionEngine`. Everything else still takes `ISolutionProvider` / `PersistentWorkspaceManager` and calls
`GetCurrentSolutionAsync` (389 call sites in 78 files as of 2026-09-24, per the design doc). It is the
prerequisite for staged writes: see `docs/current/design/design_read_chokepoint.md`, `docs/current/proposals/proposal_staged_writes.md`.
The observed-content ledger (stale-read guard, above) is read-side bookkeeping that does not depend on this reader: read tools
call `RecordObserved` explicitly, because the reader is solution-granular and cannot know which file a caller saw.

## Usage

| I want to... | Go to |
| --- | --- |
| Add a tool | The class (registration above); then `McpToolSearch(mode: showList, nameFilter: <name>)` to confirm it is active |
| Change which tools a toolset exposes | The toolset's file in `Server.Advanced/ToolSurface/Shipped/` |
| Expose a tool in claude-lean | `Server.Advanced/ToolSurface/Shipped/claude-lean.json` (always on); otherwise `McpToolsetControl(names)` at runtime |
| Add or rename a tool: which hand-kept lists to update | [finding_hand_kept_tool_classification_lists.md](../findings/closed/finding_hand_kept_tool_classification_lists.md) (about ten tables; `ErrorPolicyIntentTable` fails a test when missed, the claude-lean lists do not) |
| Persist a source edit | `ValidateAndApplyService.ValidateAndApplyAsync` (inject the service) -> `ApplyProposedChangesAsync` |
| Get the line ending for engine-built text | `IEolResolver.ResolveEol(path, preImageText)` / `await workspace.ResolveEolAsync(document, ct)`; never a `"\n"` literal or `DetectDominantEol` on the source |
| Add request-level behaviour, or change a tool response or its paging | [reference_tool_response_pipeline.md](reference_tool_response_pipeline.md): a filter sees text only, the marshaller sees the typed result |
| Let a new read-only tool run during an unrecoverable halt | Put `[UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]` on the tool method; update the golden set in `Tests.Server/UnrecoverableBreakerPolicyTests.cs` |
| See every tool, its class and breaker status | `docs/generated/architecture_tools.md` (generated; do not edit) |
| See project-to-project references | `docs/generated/architecture_projects.md` (generated; do not edit) |
| Add a startup option | Static options class in `Common` + `Configure(args)` at every `ServerStdio`/`ServerHttp` entry point |
| Understand a tool's result/error shape | `Tools.Core/Envelope/SentinelCallToolResult.cs`, `Common/ResultContract/ResultContract.cs` (`FailureCode`, `ResultError`); the exception family: `Common/ErrorVocabulary/SentinelException.cs`; size and `largeResult`: [reference_tool_response_pipeline.md](reference_tool_response_pipeline.md) |
| See what the server exposes right now | `McpToolSearch(mode: showList)` (live snapshot, includes runtime toolsets; `showSchemas` for input schemas) or the `tool_list_<toolset>.json` in the server's working folder (startup only) |
| Change which parameters a schema hides | A rule in a `ParameterSurface` (`--hide-params`/`--schema-profile` at startup, or a host/harness registration of its own surface) |
| Change how a schema is patched | An `IToolSchemaPatch` (`Server.Advanced/ToolSurface/`): register it in DI, or replace the defaults with `RemoveAll<IToolSchemaPatch>()` plus your list |

## Gotchas

- The remark on `ApplyProposedChangesAsync` points at `docs/reference-code-file-write-paths-v1.md`; the real path is
  under `docs/current/` (unfixed as of 2026-10-04).
- The unrecoverable-breaker allow-list is attribute-driven: a new read-only tool is refused during a halt until its
  method carries the attribute (and the golden test is updated). Tools missing it fail closed, not open.
- `docs/generated/*.md` are produced by `Tests.Server/ArchitectureDocGenerator.cs` and guarded by
  `ArchitectureDocFreshnessTests`. A stale file fails that test; regenerate with `scripts/Generate-ArchitectureMap.ps1`
  (sets `ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1`). Adding a tool class or changing the registry will require it.
- A new tool class is served by every `*` toolset unless it is listed in `ToolClassRegistry.OptInClasses`. A stale
  name there or in `AlwaysOnToolClasses` fails `DeclaredToolCatalogTests`, as does a `Tools.*` assembly with no
  anchor type in `DeclaredToolCatalog` (see registration above).
- Changed server source does not change the running server: check `isServerBinaryStale` / see CLAUDE.md Verification.

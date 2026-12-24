# Plan: Audit every engine against Roslyn's Features code and record a call, copy or keep verdict per engine

**Status:** IMPLEMENTED 2026-12-11. c8a76340 (approved), 9319341f, 88fea727, b8e95eba, 4e54fd00, 420c9b43, d6a88f20, 9cc7f3e2, 9cb6e1ec, e8e39430, 8eac3dea, 134d16d0, 0ceadc8b, bbb2427a, ecee4d1c, 9f907118, 1ee98277, 09f68904, bc173926, f916592d, 80b809a3, 517ee32a, 1fd0cd6f, plus the closing commit. Result: findings/finding_roslyn_features_engine_audit.md.

## Problem

Engines hand-reimplement refactorings that Roslyn already ships in `Microsoft.CodeAnalysis.Features` /
`Microsoft.CodeAnalysis.CSharp.Features` (source: `docs/current/INBOX.md` line dated 2026-12-10 23:00,
"audit per engine whether to call, copy (MIT) or keep").

Prior attempt: `docs/current/findings/closed/finding_roslyn_duplication_audit.md` (2026-08) covered 17
tools and classed most of them "Duplicate (unavoidable)" on the premise that Features services are
internal and reachable only through MEF inside an editor host. That premise was never probed for the
provider route: most Features refactorings are `[ExportCodeRefactoringProvider]` /
`[ExportCodeFixProvider]` classes whose base types (`CodeRefactoringProvider`, `CodeFixProvider`,
`CodeAction`) are public, and Roslyn's own headless host `src/LanguageServer/Microsoft.CodeAnalysis.LanguageServer`
(the VS Code C# extension backend) composes them outside Visual Studio. The one case recorded as blocked
was ChangeSignature (`docs/current/blockers/closed/blocking_error_changesignature_internal_roslyn_api.md`,
2026-09: internal options service); the D8 probe drove it through reflection with 0 errors. The remaining
~90 tools were never reviewed.

Size (inventory 2026-12-11, explore-tier1, regex counts, approximate): 60 engine classes in
`RoslynSentinel.Engines.Basic` (27 classes, ~226 public methods), `RoslynSentinel.Engines.Advanced` (32,
~243) and `RoslynSentinel.Engines.Core` (1, 1); no `*Engine`/`*Library` class in `Services.*`. Largest by
public methods: AntiPatternEngine 33, SymbolNavigationEngine 30, BasicRefactoringEngine 25,
AsyncOptimizationEngine 23, StructuralRefactoringEngine 22, AsyncAnalysisEngine 19,
SolutionStructureEngine 18, MemberEditEngine 16, SyntaxUpgradeEngine 15, DeclarationModifierEngine 14,
MsToolAugmentEngine 13, SyntaxModernizationEngine 13, TestRunEngine 13, SignatureEditEngine 11,
CodeGenerationEngine 10, DiscoveryEngine 10. Step 1a adds the `Common` and `Git` engines (D14) and counts
per D16, so its totals will be somewhat higher.

Current dependencies: `RoslynSentinel.Common.csproj` references `Microsoft.CodeAnalysis.CSharp.Workspaces`
and `Microsoft.CodeAnalysis.Workspaces.MSBuild` 5.12.0 only.

Local sources: Roslyn clone `C:\Users\Administrator\source\repos\Microsoft\roslyn` at `251f00a0a1e`
(2026-12-10, `VSCode-CSharp-11.13.5-prerelease-195`, main, not the 5.12.0 tag); VS Code clone
`C:\Users\Administrator\source\repos\Microsoft\vscode` at `4360490b268` (2026-12-11).

## Decision

- D1 (Q1 = A, 2026-12-11): the plan's steps are the audit itself, run as slices (one explore agent per
  engine group), producing one finding doc with a verdict per engine (call, copy or keep). Each replacement
  becomes its own later proposal or plan. Why: ~60 engine classes is too large for a design session, and
  every "call" verdict depends on a probe.
- D2 (Q2 = A, 2026-12-11): "Roslyn internal features" = `Features` + `CSharp.Features` refactoring
  providers, code fixes and services; the code-style analyzers and fixers; and public Workspaces APIs the
  engines bypass (`Simplifier`, `Formatter`, `ImportAdder`, `SyntaxGenerator`, ...). Compiler internals out.
- D3 (Q3 = B, 2026-12-11, confirmed in dialog): "call" = MEF composition with the Features package
  through public base types (`CodeRefactoringProvider`, `CodeFixProvider`, `CodeAction`), plus
  reflection on Roslyn internals when guarded by a test pinned to the Roslyn version.
- D-run (2026-12-11): owner absent overnight. This session finishes the plan to APPROVED and then runs it
  with `/implement-plan`. Owner decisions arising meanwhile: the recommended option is taken when
  reversible and logged as "owner absent, recommended taken"; irreversible ones park their step.
- D4 (Q4 = B, 2026-12-11): "copy (MIT)" is allowed freely, Roslyn internal helpers included (with MIT
  header, third-party notice and source commit recorded).
- D5 (Q5 agreed, 2026-12-11): done = every engine has a row: Roslyn counterpart (type and file in the
  clone at the pinned ref), route (call / copy / keep), gain (cases Roslyn handles that we miss), loss
  (snippet targeting, validation and attribution path), effort S/M/L. Top candidates by gain over effort
  get follow-up proposals. Non-goals: no code changes in this plan; ChangeSignature is not re-litigated
  unless the provider probe overturns the 2026-09 verdict.
- D6 (Q6 = A, 2026-12-11): VS Code is a second reference axis, as the final audit slice: input is every
  keep row plus a gap list (open `findings/`, `issues/`, INBOX); per gap, VS Code prior art (file,
  pattern, applies or not), in its own section of the same finding doc. Clone:
  `C:\Users\Administrator\source\repos\Microsoft\vscode`.
- D10 (Q10 = A, 2026-12-11): one audit row per public engine operation, grouped under its engine class.

- D7 (Q7, investigation, 2026-12-11): pin = Roslyn commit `1324e1d34a0490454837a22370e75bbaeecffb87`
  (`release/insiders`, 2026-10-02), from `<repository commit=...>` in the NuGet cache nuspecs of
  `microsoft.codeanalysis.common` 5.12.0 and `microsoft.codeanalysis.features` 5.12.0 (same hash). The
  commit exists in the clone; it is not an ancestor of the clone's `main` HEAD `251f00a0a1e`, but
  `git diff --name-only <pin> HEAD` over the CodeActions, CodeRefactorings, Host/Mef, ChangeSignature,
  Features CodeRefactorings and PublicAPI paths lists only
  `LanguageServer/Protocol/Handler/CodeActions/CodeActionHelpers.cs`. Rule: audit rows cite Roslyn paths
  as of the pin. Readiness round 1 found that this diff check did not cover `src/Analyzers` (132 files differ
  between pin and HEAD under `src/Analyzers` + `src/Features`), so the rule is now: every audit step reads
  the pin snapshot `C:\Users\Administrator\source\repos\RoslynSentinel-ScratchDir\roslyn_pin_1324e1d3\src`
  (extracted 2026-12-11 with `git -C <roslyn> archive 1324e1d3 src/Features src/Analyzers src/Workspaces
  src/LanguageServer src/CodeStyle`, 6256 `.cs` files), never the clone's HEAD. Cited paths are relative
  to that `src` folder.
- D8 (Q8, probe, 2026-12-11): the public-API call route works headless. Probe:
  `<scratch root>\plan_design_roslyn_features_engine_audit\probe` (net10.0 console, PackageReference
  `Microsoft.CodeAnalysis.CSharp.Workspaces` and `Microsoft.CodeAnalysis.CSharp.Features` 5.12.0; restore
  pulled Features 5.12.0 from nuget.org, plus Scripting.Common, Elfie, DiaSymReader). Call:
  `new ContainerConfiguration().WithAssemblies(MefHostServices.DefaultAssemblies).CreateContainer()`,
  `GetExports<Lazy<CodeRefactoringProvider, IDictionary<string, object>>>()` (81 refactoring providers,
  169 code fix providers), `new CodeRefactoringContext(doc, span, register, ct)`,
  `ComputeRefactoringsAsync`, `CodeAction.GetOperationsAsync(solution, progress, ct)`,
  `ApplyChangesOperation.ChangedSolution`. Results (AdhocWorkspace, single file, errors after = compile
  errors in the changed solution):
  - Plain actions, 0 errors after each: InlineTemporary, IntroduceVariable (2 actions), ExtractMethod
    (method and local function), MoveTypeToFile (3 actions; adds a document), InlineMethod (inline, inline
    and keep), EncapsulateField (2), UseExpressionBody, ConvertToRecord.
  - Same results with the workspace built on `MefHostServices.DefaultHost` (what `MSBuildWorkspace.Create()`
    uses, `MSBuildMefHostServices.cs:18`): referencing the Features package is enough for the server's
    workspace to serve Features language services; `DefaultAssemblyNames` lists Features
    (`MefHostServices.cs:109-117`).
  - Code fixes via `CodeFixContext(doc, diagnostic, register, ct)`: CS0246 -> `using System.Text;` (0
    errors), CS0535 -> Implement interface (3 variants, 0 errors).
  - Dialog actions (`CodeActionWithOptions`) throw without a host options service:
    ChangeSignature (`IChangeSignatureOptionsService ... not available from 'Custom' workspace`),
    ExtractInterface (`IExtractInterfaceOptionsService`).
  - Reflection route (D3): public `CodeActionWithOptions.GetOperationsAsync(object options, ct)` with an
    options object built by reflection works. ExtractInterface with an `ExtractInterfaceOptionsResult(false,
    members, "IC", "IC.cs", NewFile)` -> 1 changed, 1 added document, 0 errors. ChangeSignature with
    `ChangeSignatureOptionsResult(new SignatureChange(original, ParameterConfiguration.Create(reversed
    ExistingParameter list, false, 0)), false)` -> operation `ChangeSignatureCodeActionOperation`
    (internal; its `ChangedSolution` read by reflection) -> `void M(string b, int a)`, call sites
    `M(b: "x", a: 1); M("y", 2);`, 0 errors. This overturns the 2026-09 ChangeSignature verdict, so per D5
    ChangeSignature gets an audit row.
  - Zero actions on the probe input (input sensitivity, not a host failure; the slice re-tests with a
    better input): PullMemberUp (`class B { } class D : B { public void [||]Go() { } }`), SyncNamespace
    (file not under a folder).
  - IDE analyzers headless (added after readiness round 1): every non-abstract `DiagnosticAnalyzer` type in
    the Features and CSharp.Features assemblies with `[DiagnosticAnalyzer(C#)]` and a parameterless
    constructor, instantiated with `Activator.CreateInstance(type, true)` (121 analyzers), run through
    public `CompilationWithAnalyzers` (`DiagnosticAnalyzerExtensions.WithAnalyzers(comp, analyzers,
    new CompilationWithAnalyzersOptions(project.AnalyzerOptions, ...))`) with no editorconfig: reported
    IDE0055, IDE0040, IDE0090, IDE0059, IDE0052, IDE0051, IDE0005, IDE0046, IDE0028, IDE0044. The IDE0090
    diagnostic fed to `CSharpUseImplicitObjectCreationCodeFixProvider` through `CodeFixContext` gave
    `List<int> x = new();`.
  - Full output: `<scratch root>\plan_design_roslyn_features_engine_audit\probe_output_2026-12-11.txt`.
    Not run on an `MSBuildWorkspace`; that it uses `MefHostServices.DefaultHost` is source-verified only
    (`MSBuildMefHostServices.cs:18`, `MSBuildWorkspace.cs:61`).
- D9 (Q9, investigation, 2026-12-11): Roslyn's headless host `src/LanguageServer/Microsoft.CodeAnalysis.LanguageServer`
  composes Features with VS-MEF (`LanguageServerExportProviderBuilder.cs:16`,
  `src/Workspaces/Remote/Core/ExportProviderBuilder.cs:75-98`) and enumerates providers through internal
  `ICodeRefactoringService` / `ICodeFixService`, relying on IVT
  (`src/Features/Core/Portable/Microsoft.CodeAnalysis.Features.csproj:56,58`); no IVT grant covers a
  third-party assembly. A public-API host must
  re-implement `CodeRefactoringService`'s per-language filtering, ordering and exception wrapping
  (`CodeRefactoringService.cs:33-72,253,271`). The LS supplies non-interactive option services only for
  ExtractClass, ExtractInterface and MoveStaticMembers (`LanguageServer/.../Services/Lsp*OptionsService.cs`)
  and drops ChangeSignature (`ChangeSignatureCodeAction.cs:23` tags it `RequiresNonDocumentChange`;
  `CodeActionHelpers.cs:99-103`). Those three Lsp services are the copy/pattern source for our own
  non-interactive option services. Provider inventory (83 lines, regex-extracted from clone HEAD,
  including one test-only entry and C#+VB shared providers): `C:\tmp\roslyn_providers_inventory.txt`
  (scratch; Step 1b re-derives the catalogue from the pin snapshot).

Local sources also include the vs-mef clone `C:\Users\Administrator\source\repos\Microsoft\vs-mef`
(owner, 2026-12-11) for MEF composition questions in Q8/Q9.

- Readiness (plan-design), 2026-12-11: independent review clean at `ae916ed7` (three rounds: 21 findings,
  then 8 minor, then none; all fixed in this doc).

Implementer defaults (low risk, reversible; spelled out again in the steps that use them):
- D11 (row schema and vocabulary): one Markdown table per audit slice with columns
  `# | Engine.Operation | Roslyn counterpart (type; path at pin) | Route | Gain | Loss | Effort | Confidence | Notes`.
  Route is one of `call-public` (a plain `CodeAction` / `CodeFixProvider` action through public API, or a
  public Workspaces API such as `Simplifier`, `Formatter`, `ImportAdder`, `SyntaxGenerator`, `Renamer`,
  `SymbolFinder`, or an IDE analyzer run through `CompilationWithAnalyzers`; discovering and
  instantiating an internal exported or `[DiagnosticAnalyzer]` type through its parameterless constructor
  is host discovery, as MEF does, and stays `call-public`; the follow-up adapter still covers that
  discovery with the version-pinned test of D3, see Step 11), `call-reflection` (a `CodeActionWithOptions`
  with reflected options, or an internal service, member or operation reached by reflection, D3), `copy` (MIT source copy, D4), `keep` (a counterpart
  exists but ours stays: it covers more, or the switch loses something that matters), `none` (no Roslyn
  counterpart). Gain is `H` (fixes a known defect, finding or refused case), `M` (better output: trivia,
  simplification, more input shapes) or `L` (parity only), followed by a few words. Effort is S/M/L
  (`plan-writer` 3a) for the switch, assuming the shared host adapter (Step 11) exists. Confidence is
  `source-read` or `probed`.
- D12 (owner absent, recommended taken; refines D10): operations with route `none` for the same reason in
  one class may share one row that lists every operation name (for example "Git/IO/test-run, no
  Roslyn domain"). Every public operation still appears by name.
- D13: analysis engines are matched against the IDE code-style analyzers in the pin snapshot
  (`src/Analyzers/CSharp/Analyzers` and `src/Analyzers/Core/Analyzers`, IDExxxx ids; headless route
  probed in D8). A counterpart that exists only in the .NET SDK analyzers
  (CAxxxx, not in the clone, outside D2) is named in Notes with route `none`.
- D14: RoslynSentinel rows cite `Class.Method` and file path at the RoslynSentinel commit recorded in Step 1a
  (no line numbers: peer sessions are editing engines). `*Engine` classes outside `Engines.*`
  (`RoslynSentinel.Common`: `DiffEngine`, `ValidationEngine`, `ScopedOperationLedgerEngine`;
  `RoslynSentinel.Git`: `GitEngine`; others Step 1a finds) are audited in Step 5. Plan text names
  classes, not files: several live in files with other names (`StructuralRefactoringEngine` in
  `AdvancedStructuralEngine.cs`, `AsyncAnalysisEngine` in `AsyncSafetyEngine.cs`,
  `SyntaxModernizationEngine` in `ModernizationEngine.cs`, `SolutionStructureEngine` in
  `ProjectStructureEngine.cs`; `CodeStyleEngine.cs` holds two classes); Step 1a resolves each with `Search`.
  No `*Library` class exists any more.
- D16 (public operation; doc headings): an operation is a `public` method (instance, static or extension)
  declared on the class or its partial parts; overloads share one row; properties, nested types and
  non-public methods are excluded. The finding doc keeps the template's headings with audit content
  (comment the deviation in the doc): Context (sources, pin, "RoslynSentinel commit", legend, "Operation
  inventory", "Slice partition"), What is broken (the audit rows, one sub-heading per step), Root cause
  (Roslyn catalogue at pin and the "2026-08 name map"), Why it matters ("Ranking" and "VS Code prior art"
  sub-headings), Recommendation, Out of scope.
- D15: ranking = gain (H > M > L), then effort (S < M < L); the top 10 rows with route `call-public`,
  `call-reflection` or `copy` are probed in Step 10 (a failed probe does not promote rank 11; at most 10
  probes) and get a TODO.md line each in Step 13. Follow-up proposals per candidate are not written in this
  plan (each starts with `/plan-design`); the one proposal written here is the shared host adapter (Step 11),
  which every `call-*` verdict depends on.
- D17 (owner absent, recommended taken: split over-cap slices into sub-slices, 2026-12-11): the Step 1a
  partition (finding doc, "Slice partition") exceeds about 60 operations as whole steps for Step 5 (67) and
  Step 7 (79), and the classes over about 2500 lines (SymbolNavigationEngine, StructuralRefactoringEngine,
  AntiPatternEngine, AsyncOptimizationEngine, GitEngine) are split by operation-name range. So Steps 4, 5,
  6, 7 and 8 run as sub-slices "Step <n>a" and "Step <n>b" (two agents each, the Risks section already
  allows a "Step <n>b" re-dispatch); Steps 2, 3 and 9 stay whole. The finding doc has one "Step <n>x rows"
  heading per sub-slice. Pairing: two sub-slices run at once. Rebalancing moved `DeclarationModifierEngine`
  to Step 3, `TestRunEngine` to Step 5 and several small Basic engines to Step 2 and Step 4; the Done-when
  name check of each slice uses the sub-slice's own rows of the partition table.
- D18 (owner absent, recommended taken: do not add rows outside the partition, 2026-12-11): the Step 8b agent found
  `AsyncOptimizationEngine.FlagMultipleMigrationCandidates` public in source but absent from the Step 1a inventory
  (D16 count 15 for the class). It is recorded in the Step 8b Notes of the finding doc as a would-be `none` row
  (own `[MigrationCandidate]` bookkeeping), not added to the table, so the partition and the Done-when name check stay
  as written. Step 13 can re-check the inventory count (a possible miss in the Step 1a text scan).
- D19 (owner absent, recommended taken: a `partial` probe keeps the route, 2026-12-11): Step 10 ranked 75 rows and
  probed the top 10 (all `call-public`). Rule applied: a probe fails, and the route drops to `keep` or `copy`,
  only when Roslyn gives no action or errors on every mirrored fixture or its output is worse than ours on
  them. Rows where Roslyn serves the mirrors with 0 errors but offers no action on one or more other mirrors (rank 6
  InterpolateString: const format; rank 8 ClassToRecord: initialized properties) or has errors on an extra
  gain-claim shape (rank 2 ConvertForToForEach writes, CS1656; rank 8 non-record base class, CS8864) are
  verdict `partial` / `pass`, keep their route, and carry the case in Notes and Loss. Why: demoting loses the
  Roslyn gains that the probe confirmed (ours emits wrong code on those shapes too), and the adapter proposal
  covers a post-apply compile check. Reversible: Step 13 or the follow-up plan can demote them.

## Execution rules

Run mode: Batched. Not Direct: 14 steps (1a, 1b, 2-13), and the audit slices need a supervisor that appends each slice's
rows and commits.

- No C# edits, no package reference changes, no server restart. Only Markdown under `docs/current/` is
  written: the finding doc `docs/current/findings/finding_roslyn_features_engine_audit.md` (new), the
  proposal `docs/current/proposals/closed/proposal_roslyn_features_host_adapter.md` (new), this plan, `TODO.md`
  and `INBOX.md`. No `Build`/`RunTest` gate is needed (Markdown only); `Git(status)` before each commit.
- Lanes: audit slices (Steps 1a, 1b, 2-9, 12) are `explore-tier2` with `model: sonnet`, read-only; each
  returns its rows in its report and the dispatcher (orchestrator) writes them into the finding doc under
  the step's own heading, so only one writer touches the doc. Step 10 is a `general-purpose` agent: it
  edits and runs the scratch probe under `<scratch root>\plan_design_roslyn_features_engine_audit\probe`
  (never in the repo), reads repo `.cs` only through the RoslynSentinel MCP tools (`GetMethodSource`,
  `ReadFile`), writes nothing in the repo and returns its results as a table that the dispatcher applies.
  Step 11 is `design-doc-scribe` (writes the new proposal file only). Up to two read-only agents run at
  once (Steps 1a+1b, then pairs from Steps 2-9, then Steps 11+12 after Step 10); when two finish together
  the dispatcher writes and commits them one after the other.
- Each audit slice brief carries: this plan path, D7 (pin snapshot path), D11-D14, D16, the finding doc's
  catalogue section (Step 1b) and its class and operation list from the Step 1a partition table.
- Commits: one per finished step (finding doc plus this plan's `- Done:` line; Steps 1a and 1b share
  one commit because the doc is created from both), `Git` scope `listed`,
  trailers `Plan: plan_roslyn_features_engine_audit` and `Co-Authored-By`; the last commit carries
  `Closes: plan_roslyn_features_engine_audit`.
- Overlap: peer sessions edit engine source (roslynsentinel-96 "Resolver reads and ratchet plan",
  roslynsentinel-b8 "Parameter rename phase 2 plan", roslynsentinel-7d "Test engine factories vs DI").
  Read-only audit, so no held files; rows cite the RoslynSentinel commit recorded in Step 1a (D14). No
  baseline or A/B dependency. `TODO.md` and `INBOX.md` are shared: one-line edits only, re-read just
  before editing.

Sizing table (no implementer lanes; tiers in `.claude/implementer-tiers.json` do not apply):

| Step | Writes | Lane | Effort |
| --- | --- | --- | --- |
| 1a, 1b | finding doc (new) | two explore-tier2 sonnet in parallel + dispatcher | M (1a), S (1b) |
| 2-9 | finding doc sections | explore-tier2 sonnet, two at a time | S each |
| 10 | finding doc (dispatcher applies the agent's table), scratch probe | general-purpose | M |
| 11 | proposal (new) | design-doc-scribe | S |
| 12 | finding doc section | explore-tier2 sonnet | S |
| 13 | finding doc, plan, TODO.md, INBOX.md | dispatcher | S |

## Steps

### Step 1a - RoslynSentinel inventory, 2026-08 name map and slice partition
- Files: `docs/current/findings/finding_roslyn_features_engine_audit.md` (new, from `docs/current/templates/finding.md`, headings per D16)
- Depends on: none
- Pairs with: Step 1b (independent; the dispatcher creates the doc once both return)
- Effect: text-neutral (docs only)
- Change: the explore agent returns, and the dispatcher writes into the new doc (Status
  `OPEN <date>. Audit in progress (plan_roslyn_features_engine_audit).`; Context: this plan, the 2026-08
  audit, the D8 probe summary, the D11 legend verbatim):
  1. "RoslynSentinel commit": `Git(operation: log)` HEAD hash at the start of the step (D14).
  2. "Operation inventory": every D16 operation of every class whose name ends in `Engine` in
     `RoslynSentinel.Engines.Basic`, `RoslynSentinel.Engines.Advanced`, `RoslynSentinel.Engines.Core`,
     `RoslynSentinel.Services.*`, `RoslynSentinel.Common` and `RoslynSentinel.Git`, excluding the
     `EngineServiceCollectionExtensions` classes. List each project's files first (`Search(mode: symbol)`
     caps at 30 rows), then `GetFileOutline` per file. One line per class:
     `Project | Class | file(s) | operation count | operation names`.
  3. "2026-08 name map": for each tool/class named in findings #1-#17 of
     `docs/current/findings/closed/finding_roslyn_duplication_audit.md` (`RefactoringEngine`,
     `GranularRefactoringEngine`, `SemanticRefactoringLibrary`, `ModernLoggingEngine`, ...), the current
     class and method that holds that operation (`Search(mode: symbol)` on the method name, `Git(operation:
     log)` on the old file when the name is gone), or "removed".
  4. "Slice partition": assign every class to exactly one of Steps 2-9 using the seeds below, moving
     classes so that no step exceeds about 60 operations; a class over 60 operations, or over about 2500
     lines, is split into Step <n>a/<n>b by operation-name ranges. Seeds: Step 2 Basic refactoring writers
     (BasicRefactoringEngine, MemberEditEngine, SignatureEditEngine, DeclarationModifierEngine); Step 3
     MsToolAugmentEngine, SyntaxUpgradeEngine and the other Basic code-transform engines; Step 4 Basic
     navigation and structure (SymbolNavigationEngine, SolutionStructureEngine, DiscoveryEngine,
     TestRunEngine); Step 5 remaining Basic classes, Engines.Core and Common engines (D14); Step 6
     Advanced structural and generation (StructuralRefactoringEngine, CodeGenerationEngine and other
     Advanced refactoring engines); Step 7 Advanced analysis (AntiPatternEngine, SecurityEngine,
     StackOverflowEngine and other scanners); Step 8 Advanced async (AsyncOptimizationEngine,
     AsyncAnalysisEngine); Step 9 SyntaxModernizationEngine and remaining Advanced classes.
     The seeds name classes, not files (D14); Step 2 seeds (66 operations) and Step 4 seeds (71) are over
     the cap and must be rebalanced.
  5. One empty sub-heading per audit step under "What is broken" ("Step 2 rows", ...).
- Done when: the doc exists with sections 1-5 and the Step 1b catalogue; every inventoried class appears
  in exactly one partition row (the dispatcher checks the class count of section 2 against the partition
  rows); committed together with Step 1b.
- Defaults: a class that is not refactoring or analysis (a cache, a ledger, Git) is still inventoried and
  assigned (it gets `none` rows, D12). Operation counts follow D16. If the agent returns a partial
  inventory, the dispatcher re-dispatches the missing projects as a second agent and merges.
- Effort: M
- Done: 9319341f (together with Step 1b; 64 classes, 450 operations, partition in the finding doc, see D17)

### Step 1b - Roslyn catalogue at the pin
- Files: finding doc, "Root cause" heading (written by the dispatcher with Step 1a)
- Depends on: none
- Pairs with: Step 1a
- Effect: text-neutral (docs only)
- Change: from the pin snapshot (D7) only, return the catalogue: C# refactoring providers (name constant,
  class, path), C# code fix providers (class, path, `FixableDiagnosticIds` where the source shows them), IDE
  analyzers (id, class, path) and the public Workspaces API families of D11. Sources, relative to the
  snapshot `src` folder: `Features/Core/Portable/CodeRefactorings/PredefinedCodeRefactoringProviderNames.cs`,
  `Analyzers/Core/CodeFixes/PredefinedCodeFixProviderNames.cs`, `[ExportCodeRefactoringProvider]`,
  `[ExportCodeFixProvider]` and `[DiagnosticAnalyzer]` attributes under `Features/CSharp/Portable`,
  `Features/Core/Portable`, `Analyzers/CSharp` and `Analyzers/Core` (`Grep` over the snapshot). Mark
  dialog-backed actions (`CodeActionWithOptions` subclasses) so slices can see the `call-reflection` cases.
  The D9 list `C:\tmp\roslyn_providers_inventory.txt` may seed it (it was taken at clone HEAD).
- Done when: the catalogue lists every C# refactoring provider export and every C# code fix provider
  export in the snapshot. Check: the dispatcher counts `Grep` matches of `[ExportCodeRefactoringProvider(`
  and `[ExportCodeFixProvider(` with `LanguageNames.CSharp` in the snapshot's `Features` and `Analyzers`
  folders and compares them with the catalogue row counts; a gap of more than 5 is re-dispatched (the D8
  runtime counts, 81 and 169, are a sanity bound).
- Defaults: VB-only exports are left out; test-only exports are left out.
- Effort: S
- Done: 9319341f (together with Step 1a; 81 refactoring and 169 code fix providers, 121 IDE analyzers; Grep counts equal the catalogue rows)

### Step 2 - Audit slice: Basic refactoring writers
- Files: finding doc, section "Step 2 rows"
- Depends on: Steps 1a, 1b
- Effect: text-neutral (docs only)
- Change: for each operation of the Step 2 partition classes, read the operation (`GetMethodSource`) and
  find the Roslyn counterpart in the Step 1b catalogue; read the counterpart in the pin snapshot (D7); fill
  one D11 row (D12 for shared `none` rows). Gain names concrete cases (for example "named-argument call
  sites", "trivia kept", "overload disambiguation"); Loss names what the switch would drop (snippet
  targeting, a refusal or hint we emit, a mode Roslyn lacks). Rows for operations listed in the Step 1a
  "2026-08 name map" say whether the new evidence (D8) changes the 2026-08 verdict.
- Done when: every Step 2 partition operation name appears in the section (the dispatcher checks each
  name from the partition table with `Grep` over the finding doc section before committing); committed.
- Defaults: no probe runs in slices (Step 10 probes); a counterpart found only by name similarity and not
  read is marked `source-read` only after the counterpart file is opened, otherwise Notes says "unread".
  Ties between `call-public` and `call-reflection` go to `call-public`.
- Effort: S
- Done: b8e95eba (45 rows: call-public 7 / call-reflection 3 / copy 0 / keep 26 / none 9)

### Step 3 - Audit slice: Basic code-transform engines
- Files, Depends on, Effect, Change, Done when, Defaults: as Step 2, for the Step 3 partition classes,
  section "Step 3 rows".
- Effort: S
- Done: 4e54fd00 (32 rows: call-public 14 / call-reflection 0 / copy 0 / keep 9 / none 9)

### Step 4 - Audit slice: Basic navigation and structure
- Files, Depends on, Effect, Change, Done when, Defaults: as Step 2, for the Step 4 partition classes,
  section "Step 4 rows". Counterparts here are mostly public Workspaces APIs (`SymbolFinder`,
  `Renamer`, `SymbolFinder.FindImplementationsAsync`, navigation services); a hand-rolled walk that a public
  API replaces is `call-public`.
- Effort: S
- Done: 420c9b43 (Step 4a, 20 rows: call-public 5 / call-reflection 0 / copy 2 / keep 7 / none 6) and d6a88f20 (Step 4b, 19 rows: call-public 5 / call-reflection 1 / copy 2 / keep 4 / none 7)

### Step 5 - Audit slice: remaining Basic, Engines.Core and Common engines
- Files, Depends on, Effect, Change, Done when, Defaults: as Step 2, for the Step 5 partition classes,
  section "Step 5 rows". `DiffEngine` rows also cite the three-diff finding of the 2026-08 consistency
  audit (#3) and leave the editor-side answer to Step 12.
- Effort: S
- Done: 9cb6e1ec (Step 5a, 14 rows: call-public 0 / call-reflection 0 / copy 0 / keep 7 / none 7) and e8e39430 (Step 5b, 8 rows: call-public 0 / call-reflection 0 / copy 0 / keep 2 / none 6)

### Step 6 - Audit slice: Advanced structural and generation engines
- Files, Depends on, Effect, Change, Done when, Defaults: as Step 2, for the Step 6 partition classes,
  section "Step 6 rows". Dialog-backed counterparts (ExtractInterface, ExtractClass, PullMemberUp,
  MoveStaticMembers, GenerateConstructor/Equals/Overrides with dialog) are `call-reflection`, citing the
  LS non-interactive option services (D9) where one exists.
- Effort: S
- Done: 8eac3dea (Step 6a, 27 rows: call-public 5 / call-reflection 2 / copy 0 / keep 6 / none 14) and 134d16d0 (Step 6b, 19 rows: call-public 3 / call-reflection 0 / copy 0 / keep 3 / none 13)

### Step 7 - Audit slice: Advanced analysis engines
- Files, Depends on, Effect, Change, Done when, Defaults: as Step 2 plus D13, for the Step 7 partition
  classes, section "Step 7 rows". A scan whose rule matches an IDE analyzer is `call-public` (D8 probed
  the headless `CompilationWithAnalyzers` route with 121 C# IDE analyzers); one that needs an analyzer
  option or internal state that public `AnalyzerOptions` cannot set is `call-reflection` or `copy`. The
  rule-to-IDExxxx mapping is `source-read` (D8 ran with no editorconfig and most diagnostics were Hidden),
  so Notes names the severity and option the rule needs; Step 10 probes the top ones.
- Effort: S
- Done: bbb2427a (Step 7a, 35 rows: call-public 1 / call-reflection 0 / copy 0 / keep 3 / none 31) and ecee4d1c (Step 7b, 26 rows: call-public 6 / call-reflection 0 / copy 0 / keep 4 / none 16)

### Step 8 - Audit slice: Advanced async engines
- Files, Depends on, Effect, Change, Done when, Defaults: as Step 7, for the Step 8 partition classes,
  section "Step 8 rows".
- Effort: S
- Done: 9f907118 (Step 8a, 12 rows: call-public 0 / call-reflection 0 / copy 0 / keep 3 / none 9) and 1ee98277 (Step 8b, 21 rows: call-public 0 / call-reflection 0 / copy 0 / keep 1 / none 20)

### Step 9 - Audit slice: modernization and remaining Advanced engines
- Files, Depends on, Effect, Change, Done when, Defaults: as Step 7, for the Step 9 partition classes,
  section "Step 9 rows".
- Effort: S
- Done: 09f68904 (31 rows: call-public 19 / call-reflection 0 / copy 0 / keep 2 / none 10)

### Step 10 - Ranking and probes of the top candidates
- Files: finding doc, section "Ranking"; scratch probe (outside the repo)
- Depends on: Steps 2-9
- Effect: text-neutral (docs only)
- Change: the dispatcher ranks all `call-public`, `call-reflection` and `copy` rows by D15 and hands the
  top 10 to the agent. For a `copy` row the probe runs the Roslyn provider or analyzer whose source would
  be copied (it shows the behaviour the copy would bring); copying itself is not probed. For each of them
  the agent extends the D8 probe (`<scratch root>\plan_design_roslyn_features_engine_audit\probe\Program.cs`, run
  with `dotnet run -c Release` in that folder) with one case each: the Roslyn provider or fix on an input
  that mirrors the RoslynSentinel operation's own test fixture (name the test it mirrors). Record per
  candidate: actions offered, errors after (compile errors in the changed solution), and whether the
  output matches what our operation produces on the same input (match / differs: how), and returns this
  as a table. The dispatcher writes the Ranking section, sets Confidence to `probed` on those rows, and
  for a failed probe changes the row's route to `keep` or `copy` with the failure in Notes (rank 11 is not
  promoted, D15).
- Done when: the Ranking section lists the ordered candidates with a probe result for each of the top 10;
  committed.
- Defaults: probe inputs are single-project AdhocWorkspace documents (as D8); a candidate needing
  multi-project input is probed single-project and noted. The probe never references or edits repo files.
- Effort: M
- Done: f916592d (75 candidates ranked: call-public 65 / call-reflection 6 / copy 4; top 10 probed, all call-public: pass 8 (rank 2 with an erroring extra shape), partial 2 (ranks 6, 8), no route change, D19)

### Step 11 - Proposal: shared Features host adapter
- Files: `docs/current/proposals/closed/proposal_roslyn_features_host_adapter.md` (new, from `docs/current/templates/proposal.md`)
- Depends on: Step 10
- Pairs with: Step 12
- Effect: text-neutral (docs only)
- Change: Status `PROPOSED <date>`. Motivation: the Ranking section and D8. Proposal sketch, each point
  marked decided or open: the PackageReference home for `Microsoft.CodeAnalysis.CSharp.Features` (today
  every Roslyn package is referenced from `RoslynSentinel.Common.csproj`; layering in CLAUDE.md,
  Architecture); composition (System.Composition over `MefHostServices.DefaultAssemblies`, sharing the
  host with the `MSBuildWorkspace`, D8); provider lookup by export `Name` metadata (D8 shows names such as
  "Inline Temporary Code Action Provider"); span from our snippet/symbol targeting; non-interactive option
  services or reflected option results (D3, D9 Lsp services); routing `ApplyChangesOperation.ChangedSolution`
  and internal operations such as `ChangeSignatureCodeActionOperation` through `ApplyProposedChangesAsync`;
  a test pinned to the Roslyn version for every reflection use (D3), including the internal-type discovery
  and instantiation that D11 labels `call-public`; package weight (D8 restore list).
  Alternatives: VS-MEF as the LS does (D9), copy (D4). Open questions as found. Related: this plan, the
  finding doc, the 2026-08 audit, the ChangeSignature blocker.
- Done when: the proposal exists with every section filled; committed.
- Defaults: the proposal states facts and options for the layering home and does not pick one (an owner
  decision for its own `/plan-design`).
- Effort: S
- Done: 80b809a3 (proposal PROPOSED 2026-12-11, 12 open questions)

### Step 12 - VS Code prior art for gaps Roslyn does not address
- Files: finding doc, section "VS Code prior art"
- Depends on: Step 10 (it reads the `keep` rows after Step 10's demotions)
- Pairs with: Step 11
- Effect: text-neutral (docs only)
- Change: per D6, the input is every `keep` row plus a gap list drawn from open docs in
  `docs/current/findings/` and `docs/current/issues/` (not `closed/`) and the untriaged lines of
  `docs/current/INBOX.md`, filtered to editor-side problems (applying edits, undo, file watching and drift,
  text search, diff computation, refactor preview, text model and line endings). Per gap, search the VS
  Code clone `C:\Users\Administrator\source\repos\Microsoft\vscode` (`src/vs/editor`, `src/vs/workbench/services`,
  `src/vs/base`) for prior art and write one row: `Gap (doc link) | VS Code file(s) | pattern | applies to us: yes / partly / no, why`.
- Done when: every gap on the filtered list has a row; committed.
- Defaults: at most 25 gaps (most recent first if more); VS Code code is MIT and may be cited, but no copy
  verdicts are made here.
- Effort: S
- Done: 517ee32a (18 gap rows from 161 candidates: yes 6 / partly 11 / no 1)

### Step 13 - Close the audit
- Files: finding doc, this plan, `docs/current/TODO.md`, `docs/current/INBOX.md`
- Depends on: Steps 10-12
- Effect: text-neutral (docs only)
- Change: finding doc Recommendation (ranked leverage: the host adapter proposal first, then the top
  candidates) and Status `OPEN <date>. Audit complete; follow-ups in TODO.md.`; one TODO.md `[OPEN]` line per
  top-10 candidate (`effort DS`, linking the finding doc row) plus one for the host adapter proposal; move
  this plan's TODO.md `[READY]` line (added at approval by plan-design phase 9) to CLOSED.md (`scripts/Close-TodoItem.ps1` or
  `ProjectDoc(action: close)`); plan Status `IMPLEMENTED <date>. <hashes>` and move it to `plans/closed/`.
- Done when: the closing commit carries `Closes: plan_roslyn_features_engine_audit`.
- Defaults: TODO.md lines go under "P2 Next".
- Effort: S
- Done: the closing commit (`Closes:` trailer); 11 TODO.md lines (host adapter plus top 10), the READY line moved to CLOSED.md, finding Status and Recommendation set.

## Design review (checklist items 1-7, 12)

Items 1-6 have nothing to check: no type, value, helper, layer, caller or wire shape changes. Item 7: the
simplest version is one agent reading all 60 classes; it would not fit one context, so the plan slices by
partition (D10 needs per-operation rows). A smaller scope (refactoring engines only) was rejected by D2.
Item 12: Steps 1a+1b, 2-9 and 11+12 are independent read-only (or new-file) agents with disjoint doc
sections and one writer, the dispatcher. Item 13: no response keys; not applicable.

## Test table

None: the plan changes no code, so checklist items 8-11 have no behaviour to test. The probe in Step 10 is a
measurement under the scratch root, not a test.

## Out of scope

- Any code change or package reference change (follow-up plans per verdict).
- Compiler internals (D2).
- .NET SDK analyzers (CAxxxx) as a route (D13).
- Follow-up proposals per candidate, except the host adapter (D15).
- Tool-layer logic in `Tools.*` and `Services.*` that has no engine operation behind it.

## Risks and open decisions

- Slice context: about 470 operations over 8 slices is about 60 per slice; a slice that runs out of
  context returns a partial table and the dispatcher re-dispatches the rest as Step <n>b (no re-design).
- Probe drift: the Step 10 probe runs against the 5.12.0 packages, matching the pin (D7).

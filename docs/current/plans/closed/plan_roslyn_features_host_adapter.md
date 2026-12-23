# Plan: shared host adapter that runs Roslyn Features refactorings, code fixes and IDE analyzers

**Status:** IMPLEMENTED 2026-12-11. Steps 1-10 in 6b447dd2, 0f1612fe, ca8d45dc, 53352378, 12bbbf1d, cfe9c5c5, f3f40098, 2dd64d72, 9fd2e5b6, 7882123d; dedicated `ProviderFailed` code b528c348; close-out in the commit carrying `Closes: plan_roslyn_features_host_adapter`. A self-contained `Engines.RoslynFeatures` trial project with a Roslyn Features host adapter, three stages, 11 steps, 42 tests and one Experimental smoke transform; no current tool switched.

## Problem

Source: [proposal_roslyn_features_host_adapter.md](../../proposals/closed/proposal_roslyn_features_host_adapter.md).

71 of 75 candidate rows in the Roslyn Features audit are `call-*` verdicts that need one shared piece that
starts Roslyn's refactoring providers, code fix providers and IDE analyzers in our process and hands the
result to the write chokepoint. It does not exist; no project references the Features packages.

**Goal:** that shared adapter, with its package reference and version-pinned tests. It is the first step
that allows trialing switches of engine operations to Roslyn's features.

**Success:** on an `MSBuildWorkspace` solution with more than one project, one refactoring, one code fix,
one analyzer and one options-dialog action run through the adapter; changed, added and removed files are
written through `ApplyProposedChangesAsync` (via `ValidateAndApplyService`) with 0 compile errors; "no action
offered" is a typed result; every reflection use has a version-pinned test; one parallel smoke path
(`use_index_from_end_roslyn`) can be run beside the current `use_index_from_end`.

**Non-goals:** switching any engine operation or current tool value (proposal point 12, audit plan D15).

## Decision

Owner decisions are D0, D1, D10-D13, D16-D20; D2-D8, D14-D15 are measured or source facts; D9 is a corrected probe fact.

- 2026-12-11, D0 (framing): goal, success and non-goals above confirmed; switches stay out of this plan.
- 2026-12-11, D1 (amends D0): one end-to-end smoke path as a parallel implementation, switching no current tool,
  because it is S-M effort (sized in Q26: S on top of the adapter; the plan carries it as Step 8, M with its tests).
- D2 (Q19, probe): the default `MSBuildWorkspace` host serves Features. A refactoring, a code fix and an IDE analyzer
  ran on a loaded two-project solution (one project multi-targeted net10.0 and netstandard2.0) with 0 errors after
  each. Source: `<scratch>\plan_design_roslyn_features_host_adapter\probe_default.txt`, 2026-12-11.
- D3 (Q3, probe): all 81 refactoring and 169 code fix C# providers have parameterless constructors and no imports.
  Composition with `System.Composition` over `MefHostServices.DefaultAssemblies` stays (it carries the export
  metadata); direct instantiation is possible.
- D4 (Q4, probe): a separate container and `MSBuildWorkspace.Create(props, MefHostServices.Create(container))` gave
  identical results (`probe_owncontainer.txt`). No workspace-creation change; `PersistentWorkspaceManager` is not touched.
- D5 (Q11, probe): cold compose about 0.65 s, exports 0.18 s, instantiate 0.19 s, working set +50 MB, once per process.
  Disk about 8.7 MB (Features 5.68, CSharp.Features 2.33, DiaSymReader 0.35, Elfie 0.15, Scripting 0.14).
- D6 (Q5, investigation): providers are keyed `(kind, Name)` with language C#; analyzers by type full name (IDE0041 and
  IDE0049 are each reported by two analyzers). All 81 + 169 export names are non-empty and unique per kind; four are
  shared across kinds. Names are string literals (the Roslyn constants are internal).
- D7 (Q8, investigation): a new converter (in the new project, D13) turns a changed solution into writes, deletes and
  `createsFiles`. Beyond `ExtractionSolutionOps.DiffAsync` (`Engines.Basic`, internal; it throws on removed documents)
  it must compose a path for a null `FilePath` (else the write lands in the server working directory), map a rename to
  delete plus write, refuse non-document changes, refuse an added path already in the solution, and collapse identical
  texts for one path. Line endings need no handling (the write chokepoint normalizes). `LinkedDocuments` (Common) is not
  reused: it applies a text to a solution, while the converter produces writes.
- D8 (adapter call rule): always `GetOperationsAsync(originalSolution, progress, ct)`; the short overload cleans up
  against `Workspace.CurrentSolution`, which can differ from the manager's solution (`CodeAction_Cleanup.cs:101-105`,
  `PersistentWorkspaceManager.cs:3045-3059`).
- D9 (Q20, Q21, probe, corrected): `Microsoft.CodeAnalysis.CSharp.Features` 5.12.0 added to `Common.csproj` in a throwaway
  worktree at 00c09160: build OK; full suite 0 failures except
  `ProjectsArchitectureDocFreshness_WhenCommittedFileExists_MatchesRegeneratedContent`. That failure is NOT caused
  by the package: `architecture_projects.md` lists only project references, and the same test also fails in a
  worktree at ff5635c3 without the package (cause untraced; worktree artifact or pre-existing; it passes in the main
  tree per the 0-failure baseline). Distinct warnings with and without the package: 291 and 291, identical.
  Side effect: `Invoke-WorktreeTests.ps1` wrote the main tree's `.roslynsentinel/full-test-marker.json`.
- 2026-12-11, D10 (Q23): one plan, three stages in order (refactorings; code fixes and analyzers; the dialog action
  last, so a run can stop before it).
- 2026-12-11, D11 (Q18): ExtractInterface only in the dialog stage, by reflected options, always into a new file;
  ChangeSignature stays out of v1. Other dialog actions return a typed "options required" outcome.
- 2026-12-11, D12 (Q1, Q2): a new project `RoslynSentinel.Engines.RoslynFeatures` holds the
  `Microsoft.CodeAnalysis.CSharp.Features` package and the adapter, as a self-contained trial.
- 2026-12-11, D13 (owner-approved layering exception): everything of this trial may live in that project for now,
  including logic and types that belong in other layers (converter, result types, option builders, the code-fix loop).
  If the trial passes, it is split and rehomed correctly later (Step 11 records the follow-up). The 1500-line and
  "no new code in Common" rules still apply to every other file the plan touches.
- 2026-12-11, D14 (Q13): the adapter returns a typed result (file writes, deletes, `createsFiles`, outcome); the caller
  writes it through `ValidateAndApplyService`. The adapter does not write.
- D15 (Q9, settled by D14): `ValidateAndApplyService.ValidateAndApplyAsync` compiles the whole change set on every call
  (`preValidatedAgainst` null = always compile; `createsFiles` must be true for added documents). Compile validation
  is always on, with no opt-out.
- 2026-12-11, D16 (Q17): the call carries a selector (title match, and `EquivalenceKey` match when set). Zero or several
  matches return a typed refusal listing the offered actions with a ready retry selector. No first-match. Evidence:
  `EquivalenceKey` is null on 4 of 8 probed actions and, where set, copies the localized title. Selectors the plan's own
  code uses are named constants in one place (`ActionSelectors`, Step 2).
- 2026-12-11, D17 (Q22, owner-approved exception): the write is proven by end-to-end tests through the real workspace
  manager, adding ONE entry (one test file, `RoslynFeatureWriteEndToEndTests.cs`) to `RealWorkspaceManagerRatchetTests`'
  existing "Deliberate end-to-end disk smoke test" group, an exception to the allowlist's shrink-only intent. Refinement
  made while writing the plan (same single exception): the multi-target `MSBuildWorkspace` tests T31-T32 also load their
  temp solution through that real manager (its workspace is `MSBuildWorkspace.Create(properties)`, `PersistentWorkspaceManager.cs:779`),
  in the same file, instead of a hand-built `MSBuildWorkspace` with its own MSBuild registration (which could race the
  manager's `MsBuildRegistrationLock`). All other tests are light.
- 2026-12-11, D18 (Q26): the smoke path is `use_index_from_end_roslyn`, a new `transform` value on the Experimental tool
  `ApplyFileCodeTransform`, returning the same result shape (`DocumentEditResult`, text only, nothing written) as
  `use_index_from_end` (IDE0056 plus its fix through the adapter), so the two can be run on one file and compared.
  `Tools.Experimental` references the new project (inside D13).
- 2026-12-11, D19 (Q7): ExtractInterface option builders are reflected, inside the adapter; nothing is copied from
  Roslyn's language server (no third-party notice).
- 2026-12-11, D20 (Q10): a failing version-pinned test fails the test run; the Roslyn bump waits. No startup check or
  per-operation disabling.
- 2026-12-11, Readiness (plan-design): independent review clean at ff5635c3. Three review rounds; round 1 found 3 blocking defects
  and about 30 gaps, round 2 eight more, round 3 only three plan-internal count mismatches, all fixed. Accepted open points: `dotnet sln add`
  on a `.slnx` and `CreateFile` in a brand-new project are source-read routes, not run (Step 1 and the Risks section say what to do if they
  fail); `RunTest` forwarding the `|` filter verbatim is unverified.
- Defaults (implementer defaults, stated in the steps): the adapter takes a `Document` plus `TextSpan`, snippet and
  symbol mapping belongs to each later switch (Q6); "no action offered" is a typed outcome (Q12); a rename is delete-old
  plus write-new and a case-only rename is refused, a null `FilePath` gets project directory + `Folders` + `Name`,
  `OpenDocumentOperation` is ignored (Q14); identical texts for one path collapse, different texts are refused naming the
  projects, and a new file reaching only one target of a multi-targeted project is existing write-path behaviour (INBOX
  2026-12-11), not fixed here (Q15); any other operation or non-document change is refused with a typed outcome (Q16); a
  throwing provider becomes a typed failure with the exception type name only, cancellation propagates (Q24); built-in
  providers only, from `MefHostServices.DefaultAssemblies` (Q25).
- Design review (checklist 7): the simplest version is refactorings only, inside `Engines.Core`, with no code fix, analyzer,
  dialog or smoke path. The chosen design is larger because the owner asked for a self-contained trial project (D12) and for
  all four capabilities plus a smoke path (D0, D1). Steps are ordered so a run can stop after any stage.

## Execution rules

- Run mode: Batched. Eleven steps over eight projects with a pair-heavy slice map; an orchestrator per batch keeps the
  dispatcher out of the build loop.
- One `Build`/`RunTest` at a time. Implementers never run tests; the dispatcher builds and runs the named tests.
- Gates: `Build` 0 errors; baseline 0 failing tests at the commit the run starts on (run the doc-freshness tests in the
  main tree, never in a worktree, D9). Warnings: compare with `docs/known-build-warnings.*.txt` via `scripts/build.ps1`;
  no new rows from the two new projects.
- Ratchets: roughly a dozen production ratchets scan every `RoslynSentinel.Engines.*` folder, so the new project is subject to
  them with no list edit (among them `FirstMatchRatchetTests`, `PathComparisonRatchetTests`, `BareFileWriteRatchetTests`,
  `StaleReadPolicyRatchetTests`, `WhitespaceRatchetTests`, `NewlineLiteralRatchetTests`, `EnvelopeReferenceRatchetTests`,
  `DocumentEditResultInitializerScanTests`, and the tool-not-found scan in `ErrorPolicyKindRatchetTests`). Code rules that follow:
  no `.Documents` scan keyed on `FilePath` (use `Solution.GetDocumentIdsWithFilePath`), no name-keyed `First`/`FirstOrDefault`,
  path comparison only through the helper `PathComparisonRatchetTests` expects, no bare file writes. Steps 3, 4, 5, 7, 10 end
  with the dispatcher running, in `Tests.Engines.Basic` and `Tests.Server`, `RunTest` with filter
  `TestCategory=Ratchet|TestCategory=DocumentEditResultContract` (that ratchet carries the second category); a failure is fixed
  in the code, never by raising a baseline.
- Gated tools (`McpServerStatus(toolListing: inactive)`, 2026-12-11): `CreateProject` (class `WorkspaceTools`) and
  `ApplyFileCodeTransform` are inactive by default; enable with `McpToolsetControl(names: [...], enabled: true)` before use.
  `CreateFile`, `ReplaceSnippet`, `Member`, `Build`, `RunTest`, `Search`, `Git` are active.
- `CreateProject` shells out to `dotnet new <type>` then `dotnet sln <slnx> add` (`ProjectStructureEngine.cs:1773-1869`,
  source-read, not run); it leaves a `Class1.cs` per project. After Step 1 run `LoadSolution(forceReload: true)`. `CreateFile` in a
  project outside the loaded solution is believed to write with a warning (`WorkspaceFileEditService.cs:2499-2613`, source-read, not
  run); if it refuses, report `TOOL-GAP:` and stop.
- Tool authoring rules apply to Step 8 (the only step that changes tool errors): no raw exceptions or paths in a tool's
  error; a not-found or zero-result error states what was searched and names the next call; error text carries facts and
  options only, never policy.
- New public types are in-process records and enums (not serialized; the smoke path maps to the existing
  `DocumentEditResult`), so `dto-conventions` NEW-DTO justification does not apply.
- Overlap: this plan-design session (e4afe8c7) owns the plan. At 2026-12-11 peers hold uncommitted edits in
  `CodeGenerationEngine.cs`, `BasicRefactoringEngine.cs`, `MsToolAugmentEngine.cs`, `INBOX.md` and the audit finding; none
  is touched by this plan. Before Steps 8 and 9 run `Git(status)` for `CodeTransformTools.cs`, `CodeTransformCatalogues.cs`,
  `ExperimentalModeTests.cs`, `ServiceRegistrationExtensionsAdvanced.cs` and `RealWorkspaceManagerRatchetTests.cs`; if a peer
  holds one, use `peer-coordination`. Baselines are not pinned to a commit beyond "the run's starting commit"; there is no A/B step.

Sizing (`.claude/implementer-tiers.json`: depth tier 1 = 3 files, 15 edits, 1 acceptance; sweep not used). Projects touched by the
plan: eight (the two new ones, `Common`, `Tools.Experimental`, `Server.Advanced`, `Tests.Server`, `Tests.Engines.Basic` for the
ratchet entry, and `Tests.Harness` only if a golden is red).

| Step | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 5 (2 csproj, slnx, test AssemblyInfo if present, delete 2 `Class1.cs`) | about 10 | 0 | 2 new | over 3 files | implementer-senior |
| 2 | 9 new | 9 CreateFile | 0 | 1 | over 3 files | implementer-senior |
| 3 | 3 (host, keys, 1 test file) | about 8 | 0 | 2 | fits | implementer-senior (logic); test-writer (tests) |
| 4 | 2 (converter, 1 test file) | about 6 | 0 | 2 | fits | implementer-senior; test-writer |
| 5 | 3 (runner, selector, 1 test file with two classes) | about 8 | 0 | 2 | fits | implementer-senior; test-writer |
| 6 | 2 (E2E test file, ratchet entry) | about 4 | 0 | 2 | fits | test-writer |
| 7 | 2 (runner, 1 test file) | about 6 | 0 | 2 | fits | implementer-senior; test-writer |
| 8 | 8 (tool, catalogue, `ServiceRegistrationExtensionsAdvanced.cs`, tools csproj, count test, `FeatureResultErrors.cs`, 2 new test files) | about 14 | 0 | 5 | over 3 files | implementer-senior; test-writer |
| 9 | 1 (E2E test file) | 2 tests | 0 | 1 | fits | test-writer |
| 10 | 4 (runner, 2 new test files, the E2E file for T37) | about 8 | 0 | 2 | over 3 files | implementer-senior; test-writer |
| 11 | 3 docs | 3 | 0 | 0 | fits | direct edit |

## Steps

Slice map: 1 -> 2 -> {3 || 4} -> 5 -> {6 || 7} -> {8 || 9} -> 10 -> 11. Pairs have disjoint files except Step 9, which appends to the
file Step 6 created (Step 9 starts after Step 6 is built). The dispatcher builds once per pair. Steps 1-2 and the test project are
text-neutral; Step 8 is the only caller-visible step (Experimental mode, off by default). Step 10 is last of the feature steps so a
run can stop after Step 9 with stages 1 and 2 complete.

### Step 1 - Projects, package and wiring
- Files: `RoslynSentinel.Engines.RoslynFeatures/RoslynSentinel.Engines.RoslynFeatures.csproj` (new),
  `RoslynSentinel.Tests.Engines.RoslynFeatures/RoslynSentinel.Tests.Engines.RoslynFeatures.csproj` (new),
  `RoslynSentinel.slnx`, the `Class1.cs` of each new project (delete with `DeleteFile`), a copy of the parallelism
  `AssemblyInfo.cs` from `RoslynSentinel.Tests.Engines.Basic` if it has one, `docs/generated/architecture_projects.md` (regenerated).
- Depends on: none.
- Effect: text-neutral.
- Change: enable `CreateProject`; create both class libraries with it. `CreateProject` has only `projectName` and `projectType`
  (`WorkspaceTools.cs:300-308`), so afterwards open `RoslynSentinel.slnx` and move the test project's entry under the
  `<Folder Name="/Tests/">` block like its siblings (entry format: `<Project Path="RoslynSentinel.Tests.Engines.Basic/RoslynSentinel.Tests.Engines.Basic.csproj" />`).
  Delete both `Class1.cs`. Then edit the csprojs. Engines project: copy `RoslynSentinel.Engines.Core.csproj` (`net10.0`,
  `ImplicitUsings`, `Nullable`, `Configurations` `Debug;Release;DebugVisualStudio`, `<Using Include="RoslynSentinel.Common" />`),
  `ProjectReference` to `..\RoslynSentinel.Common\RoslynSentinel.Common.csproj`, `PackageReference Microsoft.CodeAnalysis.CSharp.Features`
  `Version="5.12.0"` (same version as `Common.csproj:22-23`), `InternalsVisibleTo` `RoslynSentinel.Tests.Engines.RoslynFeatures`.
  Test project: copy `RoslynSentinel.Tests.Engines.Basic.csproj` (same package versions and global usings; read it first), with
  `ProjectReference`s to Common, `RoslynSentinel.Engines.RoslynFeatures`, `RoslynSentinel.Engines.Basic` (for the public `BuildIsolation`, Step 6),
  `RoslynSentinel.Tests` and `RoslynSentinel.Tests.Support.Basic`.
  Do NOT copy `LeakDetectorSetUp.cs` (`ProcessStateWriteRatchetTests` allowlists it by name); the heavy fixture class applies the ambient test-host defaults itself (Step 6). Root namespaces
  `RoslynSentinel.Engines.RoslynFeatures` and `RoslynSentinel.Tests.Engines.RoslynFeatures`.
- Done when: `LoadSolution(forceReload: true)` loads both projects; `Build` 0 errors; the dispatcher runs
  `scripts/Generate-ArchitectureMap.ps1`, then `RunTest` for `RoslynSentinel.Tests.Server` filter `ArchitectureDocFreshness`, and for
  `RoslynSentinel.Tests.Engines.Basic` filters `PlacementGraphTests`, `TestPlacementRatchetTests` and `TestCategory=Ratchet`, all green.
- Defaults: a ratchet or test that lists projects by name and fails because of the new projects gets the new name in its list
  in this step (one file; more than one is a RESCOPE). Tie goes to copying a sibling csproj verbatim.
- Effort: S. Lane: implementer-senior.
- Done: 6b447dd2. Note: `Common.csproj` has no `CSharp.Features` reference (only `CSharp.Workspaces` and `Workspaces.MSBuild`, 5.12.0); the new package is pinned to 5.12.0 to match them.

### Step 2 - Contract skeleton
- Files (all new, in `RoslynSentinel.Engines.RoslynFeatures`, namespace `RoslynSentinel.Engines.RoslynFeatures`), created in this
  order so each file compiles when written (definitions before users): `ExtractInterfaceRequest.cs`, `ProviderKey.cs`,
  `FeatureResult.cs`, `FeatureResultErrors.cs`, `ActionSelector.cs`, `RoslynFeatureHost.cs`, `ChangedSolutionConverter.cs`,
  `RoslynFeatureRunner.cs`, `ServiceCollectionExtensions.cs` (nine files).
- Depends on: Step 1.
- Effect: text-neutral (no callers).
- Change: one `CreateFile` per file, final signatures, bodies `throw new NotImplementedException(); // TODO: implement (Step <n>)`
  except `ServiceCollectionExtensions` (a real body, below):
  - `ExtractInterfaceRequest.cs`: `public sealed record ExtractInterfaceRequest(string InterfaceName, string FileName, IReadOnlyList<string> MemberNames);` (always a new file, D11).
  - `ProviderKey.cs`: `public enum RoslynFeatureKind { Refactoring, CodeFix, Analyzer }`; `public sealed record ProviderKey(RoslynFeatureKind Kind, string Name);`
    `public static class ProviderKeys` with `public static readonly ProviderKey` members `InlineTemporary`, `MoveType`, `SyncNamespace`,
    `ExtractInterface` (refactorings), `UseIndexOperatorFixer` (code fix), `UseIndexOperatorAnalyzer` (analyzer, type full name); the
    skeleton values are `""` and Step 3 fills them.
  - `FeatureResult.cs`: `public enum FeatureOutcome { Changed, NoActionOffered, OptionsRequired, SelectorNoMatch, SelectorAmbiguous,
    ProviderNotFound, ProviderFailed, UnsupportedChange, PathAlreadyExists, CaseOnlyRename, DivergentLinkedTexts, MemberNotFound }`;
    `public sealed record ActionOffer(string Title, string? EquivalenceKey, bool RequiresOptions);`
    `public sealed record FeatureResult` with `required FeatureOutcome Outcome`, `ProviderKey? Provider`, `DocumentChangeSet Changes` (empty default),
    `IReadOnlyList<FilePathWrapper> DeletePaths`, `bool CreatesFiles`, `IReadOnlyList<ActionOffer> Offers`, `string? ProjectName`,
    `IReadOnlyList<string> OtherProjects`, `IReadOnlyList<string> ConflictingProjects`, `IReadOnlyList<string> UnknownNames`,
    `string? FailureType` (exception type name only), `int FixesApplied`. `DocumentChangeSet` is `RoslynSentinel.Common.DocumentChangeSet`;
    `FilePathWrapper` is `RoslynSentinel.Common.Paths.FilePathWrapper`.
  - `FeatureResultErrors.cs`: `public static class FeatureResultErrors` with `public static ResultError ToResultError(FeatureResult result)`
    (`ResultError` is `RoslynSentinel.Common.ResultError`; stub until Step 8).
  - `ActionSelector.cs`: `public sealed record ActionSelector(string? Title = null, string? EquivalenceKey = null)` with
    `public IReadOnlyList<ActionOffer> Match(IReadOnlyList<ActionOffer> offers)`; and `public static class ActionSelectors` with
    `public static readonly ActionSelector UseIndexOperatorFix = new(Title: "Use index operator")` (the title the probe printed for IDE0056).
  - `RoslynFeatureHost.cs`: `public sealed class RoslynFeatureHost` : `public static RoslynFeatureHost Instance { get; }` (lazy-backed: composing the
    MEF container happens on the first `TryGet*` or `Keys` call, never at registration or construction, so servers and test providers that
    register the runner do not pay D5's cold compose),
    `internal RoslynFeatureHost(IEnumerable<CodeRefactoringProvider> extraRefactorings)` (test seam), `public bool TryGetRefactoring(ProviderKey key, out CodeRefactoringProvider provider)`,
    `TryGetCodeFix(ProviderKey, out CodeFixProvider)`, `TryGetAnalyzer(ProviderKey, out DiagnosticAnalyzer)`, `public IReadOnlyList<ProviderKey> Keys(RoslynFeatureKind kind)`.
  - `ChangedSolutionConverter.cs`: `public static class ChangedSolutionConverter` with
    `public static Task<FeatureResult> ConvertAsync(Solution original, Solution changed, ProviderKey provider, string? solutionRoot, CancellationToken ct)`.
  - `RoslynFeatureRunner.cs`: `public sealed class RoslynFeatureRunner(RoslynFeatureHost host)` holding `private readonly RoslynFeatureHost _host = host;`
    (avoids an unused-parameter warning), `public const int DefaultMaxFixes = 100;` (a safety cap, not a measured number; the one definition), and
    `Task<FeatureResult> RunRefactoringAsync(Document document, TextSpan span, ProviderKey provider, ActionSelector selector, CancellationToken ct)`,
    `Task<IReadOnlyList<Diagnostic>> RunAnalyzerAsync(Document document, ProviderKey analyzer, CancellationToken ct)`,
    `Task<FeatureResult> RunCodeFixAsync(Document document, Diagnostic diagnostic, ProviderKey fixer, ActionSelector selector, CancellationToken ct)`,
    `Task<FeatureResult> FixAllInDocumentAsync(Document document, ProviderKey analyzer, ProviderKey fixer, ActionSelector selector, int maxFixes, CancellationToken ct)`,
    `Task<FeatureResult> RunExtractInterfaceAsync(Document document, TextSpan span, ExtractInterfaceRequest request, CancellationToken ct)`.
    All take `solutionRoot` from the document's project directory; the runner has no other state.
  - `ServiceCollectionExtensions.cs` (implemented now, no stub): `public static IServiceCollection AddRoslynSentinelRoslynFeatures(this IServiceCollection services)`
    registers `RoslynFeatureHost.Instance` and `RoslynFeatureRunner` as singletons (`Microsoft.Extensions.DependencyInjection.Abstractions` arrives transitively through Common; if not, add the package reference at the version Common's siblings use).
- Done when: `Build` 0 errors; `Search(mode: text, query: "NotImplementedException", fileGlob: "RoslynSentinel.Engines.RoslynFeatures/**")`
  lists exactly the skeleton stubs (Step 11 requires it empty).
- Defaults: a signature that must change during Steps 3-7 is changed in the step that needs it and named in that step's report; no extras.
- Effort: S. Lane: implementer-senior.
- Done: 0f1612fe. `RoslynFeatureHost.Instance` and its internal constructor are trivial real code (TODO for lazy composition in Step 3); no signature changed.

### Step 3 - Provider host, keys and pinned tests
- Files: `RoslynFeatureHost.cs`, `ProviderKey.cs` (fill `ProviderKeys`), `RoslynSentinel.Tests.Engines.RoslynFeatures/ProviderKeyPinTests.cs` (new).
- Depends on: Step 2. Pairs with: Step 4.
- Effect: text-neutral.
- Change: `RoslynFeatureHost` composes once (lazy, thread-safe): `new ContainerConfiguration().WithAssemblies(MefHostServices.DefaultAssemblies).CreateContainer()`,
  reads `Lazy<CodeRefactoringProvider, IDictionary<string, object>>` and `Lazy<CodeFixProvider, IDictionary<string, object>>`
  exports, keeps those whose `Languages` metadata contains `C#`, keyed `(kind, Name metadata)`; analyzers: C# types with
  `DiagnosticAnalyzerAttribute` for C# in the `Microsoft.CodeAnalysis.Features` and `Microsoft.CodeAnalysis.CSharp.Features`
  assemblies, created with `Activator.CreateInstance(type, true)`, keyed by type full name. Model: the probe
  `<scratch>\plan_design_roslyn_features_engine_audit\probe\Program.cs:15-30,221-228` (scratch = `c:\Users\Administrator\source\repos\RoslynSentinel-ScratchDir`).
  The `Name` strings for `ProviderKeys` are the export names in the 5.12.0 package (pin sources
  `<scratch>\roslyn_pin_1324e1d3\src\Features\Core\Portable\CodeRefactorings\PredefinedCodeRefactoringProviderNames.cs` and the matching
  `PredefinedCodeFixProviderNames.cs`; the analyzer is `CSharpUseIndexOperatorDiagnosticAnalyzer`, take its full name from the assembly). Built-in providers only
  (Q25). Implement the internal test-seam constructor (extra refactorings appended under `ProviderKey(Refactoring, type full name)`).
- Done when: `Build` 0 errors. Tests (dispatcher): T1, T2, T3, T5 pass (`ProviderKeyPinTests`); Ratchet-category tests green.
- Defaults: a key that resolves to 0 or 2 exports is a RESCOPE (report it), never a silent first match.
- Effort: M. Lane: implementer-senior (host), then test-writer (tests).
- Done: ca8d45dc. A duplicate `(kind, Name)` throws `InvalidOperationException` at composition. Code and tests went in one implementer-senior dispatch.

### Step 4 - Changed-solution converter and tests
- Files: `ChangedSolutionConverter.cs`, `RoslynSentinel.Tests.Engines.RoslynFeatures/ChangedSolutionConverterTests.cs` (new).
- Depends on: Step 2. Pairs with: Step 3.
- Effect: text-neutral.
- Change: implement `ConvertAsync` per D7 and the defaults. Model the key construction and unchanged-text skip on
  `ExtractionSolutionOps.DiffAsync` (`RoslynSentinel.Engines.Basic/ExtractionSolutionOps.cs:53-89`; do not call it, it is internal to
  `Engines.Basic`): keys are `new FilePathWrapper(absolutePath, solutionRoot)`. Walk `changed.GetChanges(original).GetProjectChanges()`:
  changed documents (text differs) -> writes; added documents -> writes with `CreatesFiles = true`, path = `FilePath` when set, else
  project directory + `Folders` + `Name` (project directory from `Project.FilePath`); removed documents -> `DeletePaths`; name-only
  changes -> delete old path plus write at the same directory with the new name (case-only -> `CaseOnlyRename`); an added path already in
  `original` (`original.GetDocumentIdsWithFilePath(path)` not empty) -> `PathAlreadyExists`; the same path from several documents: identical
  text collapses, different text -> `DivergentLinkedTexts` with `ConflictingProjects`; any added/removed project, reference, option,
  additional or analyzer-config document change -> `UnsupportedChange`. A change set with no writes and no deletes -> `NoActionOffered`.
  Obey the ratchet code rules in Execution rules.
- Done when: `Build` 0 errors. Tests T6-T16 pass; Ratchet-category tests green.
- Defaults: tie goes to refusing with a typed outcome over writing anything uncertain; Roslyn's linked-file merger is not used.
- Effort: M. Lane: implementer-senior, then test-writer.
- Done: 53352378. The converter also refuses (UnsupportedChange or PathAlreadyExists): a document with no path anywhere, a Folders-only change, delete or rename of a path another document still holds, one path both deleted and written, a rename onto an existing path, a project or assembly name change. Renames set `CreatesFiles`; `ProjectName` is the first contributing project.

### Step 5 - Refactoring runner and action selector
- Files: `RoslynFeatureRunner.cs`, `ActionSelector.cs`, `RoslynSentinel.Tests.Engines.RoslynFeatures/RoslynFeatureRunnerTests.cs` (new; holds the classes `RoslynFeatureRunnerTests` and `ActionSelectorTests`).
- Depends on: Steps 3 and 4.
- Effect: text-neutral.
- Change: `RunRefactoringAsync`: look up the provider (miss -> `ProviderNotFound`); run
  `provider.ComputeRefactoringsAsync(new CodeRefactoringContext(document, span, actions.Add, ct))`; flatten `NestedActions`; build
  `ActionOffer`s (`RequiresOptions` = action is `CodeActionWithOptions`); none -> `NoActionOffered`; apply `selector.Match`: 0 ->
  `SelectorNoMatch`, more than 1 -> `SelectorAmbiguous` (both carry `Offers`); a selected `CodeActionWithOptions` -> `OptionsRequired`
  with `Offers`; else call `GetOperationsAsync(document.Project.Solution, new Progress<CodeAnalysisProgress>(), ct)` (D8, never the short
  overload; `CodeAnalysisProgress` is in namespace `Microsoft.CodeAnalysis`); the result is an `ImmutableArray<CodeActionOperation>` here (and
  an `IEnumerable<CodeActionOperation>` from the options overload in Step 10), so the shared convert path takes `IEnumerable`; take the
  `ApplyChangesOperation`, ignore `OpenDocumentOperation`, any other operation type -> `UnsupportedChange`; convert with
  `ChangedSolutionConverter` (`solutionRoot` = the project's directory); fill `ProjectName` and `OtherProjects` (other projects whose
  documents have the same file path, via `GetDocumentIdsWithFilePath`). Any exception other than `OperationCanceledException` ->
  `ProviderFailed` with `FailureType` = exception type name only. `ActionSelector.Match`: exact ordinal-ignore-case `Title` and exact
  `EquivalenceKey` when each is non-null; both null matches nothing.
- Done when: `Build` 0 errors. Tests T17-T26 (including T17b) pass; Ratchet-category tests green.
- Defaults: the runner takes the caller's `Document` as given (Q6); it never picks a target project itself.
- Effort: M. Lane: implementer-senior, then test-writer.
- Done: 12bbbf1d. The shared convert path for Steps 7 and 10 is `RoslynFeatureRunner.ConvertOperationsAsync(IEnumerable<CodeActionOperation>, Solution, ProviderKey, Document, ct)`. T19 finds the rename offer by the title prefix "Rename file" (TODO in code, INBOX line); pin the literal title before relying on it as a title-change canary.

### Step 6 - End-to-end test class on a real workspace: multi-project load and ratchet entry
- Files: `RoslynSentinel.Tests.Engines.RoslynFeatures/RoslynFeatureWriteEndToEndTests.cs` (new),
  `RoslynSentinel.Tests.Engines.Basic/RealWorkspaceManagerRatchetTests.cs` (one entry in the "Deliberate end-to-end disk smoke test"
  group at ~:272: `"RoslynSentinel.Tests.Engines.RoslynFeatures/RoslynFeatureWriteEndToEndTests.cs"`).
- Depends on: Step 5. Pairs with: Step 7.
- Effect: text-neutral.
- Change: tests T31-T32 in the class `RoslynFeatureWriteEndToEndTests`. Fixture: the test writes a two-project solution to a temp folder
  (a net10.0 App referencing a `net10.0;netstandard2.0` Lib, a linked file, a class in a mismatched file name, a type in a wrong-namespace
  subfolder; the shapes of `<scratch>\plan_design_roslyn_features_host_adapter\probe\Program.cs` `MakeFixture`), restores it the way
  `TestSolutionFixture`'s private restore does (`RoslynSentinel.Tests/TestSolutionFixture.cs:~185-228`, read it first: it calls the public
  `BuildIsolation.RemoveInheritedMsBuildPins(environment)` from `RoslynSentinel.Engines.Basic`, sets `MSBUILDDISABLENODEREUSE=1` and
  `DOTNET_CLI_USE_MSBUILD_SERVER=0`, and passes `-nodeReuse:false --disable-build-servers`, because the manager's `MSBuildLocator.RegisterDefaults()`
  pins variables a restore child must not inherit; copy that routine, do not call a bare `dotnet restore`), and
  loads it with `Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance, ...).LoadSolutionAsync(path)`
  (pattern `NamedArgumentsToolTests.cs:~66-75`) using the manager's committed solution (`GetSolutionAsync(ReadSource.Committed, ct)`). The
  tests carry `[Category("OutOfProcess")]` and a comment stating the justification (only a real MSBuild load shows multi-target documents
  and null `FilePath` on moved files).
- Done when: `Build` 0 errors; `RunTest` with suite `full` and filter `RoslynFeatureWriteEndToEndTests` (T31, T32) and
  `RealWorkspaceManagerRatchetTests` green.
- Defaults: asserts are on structured fields (outcome, paths, counts); no message text. The fixture class calls
  `TestHostAmbientDefaults.Apply()` in its `[OneTimeSetUp]` (it normally runs from `WorkingDirectoryLeakDetector`, `RoslynSentinel.Tests/WorkingDirectoryLeakDetector.cs:27`,
  which this assembly does not copy); if it is not accessible from the test project, report it instead of copying the leak detector.
- Effort: M. Lane: test-writer.
- Done: cfe9c5c5. T32 proves the typed rename/move shapes on the single-target App project; on the multi-target Lib file the converter refuses rename/move with `UnsupportedChange` (a path another document still holds), pinned as part (c). Extra commit 1fa27a82 pins T19's literal title "Rename file to Foo.cs" (the title includes the target file name).

### Step 7 - Analyzers, code fixes and fix-all
- Files: `RoslynFeatureRunner.cs`, `RoslynSentinel.Tests.Engines.RoslynFeatures/CodeFixRunnerTests.cs` (new).
- Depends on: Step 5. Pairs with: Step 6.
- Effect: text-neutral.
- Change: `RunAnalyzerAsync`: `compilation.WithAnalyzers(ImmutableArray.Create(analyzer), document.Project.AnalyzerOptions)` and return the
  diagnostics located in the document's syntax tree (model: probe `Program.cs` "analyzer" block). `RunCodeFixAsync`:
  `fixer.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (a, _) => actions.Add(a), ct))`, then the same
  offer/selector/apply path as Step 5 (one shared private method). `FixAllInDocumentAsync`: loop up to `maxFixes`: analyze, take the last
  diagnostic in the file, fix it, continue on the changed document; stop when none remain; the result is the converter output against the
  original solution with `FixesApplied` set. Callers pass `RoslynFeatureRunner.DefaultMaxFixes`. Cost: the probe measured about 250 ms for
  the first analyzer run (cold); T30 records its wall time in the report, no hard gate. `CodeFixProvider.GetFixAllProvider()` is the
  alternative if the loop proves clumsy; report it instead of switching silently. A selected `CodeActionWithOptions` -> `OptionsRequired`.
- Done when: `Build` 0 errors. Tests T27-T30 pass; Ratchet-category tests green.
- Defaults: ties go to refusing; the selector for the IDE0056 fix is `ActionSelectors.UseIndexOperatorFix`.
- Effort: M. Lane: implementer-senior, then test-writer.
- Done: f3f40098. The fix-all loop worked (T30 whole test about 4.0 s cold); `GetFixAllProvider` not needed. `RunAnalyzerAsync` throws `InvalidOperationException` for a missing analyzer key (its return type has no failure channel); `FixAllInDocumentAsync` checks the key first and returns `ProviderNotFound`. `RunRefactoringAsync`'s selector-and-apply tail is now the private `SelectOperationsAsync`, shared with the code-fix path.

### Step 8 - Smoke path `use_index_from_end_roslyn`
- Files: `RoslynSentinel.Tools.Experimental/CodeTransformTools.cs` (1431 lines; adds one case and an optional constructor parameter, no
  new logic: placement justified because the logic lives in the new project),
  `RoslynSentinel.Common/CodeTransformCatalogues.cs` (one `public const string UseIndexFromEndRoslyn = "use_index_from_end_roslyn";` and the
  name in the description line ~35 and `StructuredOptions["transforms"]` ~69, built from the constant),
  `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsAdvanced.cs` (add `services.AddRoslynSentinelRoslynFeatures();` after
  `services.AddRoslynSentinelToolServicesAdvanced();` at ~:91 in `AddRoslynSentinelToolsAdvancedCore`; production and the tool tests both go through it),
  `RoslynSentinel.Tools.Experimental/RoslynSentinel.Tools.Experimental.csproj` (ProjectReference to the new project),
  `RoslynSentinel.Tests.Server/ExperimentalModeTests.cs` (the count assertion at ~:109, 25 -> 26),
  `RoslynSentinel.Engines.RoslynFeatures/FeatureResultErrors.cs` (implement the Step 2 stub),
  `RoslynSentinel.Tests.Engines.RoslynFeatures/FeatureResultErrorsTests.cs` (new),
  `RoslynSentinel.Tests.Server/CodeTransformToolsRoslynTests.cs` (new; pattern `CodeTransformToolsOutcomeTests.cs:25-37`: DI through
  `AddRoslynSentinelToolsAdvanced(...Experimental)` with `FakeWorkspaceManager`, solution from `TestSolutionBuilder.CreateSolutionWithProject`).
- Depends on: Step 7. Pairs with: Step 9.
- Effect: behaviour-changing in Experimental mode only (off by default): a new `transform` value; no current value changes.
- Change: add `case CodeTransformCatalogues.UseIndexFromEndRoslyn:` beside `use_index_from_end` (`CodeTransformTools.cs:422`; the switch uses string
  literals today, a constant is allowed in a `case`): resolve the document as `UseIndexFromEndAsync` does (`DocumentLookup.RequireDocument`), call
  `FixAllInDocumentAsync(document, ProviderKeys.UseIndexOperatorAnalyzer, ProviderKeys.UseIndexOperatorFixer, ActionSelectors.UseIndexOperatorFix, RoslynFeatureRunner.DefaultMaxFixes, ct)`
  and map: `Changed` -> `SentinelCallToolResult<object>` success with a `DocumentEditResult` (`Outcome = EditOutcome.Modified`, `FilePath`,
  `UpdatedText` = the new text of that path; nothing written, `IsCommitted` false); `NoActionOffered` -> a `DocumentEditResult` with
  `Outcome = EditOutcome.NoCandidatesFound`; every other outcome -> `(IsError = true, ErrorData = FeatureResultErrors.ToResultError(result))`.
  `FeatureResultErrors.ToResultError` (in the new project, D13) builds `new ResultError(code, message, StructuredDetail: offers)` with `code` from
  `ToolErrorCode`: `SelectorNoMatch`, `OptionsRequired`, `UnsupportedChange`, `PathAlreadyExists`, `CaseOnlyRename`, `DivergentLinkedTexts`,
  `MemberNotFound` -> `TargetIneligible` (`NoMatches` is a legacy code no tool returns); `SelectorAmbiguous` -> `Ambiguous`; `ProviderNotFound` -> `NotFound`;
  `ProviderFailed` -> `Exception`. The message states facts only (outcome name, provider name; never an exception message or path, never policy words);
  the offered actions travel in `StructuredDetail` (typed `ActionOffer`s), not in the text. The runner arrives through a new optional last constructor
  parameter `RoslynFeatureRunner? roslynFeatureRunner = null` (after `ActiveToolSurface? activeToolSurface = null`, `CodeTransformTools.cs:54`; tests resolve the
  class through DI and there is no `new` anywhere); a null runner -> `ResultError(ToolErrorCode.PreconditionNotMet, ...)` stating the feature is not registered.
  Update the hard-coded valid-values message (~:446) to include the constant (`$"..."`/concatenation as the existing line); the catalogue description is a raw
  string, so build it with `$"""` to include the constant. `ServiceRegistrationExtensionsAdvanced.cs` needs `using RoslynSentinel.Engines.RoslynFeatures;`.
  The `transform` parameter description (`:91`) lists no values, so no schema text changes.
- Done when: `Build` 0 errors; dispatcher runs T33, T33b, T33c, T33d and T34, plus `RoslynSentinel.Tests.Server` filters `ClaudeLeanSchemaBudget`,
  `ArchitectureDocFreshness` and `ExperimentalModeTests`, and `RoslynSentinel.Tests.Harness` filters `ToolSurfaceParity` and `ToolsetSurfaceParity`,
  all green. No golden or generated-doc change is expected; if a parity or freshness test is red, regenerate per its failure message in this step.
- Defaults: a refusal outcome with no obvious mapping is a RESCOPE.
- Effort: M. Lane: implementer-senior, then test-writer (T33, T33b, T33c, T33d).
- Done: 2dd64d72. Deviations: `ProviderFailed` maps to `ToolErrorCode.TargetIneligible`, not `Exception` (`ExceptionCodeUseRatchetTests` forbids a new `Exception` use; INBOX line; owner question below in Risks); T33d's "message holds no offer titles" check is its own test `MessageHoldsNoOfferTitles` tagged `[Category("MessageTextSubject")]`; `ToResultError` throws `ArgumentOutOfRangeException` for `Changed`/`NoActionOffered`; T33b asserts `ErrorData` null and the outcome (`NoCandidatesFound` makes `IsError` true by design).

### Step 9 - End-to-end write tests through the real workspace manager
- Files: `RoslynSentinel.Tests.Engines.RoslynFeatures/RoslynFeatureWriteEndToEndTests.cs` (append two tests; the ratchet entry already exists from Step 6).
- Depends on: Steps 6 and 7. Pairs with: Step 8 (disjoint files; Step 9 follows Step 6's build).
- Effect: text-neutral.
- Change: tests T35-T36 (T37 arrives in Step 10). Pattern: `NamedArgumentsToolTests.cs:~66-75`: `using var fixture = new TestSolutionFixture();`,
  `Support.Basic.TestEngines.PersistentWorkspaceManager(...)`, `LoadSolutionAsync(fixture.SolutionPath)`; add a source file containing
  `arr[arr.Length - 1]` with `fixture.AddFileToSolution(manager, relativePath, content)` (signature `(IWorkspaceManager, string relativePath, string content, bool reload = true, ct)`;
  it reloads); run the adapter on that document; write the result with
  `TestEngines.ValidateAndApplyService(...).ValidateAndApplyAsync(TestEngines.ValidationEngine(...), manager, logger, result.Changes, "RoslynFeatureTest", deletePaths: result.DeletePaths, createsFiles: result.CreatesFiles, ...)`
  (`Changes` is a `DocumentChangeSet`, which satisfies `IReadOnlyDictionary<FilePathWrapper,string>`); assert the apply outcome, the file on disk, and 0
  compile errors afterwards. T36 runs the SyncNamespace "Move file to ..." action on a file whose namespace and folder disagree and asserts the old file is gone and
  the new one exists on disk. `ContosoOrders` has two projects (`Core`, `Tests`).
- Done when: `Build` 0 errors; `RunTest` T35-T36 and `RealWorkspaceManagerRatchetTests` green.
- Defaults: if `ContosoOrders` lacks a layout the move-file action needs, create the folder with `AddFileToSolution`; do not use `FakeWorkspaceManager` here (D17).
- Effort: M. Lane: test-writer.
- Done: 9fd2e5b6. T35/T36 need `Path.GetFullPath` on the relative test paths (mixed separators otherwise), and T36's caret must sit on the namespace name (SyncNamespace is only offered there).

### Step 10 - Dialog stage: ExtractInterface by reflected options
- Files: `RoslynFeatureRunner.cs`, `RoslynSentinel.Tests.Engines.RoslynFeatures/ReflectionPinTests.cs` (new),
  `RoslynSentinel.Tests.Engines.RoslynFeatures/ExtractInterfaceTests.cs` (new); T37 is added to the Step 6 E2E file.
- Depends on: Steps 5 and 9 (T37 reuses the E2E class).
- Effect: text-neutral.
- Change: `RunExtractInterfaceAsync`: run the `ExtractInterface` refactoring, select the `CodeActionWithOptions`, find the members of the type at the span by
  `MemberNames` (any name the type lacks -> `MemberNotFound` with `UnknownNames`), build `Microsoft.CodeAnalysis.ExtractInterface.ExtractInterfaceOptionsResult` by reflection with the
  arguments `(bool isCancelled = false, ImmutableArray<ISymbol> includedMembers, string interfaceName, string fileName, ExtractLocation.NewFile)` (probe
  `<scratch>\plan_design_roslyn_features_engine_audit\probe\Program.cs:126-160` is the model), then `GetOperationsAsync(object options, ct)` and the shared convert path (which
  accepts `IEnumerable<CodeActionOperation>`). All reflection lives in one private helper; `ReflectionPinTests` asserts the type exists in the `Microsoft.CodeAnalysis.Features`
  assembly, the constructor parameter type names in order, and the nested `ExtractLocation` enum has `NewFile`.
- Done when: `Build` 0 errors; T4, T37, T38, T38b pass; Ratchet-category tests green.
- Defaults: any other `CodeActionWithOptions` still returns `OptionsRequired`.
- Effort: M. Lane: implementer-senior, then test-writer.
- Done: 7882123d. Roslyn's ExtractInterface also returns an internal `DocumentNavigationOperation` (caret move only); `ConvertOperationsAsync` ignores it, matched by type full name, and an extra pin test `DocumentNavigationOperationTypeStillExistsUnderItsPinnedName` guards the name. The action is selected inside `RunExtractInterfaceAsync` (the single `CodeActionWithOptions`); several -> `SelectorAmbiguous`.

### Step 11 - Close-out
- Files: `docs/current/TODO.md`, `docs/current/references/reference_architecture_map.md` (add the project to its Layers table and a
  one-line note that it is a D13 trial home), `docs/current/proposals/closed/proposal_roslyn_features_host_adapter.md` (Status).
- Depends on: Steps 1-10.
- Effect: text-neutral.
- Change: `Search(mode: text, query: "NotImplementedException", fileGlob: "RoslynSentinel.Engines.RoslynFeatures/**")` must find
  nothing; add one TODO.md line (header format) "Rehome the contents of `RoslynSentinel.Engines.RoslynFeatures` (converter, key
  catalog, code-fix loop, options builders) to their proper layers if the trial passes (plan D13)"; set the proposal Status;
  run the full suite once in the main tree.
- Done when: stub search returns 0; `Build` 0 errors; full suite 0 failures; no new warning rows against
  `docs/known-build-warnings.*.txt`.
- Defaults: unfinished stages are reported, never stubbed.
- Effort: S. Lane: direct edit (3 docs).
- Done: stub search 0; full suite 14517 passed, 0 failed, 537 skipped; the architecture map row, proposal Status and a TODO.md rehome line are in (also covers the dedicated `ProviderFailed` code decision). Plus b528c348: dedicated `ToolErrorCode.ProviderFailed` (owner request mid-run).

## Tests

Layers per `reference_nunit5_test_conventions.md`. All in `RoslynSentinel.Tests.Engines.RoslynFeatures` unless stated; asserts are
on structured fields; code text is asserted only where the transformed source is the behaviour under test. T35-T37 live in an engine
test project because the adapter owns the behaviour and the real manager is only the proof of the write; they are the only tests besides
T31-T32 that touch the real manager (one ratchet entry, D17).

| # | Test (class.method) | Layer | Behaviour | Fixture | Asserts and pass criterion |
| --- | --- | --- | --- | --- | --- |
| T1 | ProviderKeyPinTests.EveryDeclaredKeyResolvesToExactlyOneExportOfExpectedType | engine | D6, D20 | host only | each `ProviderKeys` member resolves; type full name equals the pinned string |
| T2 | ProviderKeyPinTests.CSharpExportNamesAreNonEmptyAndUniquePerKind | engine | D6 | host only | no empty name; `(kind, Name)` unique |
| T3 | ProviderKeyPinTests.ExportCountsAreAtLeastTheProbedCounts | engine | D3, D20 | host only | refactorings >= 81, fixers >= 169, analyzers >= 121 |
| T4 | ReflectionPinTests.ExtractInterfaceOptionsResultMatchesTheReflectedShape | engine | D11, D19, D20 | none | type, ctor parameter type names in order, enum member present |
| T5 | ProviderKeyPinTests.UseIndexOperatorAnalyzerAndFixerCoverIde0056 | engine | D6, D20 | host only | analyzer supports IDE0056; fixer fixes IDE0056 |
| T6 | ChangedSolutionConverterTests.ModifiedDocument_ReturnsChangedText | engine | D7 | AdhocWorkspace (`TestSolutionBuilder`) | one write, no deletes, outcome Changed |
| T7 | ...AddedDocumentWithFilePath_UsesItAndSetsCreatesFiles | engine | D7 | same | write path == FilePath, `CreatesFiles` true |
| T8 | ...AddedDocumentWithNullFilePath_ComposesProjectDirectoryFoldersAndName | engine | Q14 | same | path == project dir + folders + name, never a bare name |
| T9 | ...RemovedDocument_AppearsInDeletePaths | engine | D7 | same | one delete |
| T10 | ...NameOnlyRename_IsDeleteOldPlusWriteNew | engine | Q14 | same | delete old path, write new path with the old text |
| T11 | ...CaseOnlyRename_ReturnsCaseOnlyRename | engine | Q14 | same | outcome CaseOnlyRename, no writes |
| T12 | ...IdenticalTextsForOnePath_CollapseToOneWrite | engine | Q15 | `CreateTwoProjectSolution` with a shared path | one write |
| T13 | ...DifferentTextsForOnePath_ReturnsDivergentLinkedTexts | engine | Q15 | same | outcome, both project names in `ConflictingProjects` |
| T14 | ...NonDocumentChange_ReturnsUnsupportedChange | engine | Q16 | same | outcome UnsupportedChange |
| T15 | ...AddedPathAlreadyInSolution_ReturnsPathAlreadyExists | engine | D7 | same | outcome PathAlreadyExists, no writes |
| T16 | ...UnchangedText_IsNotWritten | engine | D7 | same | no writes -> NoActionOffered |
| T17 | RoslynFeatureRunnerTests.InlineTemporary_ReturnsChangedWithTheInlinedText | engine | D14 | AdhocWorkspace | Changed; one write; `ProjectName` set; text has no temp |
| T17b | ...SharedFilePath_ListsTheOtherProjectInOtherProjects | engine | Step 5 | `CreateTwoProjectSolution` with a shared path | `OtherProjects` has the second project |
| T18 | ...NoActionAtSpan_ReturnsNoActionOffered | engine | Q12 | same | outcome NoActionOffered |
| T19 | ...RenameFileOffer_SelectedByTitle_ReturnsChangedRename | engine | D16 | same | selector on title picks the rename; Changed |
| T20 | ...SelectorMatchesNoAction_ReturnsSelectorNoMatchWithOffers | engine | D16 | same | outcome; Offers non-empty |
| T21 | ActionSelectorTests.SelectorMatchingTwoOffers_IsAmbiguous | engine | D16 | none (pure) | `Match` returns 2 |
| T22 | RoslynFeatureRunnerTests.UnknownProviderKey_ReturnsProviderNotFound | engine | D6 | AdhocWorkspace | outcome |
| T23 | ...ThrowingProvider_ReturnsProviderFailedWithTypeNameOnly | engine | Q24 | internal test-seam provider | outcome; `FailureType` is the type name |
| T24 | ...CancelledToken_ThrowsOperationCanceled | engine | Q24 | same | throws |
| T25 | ...DialogAction_WithoutOptions_ReturnsOptionsRequired | engine | D11 | AdhocWorkspace | outcome OptionsRequired |
| T26 | ...DocumentFromOlderSnapshot_ActionRunsAgainstThatSnapshot | engine | D8 | AdhocWorkspace changed after the document was taken | result changes only the intended file; unrelated later edit not in it |
| T27 | CodeFixRunnerTests.UseIndexOperatorAnalyzer_ReportsIde0056OnLengthMinusOne | engine | Success | AdhocWorkspace | one IDE0056 |
| T28 | ...UseIndexOperatorAnalyzer_IgnoresDifferentReceiverShapes | engine | probe rank 3 | same | `a[b.Length - 1]` and `dict[dict.Count - 1]` give none |
| T29 | ...CodeFix_Ide0056_ReturnsChangedWithIndexOperator | engine | Success | same | Changed; text has `^1` |
| T30 | ...FixAllInDocument_FixesEveryOccurrenceUpToMaxFixes | engine | Step 7 | same | 3 occurrences -> `FixesApplied` 3; maxFixes 2 -> 2; wall time reported |
| T31 | RoslynFeatureWriteEndToEndTests.RefactoringRunsOnLoadedMultiProjectSolution | engine, heavy | D2, Success | temp two-project multi-target solution loaded through the real manager, OutOfProcess: only a real MSBuild load shows multi-target and null paths | Changed; compile of the changed solution 0 errors |
| T32 | ...RenameFileAndMoveFile_ProduceTheTypedChangeShapes | engine, heavy | Q14 | same | rename -> delete+write; move -> delete + added path composed from folders |
| T33 | Tests.Server CodeTransformToolsRoslynTests.UseIndexFromEndRoslyn_ReturnsModifiedEditResultWithoutWriting | tool | D18 | `FakeWorkspaceManager`, DI as `CodeTransformToolsOutcomeTests` | `Outcome` Modified; `UpdatedText` has `^1`; `IsCommitted` false; the workspace document text unchanged |
| T33b | ...UseIndexFromEndRoslyn_NothingToConvert_ReturnsNoCandidatesFound | tool | D18 | same | `Outcome` NoCandidatesFound |
| T33c | ...UseIndexFromEndRoslyn_RunnerNotRegistered_ReturnsPreconditionNotMet | tool | D18 | same DI, then `services.RemoveAll<RoslynFeatureRunner>()` before building the provider (the optional constructor parameter then resolves to null) | `ErrorData.ErrorCode` == `ToolErrorCode.PreconditionNotMet` |
| T33d | Tests.Engines.RoslynFeatures FeatureResultErrorsTests.EveryRefusalOutcomeMapsToItsErrorCode | engine | D18 | none (pure; builds `FeatureResult` values) | each refusal outcome -> the code named in Step 8; offers in `StructuredDetail`; message holds no offer titles |
| T34 | Tests.Server ExperimentalModeTests (existing, count 25 -> 26) | tool | D18 | existing | count assertion |
| T35 | RoslynFeatureWriteEndToEndTests.CodeFix_WrittenThroughRealManager_FileHasIndexOperatorAndZeroErrors | service, heavy | D14, D15, D17 | `TestSolutionFixture` + real manager (justified: only the real chokepoint proves the write; one ratchet entry) | apply outcome success; file on disk; 0 compile errors |
| T36 | ...MoveFileAction_WritesNewFileAndDeletesOld | service, heavy | D7, D17 | same | old path gone, new path exists |
| T37 | ...ExtractInterface_AddedFileIsWrittenToDisk | service, heavy | D11, D17 | same | interface file exists; class file changed |
| T38 | ExtractInterfaceTests.ReflectedOptions_AddsInterfaceDocumentWithPath | engine | D11 | AdhocWorkspace | Changed; two paths; `CreatesFiles` true |
| T38b | ...UnknownMemberName_ReturnsMemberNotFoundWithUnknownNames | engine | D11 | same | outcome; `UnknownNames` has the name |

Every Decision-log behaviour maps to a row: D2 T31; D3 T3; D6 T1-T2,T5,T22; D7 T6-T16; D8 T26; D11 T4,T37-T38b; D14 T17,T35; D15 T35;
D16 T19-T21; D17 T31-T37; D18 T33-T34; D19 T4; D20 T1-T5. Blast radius of the existing members changed: `CodeTransformTools` gains one optional
constructor parameter (0 `new` callers; 6 DI-resolving test classes keep working) and one `case`; `CodeTransformCatalogues` gains a constant and the
description text; `ExperimentalModeTests.cs:~109` count assertion changes; `ServiceRegistrationExtensionsAdvanced.cs` gains one line. No existing member's
signature changes beyond that one optional parameter. Tests asserting the old tool surface are the parity and doc freshness tests in Step 8's Done when.
T33 compares by `Contains("^1")` only; Roslyn's output may differ from the sibling's in line endings and formatting.

## Out of scope

- Switching any engine operation or current tool value (audit plan D15); ChangeSignature and all dialog actions other than
  ExtractInterface; project-level analyzer packages; copying code from Roslyn's language server.
- Fixing the existing multi-target new-file write-path behaviour (INBOX 2026-12-11).
- Rehoming the trial code (Step 11 records the follow-up; D13).
- Non-C# languages.

## Risks and open decisions

- Settled 2026-12-11 (owner, mid-run): `ProviderFailed` gets a dedicated `ToolErrorCode.ProviderFailed`, added now (b528c348), replacing the interim `TargetIneligible` mapping noted at Step 8 (D18's `Exception` was blocked by `ExceptionCodeUseRatchetTests`).
- The new `.cs` files in the new projects need the projects loaded; if `CreateFile` still refuses after `LoadSolution(forceReload: true)`,
  report `TOOL-GAP:` (route read from source, not run: the design session never edits the repo).
- `RoslynFeatureRunner` signatures are the contract of Steps 5-10; a change is made in the step that needs it and reported.
- `FixAllInDocumentAsync` as a loop may be slow on files with many occurrences; the fixer's `GetFixAllProvider()` is the fallback (Step 7). The
  `DefaultMaxFixes` cap of 100 is a safety value, not a measured number.
- The adapter loads Roslyn's built-in providers only; "no action offered" for a shape our engine converts (audit rows 6 and 8) is expected
  and reported typed, not a failure.
- The architecture doc freshness failure in worktree runs at HEAD without the package (D9) is untraced; run that test in the main tree.
- Roslyn's English action titles ("Use index operator", rename/move titles) are localized resources; the server's satellite resources are
  English only (`SatelliteResourceLanguages` en), so title selectors match, and T19/T29 would catch a title change on a Roslyn bump.

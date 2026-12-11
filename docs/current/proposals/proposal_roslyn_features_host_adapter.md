# Shared host adapter that calls Roslyn Features refactorings, code fixes and IDE analyzers

**Status:** IMPLEMENTED 2026-12-11. Plan: plans/closed/plan_roslyn_features_host_adapter.md (all open questions settled there; D0-D20); trial project `Engines.RoslynFeatures`, no current tool switched.

## Motivation

Every `call-*` verdict in the Roslyn Features audit needs the same piece of infrastructure: something that
starts Roslyn's own refactoring providers, code fix providers and IDE analyzers inside our process and
hands the result to our write chokepoint. Without it, a verdict "call Roslyn here" has no way to be
carried out, so each follow-up proposal would have to invent its own host. This proposal sketches that one
shared piece.

Evidence, all from the audit (finding doc `finding_roslyn_features_engine_audit.md`, section "Why it
matters" > "Ranking", and plan decision D8):

- **Scale.** Of 75 candidate rows, 65 are `call-public`, 6 are `call-reflection` and 4 are `copy`
  (Ranking, "Candidates are the 75 rows..."). The 71 `call-*` rows need a host; the 4 `copy` rows do not.
  Some `call-public` rows only use a public Workspaces API (`Simplifier`, `Formatter`, ...) and need no
  provider discovery; that split is not counted here.
- **The route works headless.** D8 composed `MefHostServices.DefaultAssemblies` with
  `ContainerConfiguration`, found 81 refactoring providers and 169 code fix providers, and ran InlineTemporary,
  IntroduceVariable, ExtractMethod, MoveTypeToFile, InlineMethod, EncapsulateField, UseExpressionBody and
  ConvertToRecord with 0 compile errors after each. Code fixes (CS0246 -> `using System.Text;`, CS0535 ->
  implement interface) and 121 IDE analyzers run through `CompilationWithAnalyzers` also worked. The probe
  used an `AdhocWorkspace`; an `MSBuildWorkspace` was not run (D8 says its use of `MefHostServices.DefaultHost`
  is source-verified only, `MSBuildMefHostServices.cs:18`, `MSBuildWorkspace.cs:61`, at the Roslyn pin).
- **The top 10 were probed; all are `call-public` and none changed route.** Eight passed outright, two are
  `partial` (rank 6 InterpolateString, rank 8 ClassToRecord; plan D19: a `partial` probe keeps the route).
  No row failed.
- **A post-apply compile check is needed.** Roslyn's own output failed to compile on two gain-claim shapes:
  CS1656 on the write shape of ConvertForToForEach (rank 2) and CS8864 on ClassToRecord with a non-record
  base class (rank 8). The adapter cannot assume that a Roslyn action is compile-safe.
- **Roslyn refuses where ours converts.** The const-format mirror of InterpolateString (rank 6) and the
  two initialized-property mirrors of ClassToRecord (rank 8) got 0 actions. The adapter must report "no
  action offered" as a distinct outcome so the caller can decide whether to keep the existing engine for
  that shape; the plan records these as `partial`, not as failed.
- **ChangeSignature is now reachable.** The 2026-09 verdict (the closed blocker) was that the whole pipeline
  is `internal`. D8 drove it through the public `CodeActionWithOptions.GetOperationsAsync(object options, ct)`
  with an options object built by reflection, plus reflection to read the internal
  `ChangeSignatureCodeActionOperation.ChangedSolution`; the result compiled with 0 errors and rewrote call
  sites (`M(b: "x", a: 1); M("y", 2);`). The adapter is the place that holds that reflection.

Current state of the tree (verified 2026-12-11): no `.csproj` references `Microsoft.CodeAnalysis.Features`,
`Microsoft.CodeAnalysis.CSharp.Features` or `System.Composition`. `RoslynSentinel.Common.csproj:22-23`
references `Microsoft.CodeAnalysis.CSharp.Workspaces` 5.12.0 and `Microsoft.CodeAnalysis.Workspaces.MSBuild`
5.12.0; `RoslynSentinel.Engines.Core.csproj` has no `PackageReference`. The 2026-09 ChangeSignature attempt
added a Features reference to the then `Basic` project and kept it; that reference is no longer in the tree.
The server's workspaces are created with `MSBuildWorkspace.Create(properties)` in
`RoslynSentinel.Common/PersistentWorkspaceManager.cs:779` and `:3182`.

## Proposal

Each point is marked **decided** (with the decision or probe that decided it) or **open** (with a pointer
to "Open questions"). This is a sketch of the adapter's shape, not a design of any one operation; each
operation's switch is its own later proposal.

1. **Route: call Roslyn's public base types, reflect only where guarded. Decided (D3).** The adapter goes
   through `CodeRefactoringProvider`, `CodeFixProvider` and `CodeAction`. Reflection on Roslyn internals is
   allowed only when a test pinned to the Roslyn version covers it.
2. **Package: reference `Microsoft.CodeAnalysis.CSharp.Features` at the same version as the other Roslyn
   packages (5.12.0 today). Decided that the package is needed (D8); its project home is open
   (Open question 1).** D8's restore pulled Features 5.12.0 plus Scripting.Common, Elfie and DiaSymReader.
3. **Workspace sharing: the existing `MSBuildWorkspace` needs no change beyond the package being present in
   the server's output. Decided on source evidence (D8), not yet probed on an `MSBuildWorkspace`.**
   `MefHostServices.DefaultAssemblyNames` lists Features (`MefHostServices.cs:109-117` at the pin), so the
   default host serves Features language services once the assembly is loadable. The first slice must run
   one provider against a real `MSBuildWorkspace` solution to close this.
4. **Provider composition: `System.Composition` over `MefHostServices.DefaultAssemblies`
   (`new ContainerConfiguration().WithAssemblies(...).CreateContainer()`). Decided as the first
   implementation (D3, D8 probe).** Open: that this is a second container beside the one inside the
   workspace host (Open question 4), and whether discovery could be direct instantiation instead (Open
   question 3).
5. **Provider lookup by export `Name` metadata, taken from the
   `Lazy<CodeRefactoringProvider, IDictionary<string, object>>` metadata. Decided as the starting
   approach (D8 shows names such as "Inline Temporary Code Action Provider"); stability is open** (Open
   question 5). The adapter must re-implement what Roslyn's internal `CodeRefactoringService` does around
   the providers: per-language filtering, ordering and exception wrapping (D9, `CodeRefactoringService.cs:33-72,253,271`
   at the pin), because the internal service cannot be used without an IVT grant, which no third-party
   assembly has (D9, `Microsoft.CodeAnalysis.Features.csproj:56,58`).
6. **Span: the adapter takes a `TextSpan` in a `Document`; how our snippet or symbol targeting produces it
   is open** (Open question 6). Fact: providers are span-sensitive (some need a caret on a declarator, some
   a selection, as for ExtractMethod), and D8's zero-action results for PullMemberUp and SyncNamespace were
   input sensitivity, not host failure.
7. **Options for dialog actions (`CodeActionWithOptions`): two routes, both shown to work (D8, D9); which
   to use per operation is open** (Open question 7).
   - Reflected option results passed to the public `GetOperationsAsync(object options, ct)`: worked for
     ExtractInterface (`ExtractInterfaceOptionsResult`) and ChangeSignature (`ChangeSignatureOptionsResult`).
   - Non-interactive option services supplied to the host: the Roslyn language server does this for
     ExtractClass, ExtractInterface and MoveStaticMembers (`Lsp*OptionsService.cs`, D9) and drops ChangeSignature.
     D9 names those three as the copy/pattern source for our own.
8. **Applying results: every result goes through `IWorkspaceMutator.ApplyProposedChangesAsync`
   (`RoslynSentinel.Common/IWorkspaceMutator.cs:32`). Decided that it is the only write route (architecture
   map, "Write chokepoint"); the conversion is open** (Open question 8). Fact: that method takes a
   `Dictionary<FilePathWrapper, string>` of new full file text plus an optional `deletePaths` list and a
   `validateChanges` flag, not a `Solution`. The adapter therefore has to turn `ApplyChangesOperation.ChangedSolution`
   (or, for ChangeSignature, the `ChangedSolution` of the internal `ChangeSignatureCodeActionOperation`,
   read by reflection) into changed-file texts, added documents (new paths) and removed documents.
9. **Post-apply compile check: use the chokepoint's `validateChanges` option so Roslyn output that does
   not compile is rejected. Whether it is always on is open** (Open question 9). Fact: CS1656 and CS8864
   appeared on Roslyn's own output in the probes (Motivation).
10. **Version-pinned tests: one test per reflection use, and one for the discovery that D11 labels
    `call-public`. Decided (D3, D11); the failure policy is open** (Open question 10). The tests cover:
    each internal type or member reached by reflection (the options result types,
    `ChangeSignatureCodeActionOperation.ChangedSolution`); the by-name provider lookup; and the
    `Activator.CreateInstance(type, true)` discovery of internal `[DiagnosticAnalyzer]` types (121 in D8).
    D11's `call-public` label covers that discovery only on the condition that this adapter carries the
    pinned test, which is why it belongs here and not in each row's switch.
11. **Package weight: restore adds Features and three transitive packages (D8). Size on disk and startup
    cost are not measured. Open** (Open question 11).
12. **Per-operation switch: not part of this proposal.** Each engine operation moves to the adapter in its
    own follow-up (plan D15; each starts with `/plan-design`), and the existing engine stays in place until
    its row is switched, so adapter work does not need a flag day.

## Alternatives considered, not pursued

- **VS-MEF composition as Roslyn's language server does (D9).** The LS composes Features with VS-MEF
  (`LanguageServerExportProviderBuilder.cs:16`, `src/Workspaces/Remote/Core/ExportProviderBuilder.cs:75-98`
  at the pin) and enumerates providers through the internal `ICodeRefactoringService` and `ICodeFixService`,
  which it can do only because of IVT grants (`Microsoft.CodeAnalysis.Features.csproj:56,58`). No grant
  covers our assembly, so we would get VS-MEF's heavier dependency without the part of the LS that makes it
  convenient. The public-API route in D8 works with `System.Composition` alone. A local vs-mef clone exists
  (`C:\Users\Administrator\source\repos\Microsoft\vs-mef`) if this is revisited.
- **Copy the provider source (D4, MIT).** Copying is allowed, and the audit's route for 4 of 75 rows
  is `copy` (FindUnusedReferences, FindImplementationsForMember, GetCallGraph, FindBestInsertionPoint). For providers it would mean copying each provider and the
  internal services it imports, then carrying every Roslyn fix by hand; the audit's gain claims rest on
  Roslyn's behavior at its current version. Not pursued as the general route; stays available per row.
- **Reflection into the internal `ICodeRefactoringService` / `ICodeFixService`.** It would reuse Roslyn's
  filtering, ordering and exception wrapping instead of re-implementing them (point 5). D3 allows reflection
  when pinned. It widens the reflection surface from a handful of option types to two service graphs and
  their MEF imports. Not chosen here; listed because it is the obvious way to avoid the re-implementation
  cost in D9, and it is an option for Open question 5.
- **Keep the hand-rolled engines (status quo).** Rejected by the Ranking evidence for the gain-claim rows,
  where our output is wrong or non-compiling; kept per row where the probe shows Roslyn refusing a shape
  ours converts (`partial` rows).

## Open questions

Each is open. The option list is not exhaustive and nothing here is a recommendation. Per plan Step 11,
the layering home is an owner decision for its own `/plan-design`.

1. **Where does the PackageReference for `Microsoft.CodeAnalysis.CSharp.Features` live?** Options:
   - `RoslynSentinel.Common.csproj`, next to the other Roslyn packages (the current practice; Common
     creates the workspaces, `PersistentWorkspaceManager.cs:779`). CLAUDE.md and the architecture map
     warn that Common is not a junk drawer, and every project above Common would inherit the package
     transitively.
   - `RoslynSentinel.Engines.Core`, which references only Common and holds logic shared by both engine
     flavors (architecture map admission rule: engine logic used by both flavors, no MCP type).
   - A new `Engines.*` project for the adapter. This keeps Features out of projects that do not need it;
     a new project needs a `ProjectReference` from `Server.Advanced` (CLAUDE.md, Architecture).
   - Facts: Basic must not reference Advanced; Advanced builds on Basic; both flavors need the adapter.
     D8 says only that the package must be present for the server's workspace to serve Features language
     services, which depends on the server's output, not on which project holds the code.
2. **Does the adapter live in `Engines.Core` or a new `Engines.*` project?** Linked to question 1. Fact:
   `Engines.Core` today has no package reference and holds `SnippetMatching/`; the adapter needs
   `System.Composition` and the Features assemblies. Unknown: whether the project count or the build
   graph matters to the owner.
3. **Discovery by `System.Composition` or by direct instantiation?** D8 used MEF composition (250 exports
   across 81 + 169 providers). The analyzers were instantiated directly with `Activator.CreateInstance(type, true)`.
   Direct instantiation avoids a container but providers with `[ImportingConstructor]` may need services
   from the container. Unmeasured: how many of the providers we would call have imports.
4. **One container or two?** Fact: D8 built its own `CompositionHost` from `MefHostServices.DefaultAssemblies`,
   separate from the container inside the workspace's `MefHostServices.DefaultHost`. If a provider imports
   a stateful service such as the global options service, it gets a different instance than the workspace
   does. Unknown whether that changes any result; D8 saw none. Options: accept two containers; obtain
   providers through the workspace host (no public API for that, per D9); create the workspace with a
   `MefHostServices` we build (the public `MSBuildWorkspace.Create` overload that takes a `HostServices`;
   to be verified against the 5.12.0 surface before relying on it).
5. **Is the export `Name` metadata a stable key?** Fact: D8 shows names such as "Inline Temporary Code
   Action Provider". Unknown whether names are guaranteed unique or stable across Roslyn versions. Options:
   key by `Name` metadata; key by the provider type's full name (the type is internal, so a string);
   key by the action's `Title` or `EquivalenceKey`. The pinned test of point 10 would catch a rename either way.
6. **How does our snippet or symbol targeting map to a `TextSpan`?** Options: the span of the matched
   snippet; the identifier span of the resolved symbol; a caller-supplied selection; for each operation, a
   fixed rule written in its switch proposal. Fact: our snippet matching lives in `Engines.Core/SnippetMatching`
   and yields a location in a document; whether a match span or a point is the better input varies by
   provider (caret vs selection).
7. **Where do the non-interactive option services (or reflected option builders) live?** Options: reflected
   option results built inside the adapter (no host registration; the route D8 proved for ExtractInterface
   and ChangeSignature); our own `IExtractInterfaceOptionsService`-style implementations copied from the three
   Lsp services (D9, copy allowed by D4) and exported into the host. Fact: the LS supplies services only for
   ExtractClass, ExtractInterface and MoveStaticMembers; for ChangeSignature only the reflected route exists
   (D8, D9). Unknown: whether the exported-service route needs a custom `MefHostServices` (question 4).
8. **How is a `ChangedSolution` turned into the chokepoint's input?** Facts: the chokepoint takes full file
   text keyed by path plus `deletePaths`; D8's MoveTypeToFile and ExtractInterface add documents; the
   `ChangedSolution` comes from the solution the adapter was given, so a concurrent edit makes it stale.
   Options: diff via `Solution.GetChanges` and `DocumentId`-to-path mapping; require the caller to pass the
   solution it read under the same stale-read policy (`StaleReadPolicy`) the chokepoint already has.
   Unknown: how a new document's path is chosen when Roslyn gives only a name and folders, and whether any
   probed action returned operations other than `ApplyChangesOperation` (D8 read only that one and the
   reflected ChangeSignature operation).
9. **Is the post-apply compile check always on?** Fact: CS1656 and CS8864 on Roslyn output (Motivation);
   `validateChanges` exists on the chokepoint. Options: always on for adapter results; on when the operation
   is known to change shapes beyond the probe; opt-in by caller. The cost of validating a large solution is
   unmeasured here.
10. **Does a failing version-pinned test block the build or only the adapter?** Options: a failing test
    fails the build and the Roslyn bump waits (consistent with the 0-failure baseline); the adapter checks
    its reflected members at startup and disables only the affected operations, falling back to the
    existing engine for those. Fact: until a row is switched, the old engine is still in place (point 12),
    so a disabled operation has somewhere to fall back to during the transition, but not after the old
    engine is deleted.
11. **How heavy is the package?** Fact: D8 restore pulled Features plus Scripting.Common, Elfie and
    DiaSymReader. Not measured: disk size of the server output, MEF composition time at startup, memory.
    A measurement belongs in the first slice, before the layering decision if it affects it.
12. **What does the adapter return when Roslyn offers no action?** Fact: ranks 6 and 8 got 0 actions on
    shapes ours converts. Options are a typed "no action offered" result carrying the provider name, or
    an exception. If this surfaces as tool text, that wording is for the tool-authoring rules, not decided here.

## Cost / risk

- **Touches (when built):** one `.csproj` package reference and a new adapter in the home chosen by
  question 1; version-pinned tests; per-operation switches later, each its own proposal. No existing engine
  changes in this slice.
- **Roslyn version coupling.** Reflection on `ChangeSignatureCodeActionOperation`, options result types and
  internal analyzer/provider types ties the adapter to Roslyn's internals. Every Roslyn package bump needs the
  pinned tests green; a break means fixing the adapter, not a runtime surprise, only if the tests exist
  and are run.
- **Weight.** One large package and three transitive ones in every server start; startup and memory not
  measured (question 11).
- **Behavioral differences are real.** The probe shows Roslyn's output differs from ours in many mirrors
  (for example `int item = items[i];` vs our `var item`; `{(f ? 1 : 2)}` parenthesization;
  `[property: Required]` vs our class-body record). Switching an operation changes its output; that is a
  decision per operation, not an adapter concern.
- **Re-implemented glue.** Per-language filtering, ordering and exception wrapping of
  `CodeRefactoringService` (D9) become our code and our bugs.
- **Verification gap to avoid.** Green adapter tests prove only the paths they run. D8 and the Ranking probes
  ran on an `AdhocWorkspace` with single-file input; the `MSBuildWorkspace` path, multi-project solutions
  and the write-chokepoint conversion (question 8) are not covered by any probe. The first slice's test
  plan must name those paths explicitly; deciding what a test must cover is the planner's job, confirming it
  covers it is the reviewer's, and an implementer's green build says neither.

## Related

- `docs/current/plans/closed/plan_roslyn_features_engine_audit.md` (this proposal is its Step 11; decisions D3, D4,
  D5, D7, D8, D9, D11, D15, D19).
- `docs/current/findings/finding_roslyn_features_engine_audit.md` (sections "Ranking", "Root cause").
- `docs/current/findings/closed/finding_roslyn_duplication_audit.md` (the 2026-08 audit).
- `docs/current/blockers/closed/blocking_error_changesignature_internal_roslyn_api.md` (the 2026-09
  ChangeSignature verdict that D8 overturns).
- `docs/current/references/reference_architecture_map.md` (layers, "Write chokepoint").

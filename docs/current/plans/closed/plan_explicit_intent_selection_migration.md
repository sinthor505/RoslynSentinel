# Plan: selection intent is explicit in code, part B: migration, ban rollout, ratchet retirement

**Status:** IMPLEMENTED 2026-12-12. Steps 1-10 done (Step commits in each Done line; Step 9 = 5c35b974; Step 10 = this commit); part A IMPLEMENTED (49f02679). Run: owner away, batched. Part B of the intent-selection programme: 10 steps, no owner questions open, independent readiness review clean after 4 rounds; gated on part A (`plan_explicit_intent_selection_helpers`) being IMPLEMENTED. Step 4 (the Git pilot) is out-of-run until the dispatcher restarts the server.

**Part of:** the intent-selection programme; part A is plan `plan_explicit_intent_selection_helpers` (helper family, `SemanticFindReplace` extension fix, reviewed classification), which this plan depends on. Plans are referenced by id, not by link, because a closed plan moves to `closed/`.

## Problem

After part A the helpers exist, the tool can retarget extension-syntax calls and every baselined pick has a reviewed intent class.
Roughly 800 bare `First`, `FirstOrDefault`, `Last`, `LastOrDefault`, `Single` and `SingleOrDefault` calls remain in production (about
794 call lines in 150 files at HEAD `a6b69d52`, before plan 5's migrations; re-measured at each wave). This plan moves them to the helpers project by
project, bans the bare `System.Linq.Enumerable` calls with `Microsoft.CodeAnalysis.BannedApiAnalyzers` (RS0030) once a project is at zero,
and retires the `FirstMatchRatchetTests` `First*` rules and rule 1's baseline. Owner direction: Q24 (per project at zero), Q25 (slim indexer
ratchet), D2 (migrate then ban), Q23 (classified, never blanket).

Source idea: [idea_explicit_intent_selection_helpers](../../ideas/closed/idea_explicit_intent_selection_helpers.md).

Success: every production project builds with the ban enabled at 0 `RS0030` errors; `FirstMatchRatchetTests` keeps only the indexer and
named-pick rules with a smaller baseline; a new bare `Enumerable.First*/Last*/Single*` call in a production project fails the build; the test
baseline stays 0 failures.

Non-goals: `ElementAt*` and `System.Linq.ImmutableArrayExtensions` bans (D6 in part A; calls on `ImmutableArray<T>` bind to the latter and stay
unbanned and unratcheted, so they are an accepted gap, recorded as a `// TODO:` in `BannedSymbols.txt`); test projects; `[0]` bans (the analyzer
cannot see indexers); changes to H1 or H2.

### Grounding (2026-12-12; counts at HEAD `810988a5`, plan 5's closing commit, unless noted)

- Counts and layers (reviewer re-measure 2026-12-12): Engines.Basic 365 call lines in 64 files (the probe's 374 distinct `RS0030` sites at `a6b69d52`
  were the same population before plan 5's edits), Engines.Advanced 262 lines in 26 files, Git 10 lines in 5 files (`GitEngine.cs`,
  `Libgit2GitReader.cs`, `Libgit2GitReader.Patch.cs`, `GitHooks.cs`, `Libgit2GitReader.CasCommit.cs`), Services 37, Server.Advanced 6, PlanStepRunner 1.
  Biggest Engines.Basic files: `MemberMoveEngine.cs` 32, `BasicRefactoringEngine.cs` 31, `SymbolNavigationEngine.cs` 29, `DiscoveryEngine.cs` 22.
- Production projects (the `FirstMatchRatchetTests.IsProductionProject` set, `FirstMatchRatchetTests.cs:24-34`, with csprojs present on
  2026-12-12): Common, Git, Engines.Core, Engines.Basic, Engines.Advanced, Engines.RoslynFeatures, Services.Core, Services.Basic, Rendering,
  Tools.Core, Tools.Basic, Tools.Advanced, Tools.Experimental, Server.Advanced, AgentLoop, Utilities.PlanStepRunner,
  Utilities.AgentIdentityHook (17; `RoslynSentinel.CodeFixAnalyzer` is in the predicate but has no csproj and no sources). Not every production project
  references `Common`: `Utilities.AgentIdentityHook` (a `PublishAot` exe, 0 bare calls) has no `ProjectReference`; `Rendering` references only `Tools.Basic`
  and gets `Common` transitively.
- Build plumbing (2026-12-12): `Directory.Build.props` has two `PropertyGroup`s and no `ItemGroup`; `Directory.Build.targets` exists and is unrelated;
  no `Directory.Packages.props`, no `nuget.config`, no `BannedSymbols*.txt`, nothing mentioning `RS0030` or `BannedApi` in any
  `.csproj/.props/.targets/.editorconfig/.globalconfig`. MSBuild evaluates all properties before items, so a csproj `EnforceIntentSelection` is visible to an
  `ItemGroup Condition` in `Directory.Build.props`. `.editorconfig` has `root = true`, a `[*.cs]` section at line 5 and a test-only section at line 284.
  12 production csprojs already use `<Using Include="RoslynSentinel.Common" />`. `BannedApiAnalyzers` 5.6.0 and 3.3.4 are in the local NuGet cache.
  `scripts/build.ps1` keys warnings by `SEVERITY ID path:line` against `docs/known-build-warnings.{Advanced,Solution}.txt`: `RS0030` cannot be baselined.
- Tier file (`.claude/implementer-tiers.json`, 0-indexed): depth tier 1 = 3 files, 15 edits, 1 acceptance, 35 tool calls; sweep tier 3 = 2 operations,
  200 files, 500 call sites, 14 projects, 30 tool calls.
- Tool route: `SemanticFindReplace(replaceInvocation)` after part A Step 2 (extension syntax retargeted when symbol and factory are both extension
  methods and the speculative binding succeeds; otherwise skipped with a reason). Needs the factory's namespace in scope. The tool description says
  `symbol`/`factory` ids are passed exactly as `Search(mode: symbol)` returns them; `Search(mode: symbol)` lists source declarations only, so the BCL ids
  below are constructed in the documentation-comment-id form the 2026-12-11 probe used successfully (124 sites found for `FirstOrDefault`).
- Ratchet (`FirstMatchRatchetTests.cs`, 494 lines): rule 1 `FindNameKeyedPicks` (`:140`) with the in-code `Baseline` (27 entries) and
  `NameKeyedPicks_AreOnlyInTheBaseline` (`:219-267`); rule 2 `FindSymbolPicks` (name test at `:392`) with `docs/known-symbol-picks.txt` (214 picks, 163 members) and
  `SymbolPicks_AreOnlyInTheBaseline` (`:424-463`); both compare for equality, so a lower count fails too. `FindSymbolPicks_CountsAPick` (`:465-474`) has 6
  cases, 4 of them with the `First*`/`Last*` names; `FindNameKeyedPicks_ReadsBothArgumentsOfStaticStringEquals` (`:487`), dead helpers `IsNameKeyedPair`
  and `IsNameKeyedComparison` (`:89-136`); `SymbolSetSource` (`:271-274`) names `GetMembers`, `GetTypeMembers`, `CandidateSymbols`,
  `DeclaringSyntaxReferences`; `IsProductionProject` is `private static`; `// TODO: one baseline mechanism for both ratchet rules` at `:15`; the same issue
  is an `INBOX.md` line starting "The two FirstMatchRatchetTests rules keep separate baselines" (line 139 on 2026-12-12).
- Overlaps (2026-12-12): `plan_central_engine_throw_and_lookup_helpers` (DRAFT; Steps 6 and 8 lower rule 1 `Baseline` keys) and `plan_error_codes_follow_cause` (IN
  PROGRESS) touch engine files; `plan_roslyn_features_host_adapter` is closed. This plan edits most engine files: see Execution rules.

## Decision

Owner decisions (2026-12-11, in part A's Decision log): D2, Q21-Q26. Design defaults for this plan (implementer defaults, owner may
reclassify):

- **D4: mechanical mapping.** Every `First`/`FirstOrDefault` (both forms) -> `FirstInOrder`/`FirstInOrderOrDefault`; `Last*` -> `LastInOrder*`; `Single*` ->
  `ExactlyOne*` (all behaviour-preserving drop-ins). `AnyOne*` is written only from the reviewed classification, never by the mechanical mapping
  (a blanket `AnyOne` would declare every site equivalent unchecked, the wrong-target-write risk). `FirstInOrder*` claims "the sequence's own order is
  meaningful", an unverified claim for sites the classification did not cover; the helper names are greppable (Risks).
- **D5: global using.** A project with sites to rewrite gets `<ItemGroup><Using Include="RoslynSentinel.Common.Utilities" /></ItemGroup>` in its csproj
  before its renames, so the tool's speculative binding succeeds without per-file usings. A project without a path to `Common`, or with 0 sites, gets no
  using. A type-name clash (CS0104/CS0121) is a RESCOPE for that project (fallback: `UsingDirective` per file).
- **D7: ban mechanism.** One repo-root `BannedSymbols.txt`; `Directory.Build.props` adds the `Microsoft.CodeAnalysis.BannedApiAnalyzers` 5.6.0 `PackageReference`
  (`PrivateAssets="all"`) and the `AdditionalFiles` item only for a project that sets `<EnforceIntentSelection>true</EnforceIntentSelection>` in its own
  csproj; `.editorconfig` sets `dotnet_diagnostic.RS0030.severity = error` under `[*.cs]` (inert in a project without the package). A project sets the property in
  the commit that brings it to zero. `BannedSymbols.txt` has no comment lines (the comment prefix is unprobed; the D6 gap note lives in an XML comment in `Directory.Build.props`).
  The pilot build proves the ban works: the scratch build before the rename must show `RS0030` sites in `Git` (a count of 0 there means the file is not being read: stop).
- **D8: exceptions.** `[SuppressMessage("ApiDesign", "RS0030:Do not use banned APIs", Justification = "<reason>")]` on the member or class; `#pragma warning disable RS0030`,
  `<NoWarn>` containing `RS0030`, `GlobalSuppressions.cs` and any other `RS0030` severity line are not allowed; the justification is mandatory (a test scans for all).
- **D9: leftover forms.** `Enumerable` overloads taking a `defaultValue` are banned and, if any site exists, fixed by hand (`x.FirstInOrderOrDefault() ?? v`);
  expected 0 sites, measured by the project's first enforced build.
- **D11: ratchet tolerates decreases during the migration.** Step 2 gives the shared comparison a `tolerateDecreases` switch and the two baseline tests pass `true`, so they
  fail only on an increase or a new key (renamed calls drop out of the detectors, so an equality check would force a baseline edit in every slice and make all slices contend
  for the same two baseline files). Step 9 passes `false` again (strict: any difference or stale key fails, as before) and regenerates the slim baseline. A comment records the
  intentional deviation.

## Tests and measurement

| Test (class.method) | Behaviour | Asserts | Pass criterion |
| --- | --- | --- | --- |
| `FirstMatchRatchetTests.Compare_Tolerant_LowerCountIsAccepted`, `Compare_Tolerant_HigherCountIsRefused`, `Compare_Tolerant_NewKeyIsRefused`, `Compare_Strict_LowerCountIsRefused`, `Compare_Strict_RemovedKeyIsRefused` | D11: tolerant mode accepts decreases and refuses increases; strict mode (restored in Step 9) refuses every difference | the extracted comparison's list of refused keys | tolerant: lower count and removed key give an empty list, higher count or new key list the key; strict: every difference lists the key |
| `IntentSelectionBanTests.BannedSymbols_AllIdsResolve` | a wrong ID would ban nothing silently (probe, 2026-12-11) | each non-comment line's documentation-comment ID resolves to a symbol in a compilation referencing every trusted platform assembly | zero unresolved IDs |
| `IntentSelectionBanTests.BannedSymbols_CoverEveryEnumerableOverload` | the ban is total over the six names | the set of public `System.Linq.Enumerable` overloads named `First`, `FirstOrDefault`, `Last`, `LastOrDefault`, `Single`, `SingleOrDefault` vs the IDs in the file | sets equal |
| `IntentSelectionBanTests.BannedSymbols_HasNoDuplicateLines` | duplicate lines raise RS0031 | duplicate count | 0 |
| `IntentSelectionBanTests.Rs0030_IsOnlySuppressedWithAJustification` | D8 | syntax scan of production sources (`SuppressMessage` with `RS0030` lacking a non-empty `Justification`; `#pragma warning disable RS0030`; `[assembly: SuppressMessage]` for it) plus a text scan of csprojs, props, targets and `.editorconfig` for `RS0030` (only the one `severity = error` line and the one `Justification`-carrying attribute on `IntentSelection` and any approved exception) | zero violations |
| `IntentSelectionBanTests.ProductionProjects_AreEnforcing` (was `ProductionProjects_AreEnforcingOrListed`) | a project cannot escape the ban (Q24) | production csprojs (names through `IsProductionProject`) containing `<EnforceIntentSelection>true</EnforceIntentSelection>`, plus a non-empty guard | every production project enforces; the `NotYetEnforced` constant used during the rollout was deleted in c373eac5 |
| `FirstMatchRatchetTests` slim set, re-pointed in Step 9 | slim indexer ratchet (Q25) | counts per key | `SymbolPicks_AreOnlyInTheBaseline` passes at the new, smaller baseline; rule 1 tests deleted with `Baseline` |
| every affected project's own tests (engine, service, tool) | behaviour preserved by the renames | pass/fail | test baseline 0 failures after each project |

Every Decision-log behaviour maps to a row: D7 (ban rows, pilot build), D8 (suppression row), D11 (compare rows), Q24 (enforcing row), Q25 (slim set). D4, D5 and D9 are
verified by the build and the existing project tests (a rename that breaks behaviour fails a project test).

Baseline and size (2026-12-12): see Grounding. Per wave counts are re-measured at the wave start by a scratch `Build` of the project with
`EnforceIntentSelection` temporarily true (the `RS0030` count is the progress measure; no generator). Tests asserting the old state: the rule 1 and rule 2 tests of
`FirstMatchRatchetTests` (Steps 2 and 9 re-point or delete them; no other test asserts bare calls). No tool description, schema or response change in this plan
(part A holds the only tool change), so no schema-budget delta.

Measurement thresholds (agreed now):
- A wave keeps if `Build` shows 0 errors with the ban on for its projects and the affected projects' tests keep 0 failures.
- A project whose first enforced build shows more than 10% of its pre-wave site count still unmigrated for reasons other than a missing using (the same threshold as part A's
  pilot rule) is reported; at most 10 hand fixes per project, beyond that RESCOPE part A Step 2 (the tool) instead of brute-forcing (CLAUDE.md tool-gap rule).
- A renamed member whose test fails is reverted for that member, recorded as a non-equivalent pick (`// TODO:` at the site, INBOX line) and the site is kept as a
  justified `SuppressMessage` or a hand fix; not a reason to stop the wave.
- Build time: the ban adds about 1.7 s to an `Engines.Basic` rebuild (probe, about 40% of a project-only rebuild); accepted (Q24).
- No model eval, no host.

## Execution rules

Run mode: Batched (orchestrator), supervised: the work spans 17 projects and many slices, and each wave needs a clean-tree check. The classified rewrites
and the mechanical sweeps of one project run in order; projects run one after another (every project's commit edits `IntentSelectionBanTests.cs`, so no two are disjoint).

Overlap and baseline pin: this plan edits most engine files. Before each project the dispatcher checks `Git(status)` and `ListAgents` for another session or plan
(`plan_central_engine_throw_and_lookup_helpers`, `plan_error_codes_follow_cause`) with uncommitted edits in that project's files, and waits or asks the owner. The pin is the
commit that closed part A (record it in each wave's report); plan 5's closing commit is `810988a5`. Counts are re-measured at each project's start, never taken from this plan.

Per-project procedure (every wave step runs it for each of its projects, in this order):
1. **Using (D5):** if the project has sites and a path to `Common`, add `<ItemGroup><Using Include="RoslynSentinel.Common.Utilities" /></ItemGroup>` to the csproj (Edit, non-C#);
   `Build` 0 errors; then `LoadSolution(solutionPath: RoslynSentinel.slnx, forceReload: true, timeoutSeconds: 120)` (it restores first, then reloads from disk) so the server's in-memory project sees the global using (the sweep binds against that compilation; without it every
   extension site skips as "would not bind"). The pilot checks this: its preview must show rewritten sites, not only skips.
2. **Classified rewrites:** the rows of `docs/pick-intent-classification.txt` whose `file` is in this project become per-site edits (`ReplaceSnippet` on the normalised snippet, or `Member`
   for a multi-line change), by class: `ANY` -> `AnyOne*`; `ORDERED-SEQ` -> `FirstInOrder*` or `LastInOrder*`; `ORDERED-KEY` -> `FirstInOrderBy*` (`Where(pred).FirstInOrderBy(key)` for a
   predicate site); `UNIQUE` -> `ExactlyOne*`, or `SingleElement.OrAmbiguous` (only where the code already handles its null result; its `kind` and `name` arguments are the strings the site's
   error text already uses); `H1` -> `CandidateSymbolPick.FromSymbolInfo`; `NAME-LOOKUP` -> `NameTargetLookup.RequireSingleWithParts` or `ExactlyOne*`; `GUARDED-INDEX` -> a list pattern;
   `NAMED-PICK` and `INDEXER` -> left as is (the slim ratchet keeps counting them); `FALSE-POSITIVE` -> left for step 3; `UNCLEAR` -> the part B mapping of its BCL call plus
   `// TODO: confirm intent`. A row whose snippet no longer exists is reported and skipped. One slice is at most 3 files and 15 edits (lane `implementer`, depth tier 1), disjoint
   files per slice so slices may pair; no baseline file is edited (D11).
3. **Mechanical sweep (D4):** for each mapping row below, `SemanticFindReplace(operation: replaceInvocation, mode: preview, symbol: <BCL id>, factory: <helper id>, projectFilter: <project>)`
   first, then `mode: apply` when the preview's skipped list is empty or only lists sites the step will fix by hand (lane `implementer-sweep`, sweep tier 3: at most 2 operations,
   200 files, 500 sites, 14 projects and 30 tool calls per dispatch; one dispatch covers one row of the mapping table below, whose two forms (parameterless, predicate) are the 2
   operations, so 6 dispatches cover the table; a preview whose `found` is 0 for a name that `Search(mode: text)` finds in the project is reported as a wrong id, a legitimate 0 is not).
4. **Zero check (D7):** set `<EnforceIntentSelection>true</EnforceIntentSelection>` in the csproj, remove the project from `NotYetEnforced`, `LoadSolution(solutionPath: RoslynSentinel.slnx, forceReload: true, timeoutSeconds: 120)` (it restores first, so the new package is visible to the workspace), `Build` the project: 0 errors and 0 `RS0030`. Fix any
   leftover by hand (D9) or justify it with `SuppressMessage` (D8).
5. **Verify and commit:** `RunTest` the tests of every test project that references the touched project (find them with the csproj `ProjectReference`s), one at a time, plus
   `RoslynSentinel.Tests.Engines.Basic` (`FirstMatchRatchetTests`); commit with scope `listed`, a `Plan: plan_explicit_intent_selection_migration` trailer and the `Co-Authored-By` trailer; never push.

Mapping (D4). BCL ids: `M:System.Linq.Enumerable.<Name>``1(System.Collections.Generic.IEnumerable{``0})` for the parameterless form and
`M:System.Linq.Enumerable.<Name>``1(System.Collections.Generic.IEnumerable{``0},System.Func{``0,System.Boolean})` for the predicate form; helper ids (after part A, look each up with
`Search(mode: symbol, query: <helper>, containerName: IntentSelection)` and pass it as returned): `M:RoslynSentinel.Common.Utilities.IntentSelection.<Helper>``1(...)` with the same parameter lists.

| BCL method (both forms) | Helper (both forms) |
| --- | --- |
| `First` | `FirstInOrder` |
| `FirstOrDefault` | `FirstInOrderOrDefault` |
| `Last` | `LastInOrder` |
| `LastOrDefault` | `LastInOrderOrDefault` |
| `Single` | `ExactlyOne` |
| `SingleOrDefault` | `ExactlyOneOrDefault` |

Tool-route probe record: part A's 2026-12-11 probe (124 of 124 skipped before the fix). The live probe of the fixed tool is Step 4 (the pilot), which needs the part A commit
built and a server restart first (`reference_live_server_freshness.md`); Step 4 is out-of-run until the dispatcher has restarted the server. If the pilot's preview shows more than 10% of
found sites skipped for a reason other than a missing using, stop and RESCOPE part A Step 2.

Sizing (tiers as in Grounding):

| Step | Files | Edits | Call sites | Projects | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 3 | 3 | 0 | 0 (repo root) | implementer |
| 2 | 1 | about 8 | 0 | 1 | implementer-senior (test refactor) |
| 3 | 2 (1 new, 1 existing) | about 4 | 0 | 2 | implementer |
| 4 (Git pilot) | csproj + 5 code files + test file = 7 | about 14 | about 10 | 1 | three slices: (a) csproj + using, `implementer`; (b) classified rewrites, `implementer-senior`; (c) sweep dispatches, `implementer-sweep`, then flag + test list, `implementer` |
| 5 (12 small projects) | per project, in slices | per project | about 55 | 12 | orchestrator: implementer slices + implementer-sweep dispatches (one per table row, 2 operations each) |
| 6 (Common, Engines.Core) | per project, in slices | per project | about 70 | 2 | orchestrator |
| 7 (Engines.Basic) | csproj + 64 files | in slices | about 365 | 1 | orchestrator: slices of at most 3 files; 6 sweep dispatches |
| 8 (Engines.Advanced) | csproj + 26 files | in slices | about 262 | 1 | orchestrator: slices of at most 3 files; 6 sweep dispatches |
| 9 | 3 | about 14 | 0 | 1 | implementer-senior |
| 10 | 5 (docs) | 5 | 0 | 0 | implementer |

## Steps

### Step 1 - Ban plumbing (not enabled for any project yet)
- Files: `BannedSymbols.txt` (new, repo root), `Directory.Build.props`, `.editorconfig`.
- Depends on: part A IMPLEMENTED (Steps 1, 2 and 4: helpers, tool fix, approved classification).
- Effect: text-neutral (no project sets `EnforceIntentSelection`, so no analyzer runs).
- Change: `BannedSymbols.txt` (no comment lines): one line
  per public `System.Linq.Enumerable` overload of `First`, `FirstOrDefault`, `Last`, `LastOrDefault`, `Single`, `SingleOrDefault` (parameterless, predicate and the `defaultValue` forms),
  format ``M:System.Linq.Enumerable.First``1(System.Collections.Generic.IEnumerable{``0});Selection intent helpers: RoslynSentinel.Common.Utilities.IntentSelection (AnyOne, FirstInOrder, FirstInOrderBy, LastInOrder, ExactlyOne)``
  (the message is facts and options only; `SingleElement.OrAmbiguous` is not named because `Common` and `Git` cannot see it). `Directory.Build.props`: an
  `ItemGroup Condition="'$(EnforceIntentSelection)' == 'true'"` (with an XML comment: `ElementAt*` and `System.Linq.ImmutableArrayExtensions` forms are not banned, plan_explicit_intent_selection_helpers D6) with `<PackageReference Include="Microsoft.CodeAnalysis.BannedApiAnalyzers" Version="5.6.0" PrivateAssets="all" />` and
  `<AdditionalFiles Include="$(MSBuildThisFileDirectory)BannedSymbols.txt" />`. `.editorconfig`: under the existing `[*.cs]` section (line 5), `dotnet_diagnostic.RS0030.severity = error`.
- Done when: `Build` 0 errors for the solution (no new warning keys vs `docs/known-build-warnings.*.txt`); `Grep` of `Directory.Build.props` finds the one `PackageReference` and of `.editorconfig` the one
  `RS0030` line.
- Defaults: version 5.6.0 (restored in the 2026-12-11 probe); no `Directory.Packages.props`; a documentation-comment-id typo is caught by Step 3's tests; the file has no comment lines; the D6 gap note goes in an XML comment inside the new `ItemGroup` in `Directory.Build.props`.
- Effort: S
- Done: 9da72122

### Step 2 - Ratchet fails only on increases
- Files: `RoslynSentinel.Tests.Engines.Basic/FirstMatchRatchetTests.cs`.
- Depends on: none (may run before part A is IMPLEMENTED).
- Effect: test-only; the two baseline tests accept a lower count or a removed key (D11).
- Change: extract the comparison used by `NameKeyedPicks_AreOnlyInTheBaseline` (`:219-267`) and `SymbolPicks_AreOnlyInTheBaseline` (`:424-463`) into one `internal static` method
  `RefusedKeys(actual, baseline, bool tolerateDecreases)` returning the list of refused keys. Strict mode (`false`) lists every difference: a higher or lower count, a new key and a stale key
  (today's behaviour). Tolerant mode (`true`) lists only a key whose actual count exceeds the baseline count or that is absent from the baseline. Both tests call it with `true` and assert the
  list is empty. Add the five `Compare_*` tests in "Tests and measurement". Keep every other assertion. Comment the deviation: `// Intentional: decreases are accepted while plan_explicit_intent_selection_migration renames picks; its Step 9 switches back to strict.`
  Widen `IsProductionProject` (`:24-34`) from `private static` to `internal static` (Step 3's test uses it).
- Done when: `Build` 0 errors; `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Engines.Basic, filter: FullyQualifiedName~FirstMatchRatchetTests)` passes.
- Defaults: the name and body of every other member stay; unspecified behaviour is a RESCOPE.
- Effort: S
- Done: 30227e6f

### Step 3 - Ban tests and suppression of the helper bodies
- Files: `RoslynSentinel.Tests.Engines.Basic/IntentSelectionBanTests.cs` (new), `RoslynSentinel.Common/Utilities/IntentSelection.cs`.
- Depends on: Steps 1 and 2.
- Effect: text-neutral.
- Change: add `IntentSelectionBanTests` with the five tests in "Tests and measurement". The repo root comes from `RepoRootLocator.Find` (`RoslynSentinel.Common.Paths`); the production-project test lists the
  production csprojs by `IsProductionProject` over the project directory names, so no project list is copied by hand; `NotYetEnforced` holds the production project names lacking the flag at this step
  (computed by the implementer from the csprojs: all 17 now). The compilation for `BannedSymbols_AllIdsResolve` references every assembly in `AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")`
  (so `IEnumerable{``0}` resolves), and the file parser skips blank lines. The production-project test finds csprojs by walking the repo for `*.csproj` whose directory name passes `IsProductionProject` and does not contain `Tests` (a predicate-listed project without a csproj, `CodeFixAnalyzer`, is simply not found). Add to `IntentSelection` (class level)
  `[SuppressMessage("ApiDesign", "RS0030:Do not use banned APIs", Justification = "The selection helpers wrap the banned Enumerable overloads.")]` with `using System.Diagnostics.CodeAnalysis;`
  (a no-op until `Common` enforces).
- Done when: `Build` 0 errors; `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Engines.Basic, filter: FullyQualifiedName~IntentSelectionBanTests)` passes.
- Defaults: no behaviour outside the tests; `DocumentationCommentId.GetFirstSymbolForDeclarationId` resolves IDs; a mismatch between the six method names and the public overloads is a
  test failure listing the missing IDs.
- Effort: S
- Done: f257fe19

### Step 4 - Pilot: Git (the first live run of the fixed tool)
- Files: `RoslynSentinel.Git/RoslynSentinel.Git.csproj`, the five files with bare picks (see Grounding), `RoslynSentinel.Tests.Engines.Basic/IntentSelectionBanTests.cs` (`NotYetEnforced`).
- Depends on: Step 3; the part A commit built and the server restarted (out-of-run until done).
- Effect: behaviour-preserving renames in `Git`; ban enabled for `Git`.
- Change: run the per-project procedure (1-5) for `RoslynSentinel.Git`. Record in the report: preview counts per mapping row (found, rewritten, skipped with reasons; `found` 0 for a name that `Search(mode: text)` finds in the project means a wrong id), the `RS0030`
  count before the rename (a scratch build with the property on; 0 means the ban file is not being read, stop and fix Step 1) and after, and build time.
- Done when: `Build` 0 errors with `Git` enforcing; `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Git)` passes; `FirstMatchRatchetTests` and `IntentSelectionBanTests` pass; the report shows skipped
  sites at 10% or less of found, or the wave stops (RESCOPE of part A Step 2).
- Defaults: a skipped site is fixed by hand only if 10 or fewer in the project; counts by distinct call site, not by line.
- Effort: M
- Done: 0605de33 (10 sites, 0 skipped, RS0030 10 -> 0; Tests.Git 126/0)

### Step 5 - Small projects
- Files: per project csproj and files with sites; `IntentSelectionBanTests.cs` (`NotYetEnforced`).
- Depends on: Step 4 reported success.
- Effect: behaviour-preserving renames; ban enabled.
- Change: run the per-project procedure for `Services.Core`, `Services.Basic`, `Tools.Core`, `Tools.Basic`, `Tools.Advanced`, `Tools.Experimental`, `Rendering`, `Server.Advanced`, `AgentLoop`,
  `Engines.RoslynFeatures`, `Utilities.PlanStepRunner`, `Utilities.AgentIdentityHook` (12 projects, one commit each; about 55 call lines), skipping steps 1-3 for a project with 0 bare calls after re-measuring
  (it still gets the flag and the `NotYetEnforced` edit). `Utilities.AgentIdentityHook` gets no using (no path to `Common`).
- Done when: per project the same as Step 4; all 12 removed from `NotYetEnforced`.
- Defaults: one `RunTest` at a time; a project that forces a RESCOPE is skipped, listed in the report and left in `NotYetEnforced` (the wave continues; the plan then closes as PARTIAL, Step 10).
- Effort: M
- Done: e42e055f, dd5e719f, e4e9dfa4, e1e152f7, b193b690, 86aeb272, a182811e, e274a736, 377981a1, 16968c4c, 7bbdb35a, 30d4f40b (only Services.Basic 33, Server.Advanced 6, AgentLoop 9, Engines.RoslynFeatures 4, PlanStepRunner 1 had sites; 0 skipped, 0 hand fixes). Follow-up ba22187e: `PathComparisonRatchetTests.ScanMethodNames` includes the helper names (a strict ratchet outside D11 lost 3 counted scans to the rename).

### Step 6 - Common and Engines.Core
- Files: the two csprojs, their files with sites (about 70 call lines), `IntentSelectionBanTests.cs`.
- Depends on: Step 5.
- Effect: behaviour-preserving renames; ban enabled. `IntentSelection`'s class-level suppression (Step 3) becomes live in `Common`.
- Change: per-project procedure for `RoslynSentinel.Common` then `RoslynSentinel.Engines.Core`. In `Common`, `UNIQUE` uses `ExactlyOne*` (H2 is not visible there). The helper bodies use
  static-style `Enumerable.First(...)` calls (part A Step 1) so the sweep cannot turn them into self-calls.
- Done when: per project as in Step 4; `RoslynSentinel.Common` builds with `RS0030` suppressed only in `IntentSelection`; because `Common` is referenced by everything, `RunTest(suite: fast)` for the whole solution
  passes after Step 6's last commit.
- Defaults: as Step 5.
- Effort: M
- Done: c3c0a1d7 (Common: RS0030 39 -> 0; 6 hand fixes for parameterless `FirstOrDefault` because the tool threw an NRE there, blocker dd55860f), a3143196 (Engines.Core: 15 -> 0, 0 hand fixes). Fast run of Step 6's head: see tracker.

### Step 7 - Engines.Basic
- Files: csproj, about 64 files with sites (re-measure; 365 lines at 2026-12-12), `IntentSelectionBanTests.cs`.
- Depends on: Step 6.
- Effect: behaviour-preserving renames; ban enabled.
- Change: per-project procedure for `RoslynSentinel.Engines.Basic`. Classified rewrites go first in slices of at most 3 files and 15 edits (the dispatcher derives the slice list from the classification rows for
  this project, grouped by file); the mechanical renames run as 6 sweep dispatches, one per table row (its two forms are the 2 operations).
- Done when: `Build` 0 errors with `Engines.Basic` enforcing; the tests of every test project referencing it (`RoslynSentinel.Tests.Engines.Basic`, `Tests.Tools.Basic`, `Tests.Services.Basic`, and the others the
  `ProjectReference`s show) pass one at a time; ban and ratchet tests pass.
- Defaults: as Step 5; a file that peer sessions hold is deferred, not skipped silently: report it and finish when it frees.
- Effort: L
- Done: 05439272, 9520738f, b6bf6541, 96600496, 2c980f49, 88221cf9 (classified A-L); 6e71e70d, d215b785, a66a83bd, b6803081, 73e082cf, c6b4d967, 84ffb1de, 1070fe24, 655224fd, 95273d59, e7f65819 (classified M-Z); sweep 7712da9c, d2018122, a353b75d, fd74c8fe, 2a130f22, 363fc0c4; enforce 76ef3a95. RS0030 214 after the classified rewrites -> 0; 0 skipped, 0 hand fixes. 8 classified sites were deferred with `// TODO:` and an INBOX line (CrefQualifier H1, MoveAllTypesToFilesForDocumentAsync indexer, 2 H1 in MemberMoveEngine, SemanticReplaceEngine file-name fallback, 3 indexer picks) and renamed mechanically by the sweep.

### Step 8 - Engines.Advanced
- Files: csproj, about 26 files with sites (262 lines at 2026-12-12), `IntentSelectionBanTests.cs`.
- Depends on: Step 7.
- Effect: behaviour-preserving renames; ban enabled; `NotYetEnforced` becomes empty if no project was skipped.
- Change: per-project procedure for `RoslynSentinel.Engines.Advanced`. If `NotYetEnforced` is then empty, delete the constant and simplify the test to "every production project enforces" (done in c373eac5: `ProductionProjects_AreEnforcing`, with a non-empty guard).
- Done when: `Build` 0 errors; the tests of every test project referencing it pass; `scripts/build.ps1 -Flavor Solution -Mode Build` reports no new warning key and no `RS0030`.
- Defaults: as Step 7.
- Effort: L
- Done: 23435dbc, fca9442f, b84ce8ea (mechanical sweeps), c373eac5 (enforce; RS0030 119 after the classified rewrites -> 0; `NotYetEnforced` deleted).

### Step 9 - Retire the First* ratchet rules, keep the slim indexer rule
- Files: `RoslynSentinel.Tests.Engines.Basic/FirstMatchRatchetTests.cs`, `docs/known-symbol-picks.txt`, `docs/current/references/reference_removed_code.md`.
- Depends on: Step 8 with `NotYetEnforced` empty (every production project enforcing). If a project was skipped, this step does not run: its bare calls would be neither banned
  nor ratcheted once the `First*` names are dropped, so the ratchet stays in tolerant mode and Step 10 closes the plan as PARTIAL.
- Effect: test-only; deletes reusable test code, logged in the same commit.
- Change: in `FirstMatchRatchetTests`: delete rule 1 (`FindNameKeyedPicks`, the dead helpers `IsNameKeyedPair` and `IsNameKeyedComparison`, the `Baseline` dictionary, `NameKeyedPicks_AreOnlyInTheBaseline`,
  `FindNameKeyedPicks_ReadsBothArgumentsOfStaticStringEquals` and the other rule 1 tests); in `FindSymbolPicks` drop the method names `First`, `FirstOrDefault`, `Last`, `LastOrDefault` and keep `ElementAt(0)`, `[0]`,
  `?[0]`, the `Prefer*` calls, `RequireSinglePreferringInterfacePair` and `ResolveBySnippetTrustingSingleCandidate`; remove the cases of `FindSymbolPicks_CountsAPick` that used the dropped names
  (4 of its 6) and keep the others; remove the `// TODO: one baseline mechanism for both ratchet rules` at `:15`; switch both baseline tests back to the strict comparison (`tolerateDecreases: false`, Step 2) and remove the deviation comment; keep the `Compare_Strict_*` tests and delete the
  `Compare_Tolerant_*` tests;
  regenerate `docs/known-symbol-picks.txt` from the test's failure output (the message prints the lines for pasting) so it lists only the remaining picks. `SymbolSetSource` keeps its names (the remaining
  rule still reads symbol-set receivers). Log the removed rule 1 detector and `Baseline` in `reference_removed_code.md` per its format, with "last commit containing it" (the commit before this one).
- Done when: `Build` 0 errors; `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Engines.Basic, filter: FullyQualifiedName~FirstMatchRatchetTests)` passes at the smaller baseline; `Search(mode: text,
  query: "FindNameKeyedPicks")` finds nothing; `docs/known-symbol-picks.txt` has fewer lines than at the start of the step and contains only `NAMED-PICK` and `INDEXER` members.
- Defaults: counts go by distinct `file::member`; a remaining pick that is a bare `First*` in a project outside the production set keeps its rule 2 name and is noted.
- Effort: M
- Done: 5c35b974 (slim baseline 163 -> 60 members; see the Decision log for the Done-when deviation).

### Step 10 - Closure
- Files: `docs/current/INBOX.md`, `docs/current/ideas/closed/idea_explicit_intent_selection_helpers.md`, `docs/current/TODO.md`, `docs/pick-intent-classification.txt` (delete via `DeleteFile`) and this plan.
- Depends on: Step 9.
- Effect: text-neutral.
- Change: close the INBOX line starting "The two FirstMatchRatchetTests rules keep separate baselines" per its header format; delete the classification file (its use is over) with `DeleteFile`; idea doc Status IMPLEMENTED
  with pointers; TODO.md lines closed; this plan IMPLEMENTED with the final numbers (sites before and after per project, `RS0030` at 0, test baseline 0 failures, build-time delta). If any project stayed in
  `NotYetEnforced`, the plan closes as PARTIAL with one TODO.md line per remaining project instead.
- Done when: the docs and the plan are updated, the classification file is gone from `git ls-files`, `Search(mode: text, query: "NotYetEnforced")` finds none (or only the PARTIAL case's constant).
- Defaults: ASCII only; the `Plan:` trailer on the commit.
- Effort: S
- Done: this commit.

## Out of scope

- `ElementAt*`, `System.Linq.ImmutableArrayExtensions`, `Queryable` forms; test projects; `[0]` bans.
- Changing what a site means: this plan only names intent (reviewed or behaviour-preserving) and never changes a lookup's ambiguity policy except where the classification said `UNIQUE`/`NAME-LOOKUP`
  (H1/H2/`NameTargetLookup`, whose behaviour is plan 5's).

## Risks and open decisions

None open. Risks:

- The fixed tool may skip more than 10% of a project's sites (receiver types with same-named members, `ImmutableArray` receivers, `using` clashes): the pilot (Step 4) measures it before the large waves; fallback is RESCOPE of
  part A Step 2, not a hand-edit sweep.
- `ImmutableArray<T>` receivers bind to `System.Linq.ImmutableArrayExtensions`, not `Enumerable`: those calls are untouched by the tool and not banned (D6); a later plan can add `ImmutableArray` helper overloads.
- A global using may collide with a type name in a project (CS0104/CS0121): the build catches it; fallback per file with `UsingDirective` (D5).
- `FirstInOrder*` applied by the mechanical mapping to a site the classification missed claims order that may not exist (D4 residual); the names are greppable
  (`Search(mode: text, query: "FirstInOrder")`), so a later review can target them.
- Mass edits conflict with peer plans: see Execution rules; classification rows are keyed by snippet, not line, so drift loses at most a row (reported).
- Build time +40% on an enforced project (accepted, Q24).
- The pilot's `found` counts may disagree with `Search` counts because the tool counts bound call sites and `Search` counts lines; the pilot reports both.

## Current design (2026-12-12)

- Built: ban plumbing (`BannedSymbols.txt`, conditional package, `.editorconfig` severity) with a per-project `EnforceIntentSelection` opt-in set at zero; tests that every banned ID resolves, the ban is total over the
  six names, suppressions carry a justification and every production project ends up enforcing; a ratchet that tolerates decreases during the migration (D11); the per-project migration (classified rewrites then the
  mechanical mapping to `FirstInOrder*`/`LastInOrder*`/`ExactlyOne*`); the slim indexer ratchet.
- Left out: baselining `RS0030`, an inventory generator (D3 replaced), `ElementAt*`/`ImmutableArray` bans, test projects.
- Exceptions: none beyond part A's Q12 (helpers in `Common`).
- Simplest version (checklist item 7): one all-solution sweep with the global using everywhere and one commit; rejected because the ban must be enabled per project at zero (Q24) and a wave failure should not block the others.

## Result (2026-12-12)

- Bare-call sites rewritten per project at the wave start: Git 10, Services.Basic 33, Server.Advanced 6, AgentLoop 9, Engines.RoslynFeatures 4, Utilities.PlanStepRunner 1, Common 39, Engines.Core 15; Engines.Basic 214 left after the classified rewrites, then 0; Engines.Advanced 119 left after the classified rewrites, then 0; the other 5 small projects had 0.
- `RS0030` is 0 in every production project (17 enforce; `Utilities.AgentIdentityHook` has 0 sites and no using).
- Slim ratchet baseline 163 -> 60 members (`docs/known-symbol-picks.txt`).
- Test baseline 0 failures: full run of 5c35b974 15,042 tests, 0 failures, 1324 s; fast runs of every wave head green.
- Solution build 0 errors with the same 292 warnings as before the plan (no `RS0030`).
- Build time: the `Git` project builds in about 5 s with the ban on; no solution-wide time delta was measured.

## Decision log

- **Closure (2026-12-12):** (a) Step 6 found `SemanticFindReplace` throwing an NRE for receivers of a later `?.` link; fixed in 62e72002 (blocker dd55860f closed). (b) `PathComparisonRatchetTests.ScanMethodNames` gained the helper names in ba22187e because a strict ratchet outside D11 lost counted scans to the rename. (c) Step 9 deviation: after the First* retirement 38 of the 60 remaining baseline members are classified other than NAMED-PICK/INDEXER (INBOX line 2026-12-12 06:40), so the Done-when "only NAMED-PICK and INDEXER" was not met literally. (d) Deferred classified sites (`CandidateSymbolPick.FromSymbolInfo` H1 picks and guarded indexes a list pattern would change) carry `// TODO:` markers plus INBOX lines and were renamed mechanically. (e) The part A gate was opened early for Steps 1-3 by owner ruling.
- **Run settings (owner, 2026-12-12):** owner AWAY; mode BATCHED; may restart the session's own server instance (so Step 4's restart is in-run). Part A gate: Steps 1-3 start before part A is IMPLEMENTED (they need only part A Steps 1, 2 and 4, done; part A Step 5 close-out is session eac99855's); Step 4 waits for part A to be IMPLEMENTED. Staleness review clean at 5ffa40b6: since 810988a5 only part A's files changed, no engine files.
- **Readiness (plan-design): independent review clean at 810988a5 (2026-12-12).** Four rounds by a fresh `explore-tier2` (sonnet), resumed after each fix list: round 1 found 9 blocking (Common
  reachability, ratchet equality, tier numbers, Step 9 and Step 3 mechanics, D4), round 2 found 4 (Step 9 vs tolerant mode, INBOX anchor, unprobed comment syntax, PARTIAL path), round 3
  found 1 (workspace reload after csproj edits), round 4 CLEAN (it also confirmed `LoadSolution` has `forceReload`, which restores first, from source). Accepted unverified: a live reload of the
  40-project solution may need more than the 120 s timeout given in the procedure (measure at the pilot); the part A tool fix is first exercised live in Step 4.
- **Q24 (owner, 2026-12-11):** per project at zero warnings; exceptions via `SuppressMessage` with a mandatory justification; helper bodies suppressed; a test that every banned line resolves. Evidence: probes in part A's
  Decision log (RS0030 cannot be baselined because `scripts/build.ps1` keys include the line number).
- **Q25 (owner, 2026-12-11):** keep a slim ratchet for indexer picks. The `[0]`/`?[0]` shapes are not bannable (probe).
- **Q26 (owner, 2026-12-11):** two plans; this is part B.
- **D4, D5, D7, D8, D9, D11 (design defaults, 2026-12-12):** see Decision; the owner may reclassify any. D4 changed after readiness round 1 (finding B7): `FirstInOrder` carries both `First` forms, so the mechanical
  mapping never writes `AnyOne`. D11 added after finding B2 (the ratchet's equality check).
- **Plan 5 closed (2026-12-11):** closing commit `810988a5`; baselines 214 picks in 163 members in `docs/known-symbol-picks.txt` and 27 rule 1 entries; the part B re-measure happens at each project start.
- **Readiness round 1 (2026-12-12, independent explore-tier2, sonnet): 9 blocking, applied:** B1 using only where a path to `Common` exists; B2 ratchet equality (D11, Step 2); B3 tier numbers and sweep operations corrected,
  Step 4 files recounted; B4 Step 9 re-pointed tests and a checkable Done-when; B5 Step 3 test mechanics; B6 Step 1 Done-when by `Grep`, `//` comments; B7 D4/mapping; B8 class-to-rewrite list; B9 pin and counts.

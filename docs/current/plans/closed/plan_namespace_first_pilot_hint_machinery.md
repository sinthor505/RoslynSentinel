# Plan: Namespace-first pilot on the hint machinery and the ToolErrorMapper split (roadmap Phase 4.0)

**Status:** IMPLEMENTED 2026-11-29. 16c5ee31, 277db5d8, 8fe1a147, 122212ab, c5cd1b93, 371aaac3, 2dfec7e9, 2cf3fb2a, 32eb5f41. Roadmap Phase 4.0: 11 steps, 7 owner decisions, 7 new tests; readiness review clean at 06fc275f.

## Problem

Roadmap Phase 4.0 ([plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md)): tool-layer types sit in `Common` and
`Engines.Basic`, below the layer that should own them. The layering proposal
([proposal_engines_report_facts_tool_layer_writes_text.md](../../proposals/proposal_engines_report_facts_tool_layer_writes_text.md), APPROVED 2026-11-29)
settles the route: namespace first (D-Q82), so a later project move rewrites no references and a `using` of an `Impl` namespace below the `Impl`
layer is a visible violation.

Scope, from the roadmap and D-Q82 / D-Q38 / D-Q111:
- `ToolCallHint` and the signature catalog take their `RoslynSentinel.Impl.Core.<Area>` namespace while still in `Common`.
- `ToolErrorMapper` is split out of `ToolException.cs` into its own file; `ToResultError` and `ToErrorMessage` take the `Impl.Core` namespace;
  `ToStructuredDetail` stays in `Common` as a kernel helper.
- The `Impl` layer is written down (a "planned layer" note, D-Q5); CLAUDE.md changes in the plan that creates the `Impl.Core` project (4.1).

Non-goals: no project move, no new project, no wire-text change, no hint-fact types, no sweep of the rest of `Common` (Phase 4.0b).

"It worked": the pilot namespaces exist, `ToolErrorMapper` has its own file, a ratchet counts the below-layer users of `Impl.*`, `Build` is clean
with 0 errors, and test results are unchanged apart from the 7 new tests.

## Decision

- **2026-11-29, Q1 = A (owner). D-Q1: one hint area, `RoslynSentinel.Impl.Core.Hints`.** `ToolCallHint`, `ToolSignatureCatalog`,
  `ToolParameterSpec` and `ToolSignatureCatalogReflection` share it. Why: the catalog is hint input; probe P1 validated the name. Rejected: B (a
  separate `ToolSurface` area).
- **2026-11-29, Q2 = A (owner). D-Q2: `ToStructuredDetail` moves to a new static class `ToolErrorDetail` in `Common`** (namespace
  `RoslynSentinel.Common`), one `MoveMember` call fixing its 7 callers. Why: the wire shape stays defined in one place. Rejected: B (a method on the
  `AmbiguousCandidate` DTO).
- **2026-11-29, Q3 = A (owner). D-Q3: the `ToolException.cs` split covers only `ToolErrorMapper`.** The area exceptions (`BatchEditFailure`,
  `DiffApplyException`, `ToolBatchEditException`) keep their namespace until their area plans (D-Q53: existing code is not swept); a `// TODO`
  marks them. Rejected: B (move them now).
- **2026-11-29, Q4 = B (owner). D-Q4: a ratchet test with a baseline file makes the violation visible.** It scans `Common`, `Git` and `Engines.*`
  sources for a `using` or qualified use of `RoslynSentinel.Impl.*` and fails on a file outside the baseline; the baseline only shrinks.
  In-process, asserts on file lists. Why: Phases 5 and 6 need a count to drive to zero. Rejected: A (grep recipe only), C (BannedApiAnalyzers: adds
  a package, about 60 new warnings against the build-warning baseline, namespace-ban support unverified).
- **2026-11-29, Q5 = B (owner). D-Q5: 4.0 adds a "planned layer" note to `reference_architecture_map.md` only.** It says `Impl` is a namespace-only
  layer until Phase 4.1 creates the project, and that a `using` of it below the layer is the violation D-Q4 counts. CLAUDE.md is untouched (D-Q82:
  it changes in the plan that creates the project). Rejected: A (no edit), C (map and CLAUDE.md now).
- **2026-11-29, Q6 = B (owner). D-Q6: run in parallel with the split-MemberRefactoringEngine plan, risk-ordered.** That plan is IN PROGRESS
  (Steps 1-15a and 17 done, Steps 16, 18, 19 blocked on the `RetargetForwarderCallers` tool, still being designed); no C# of it was dirty at
  2026-11-29. Each overlap-prone step starts with `Git(status)` and `ListAgents`, sends `HOLD` for dirty files in its rewrite set to the owning
  peer and `RELEASE` after its commit; the 115-file `ToolCallHint` rename is the last rename step, preceded by a `SendMessage` to the peer working
  on `MemberRefactoringEngine` naming the `using RoslynSentinel.Impl.Core.Hints;` fix for new files (and, once Step 9 lands, the baseline-edit rule of D-Q7). Rejected: A (wait for the split plan: no date),
  C (hold only the `ToolCallHint` slice: same unscheduled gate).
- **2026-11-29, Q7 = A (owner). D-Q7: ratchet growth is an explicit baseline edit.** Reopens D-Q4 in one detail: "the baseline only shrinks" means a
  stale entry fails the test and a new below-layer user fails it until its path is added to `docs/known-impl-namespace-users.txt` (or its code
  moves to the `Impl` layer); the failure message says so. Same model as `StaleReadPolicyRatchetTests` and `ToolHintRatchetTests`; growth shows in the
  diff. Why: the split plan and the retarget tool still add engine files that build hints, so a hard block would stall them. Rejected: B (hard
  block), C (count cap: hides growth behind a removal). Downstream: Step 8 heads-up message, Step 9 failure messages.
- **2026-11-29, Readiness (plan-design): independent review clean at 06fc275f.** Three rounds with a fresh Sonnet reviewer: round 1 found 3
  blockers and minors, round 2 one new blocker (Step 10 ordering) and minors, round 3 no blocker; its last 3 minors (stale-entry wording in the peer
  message, header-only first baseline file, hedged counts in the rules) are applied. Not verified by the reviewer: the `cref`-only behaviour of
  `ChangeNamespace` (Step 6 notes it), whether the Whitespace, Newline and Eol ratchets constrain the new test file (the first `RunTest` shows).
- **2026-11-29, design review (plan-design phase 5).** Checklist 1-7 pass; item 7 simplest version is "rename the namespaces, no ratchet, no map
  note"; the owner chose the ratchet (D-Q4) and note (D-Q5) so the violation count exists for Phases 5 and 6. Item 3: the sibling ratchets each keep
  private copies of `RepoRoot` and `ParseProductionSources`; the new ratchet follows that pattern, a shared helper would touch 9 sibling test files
  (rejected). Item 4: no new member goes into a class over 1,500 lines; `ToolErrorDetail` is a moved member in `Common`, placed there because
  `ToolException.cs` (Common) and `Engines.Basic` and `Tools.Basic` callers all need it, so `Common` is the lowest layer that needs it.
- **2026-11-29, tests and measurement (plan-design phase 6).** Test table below; no eval or live work, so no arms or thresholds. Baseline: test
  counts and `Build` warnings from Step 1 at the HEAD recorded there; the final run compares against it.

## Current design

- Built: `ToolCallHint`, `ToolSignatureCatalog`, `ToolParameterSpec` (own file first) and `ToolSignatureCatalogReflection` in
  `RoslynSentinel.Impl.Core.Hints`, still in `Common`; `ToolErrorMapper` (own file `ToolErrorMapper.cs`) in `RoslynSentinel.Impl.Core` with
  `ToResultError`, `ToErrorMessage` and private `ToCodeAndMessage`; `ToStructuredDetail` in new `Common` class `ToolErrorDetail`; a layering
  ratchet test with baseline file `docs/known-impl-namespace-users.txt`; a "planned layer" note in `reference_architecture_map.md`.
- Left out: area exceptions, project moves, the `Impl.Core` project, the other `Common` families, CLAUDE.md, any analyzer.
- Exceptions: none.

### Test table (checklist items 8-11)

All in-process, no workspace and no child process (items 9, 10): source files are read from disk and parsed with Roslyn syntax; the csproj check
reads XML. Asserts are on file lists, counts and namespaces, not message text (item 11); the namespace prefix is one constant shared by scanner and
tests (item 2).

| Test (class.method) | Project | Behaviour (decision) | Asserts | Pass criterion |
| --- | --- | --- | --- | --- |
| `LayeringRatchetTests.ImplNamespaceUsers_BelowTheImplLayer_AreInTheBaseline` | Tests.Basic | below-layer users of `Impl.*` are counted (D-Q4) | the set of repo-relative paths in `Common`, `Git`, `Engines.*` that use `RoslynSentinel.Impl.*` minus the baseline file entries | the difference is empty |
| `LayeringRatchetTests.Baseline_OnlyShrinks_EveryEntryStillUsesAnImplNamespace` | Tests.Basic | the baseline cannot keep stale entries (D-Q4) | baseline entries minus the scanned set | the difference is empty |
| `LayeringRatchetTests.Scanner_FlagsUsingsAndQualifiedNames_IgnoresCommentsAndStrings` | Tests.Basic | scanner self-test on inline source (D-Q4) | a using, a static using, an alias using and a qualified name are flagged; a comment, a string literal, `RoslynSentinel.Common`, a using equal to the file's own declared namespace and a `namespace RoslynSentinel.Impl.Core.Hints;` declaration name are not | 4 flagged, 5 ignored |
| `LayeringRatchetTests.ImplNamespaces_AreNeverAGlobalUsing` | Tests.Basic | no global `<Using>` of an `Impl` namespace (D-Q82) | csproj files whose `<Using Include>` starts with the prefix | none |
| `LayeringRatchetTests.PilotTypes_LiveInImplCoreNamespaces` | Tests.Basic | the pilot types sit in their namespaces (D-Q1, mapper per D-Q82) | `typeof(ToolCallHint).Namespace`, `ToolSignatureCatalog`, `ToolParameterSpec`, `ToolSignatureCatalogReflection` equal the Hints namespace; `ToolErrorMapper` equals the layer namespace; all start with the prefix | all equal |
| `ToolErrorDetailTests.ToStructuredDetail_NullOrEmpty_ReturnsNull` | Tests.Basic | `ToolErrorDetail` keeps the wire shape (D-Q2) | result is null for null and for an empty list | null |
| `ToolErrorDetailTests.ToStructuredDetail_NonEmpty_ReturnsCandidatesInOrder` | Tests.Basic | same | result items equal the input candidates, same order and count | equal |

Unchanged tests that must pass with only `using` edits (D-Q1, D-Q3, D-Q6 text-neutral): `ToolCallHintTests` (25), `ToolSignatureCatalogTests`
(12), `ToolSignatureCatalogReflectionTests` (3), `ResultStatusTests` (108, 9 mapper references), `ErrorPolicyMissingTargetTests` (6),
`ToolHintRatchetTests` (4), `FirstMatchRatchetTests`. D-Q5 (doc note) and D-Q6 (process) have no test. New test count: 7.

## Execution rules

- Text-neutral throughout: no wire text, no hint wording, no behaviour changes. Every step ends at a compile-green point with `Build` 0 errors.
- Steps that use `MoveType`, `MoveMember` or `ChangeNamespace` first call `McpToolsetControl(toolSet: moveExtract, enabled: true)`.
- Every `ChangeNamespace` starts with `dryRun: true`; read `lineChanges`. A dry run that qualifies names instead of adding a `using` (probe P1
  showed none for `ToolCallHint`) is a `TOOL-GAP:`, not worked around by hand edits. The redundant `using RoslynSentinel.Common;` quirk (INBOX
  2026-11-27) is tolerated, not cleaned here.
- Rename steps (6, 7, 8) are `implementer-senior`: one tool call each, but the rewrite set (about 34, about 12 and about 115 files; each dry run gives the real list) is over the sweep tier
  (`.claude/implementer-tiers.json`, tier 0: 8 files, 25 sites, 2 projects).
- Peer protocol (D-Q6) before steps 6, 7 and 8: `Git(status)`, `ListAgents`, `HOLD` for dirty files in the rewrite set, `RELEASE` after the
  commit. Step 8 also sends the heads-up message first.
- One `RunTest` or solution `Build` at a time. The dispatcher runs the existing tests named in a Done-when (implementers never run tests); the
  `test-writer` steps (5, 9) run their own filtered `RunTest`. The only pair is Step 2 with Step 3 (two implementers on disjoint files, no test
  runs); every other step runs alone. Commit each step with the `Plan: plan_namespace_first_pilot_hint_machinery` trailer; the last carries
  `Closes:`.
- Search the plan's files for `TODO` before editing them; Step 3 adds one `// TODO` with an INBOX line (CLAUDE.md, deferred issues).

## Steps

No contract skeleton: the only new types (`ToolErrorMapper.cs` and `ToolErrorDetail`) are moved out of existing code by tools, never written as
stubs; no step leaves a `NotImplementedException`.

### Step 1 - Baseline
- Done: baseline note under the scratch root (HEAD 0e927e7a; `Tests.Git` was excluded then because of the git-spawn hang fixed in 15a84b71).
- Files: none (a result note under the scratch root, `plan_namespace_pilot\baseline.txt`).
- Depends on: none
- Effect: text-neutral
- Change: record `git rev-parse HEAD`, run `Build` and compare warnings with `docs/known-build-warnings.Solution.txt`, run one full `RunTest` on a
  clean tree and record total tests, failures, and per-project counts. If the run reports the nightly's known failure
  (`WholeFileRead_FollowedByNextOffsetAlone_PagesTheFileOnce_WithOneInstructionPerResponse`, nightly 2026-11-28), note it as pre-existing with its
  run id.
- Done when: the note holds HEAD, test total, failure list and warning count.
- Lane: main session, plain `Build` and `RunTest` calls. Effort: S

### Step 2 - Split `ToolParameterSpec` out of `ToolSignatureCatalog.cs`
- Done: 16c5ee31
- Files: `RoslynSentinel.Common/ToolSignatureCatalog.cs`, `RoslynSentinel.Common/ToolParameterSpec.cs` (new)
- Depends on: 1
- Effect: text-neutral
- Change: `MoveType(ToolParameterSpec)` into its own file (D-Q82: split multi-concept files first). Check the diff: `MoveType` can reformat the
  source file. No namespace change yet. `ToolHintRatchetTests.SkippedFileNames` and `FirstMatchRatchetTests` keys name the existing files and stay
  unchanged; `ToolHintRatchetTests` runs unchanged in Step 11.
- Done when: `Build` 0 errors; `GetFileOutline(ToolSignatureCatalog.cs)` lists only `ToolSignatureCatalog`; the new file lists only `ToolParameterSpec`.
- Pairs with: Step 3 (disjoint files)
- Lane: `implementer` (2 files). Effort: S

### Step 3 - Split `ToolErrorMapper` out of `ToolException.cs`
- Done: 277db5d8
- Files: `RoslynSentinel.Common/ToolException.cs`, `RoslynSentinel.Common/ToolErrorMapper.cs` (new), `docs/current/INBOX.md`
- Depends on: 1
- Effect: text-neutral
- Change: `MoveType(ToolErrorMapper)` (currently `ToolException.cs:323-394`) into `ToolErrorMapper.cs`, namespace unchanged. In `ToolException.cs`,
  above the XML doc comment of `BatchEditFailure` (the comment starts at `:412`, the record is `:413`; the `// TODO` goes above the comment, not
  between comment and record), add `// TODO area exceptions (BatchEditFailure, DiffApplyException, ToolBatchEditException) take their
  area namespaces in their area plans (D-Q3)`, and append one INBOX line in the format of its header naming it.
- Done when: `Build` 0 errors; `GetFileOutline(ToolException.cs)` no longer lists `ToolErrorMapper`; the new file lists `ToolErrorMapper` with
  `ToResultError`, `ToStructuredDetail`, `ToErrorMessage`, `ToCodeAndMessage`.
- Pairs with: Step 2
- Lane: `implementer` (3 files). Effort: S

### Step 4 - Move `ToStructuredDetail` into `ToolErrorDetail`
- Done: 8fe1a147
- Files: `RoslynSentinel.Common/ToolErrorMapper.cs`, `RoslynSentinel.Common/ToolErrorDetail.cs` (new), callers: `RoslynSentinel.Common/ToolException.cs`
  (`:96`, `:200`), `RoslynSentinel.Engines.Basic/RefactoringToolHelpers.cs` (`:101`, `:179`, `:192`),
  `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationImpl.cs` (`:286`, `:399`)
- Depends on: 3
- Effect: text-neutral
- Change: first `CreateFile` `RoslynSentinel.Common/ToolErrorDetail.cs` holding an empty `public static class ToolErrorDetail { }` in namespace
  `RoslynSentinel.Common` (the implementer creates it; `MoveMember` needs an existing target). Then `MoveMember` the public static
  `IReadOnlyList<object>? ToStructuredDetail(IReadOnlyList<AmbiguousCandidate>? candidates)` from `ToolErrorMapper` (source file
  `ToolErrorMapper.cs`) to target class `ToolErrorDetail` (target file `ToolErrorDetail.cs`) in one call that retargets the 7 call sites (5 files,
  3 projects); keep the default `oldMember: remove`. Read the `MoveMember` schema first for the exact parameter names. Blast radius measured at
  grounding: 7 sites. Line numbers drift: re-run `Search(mode: references)` first.
- Done when: `Build` 0 errors; `Search(mode: text, query: "ToolErrorMapper.ToStructuredDetail")` returns nothing; `ToolErrorMapper` has three
  members (`ToResultError`, `ToErrorMessage`, `ToCodeAndMessage`).
- Lane: `implementer-senior` (5 files over 3 projects, over the depth and sweep tiers). Effort: S

### Step 5 - Tests for `ToolErrorDetail`
- Done: 122212ab
- Files: `RoslynSentinel.Tests.Basic/ToolErrorDetailTests.cs` (new)
- Depends on: 4
- Effect: text-neutral (tests only)
- Change: the two tests of the test table (`ToolErrorDetailTests.ToStructuredDetail_NullOrEmpty_ReturnsNull`,
  `ToolErrorDetailTests.ToStructuredDetail_NonEmpty_ReturnsCandidatesInOrder`); build `AmbiguousCandidate` through its 8-parameter positional
  constructor (`AmbiguousCandidate.cs:4`: `FilePath, Line, Kind, Signature, ContainingType, ContextSnippet, LineBefore, Counted`; no factory exists)
  with named arguments; NUnit 5, no async.
- Done when: `Build` 0 errors; `RunTest(filter: ToolErrorDetailTests)` 2 passed.
- Lane: `test-writer` (runs its own filtered `RunTest`; runs alone, before Step 6 starts). Effort: S

### Step 6 - Mapper namespace
- Done: c5cd1b93 (33 files, 168 references; the dry run added a `using` to `DocumentLookup.cs` for its `cref` and left the other two cref-only files alone)
- Files: `RoslynSentinel.Common/ToolErrorMapper.cs` plus its consumers (about 34 files at grounding, 175 to 189 references: Tools.Basic 16,
  Tools.Advanced 8, Tools.Experimental 1, Server 1, Common 3, Engines.Basic at most 1, tests 4; the dry run's `affectedFiles` is the
  authoritative list), rewritten by one tool call
- Depends on: 5
- Effect: text-neutral
- Change: peer protocol, then `ChangeNamespace(ToolErrorMapper.cs, newNamespace: RoslynSentinel.Impl.Core, dryRun: true)`, read `lineChanges`, then
  the real call. Expected below-layer use afterwards: `ValidateAndApplyHelper` (Common, 2 calls). `RefactoringToolHelpers` (Engines.Basic) uses only
  `ToStructuredDetail`, moved in Step 4, and may mention the mapper only in a comment; `DocumentLookup.cs:45` and `ToolCallContext.cs:127` mention it
  only in doc comments. Whether `ChangeNamespace` adds a `using` for a `cref`-only file is not established; note what the dry run does. Either
  way the Step 9 baseline is generated from the real scan, and a `using` in a `cref`-only file counts as a user there (the scanner is syntactic).
- Done when: `Build` 0 errors; `Search(mode: text, query: "namespace RoslynSentinel.Impl.Core;")` finds `ToolErrorMapper.cs`; `Git(diff)` shows
  only `using` and namespace lines changed.
- Lane: `implementer-senior`. Effort: S

### Step 7 - Catalog namespace
- Done: 371aaac3 (10 files)
- Files: `RoslynSentinel.Common/ToolParameterSpec.cs`, `ToolSignatureCatalog.cs`, `ToolSignatureCatalogReflection.cs` plus consumers (about 9
  production files and 2 test files at grounding), rewritten by three tool calls
- Depends on: 2, 6 (sequential: both renames edit the `using` lines of shared consumer files)
- Effect: text-neutral
- Change: peer protocol, then per file `ChangeNamespace(<file>, newNamespace: RoslynSentinel.Impl.Core.Hints, dryRun: true)` and the real call,
  in the order `ToolParameterSpec.cs`, `ToolSignatureCatalog.cs`, `ToolSignatureCatalogReflection.cs`. `ToolCallHint.cs` still lives in
  `RoslynSentinel.Common` and is rewritten to import the catalog namespace.
- Done when: `Build` 0 errors after each call; `Search(mode: text, query: "namespace RoslynSentinel.Impl.Core.Hints;")` lists the 3 files.
- Lane: `implementer-senior`. Effort: S

### Step 8 - `ToolCallHint` namespace
- Done: 2dfec7e9 (114 files, 553 references; 4 existing qualified calls were rewritten too, so "only using and namespace lines" held except those 4)
- Files: `RoslynSentinel.Common/ToolCallHint.cs` plus consumers (115 files, 597 references per probe P1 at 2026-11-29: Common 21, Engines.Advanced
  11, Engines.Basic 28, then Server, Tools.*, tests; later counts differ, the dry run's `affectedFiles` is authoritative), rewritten by one tool call
- Depends on: 7
- Effect: text-neutral
- Change: `Git(status)`, `ListAgents`, `SendMessage` to the peer working on `MemberRefactoringEngine` ("`ToolCallHint` moves to
  `RoslynSentinel.Impl.Core.Hints`; a new file needs `using RoslynSentinel.Impl.Core.Hints;`"), `HOLD` for dirty files in the set; then
  `ChangeNamespace(ToolCallHint.cs, newNamespace: RoslynSentinel.Impl.Core.Hints, dryRun: true)`, compare with probe P1 (115 files, 597
  references; a larger set means a peer added consumers: re-read the list), then the real call, `RELEASE`.
- Done when: `Build` 0 errors; `Git(diff)` shows only `using` and namespace lines changed; `ToolHintRatchetTests` and `ToolCallHintTests` pass
  (dispatcher runs them).
- Lane: `implementer-senior`. Effort: M

### Step 9 - Layering ratchet and baseline
- Done: 2cf3fb2a (baseline 65 paths: Common 22, Engines.Advanced 11, Engines.Basic 31, Engines.Core 1, Git 0)
- Files: `RoslynSentinel.Tests.Basic/LayeringRatchetTests.cs` (new), `docs/known-impl-namespace-users.txt` (new)
- Depends on: 8
- Effect: text-neutral (tests only)
- Change: the five `LayeringRatchetTests` of the test table. Patterns: baseline load from `TestPlacementRatchetTests.cs:342-383`
  (`LoadBaseline`), scanner self-test and private `RepoRoot` (`RepoRootLocator.Find(AppContext.BaseDirectory)`) from
  `StaleReadPolicyRatchetTests`; the project list follows `ErrorPolicyKindRatchetTests.cs:26` (not `StaleReadPolicyRatchetTests.IsProductionProject`,
  which excludes `Common`). Scan the production `.cs` files of `RoslynSentinel.Common`, `RoslynSentinel.Git` and every `RoslynSentinel.Engines.*`
  project (skip `bin`, `obj`, `Worktree`). Scanner rules: flag a using directive (plain, static, alias target) or a qualified name outside a
  namespace declaration whose text starts with `RoslynSentinel.Impl.`; never read `BaseNamespaceDeclaration.Name` or its inner qualified names;
  ignore a using that names the file's own declared namespace (a pilot file declares `Impl.Core.Hints` and imports a sibling in that namespace);
  a file that only declares an `Impl` namespace is not a use. Known limit, stated in the class header: a name qualified from a parent namespace
  (`Impl.Core.X` inside `namespace RoslynSentinel.*`) is invisible (D-Q82: the check is per file, not per use). Constants (item 2), `internal const`
  in `LayeringRatchetTests` and used by scanner and tests: `ImplLayerNamespacePrefix` (`RoslynSentinel.Impl.`), `HintsNamespace`
  (`RoslynSentinel.Impl.Core.Hints`), `LayerNamespace` (`RoslynSentinel.Impl.Core`). Baseline file: one repo-relative path per line plus a header
  comment; create it first with only the header (the test must not depend on a missing-file default), then generate its first content from the failure output of the first test run (about 60 or more paths: grounding counted 20 Common and 40
  engine consumers of `ToolCallHint`, later counts 21 and 43, plus any catalog or mapper user such as `ValidateAndApplyHelper`). Growth rule (D-Q7):
  a new below-layer user of `Impl.*` fails `ImplNamespaceUsers_BelowTheImplLayer_AreInTheBaseline` until its path is added to the baseline file,
  and the assert message names the baseline path and the alternative (move the code to the `Impl` layer); a stale entry fails the only-shrinks test. The class header states why there is no update env var and no `WriteBaseline` (a new env var needs a declaration; the baseline is
  edited by hand, and a stale entry fails the test, unlike `TestPlacementRatchetTests` which only warns).
  `ImplNamespaces_AreNeverAGlobalUsing` reads every `*.csproj` plus `Directory.Build.props` and `Directory.Build.targets` at the repo root.
- Done when: `Build` 0 errors; `RunTest(filter: LayeringRatchetTests)` 5 passed. After the commit the dispatcher runs `ListAgents` and sends one
  `SendMessage` to each peer editing `Common` or `Engines.*`: "a new file that uses `RoslynSentinel.Impl.*` fails `LayeringRatchetTests` until its
  path is added to `docs/known-impl-namespace-users.txt`; remove the entry for a file you delete or whose `Impl` use you remove (a stale entry
  fails too) (D-Q7)".
- Lane: `test-writer` (runs its own filtered `RunTest`, which also produces the failure output the first baseline is copied from). Effort: M

### Step 10 - Docs: planned-layer note, roadmap and proposal corrections
- Done: 32eb5f41
- Files: `docs/current/references/reference_architecture_map.md`, `docs/current/plans/plan_roadmap_layering_and_project_splits.md`,
  `docs/current/proposals/proposal_engines_report_facts_tool_layer_writes_text.md`
- Depends on: 9 (it counts and cites the baseline file)
- Effect: text-neutral
- Change: (a) architecture map (hand-written, not generated; `ArchitectureDocFreshnessTests` checks only `docs/generated/`), below the layers
  header (`:14`): one note, starting with the exact words "Planned layer: `Impl`", stating `Impl` is a namespace-only layer until Phase 4.1 creates `RoslynSentinel.Impl.Core`, that
  `RoslynSentinel.Impl.*` namespaces now exist in `Common`, and that `docs/known-impl-namespace-users.txt` lists below-layer users.
  (b) roadmap: Phase 4.0 row gets the commit hashes and a `Done:` line, the Status line says 4.0 done, and the Appendix B text "25 Common and 27
  engine files" (`:365`) is replaced by the per-project counts of the baseline file written in Step 9 (count its lines by project prefix; not
  hard-coded from this plan). (c) proposal D-Q38 (`:388`): "moves to `Impl.Core` before the first exception-channel area (4.2)" becomes "moves in
  4.1b (D-Q67)".
- Done when: `Grep` over the three files finds "Planned layer: `Impl`" once (in the map) and finds neither "25 Common and 27 engine files" nor "before the first
  exception-channel area (4.2)".
- Lane: main session directly (3 non-C# files). Effort: S

### Step 11 - Verify and compare
- Done: `Build` 0 errors, 15 warnings (baseline 15). Full `RunTest` at 32eb5f41 with `Tests.Git` included: 13,389 tests, 5 failed; all 5 passed on a rerun alone (a name-keyed-pick ratchet, two tool-catalog tests and the tools architecture doc freshness test saw a peer session's in-flight `RetargetForwarderCallers` work, and one new `ChildProcessCapture` drain-grace timing test ran under contention). Totals are not comparable with the Step 1 note (peers added and removed tests meanwhile); this plan's 7 new tests are in `RoslynSentinel.Tests.Basic`.
- Files: none
- Depends on: 5, 9, 10
- Effect: text-neutral
- Change: `Build` (0 errors, warnings compared with `docs/known-build-warnings.Solution.txt`), one full `RunTest`, compare with the Step 1 note.
- Done when: 0 failures (or exactly the pre-existing set from Step 1); total tests equal the Step 1 total plus 7; warning count not above the baseline;
  `Git(status)` shows no stray files.
- Lane: main session. Effort: S

Slice map: 1; then 2 || 3; then 4; 5; 6; 7; 8; 9; 10; 11 in strict order. The only pair is 2+3 (disjoint files, no test runs). Steps 6, 7, 8
are sequential because their consumer files overlap; 5 and 9 run their own tests, so nothing runs beside them.

## Out of scope

Project moves, `Impl.Core` / `Impl.Basic` creation and the CLAUDE.md layering edit (Phase 4.1), the other `Common` families (Phase 4.0b), the
exception-channel render step and the mapper's project move (Phase 4.1b), area-exception namespaces (D-Q3), any hint wording or fact type,
a compiler analyzer (D-Q4 option C).

## Risks and open decisions

None open. Risks:
- A peer commits new `ToolCallHint` consumers between the dry run and the real call: re-read the dry-run list in Step 8 (stated there).
- A new file created by a peer after Step 8 fails with CS0103 until it adds the `using`: covered by the heads-up message; the `Build` gate catches it.
  After Step 9 it also fails `LayeringRatchetTests` until its path is added to the baseline (D-Q7): covered by the Step 9 message.
- Steps 6-8 hold up other sessions' writes to up to 115 files for the call's duration (about 10 s per dry run in probe P1): `HOLD` first.
- A type or namespace named `Core` or `Impl` in the `RoslynSentinel` namespace would capture the new names; grounding found none (only private
  methods named `Impl` in Tests.Git). `ChangeNamespace` reports a clash as a fact and the gate is the backstop.
- Step 1's full run takes about 25 minutes (1,478 s at a6d07ed1); the nightly of 2026-11-28 reported one failing test.

### Grounding (2026-11-29, HEAD 56ffd48f plus live commits)

- Verified: mapper callers (`ToStructuredDetail` 7 sites; `ToErrorMessage` only `AsyncifyTools.cs:3964`; 146 non-test `ToResultError` sites; 23
  `ToolException` subclasses). `ToolErrorMapper` is `ToolException.cs:323-394` (438 lines, 20 types); members `ToResultError`,
  `ToStructuredDetail`, `ToErrorMessage`, private `ToCodeAndMessage` (used by `ToResultError` and `ToErrorMessage`; read in source 2026-11-29).
- Definitions: `ToolCallHint.cs` 319 lines; `ToolSignatureCatalog.cs` 232 lines holds `ToolParameterSpec` record + `ToolSignatureCatalog` class
  (multi-concept, split first, D-Q82); `ToolSignatureCatalogReflection.cs` 98 lines. All `RoslynSentinel.Common`, project Common. "The signature
  catalog" is not defined in any doc; read here as these three types. No `RoslynSentinel.Impl` namespace exists.
- 22 csproj carry a global `<Using Include="RoslynSentinel.Common" />`: consumers need an explicit `using` for the new namespace (no global
  `<Using>`, D-Q82).
- Consumers: `ToolCallHint` 543 refs / 114 files (Common 20 files, Engines.* 40, Tools.* 26, Server 4, tests 26); catalog types about 9 files;
  mapper 175 refs / 34 files.
- No type names in strings or reflection. Name/path keyed: `ToolHintRatchetTests.cs:28` `SkippedFileNames`, `:206`; `FirstMatchRatchetTests.cs:151`
  (key `ToolCallHint.cs::FindSpec`); both keyed by file name, unchanged by this plan.
- No namespace/layering test exists; `.editorconfig:83` match-folder is not enforced.
- Overlap at grounding: live split-MemberRefactoringEngine run; its Steps 16, 18, 19 wait on a tool (checked 2026-11-29); no dirty C# at that
  check.
- Stale (corrected in Step 10): roadmap Appendix B "25 Common / 27 engine files" (grounding 20 / 40, a later count 21 / 43; Step 10 takes the figures from the Step 9 baseline); D-Q38 text "moves ... before 4.2".

### Probe P1 (2026-11-29, done)

`ChangeNamespace(ToolCallHint.cs, newNamespace: RoslynSentinel.Impl.Core.Hints, dryRun: true)`: validated, introduces no new compiler errors;
115 files rewritten, 597 references; each consumer gets one added `using` line (no name qualification despite the global `Common` using). Settles
the global-using hypothesis. Not probed: catalog files, mapper (their steps start with a dry run).

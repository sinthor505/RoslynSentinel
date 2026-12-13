# INBOX - untriaged issues

Rules: (1) append one line the moment an issue is noticed, before continuing:
`- YYYY-MM-DD HH:mm <symptom> - <evidence: file:line, quoted error, run/turn id> - <code TODO location, or "no code spot">`;
(2) append only - never edit or reorder another line, so concurrent sessions do not collide; (3) an issue with
a code location also gets its inline `// TODO:` (CLAUDE.md, Deferred issues) - the code stays the source of truth,
this line is the pointer; (4) do not judge size or cause when adding - triage does that; (5) `todo-review` and
`todo-punchlist` triage every line: move it to [TODO.md](./TODO.md) (with a doc if it needs design), fix it, or
close it with a reason in [CLOSED.md](./CLOSED.md), then delete the line here. Code TODO markers are listed in
[todo_markers.md](../generated/todo_markers.md) (regenerate with `pwsh -NoProfile -File scripts/Get-TodoMarkers.ps1`).

## Untriaged
- 2026-12-12 22:19 MoveType(ownFile) reformats an unrelated property and adds blank lines in the source file (moving ModifierEdit, AttributeEdit or BaseTypeEdit out of BatchTypes.cs also rewrites SnippetEdit.NewContent) - 2026-12-12 dry runs for plan_common_hub_family_namespace_sweep - no code spot
- 2026-12-12 22:50 MoveMember rewrites a fully qualified call site (Ns.Source.Member) to the bare target type name with no using, so the move is refused (CS0103) and callSiteFixups does not apply to it; adding the using first works - probe for plan_isolate_build_test_area_into_own_project (RoslynSentinel.Tests/TestSolutionFixture.cs, BuildIsolation.RemoveInheritedMsBuildPins) - no code spot (design session, no C# edits)
- 2026-12-12 23:08 TypeConsumers stays slow on a 40-thread box after the parallel scan (77622e45): 22-23 s warm vs 24.5 s before, about 6-7 cores busy; workstation GC is a hypothesis (no System.GC.Server in the server runtimeconfig) - RoslynSentinel.Engines.Basic/TypeConsumersEngine.cs - no code TODO yet (peer file hold in progress)
- 2026-12-12 23:30 Git(stage, lineRange) on a replace hunk stages all of its removed lines but only the selected added lines, so staging one new line next to another session's edited lines would delete their lines in the commit - docs/current/TODO.md, caught by Git(diff, ref: staged) - no code spot
- 2026-12-13 01:10 MoveType(outerScope) answers NotFound for a nested enum that GetFileOutline lists, and says the file does not declare it - MoveType dry run of ScanTools.DetectorId (RoslynSentinel.Tools.Advanced/ScanTools.cs:941), "Type 'DetectorId' not found" - no code spot
- 2026-12-13 02:20 TOOL-GAP: MoveFile(namespaceHandling: update) leaves namespace-qualified type names in string literals stale, so each slice of the hub sweep hand-fixed them - RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs; option to rewrite or report them - no code spot
- 2026-12-13 02:36 MoveType(ownFile) creates the new file without the usings the type needs (JsonIgnore, AnalyzerRuleStatus on a positional record), so it refuses its own output; hand move used - plan_extract_advanced_services Step 2 - no code spot
- 2026-12-13 02:52 ExtractClassWithForwarders copies a private nested type (AsyncifyRunState) into the new class and leaves a dead copy in the source with no DuplicatedCompanion warning (28 CS0649) - plan_extract_advanced_services Step 3 - no code spot
- 2026-12-13 04:03 Member(replace) of a one-line type declaration offers no ReplaceRange call (the two anchors would collide); a ReplaceSnippet call could be offered - RoslynSentinel.Engines.Basic/MemberEditEngine.cs TypeReplaceRefusalMessage - TODO marker in place (punchlist #7)
- 2026-12-13 04:18 The multi-variable field split call does not carry comments or directives that sit between the variables - RoslynSentinel.Engines.Core/Resolution/MultiVariableFieldGuard.cs:73 - TODO marker in place (punchlist #6)
- 2026-12-13 04:49 replaceInvocation grouped refusal counts only declared-type result uses and discards as compatible (arguments, var, member access, await, lambdas do not), and a target constraint naming a type parameter counts as unmet - RoslynSentinel.Engines.Basic/InvocationReplacer.cs DescribeResultUse, SatisfiesConstraintType - TODO markers in place
- 2026-12-13 05:35 TOOL-GAP: UnwrapResultEnvelope refuses a method returning SentinelCallToolResult<T>.Fail(...) (or .Ok) as ReturnShapeNotSupported and reports the method's line, not the refusing statement - plan_move_advanced_services_into_services_advanced Step 4 (ScanService) - no code spot
- 2026-12-13 13:40 FactRendererCoverageTests does not list RoslynSentinel.Services.Advanced: the project has no source yet, so the compiler drops the reference the walk follows; add it after plan_move_advanced_services Step 6 - RunTest "Missing items: RoslynSentinel.Services.Advanced" - RoslynSentinel.Tests.Server/FactRendererCoverageTests.cs (EveryFactType_HasExactlyOneRenderer)

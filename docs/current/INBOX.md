# INBOX - untriaged issues

Rules: (1) append one line the moment an issue is noticed, before continuing:
`- YYYY-MM-DD HH:mm <symptom> - <evidence: file:line, quoted error, run/turn id> - <code TODO location, or "no code spot">`;
(2) append only - never edit or reorder another line, so concurrent sessions do not collide; (3) an issue with
a code location also gets its inline `// TODO` (CLAUDE.md, Deferred issues) - the code stays the source of truth,
this line is the pointer; (4) do not judge size or cause when adding - triage does that; (5) `todo-review` and
`todo-punchlist` triage every line: move it to [TODO.md](./TODO.md) (with a doc if it needs design), fix it, or
close it with a reason in [CLOSED.md](./CLOSED.md), then delete the line here. Code TODO markers are listed in
[todo_markers.md](../generated/todo_markers.md) (regenerate with `pwsh -NoProfile -File scripts/Get-TodoMarkers.ps1`).

## Untriaged
- 2026-11-30 00:23 TypeConsumers has no downward-move analysis (a type moving to a project the declaring project references needs the type's outbound project dependencies plus the mirror of in-project propagation) - plans/plan_type_consumers_tool.md decision D7/D10, no known caller - no code spot
- 2026-11-30 01:00 Offload re-scan (Find-OffloadedResults.ps1 -Since '2026-11-26 17:22', 278 runs) found 1 error-only failure cut at or under 40,960 chars: ReplaceRange 16,438 chars (kind fit, errorOnly) at run 20261127-010531-733 turn 3; non-detached offloads at or under 19,200: 0 - scratch offload-scans\20261130-005315\summary.txt - no code spot
- 2026-11-30 00:56 CLAUDE.md says sibling projects cannot see each other, but the graph is one-way (Engines.Advanced, Tools.Advanced and Tools.Experimental reference Engines.Basic; Basic cannot see Advanced) - docs/generated/architecture_projects.md rows, plans/plan_type_consumers_tool.md Q16 - no code spot
- 2026-11-30 03:05 ChangeNamespaceEngine derives a file's declared namespace privately (DeclaredNamespacesAsync), so MoveFile update duplicates ~5 lines; expose a planner entry taking only destination paths - RoslynSentinel.Tools.Basic/WholeFileWriteService.cs:672 ComposeNamespaceUpdateAsync
- 2026-11-30 03:05 BatteryToolFactory shim is now deletable (MoveFile namespaceHandling update exists) but removal is a ~118-site inline into TestTools calls - RoslynSentinel.Tests.Tools.Basic/BatteryToolFactory.cs:11
- 2026-11-30 11:00 ModelAgentRunner has no stop-reason mapping for ResponseIncompleteException (status=incomplete now surfaces as a generic exception, was InvalidOperationException) - RoslynSentinel.AgentLoop/ModelAgentRunner.cs:~442-477 maps StreamRunaway/SamplerMismatch/ContextSizeExceeded only - no code spot
- 2026-11-30 11:20 ScenarioReport.Parse counts any prose line containing a colon as a Report line, so the DONE/Report-only grading (#26) can still be satisfied from prose - RoslynSentinel.Tests.Harness/ScenarioReport.cs ReportPairs - no code spot
- 2026-11-30 12:00 Item #35: SourceLine==SpanText dedupe saves 0 of 29 on the real shape; the repeated absolute paths are in CompilerErrorLookupHelper.DescribeAsync (text) and DiagnosticInfo.FilePath values, not the analyzer text; error-only rejections already use the Whole budget (40960) - RoslynSentinel.Engines.Basic/CompilerErrorLookupHelper.cs:200, EditImpactGate.cs:44 - no code spot
- 2026-11-30 14:50 Item #35 compile-gate rejection still over the inline budget: the 29-diagnostic fixture is ~21,000 chars before and ~16,300 after the relative-path changes (budget 15,360); the rest is message+sourceLine+spanText repeated in text and structuredDetail (~5,500) plus startColumn/endLine/endColumn per diagnostic (~340 chars each) - RoslynSentinel.Tests/CompileGateRejectionSizeTests.cs Rejection_TwentyNineDiagnostics_FitsStockInlineBudget ([Explicit]) - code TODO in that test
- 2026-11-30 13:30 Rename lift: the lift's rewritten call-site rows are still prose in ReplaceSnippet Note; type them like RenameSymbol.callSites - RoslynSentinel.Tools.Basic/WorkspaceFileEditService.cs TryLiftRenameAsync (// TODO at DescribeRewrittenLines)
- 2026-11-30 13:31 RenameSymbol SuccessData is an anonymous object; give it a named result type (dto-conventions 1a) - RoslynSentinel.Tools.Basic/RefactoringSignatureService.cs (// TODO at the SuccessData = new line)
- 2026-11-30 15:40 IsGeneratedPath suffix rules duplicated in TypeConsumersEngine, TestCategoryTaggingEngine and NamedArgumentsEngine (three private copies) - RoslynSentinel.Engines.Basic/TestCategoryTaggingEngine.cs:820, RoslynSentinel.Engines.Basic/NamedArgumentsEngine.cs:231 - RoslynSentinel.Engines.Basic/TypeConsumersEngine.cs:273 (// TODO consolidate with TestCategoryTaggingEngine.IsGeneratedPath)

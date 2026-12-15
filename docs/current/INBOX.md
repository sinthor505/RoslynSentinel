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
- 2026-12-14 18:00 shell delete rule misses piped input (gci | Remove-Item, xargs rm), find -delete, [IO.File]::Delete and Bash `then rm`; edge cases, fix when one bites - .claude/hooks/enforce-dogfood.ps1 Find-TrackedDelete - code TODO there
- 2026-12-14 19:00 MoveFile namespaceHandling update adds a redundant `using <new namespace>;` to files already declared in that namespace - change 3f92785f: 13 Engines.Basic files - code TODO at RoslynSentinel.Engines.Basic/ChangeNamespaceEngine.cs PlanMovesAsync
- 2026-12-14 20:00 whole-type Member(replace) lists a method as removed when only a reference-type nullable annotation other than string?/object? changed on a parameter (syntactic compare) - TODO 92 implementation - code TODO at RoslynSentinel.Engines.Basic/TypeReplaceMemberDiff.cs ParameterType
- 2026-12-14 21:00 ConvertAnonymousToNamed refuses a file with several anonymous objects and has no selector; its description still says "first" (changing it needs the tool-surface goldens) - unit AdvancedStructuralEngine - code TODOs at AdvancedStructuralEngine.cs ConvertAnonymousToNamedAsync and AdvancedRefactoringTools.cs ConvertAnonymousToNamedTool
- 2026-12-14 20:30 Member(remove, memberNames) refuses a set holding an overloaded name, a type, an enum member or a local function - TODO 34 implementation - code TODOs at RoslynSentinel.Engines.Basic/MemberEditEngine.cs RemoveMemberSetAsync
- 2026-12-14 20:30 Member(remove) offers no using static replaceInvocation route when the method's doc comment id is declared in several projects - TODO 136 implementation - code TODO at RoslynSentinel.Engines.Basic/SharedMethodRemovalFinder.cs RedirectsEveryUseAsync
- 2026-12-14 18:11 MoveMember refuses a pull-up into a partial base split across files without targetFilePath instead of picking the part - item 75 fix - code TODO at RoslynSentinel.Engines.Basic/MemberMoveEngine.cs MoveMembersToBaseTypeAsync
- 2026-12-14 21:00 ChangeSignature refuses when a removed parameter is passed to a linked or retargeted copy from another project (counts as a body use; safe side) - item 77 - code TODO at RoslynSentinel.Engines.Basic/ChangeSignatureHierarchy.cs IsInDroppedArgument
- 2026-12-14 21:30 adding edits through the Advanced wrappers (ConvertAnonymousToNamed, IntroduceParameterObject, IntroduceSymbol, SyncInterface, GenerateMapping) record no Added EditEffect - item 94 (moves and removals done) - code TODO at RoslynSentinel.Services.Advanced/Refactoring/AdvancedRefactoringService.cs ValidateAndApplyAsync
- 2026-12-14 22:00 a new .cs file in a multi-targeted project reaches only the first target in validation and the fold; the response now names the unchecked targets (no test, not reproduced) - item 91 - code TODOs at RoslynSentinel.Common/EditApplication/ValidationEngine.cs ValidateChangesAgainstBaselineAsync and RoslynSentinel.Engines.Workspace/PersistentWorkspaceManager.cs ApplyInMemoryDocumentUpdatesAsync
- 2026-12-14 22:30 view results (Member, UsingDirective, SummaryComment, MethodSignature, ConstructorParameter) carry no FileResolved finding for a bare file name; needs an other-data list on the view DTOs (wire shape) - item 91 W20 - code TODO at RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs WithFileFinding
- 2026-12-14 23:00 SIGNAL-GAP ResultError has no typed field for a ready retry call, so 'no split call offered' is only visible in Message - RoslynSentinel.Common/SentinelCallToolResult.cs ResultError (suggest a typed ReadyCalls list); test pinned with [Category(MessageTextSubject)] meanwhile - no code TODO
- 2026-12-14 23:30 GenerateDecoratorClass refuses events, inherited interface members, ref/out/in/params, indexers and generic interfaces/constraints instead of generating them - TODO 81 - code TODO at RoslynSentinel.Engines.Advanced/CodeGenerationEngine.cs GenerateDecoratorClassAsync
- 2026-12-14 23:30 UpdateXmlDocsFromSignature refuses to add param tags to a /** */ doc comment - TODO 81 - code TODO at RoslynSentinel.Engines.Basic/BasicRefactoringEngine.cs UpdateXmlDocsFromSignatureAsync
- 2026-12-14 23:45 SIGNAL-GAP "a primary constructor cannot be selected by signature or symbolKind" is message text only; suggest a typed field on the not-found detail - TODO 84 (finding_inbox_triage W12) - code TODO at RoslynSentinel.Engines.Basic/UsageTargetResolver.cs ApplySelectors
- 2026-12-14 23:55 SIGNAL-GAP the tool-name prefix of a tool error ("Search failed:") is message text only, so no test pins it - TODO 85; suggest a typed tool label on the error if it ever matters - RoslynSentinel.Tools.Core/ToolCall.cs:86 - no code TODO

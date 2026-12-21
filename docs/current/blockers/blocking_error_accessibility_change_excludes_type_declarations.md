# `Declaration(operation: accessibility)` cannot target a type declaration

**Status:** OPEN 2026-12-21. Root cause traced to source (a candidate filter drops every type kind); not fixed, no regression test yet. The run is not blocked (workaround below).

## What was being attempted
An implementer subagent tried to make three test-support types `public` with `Declaration`. Server build
sha 764b63a1, repo HEAD ae53004c1, seen 2026-12-21. The files may since have moved from
`RoslynSentinel.Tests.Tools.Basic` to `RoslynSentinel.Tests` (another agent's work).

1. `Declaration(operation: accessibility, targetName: "ContosoOrdersInMemory", filePath:
   "RoslynSentinel.Tests.Tools.Basic/ContosoOrdersInMemory.cs", contextSnippet: "internal sealed class
   ContosoOrdersInMemory : IDisposable", accessibility: public)`. Retried with the `lineBefore`/`lineAfter`
   that the error offered: same error. The type is at line 13, its private constructor at line 24.
2. The same for `SeededContosoOrders` (type at line 10, constructor at line 16).
3. `Declaration(operation: accessibility, targetName: "DeclarationNotFoundAssert", filePath:
   "RoslynSentinel.Tests.Tools.Basic/DeclarationNotFoundAssert.cs", accessibility: public)`, no
   `contextSnippet`. `Search(mode: symbol)` finds it at line 11 as
   `internal static class DeclarationNotFoundAssert`.

Workaround used: `ReplaceSnippet` on the declaration line.

## The exact symptom
Excerpts as relayed by the implementer (`...` marks text it left out).

Calls 1 and 2 (call 1 shown):
```
Ambiguous ... contextSnippet matches 1 place(s) in the file, but none is inside the 1 candidate declaration(s) (line 24) ... Candidate 1 of 1 (line 13): lineBefore="/// </summary>" lineAfter="{"
```

Call 3:
```
errorCode NotFound: Declaration 'DeclarationNotFoundAssert' was not found in 'RoslynSentinel.Tests.Tools.Basic\DeclarationNotFoundAssert.cs'. ... Did you mean 'DeclarationNotFoundAssert'?
```

## Source trace
- `RoslynSentinel.Services.Basic/Refactoring/DeclarationService.cs:77` - `operation: accessibility`
  delegates to `RefactoringSignatureService.ChangeAccessibility`, which calls
  `SignatureEditEngine.ChangeAccessibilityAsync`.
- `RoslynSentinel.Engines.Basic/SignatureEdit/SignatureEditEngine.cs:825` - **root cause.** The result of
  `SyntaxTargetResolver.ResolveCandidates` is filtered with
  `c.Kind is not (Class or Interface or Struct or Record or Enum or EnumMember)`. `ResolveCandidates` does
  collect the types (`RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs:662` onwards); this
  filter removes them before selection.
- Calls 1 and 2: the only survivor is the same-named constructor (collected at
  `SyntaxTargetResolver.cs:646`). The snippet matches the type's line, which is outside the constructor,
  so `survivors.Count == 0` (`SyntaxTargetResolver.cs:874`) throws the "none is inside" ambiguity.
- Call 3: there is no constructor, so the candidate list is empty, resolution returns null, and
  `SignatureEditEngine.cs:831` throws `MemberRefactoringNotFound.Target`.
- The self-referencing "Did you mean": the suggestion pool is `MemberNames(root)`
  (`RoslynSentinel.Engines.Core/NotFound/MemberRefactoringNotFound.cs:49`), documented and built to
  include type names, so it offers the type that the lookup just excluded.

## What is and is not confirmed
Confirmed by reading the working-tree source:
- The filter above leaves only non-type candidates, so no type can be targeted through this path.
- `ChangeAccessibility` shares the path, and its description says "Sets the accessibility of a type or
  member" (`RoslynSentinel.Tools.Basic/RefactoringSignatureTools.cs:78`).
- The `Declaration` description says it changes "a declaration's ... accessibility"
  (`RoslynSentinel.Tools.Basic/DeclarationTools.cs`), with no exclusion of types.

Not confirmed:
- No repro was run while writing this doc; the calls and errors are the implementer's. The server reported
  `isServerBinaryStale: true`, so the running binary may differ from the source read here.
- Suspected from the code: the `(line 13)` "Candidate 1 of 1" row is the place the snippet matched, not a
  declaration candidate, so its `lineBefore`/`lineAfter` cannot change the outcome. The formatter itself
  (`SnippetErrorFormatter`) was not read.
- Suspected: a type with no same-named constructor plus a `contextSnippet` gives the same NotFound as call 3.
- Not checked: why the filter was written, whether delegate declarations are affected
  (`ResolveCandidates` has no `DelegateDeclarationSyntax` case in its switch), and whether the other
  `Declaration` operations on a type behave correctly.

## Why this matters
- A basic tool cannot do an operation its description promises; the caller must fall back to a text edit.
- Neither refusal names the cause ("types are not supported here") or a working retry. The ambiguity
  offers disambiguators that lead to the same error, and the NotFound suggests the exact name that was
  passed. A weaker caller would likely loop on either.

## Suggested direction (not implemented)
- Let `ChangeAccessibilityAsync` accept type candidates, preferring by snippet position when a type and its
  constructor share a name. With no snippet, both should be listed as candidates with a verified retry for
  each. `SyntaxTargetResolver.PreferKind` / `PreferConstructorOverType` (`SyntaxTargetResolver.cs:55-89`)
  may already cover part of this; a `preferredTarget` selector is the documented option
  (`docs/current/references/reference_selector_gap_options.md`) if a name alone cannot pick the type.
- Changing only the filter is probably not enough: `target.Modifiers` / `WithModifiers` work on
  `MemberDeclarationSyntax`, but the valid levels differ for top-level types, and static or partial types
  need checking.
- Regression tests: a type with a same-named constructor (with and without `contextSnippet`), and a static
  class with no constructor.
- Open question: `RoslynSentinel.Engines.Core/EditValidation/MemberEditEffectFacts.cs:69` and
  `RoslynSentinel.Engines.Core/Support/StaticConversionEngine.cs:56` also filter candidates by kind; check
  whether either depends on the accessibility path excluding types (not read here).

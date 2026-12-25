---
name: nunit5-test-conventions
description: "Solution uses NUnit 5.0 (not 4.6) - async assertions must be awaited, removed delegate types, what to assert, which layer a test belongs to, how to write new tests correctly first time"
metadata:
  node_type: memory
  type: reference
  originSessionId: 5c6305b5-d257-4cd4-8144-5fecc14519c1
  modified: 2026-10-08T22:57:41.276Z
---

All test projects moved NUnit 4.6.1 -> 5.0.0 in commit c0d1837 (44 files; ~150 call sites were
changed to `await`). Sources: docs.nunit.org V5BreakingChanges / V5NewFeatures.

## Rules for new tests

- `Assert.ThrowsAsync`, `Assert.CatchAsync`, `Assert.DoesNotThrowAsync` now return `Task` and **must
  be awaited**; the test must be `public async Task`. Un-awaited, they compile (maybe with an analyzer
  warning) but assert nothing - the test silently passes.

  ```csharp
  var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await Sut.RunAsync());
  await Assert.DoesNotThrowAsync(async () => result = await engine.AnalyzeAsync(path));
  ```
- Sync `Assert.Throws<T>(() => ...)` / `Assert.DoesNotThrow` are unchanged (still sync, not awaited).
- `Assert.That(x, constraint)` is unchanged. Prefer it for value checks.
- `TestDelegate`, `AsyncTestDelegate`, `ActualValueDelegate<T>` are removed: use `Action`, `Func<Task>`,
  `Func<T>`.
- `Is.SameAs` is reference types only (`where T : class?`); use `Is.EqualTo` for value types.
- `Has.Attribute<T>()` requires `T : Attribute`.
- `StringAssert`, `CollectionAssert`, `FileAssert`, `DirectoryAssert` live in `NUnit.Framework` again;
  do not add `using NUnit.Framework.Legacy;` (the repo has no remaining uses of it or `ClassicAssert`).
- Targets are `net462`, `net8.0`, `net10.0` (no net6.0). Repo tests are `net10.0`.

## What to assert

Applies to every agent that adds or changes a test. Goal: no test depends on message wording unless the wording is
the behaviour under test. A failure that can only be recognised by its prose is a product defect (callers cannot
recognise it either), so report it instead of pinning the text.

Assert, in this order:

1. **Outcome.** A failure: `ErrorAssert.Is(error, ToolErrorCode.X)` (`RoslynSentinel.Tests/Support/ErrorAssert.cs`),
   with the constant and without the message fragment argument. A success: the status or outcome value. `IsError` or
   "an exception was thrown" alone is not enough for a failure; it passes when the call fails for the wrong reason.
2. **Typed fields** that identify the cause or target: candidates, paths, line numbers, counts, `StructuredDetail`.
3. **Effects.** The exact resulting source, or the files unchanged after a refusal.

Message text is `Message`, `StatusMessage`, `Hint`, `Detail`, `Reason` and similar prose, in any form: `Does.Contain`,
`Is.EqualTo`, a short fragment, or the `ErrorAssert.Is` fragment argument. Generated or edited C# and file content are
not message text; exact checks on them are wanted.

**Wording under test** (a message builder, a required next-call hint): assert the text and mark the test or fixture
`[Category("MessageTextSubject")]`. Never use the category to get past `MessageTextRatchetTests`.
A golden file of a complete response may contain message text: a rewording regenerates it and shows as a reviewed diff.

**No suitable signal (`SIGNAL-GAP`).** When no code or field separates this failure from another one:

- First read the members of the result type, inherited and computed ones included; the signal is often there and unused.
  Example: a write refusal (`WriteRejectedException`) has `ErrorCode` and `Failure.FailedFiles`, so matching "stale" in `Summary` is not needed.
- Write the structured asserts that are possible, put `// SIGNAL-GAP: <missing code or field>` in the test (a plain
  comment, not a `TODO`), and report `SIGNAL-GAP:` with the production `file:line`, the causes that look alike, and the
  suggested signal. Suggest a typed field when the difference is data (a name, a path, a count); a new code only when a
  caller would react differently.
- A typed field is added only when a production consumer reads the fact. A test that wants one is not a reason: the
  text check stays, with its `// SIGNAL-GAP:` comment.
- If the test could then pass for the wrong reason, do not add it; report the gap and the missing test.
- The dispatcher handles the report: `dispatch-implementer` skill, "Replies and what to do with them".

**Existing text checks.** Copy a neighbouring test's naming and setup, not its text checks. When a change breaks a text
check, replace it with an equally specific code or field check, not with the new wording. That is not weakening the
test. With no equally specific signal, keep the text check (updated to the new wording) and report the `SIGNAL-GAP:`;
never drop it without a replacement. Leave text checks the task does not touch.

## Which layer a test belongs to

Applies to every agent that adds, moves or changes a test, and to reviewers. Test a behaviour at the layer that owns
it; each higher layer tests only what it adds. Edge cases at the tool surface multiply tool tests and widen the blast
radius of every surface change.

| Layer | Owns | Test project | The test calls |
| --- | --- | --- | --- |
| Engine | resolution rules, edge cases, exhaustive matrices, typed exceptions and their candidate rows | `Tests.Engines.Core` / `.Basic` / `.Advanced` (the engine's own project) | the engine |
| Service | composition across engines, notes and `otherData`, payload DTOs, error mapping | `Tests.Services.Basic` / `.Advanced` | the service, not the tool method |
| Tool | parameter binding and defaults, schema and descriptions, envelope, rendered retry calls | `Tests.Tools.*` | the tool method |
| Server / harness | call pipeline, marshaller, toolset filtering | `Tests.Server`, `Tests.Harness` | the pipeline |

A test file that names a `Services.*` class and no tool class belongs in `Tests.Services.Basic` or `.Advanced`;
`ServiceTestPlacementRatchetTests` enforces it (exceptions with a reason: `docs/known-service-tests-outside-services.txt`).
`Tests.Git`, `Tests.Git.ProcessState` and `Tests.Tools.Basic.BuildRunTest` are exempt. `CodeTransform` tool tests are in
`Tests.Tools.Experimental`.

- **New test:** each case goes at the lowest layer where it is observable. A higher layer gets at most one smoke test
  per behaviour, proving it is wired through, not repeating its cases.
- **A change broke a test:** if a tool or service test fails because an engine rule changed, move the assertion down
  to an engine test instead of patching the tool test; delete the tool test or cut it to the smoke path, and name the
  move in your report.
- **"Project X cannot see type Y":** move only the tests that assert Y, never the whole group.
- **Reviewing:** a tool- or service-level test that varies edge-case inputs is a finding.

## Process-wide writes

Test assemblies with `[assembly: Parallelizable]` run fixtures side by side, so prefer passing a setting in (DI or a
parameter) over writing a static or an environment variable. A fixture that must write one carries
`[NonParallelizable]` with a `// writes <member>` comment: on the class (or an outer or base class), or on the method
only when the write sits inside that test method. `ProcessStateWriteRatchetTests` (Tests.Ratchets) fails on an
unguarded write; its file defines the tracked APIs and the allowlist. A new process-wide setting that tests write is
added to its lists. It does not see writes through shared helpers or by production code during a test.

## Useful new features (optional)

- `[DependsOnTest(nameof(Other))]` / `[DependsOnFixture]`: ordering plus skip-if-dependency-failed.
- `Throws.ArgumentNullException.ParamName.EqualTo("x")`.
- `TestCaseData.Create(1, 2).Returns(3)` is compile-time typed.
- `[MaxTime(2000, WarningTime = 1000)]`, `[Repeat(20, RequiredPassPercentage = 90)]`.

## Gotcha when reviewing agent-written tests

Haiku-tier agents trained on NUnit 4 will write `Assert.ThrowsAsync(...)` without `await`. After any
agent adds tests, check with `Search(mode: text, query: "(?<!await )Assert\\.(ThrowsAsync|CatchAsync|DoesNotThrowAsync)")`
- zero matches is the healthy state as of 2026-10-08. Hand this rule to `test-writer` / `implementer`
briefs for test work.

Agents also tend to put tests at the tool surface, or move a whole group there, when the engine or service owns the
behaviour. Check each new or moved tool-level test against "Which layer a test belongs to".

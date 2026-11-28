# Plan: Cut Tests.Git's per-test git process spawns (shared empty-repo template in InitRepo, per-fixture template repos for the two heaviest serial classes)

**Status:** IMPLEMENTED 2026-11-28 (`1e03fc48`, `acb28c10`, `acb9abd8`, `7f5acbc4`). Tests.Git wall 799.5 s -> 691.0 s (13.6 % faster, the 10-25 % outcome class): kept; the parked `plan_full_suite_nightly_and_tail_shard.md` stays parked; rolling `CopyRepo` into more fixtures is a TODO.md line. Outcome and caveats are under Measurements.

## Problem

The parked plan (`plan_full_suite_nightly_and_tail_shard.md`, Decision log) attacked serialization: a second `dotnet test` process, an NUnit worker cap and a parallel default. Its own measurements say the wall is mostly per-test cost:

- VS Instrumentation, `GitRelativeWorktreeTests` (owner, 2026-11-27): 5.72 s instrumented, 22 `GitTestRepo.RunGitRaw` calls take 1.81 s (about 82 ms each); the rest is `TextReader.ReadToEnd` (3.36 s) and `Process.WaitForExit` (1.70 s) blocked on child `git` processes.
- Resource probe (sequential full run `45fe5686-20261127-175551-16780`): Tests.Git 57 % of its 762 s wall at machine CPU under 15 %, which on 20 logical CPUs is serial work, not saturation. The same `RepoLocalSetting_*` tests took 9-10 s alone and 29-31 s at 98 % CPU in the parallel phase, so parallelism trades one cost for contention.
- A `git` process costs about 75-80 ms to spawn; `RunGitRaw` (`RoslynSentinel.Tests.Support.Basic/GitTestRepo.cs`) is the single spawn point for repo setup.

Verified in source (2026-11-28):

- `GitTestRepo.InitRepo` runs 2 `git` processes (`init --quiet`, `config roslynsentinel.inProcessCommit false`) and has 52 call sites in 46 files (`Search(mode: references)`), most in a per-test `SetUp` or `NewRepo`.
- `GitWorktreeRepoLocalConfigTests.SetUp` (`RoslynSentinel.Tests.Git/GitWorktreeRepoLocalConfigTests.cs:31`) runs about 19 `git` processes per test: `InitRepo` 2, `config` 1, `CommitAll` 3, `update-index` 2, `hash-object` 1, `Commit` 2, `mv` 1, `branch` 1, `stash push` 1, `worktree add` 1, and `ApplyWorkingState` 2 per tree x 2 trees. The class has 34 tests (28 `SettingCases` plus 6 others). Everything up to and including `worktree add` is identical for every test.
- `GitReaderEnvironmentTests.Fixture` (`RoslynSentinel.Tests.Git/GitReaderEnvironmentTests.cs:194`) runs about 11 `git` processes (`InitRepo` 2, `config` 2, `CommitAll` 3 twice, `branch` 1) before `Dirty` (1 more), once per `Fixture` call; its 2026-11-24 time was 173 s.
- `SetUp` in both classes also pays one `IsGitAvailable()` spawn (`git --version`), unchanged by this plan; the spawn counts above exclude it.
- 5 of the 52 `InitRepo` call sites are outside Tests.Git: `RoslynSentinel.Tests.Harness/GoldenStepRepository.cs:16` and `DocTrailerEngineTests`, `DocCloseTests`, `ServerBinaryStalenessGitTests`, `TestInstanceLauncherGitStampTests` in `RoslynSentinel.Tests.Tools.Basic`. They get the change too; the measurement (Step 1) covers Tests.Git only.
- A template-copy pattern already exists privately: `GitToolsSmokeTests.BuildTemplateRepo` (`GitToolsSmokeTests.cs:3150`) builds one repo and `SetUp` copies it (`:43`, `CopyDirectory` at `:3176`).
- The write-chokepoint ratchet (`RoslynSentinel.Tests.Basic/BareFileWriteRatchetTests.cs`) scans production `.cs` files only, so test helpers may use `File.Copy`.

What this plan does not address: Tests.Server's 35 `[NonParallelizable]` fixtures that load a solution per test (owned by `plan_in_memory_test_tier_for_battery.md`), and CPU oversubscription in parallel phases (the parked plan's worker cap).

Honest expectation (hypotheses, Step 5 measures): `GitWorktreeRepoLocalConfigTests` test bodies call the CLI reader for about 35 probes in two places per case, so SetUp is probably about a third of that class: 34 tests x 14 saved spawns x 82 ms is about 39 s. `GitReaderEnvironmentTests` about 20 s. `InitRepo` saves 2 spawns (about 160 ms) in every test that calls it. Together a few percent to low tens of percent of Tests.Git's 780 s; if the result is under 10 %, the finding is that spawns in test bodies bound the wall.

## Decision

1. One shared helper does the repo-per-test setup in `GitTestRepo`: `InitRepo` copies a process-wide empty template repo (built once, with `git` run under a scrubbed `GIT_*` environment) instead of spawning 2 `git` processes, and a public `CopyRepo` is the copy primitive fixtures reuse. All 52 `InitRepo` call sites keep their signature.
2. The two heaviest serial fixtures build their committed starting state once in `[OneTimeSetUp]` and copy it per test, keeping only the state that varies per test (linked worktree, working-tree state, config key) as `git` calls.
3. Measure before and after with the same script and decide: continue (roll the template into the next heaviest fixtures), stop, or reopen the parked plan's parallelism steps.
4. The parked plan stays parked. This plan does not touch `scripts/`, the nightly run or `Invoke-WorktreeTests.ps1`.

## Execution rules

- One `Build`/`RunTest`/`dotnet test` at a time in the main tree (CLAUDE.md). Implementer acceptance is a clean `Build`; test runs are the dispatcher's. Verification runs use `scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees`.
- C# edits with the MCP edit tools; non-C# files with Edit/Write. `Search` each file for `TODO` before editing it; re-read it first (peer sessions share the tree).
- Compare results with the 0-failure baseline (`reference_known_failing_tests.md`). Tests.Git fixtures that spawn `git` carry a "KNOWN FLAKE on full/parallel runs" note; re-run a failing class alone before treating it as new.
- No contract skeleton: the only new members are two static methods in one file (`GitTestRepo`), added in Step 2a.
- Tier sizing (`.claude/implementer-tiers.json`, depth tier 1: 3 files, 10 edits): every C# slice below is 1-2 files and under 10 edits.
- A worktree run tests a commit, not the working tree (`Invoke-WorktreeTests.ps1 -Ref`, default `HEAD`). So each C# step ends with `Build` 0 errors and a commit of its listed files (`Git` commit, scope `listed`, `Plan: plan_cut_test_git_spawns_with_template_repos` trailer); Step 1 records the baseline commit and Step 5 runs at the then-current `HEAD`.
- Step 1 runs alone on an idle box: dispatch nothing (no `Build`, no agent) until it finishes.
- A new libgit2-versus-CLI difference in Step 3 or 4 is a template-copy defect (see Step 3's stat-state risk), not a flake, until a run of the unchanged baseline commit shows the same difference.

Slice map:

| Lane | Steps | Files |
| --- | --- | --- |
| Measure | 1 (alone), then 5 | none (script runs) |
| Helper | 2a -> 2b -> 2c | `GitTestRepo.cs` and one TODO line in `GitToolsSmokeTests.cs`; `GitTestRepoTests.cs` (new); dispatcher test run |
| Fixtures | 3, 4 (independent, pair) | `GitWorktreeRepoLocalConfigTests.cs`; `GitReaderEnvironmentTests.cs` |
| Close | 5 | this plan |

Pairs: 3 with 4 after 2c. Nothing else pairs (Step 1 needs a quiet box; 2b follows 2a; 3 and 4 wait for 2c's gate).

## Steps

### Step 1 - Baseline
- Files: none (writes a run directory under `c:\tmp\rs-testtrees\_results`)
- Depends on: none
- Effect: text-neutral
- Change: on an idle box (no test processes, peers idle, nothing else dispatched) record `git rev-parse HEAD` as the baseline commit, then run `pwsh scripts\Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees -Ref <baseline commit> -Projects RoslynSentinel.Tests.Git -Suite full -Sequential`, then `pwsh scripts\Get-TestRunTimings.ps1 -View Fixtures -Run <run id>` and `-View Projects -Run <run id>` (check the script's own help for the run-selection parameter name first). Record in this plan's Measurements section: baseline commit, Tests.Git wall, and seconds for `GitWorktreeRepoLocalConfigTests`, `GitReaderEnvironmentTests` and the sum over the Tests.Git test fixtures that call `InitRepo` (each file under `RoslynSentinel.Tests.Git/` in the `InitRepo` reference list that declares a `[TestFixture]`; helper types such as `CasCommitTestSupport` are excluded and the 5 sites in other projects are not measured).
- Done when: the Measurements section holds those numbers, the baseline commit and the run id; the run has 0 failures (otherwise note the failures and repeat once).
- Lane: dispatcher. Effort: S (about 15 min of run time)

### Step 2a - `InitRepo` copies a shared template; add `CopyRepo`
- Files: `RoslynSentinel.Tests.Support.Basic/GitTestRepo.cs`; `RoslynSentinel.Tests.Git/GitToolsSmokeTests.cs` (one `// TODO` line only; `Search` it for `TODO` first)
- Depends on: Step 1 finished (it must not start while Step 1 runs)
- Effect: text-neutral (same repo on disk; two fewer processes per call)
- Change, in one `batchEdits` call on `GitTestRepo.cs`:
  1. New `public static void CopyRepo(string sourceDirectory, string destinationDirectory)`: recursive copy including `.git` (directories and files), creating directories, clearing read-only attributes on every copied file (the logic of `GitToolsSmokeTests.CopyDirectory`, `GitToolsSmokeTests.cs:3176`).
  2. `RunGitRaw(string workingDirectory, TimeSpan timeout, params string[] args)` becomes the one-line wrapper `=> RunGitCore(workingDirectory, timeout, scrubGitEnvironment: false, args);`. The existing body moves, unchanged except for the new parameter, into `private static (int ExitCode, string StdOut, string StdErr) RunGitCore(string workingDirectory, TimeSpan timeout, bool scrubGitEnvironment, string[] args)`, carrying the `[SuppressMessage("AsyncFixer", "AsyncFixer04")]` attribute and its comment. When `scrubGitEnvironment` is true, remove from `psi.Environment` every key starting with `GIT_` and `XDG_CONFIG_HOME` before the isolated-config assignments.
  3. New private `static readonly Lazy<string> EmptyRepoTemplate = new(BuildEmptyRepoTemplate, LazyThreadSafetyMode.PublicationOnly)` (a failed build is retried, not cached) and `BuildEmptyRepoTemplate()`: creates `Path.Combine(Path.GetTempPath(), "rs-initrepo-template-" + Guid.NewGuid().ToString("N"))`, runs `init --quiet` and `config roslynsentinel.inProcessCommit false` in it through `RunGitCore(..., scrubGitEnvironment: true, ...)`, throwing `InvalidOperationException` (with stderr) on a non-zero exit as `RunGit` does, records the environment fingerprint (step 4) in a private static, and registers `AppDomain.CurrentDomain.ProcessExit` to delete the directory (clearing read-only attributes first, best effort, swallowing `IOException` and `UnauthorizedAccessException`). Under `PublicationOnly`, two threads can each build one; the factory result that loses is deleted by the same ProcessExit handler registration (each build registers its own).
  4. `InitRepo`: `Directory.CreateDirectory(directory)`; keep the old two-call path when `<directory>/.git` exists as a directory or a file (a re-init, or inside a linked worktree), or when the current values of `HOME`, `USERPROFILE`, `HOMEDRIVE`, `HOMEPATH`, `XDG_CONFIG_HOME` differ from the fingerprint recorded when the template was built (global git config may differ: `GitConfigOperationTests` and `GitConfigReadParityTests` point `HOME`/`USERPROFILE` at an empty config); otherwise `CopyRepo(EmptyRepoTemplate.Value, directory)`.
  5. In `GitToolsSmokeTests.cs` add `// TODO replace BuildTemplateRepo/CopyDirectory with GitTestRepo.CopyRepo` on the line above `CopyDirectory` (`:3176`) and append one line to `docs/current/INBOX.md` (format in its header).
  Why scrub: `GitReaderEnvironmentTests` sets `GIT_DIR`, `GIT_INDEX_FILE` and others process-wide inside a test; if the lazy template were first built there, the child `git init` would inherit them. Why the fingerprint: a template built under one global config must not serve a caller running under another.
- Done when: `Build` 0 errors; `Search(mode: references, query: "InitRepo")` still finds 52 sites; then commit `GitTestRepo.cs` and `GitToolsSmokeTests.cs` (and `INBOX.md` if it has no foreign edits).
- Lane: `implementer` (2 files, 6 edits). Effort: S

### Step 2b - Tests for the helper
- Files: `RoslynSentinel.Tests.Git/GitTestRepoTests.cs` (new)
- Depends on: 2a
- Effect: text-neutral
- Change: new `[TestFixture] public class GitTestRepoTests` in namespace `RoslynSentinel.Tests.Tools.Basic` (the sibling fixtures' namespace) with `using static RoslynSentinel.Tests.Battery.Basic.GitTestRepo;`. A per-test temp root (`Path.Combine(Path.GetTempPath(), "rs-gittestrepo-" + Guid)`); `[TearDown]` clears read-only attributes on every file under it, then deletes it recursively (as `GitWorktreeRepoLocalConfigTests.TearDown` does). Tests:
  - `InitRepo_NewDirectory_IsAWorkingRepoWithTheInProcessCommitRoutePinnedOff`: `RunGit(dir, "rev-parse", "--git-dir")` is `.git`; `RunGit(dir, "config", "roslynsentinel.inProcessCommit")` is `false`; `CommitAll(dir, "x")` returns a 40-character sha.
  - `InitRepo_TwoDirectories_AreIndependent`: commit in the first; `RunGitRaw(second, "rev-parse", "--verify", "HEAD").ExitCode` is not 0.
  - `InitRepo_ExistingRepo_KeepsItsCommits`: `InitRepo` twice on one directory with a `CommitAll` between; `rev-parse HEAD` still returns that commit.
  - `CopyRepo_CopiedRepo_HasTheSourceHeadAndIsWritable`: commit in a source, `CopyRepo`, same `HEAD` sha, and `CommitAll` in the copy succeeds (read-only loose object files cleared).
  Plain `[Test]` methods, no `[NonParallelizable]`, no environment changes.
- Done when: `Build` 0 errors; commit the new file. (The four tests are run in Step 2c.)
- Lane: `test-writer`. Effort: S

### Step 2c - Behavioural gate for the helper
- Files: none
- Depends on: 2a, 2b
- Effect: text-neutral
- Change: the dispatcher runs `RunTest` once with filter `FullyQualifiedName~GitTestRepoTests`, then once each for `FullyQualifiedName~GitRelativeWorktreeTests`, `FullyQualifiedName~GitStageLineRangeTests` and `FullyQualifiedName~GitConfigOperationTests` (repo-per-test fixtures that exercise `InitRepo` in a SetUp, a worktree, and an overridden `HOME`).
- Done when: all four runs pass with 0 failures; otherwise fix before dispatching Steps 3 and 4.
- Lane: dispatcher. Effort: S

### Step 3 - `GitWorktreeRepoLocalConfigTests` builds its committed repo once
- Files: `RoslynSentinel.Tests.Git/GitWorktreeRepoLocalConfigTests.cs`
- Depends on: 2c. Pairs with: 4
- Effect: text-neutral (same repository state per test)
- Change, one `batchEdits` call:
  1. New `private static string? _template` and `private static string? _templateFirstSha`, a `[OneTimeSetUp]` and a `[OneTimeTearDown]`. `OneTimeSetUp` (calls `Assert.Ignore` when `!IsGitAvailable()`, as `SetUp` does) builds the repo once in a local template root (a new `Path.Combine(Path.GetTempPath(), "rs-wtcfg-template-" + Guid)`; instance fields such as `_root` are null here, so `link-target.tmp` goes under this local root) exactly as `SetUp` does today from `InitRepo` through the stash push (everything before `worktree add`), including the baseline `core.autocrlf false` pin and its comment, and sets `_templateFirstSha` from `CommitAll(..., "first")`. `OneTimeTearDown` returns at once when `_template` is null, otherwise clears read-only attributes and deletes it.
  2. `SetUp`: keep the `IsGitAvailable` ignore and `_root`, `_repo`, `_wt`, `_excludesFile`, `_orderFile` assignments; replace the repo build with `CopyRepo(_template!, _repo)` and `_firstSha = _templateFirstSha!`; keep the two `File.WriteAllText` lines for the excludes and order files; then `RunGit(_repo, "update-index", "--refresh")`, `git worktree add --quiet _wt -b linked` and the `ApplyWorkingState` loop over both trees (6 spawns instead of about 19).
  Everything else (probes, cases, helpers) is unchanged.
- Risks to check in the live runs:
  - Stash and `refs` are relative, so a copied repo keeps them; `worktree add` runs after the copy, so no absolute path is copied.
  - Stat state: `File.Copy` keeps `LastWriteTime` but I believe not the creation time (git's ctime on Windows; hypothesis, unverified), so the copied main-tree index may be stat-dirty and force content re-hashing that the old per-test build never did, while the linked worktree is built fresh. `update-index --refresh` (above) re-stats the copy so both trees start stat-clean. If a `core.autocrlf`, `safecrlf` or `core.eol` case still differs libgit2 versus CLI, this is the first suspect.
- Done when: `Build` 0 errors, then commit; the dispatcher runs `RunTest` `FullyQualifiedName~GitWorktreeRepoLocalConfigTests` 3 times alone, 0 failures each, and records per-class seconds.
- Lane: `implementer` (1 file, about 4 edits). Effort: S

### Step 4 - `GitReaderEnvironmentTests.Fixture` copies a template
- Files: `RoslynSentinel.Tests.Git/GitReaderEnvironmentTests.cs`
- Depends on: 2c. Pairs with: 3
- Effect: text-neutral
- Change, one `batchEdits` call:
  1. New `private static string? _template` and `private static string? _templateFirstSha`, a `[OneTimeSetUp]` and a `[OneTimeTearDown]`. `OneTimeSetUp` builds the repo `Fixture` builds today up to and including `branch side` (the part before `Dirty`) in a local template root (`rs-gitenv-template-` + Guid), writing its files with the existing static `Write` helper, and sets `_templateFirstSha`; it skips (leaves `_template` null) when `!IsGitAvailable()` or any `TouchedVariables` entry is set in the host (the instance `SetUp` already ignores each test in those cases). `OneTimeTearDown` returns at once when `_template` is null, otherwise clears read-only attributes and deletes it.
  2. `Fixture(name)`: `CopyRepo(_template!, Path.Combine(_root, name))`, then `Dirty(directory)`; returns `(directory, _templateFirstSha!)` (1 spawn instead of about 12).
  Template creation runs in `OneTimeSetUp`, before any test sets a `GIT_*` variable (the fixture is `[NonParallelizable]`, so no other fixture runs beside it); `RunGit` here is not scrubbed, which is fine because the environment is clean at that point.
- Done when: `Build` 0 errors, then commit; the dispatcher runs `RunTest` `FullyQualifiedName~GitReaderEnvironmentTests` 3 times alone, 0 failures each.
- Lane: `implementer` (1 file, about 3 edits). Effort: S

### Step 5 - Measure, decide and close
- Files: this plan; possibly `docs/current/TODO.md`
- Depends on: 2a, 2b, 2c, 3, 4 (all committed) and Step 1
- Effect: text-neutral
- Change: repeat Step 1's run on an idle box with the same command but `-Ref HEAD` (the commit holding Steps 2a-4) and record a before/after table: Tests.Git wall, `GitWorktreeRepoLocalConfigTests`, `GitReaderEnvironmentTests`, sum over `InitRepo` fixtures, failure set. Outcome classes on the Tests.Git wall against Step 1:
  - At least 25 % faster: kept; mark the parked plan's second process and worker cap SUPERSEDED in its Status; close this plan.
  - 10-25 % faster: kept; close this plan; add a TODO.md line to roll `CopyRepo` into the next fixtures by Step 1's per-fixture seconds, and leave the parked plan parked.
  - Under 10 % faster: keep the helper (it is correct and removes spawns), close this plan with the finding that spawns inside test bodies (CLI reader calls in probes, `RunGit` in test bodies) bound the wall; reopen the parked plan's question of reducing the work per probe or running in parallel.
  - Any new failure: do not close; investigate the template difference (Step 3 and 4 risks) first.
- Done when: the table and outcome are in this plan, Status is set and the doc is closed per `docs/current/templates/README.md` (`Closes: plan_cut_test_git_spawns_with_template_repos` on the last commit).
- Lane: dispatcher (edits by the main session, at most 3 edits in 2 files). Effort: S (about 15 min of run time)

## Measurements

Filled in by Steps 1 and 5.

| Metric | Step 1 (before) | Step 5 (after) |
| --- | --- | --- |
| Run id | `88b27e49-20261128-005202-59968` (commit `88b27e49`, sequential, full) | `ca80c255-20261128-014126-65376` (commit `ca80c255`, holds Steps 2a-4, sequential, full) |
| Tests.Git wall (s) | 799.5 (867 s script total with build) | 691.0 (764 s script total): 13.6 % faster |
| Tests.Git total test seconds | 4,148.2 (serialSec 473.9) | 3,446.0 (serialSec 408.0): 16.9 % less |
| `GitWorktreeRepoLocalConfigTests` (s, 34 tests) | 400.1 (tail starts at 329.4 s; 9 tests in the tail) | 337.0 (tail at 286.8 s; 8 in the tail): 15.8 % less |
| `GitReaderEnvironmentTests` (s, 25 tests) | 224.1 (all 25 in the serial tail) | 188.5 (all 25 in the serial tail): 15.9 % less |
| Failures | 0 of 1,328 (2 skipped) | 0 of 1,332 (2 skipped; the 4 new are `GitTestRepoTests`) |

Step 5 outcome (2026-11-28): 13.6 % faster on the Tests.Git wall falls in the 10-25 % class, so the change is kept, the parked plan stays parked, and a TODO.md line covers the roll-out. Caveats: the box was not guaranteed idle in either run (a peer's fast run overlapped the baseline; peers were committing during the second), the second run's commit `ca80c255` also holds unrelated peer commits (none in Tests.Git), and each run is one sample. The two edited classes dropped about 16 % each, matching the estimate that their test bodies (CLI probes) bound most of their time; the serial tail is still about 408 s (the 25 `GitReaderEnvironmentTests`, `GitInProcessCommitRouteTests` and the rest), so `GitReaderEnvironmentTests` and the tail are where the next saving is.

Step 1 notes (2026-11-28): the sum over `InitRepo` fixtures is replaced by Tests.Git total test seconds (no fixture list to maintain). The run was not on a fully idle box: a peer's fast run (`e981d549-20261128-010241-69156`, 92 s) overlapped it. The two classes together are 624 s of 4,148 test-seconds, so their SetUp share bounds what Steps 3 and 4 can save.

## Out of scope

- A second `dotnet test` process, the NUnit worker cap, the parallel default for full runs, and parallel children for Git parity fixtures: the parked `plan_full_suite_nightly_and_tail_shard.md`.
- Tests.Server's per-test solution loads and its `[NonParallelizable]` fixtures: `plan_in_memory_test_tier_for_battery.md`.
- Replacing `GitToolsSmokeTests`' private `BuildTemplateRepo`/`CopyDirectory` with `GitTestRepo.CopyRepo`: a follow-up once `CopyRepo` exists (Step 2a leaves the `// TODO` and an INBOX line).
- Rolling the template into the other repo-per-test fixtures: decided by Step 5 from Step 1's per-fixture seconds.
- Reducing the number of `git`/CLI-reader calls inside test bodies: changes what the tests prove.
- `GitCasCommitTests`, `GitCommitMessageParityTests`, `GitCommitSeamParityTests`: they depend on repo timing and committer races; their `NewRepo` already benefits from the `InitRepo` change only.

## Risks and open decisions

- The savings are hypotheses (see Problem); Step 5's outcome classes name what to do if they are small.
- `InitRepo` template difference: `git init` records filesystem-dependent settings (`core.filemode`, `core.symlinks`, `core.ignorecase`) from the temp directory's filesystem; the template and every test repo live under `Path.GetTempPath()`, so they match. A caller that passes a directory on another volume would get the template's values (hypothesis: none exists; the 52 sites use temp paths or `_root` under temp). Step 5's full Tests.Git run is the check.
- A test that deletes or edits files under the shared template would corrupt later copies: the template path is private to `GitTestRepo`; nothing else references it.
- Template cleanup on `ProcessExit` does not run if the testhost is killed (the hang rule in `project_modeleval_testhost_gotchas`); a leftover `rs-initrepo-template-*` temp directory is harmless but untidy.
- Global git config: the old per-test `git init` read the machine's global config (for example `init.defaultBranch`, `init.templateDir`); the template reads whatever global config is current when it is built. Step 2a's fingerprint check (`HOME`, `USERPROFILE`, `HOMEDRIVE`, `HOMEPATH`, `XDG_CONFIG_HOME`) falls back to the old path when they differ. Options: accept the difference; build under an empty global config (changes branch naming for every caller); or the fingerprint fallback (chosen: preserves the old behaviour exactly, costs speed only in the two config fixtures). `GitCasCommitTests.cs:596` checks out `"master"`, so a default-branch change would matter there.
- Peer sessions may have uncommitted edits in `RoslynSentinel.Tests.Git/` files; re-run `Git status` before each step and follow the `peer-coordination` skill if a target file is dirty.
- Open decision for the owner: whether Step 5's under-10 % outcome should close this plan (recommended: yes, with the finding) or keep it open for the roll-out.

## Related

- [plan_full_suite_nightly_and_tail_shard.md](../plan_full_suite_nightly_and_tail_shard.md) (PARKED; its Decision log holds the profiler and resource-probe measurements)
- [plan_in_memory_test_tier_for_battery.md](../plan_in_memory_test_tier_for_battery.md)
- [plan_shorten_verification_loop.md](../plan_shorten_verification_loop.md)

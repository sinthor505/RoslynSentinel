// Fixtures run in parallel with each other; tests inside one fixture stay serial, so per-fixture
// instance fields set in [SetUp] remain safe. Same policy as RoslynSentinel.Tests.Tools.Basic, whose
// Git fixtures moved here: no test in this assembly may mutate process-wide state (env vars, current
// directory, RepoQueryProvider.Current) without restoring it. Fixtures that mutate env vars or libgit2's
// global config live in RoslynSentinel.Tests.Git.ProcessState (own test process); a new fixture that must
// mutate process-wide state belongs there, not here.
[assembly: Parallelizable(ParallelScope.Fixtures)]

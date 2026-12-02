// Fixtures here mutate process-wide state (GIT_* and HOME/USERPROFILE env vars, libgit2's global config
// search path) and are individually [NonParallelizable]; they run serially inside this project, in a
// test process of their own so the mutation cannot reach RoslynSentinel.Tests.Git. A new env-mutating
// fixture belongs in this project.
[assembly: Parallelizable(ParallelScope.Fixtures)]

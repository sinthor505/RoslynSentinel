// Fixtures run in parallel with each other; tests inside one fixture stay serial, so per-fixture
// instance fields set in [SetUp] remain safe. If a test must mutate process-wide state (env vars,
// current directory, static options), mark its fixture [NonParallelizable].
[assembly: Parallelizable(ParallelScope.Fixtures)]

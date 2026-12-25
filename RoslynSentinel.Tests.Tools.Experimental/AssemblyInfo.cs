// Fixtures run in parallel with each other; tests inside one fixture stay serial, so per-fixture instance fields set in
// [SetUp] remain safe. A test that mutates process-wide state must mark its fixture [NonParallelizable].
[assembly: Parallelizable(ParallelScope.Fixtures)]

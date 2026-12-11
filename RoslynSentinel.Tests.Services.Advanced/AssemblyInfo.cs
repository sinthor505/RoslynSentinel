// Fixtures run in parallel with each other; tests inside one fixture stay serial.
[assembly: Parallelizable(ParallelScope.Fixtures)]

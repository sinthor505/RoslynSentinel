using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Advanced.Data;

/// <summary>Source of a BenchmarkDotNet stub class for one method of the class declared in <paramref name="FilePath"/>; nothing is written.</summary>
public record BenchmarkStubResult(FilePathWrapper FilePath, string StubSource) : IOperationSuccess;

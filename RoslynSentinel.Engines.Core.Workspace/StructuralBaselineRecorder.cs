using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>Records content-hash baselines for project, solution and build-config files; shared by the load and both reload variants.</summary>
internal sealed class StructuralBaselineRecorder(WorkspaceKernel kernel, FileBaseline fileBaseline, ILogger logger)
{
    private readonly WorkspaceKernel _kernel = kernel;
    private readonly FileBaseline _fileBaseline = fileBaseline;
    private readonly ILogger _logger = logger;

    internal void PopulateKnownFileHashes(WorkspaceWriteScope scope)
    {
        throw new NotImplementedException(); // TODO: implement (Step 3)
    }

    internal void RecordStructuralFileHashes(WorkspaceWriteScope scope, Solution solution)
    {
        throw new NotImplementedException(); // TODO: implement (Step 3)
    }

    internal void RecordBuildConfigFileHashes(WorkspaceWriteScope scope, IEnumerable<string> changedPaths)
    {
        throw new NotImplementedException(); // TODO: implement (Step 3)
    }

    internal void RebaselineStructuralFileHashesAfterProjectLoadFailure(WorkspaceWriteScope scope)
    {
        throw new NotImplementedException(); // TODO: implement (Step 3)
    }
}

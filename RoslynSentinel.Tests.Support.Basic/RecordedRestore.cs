using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core.WorkspaceManagement;

namespace RoslynSentinel.Tests.Support.Basic;

/// <summary>
/// Records a successful (faked) restore for a test solution. A fixture copy has no obj/, and writes that depend on a
/// reference search refuse on an unrestored solution, so a test of such a write records one after writing its project files.
/// Tests of the refusal or of restore state do not call this.
/// </summary>
public static class RecordedRestore
{
    public static Task ForAsync(string solutionOrProjectPath) =>
        new SolutionRestoreAdvisor(NullLogger.Instance, SolutionRestore.NoOpRestoreForTests)
            .RunRestoreAsync(solutionOrProjectPath, "the solution", null, CancellationToken.None);
}

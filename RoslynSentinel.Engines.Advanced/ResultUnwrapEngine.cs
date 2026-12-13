using RoslynSentinel.Common;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced;

/// <summary>Plans the conversion of result-envelope forwarders into plain task-returning methods.</summary>
public class ResultUnwrapEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public ResultUnwrapEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// Plans the unwrap for a class. A null methodNames means every method of the class that returns the
    /// result envelope. The engine takes no error policy: it always returns every acceptable method's change
    /// and every refusal.
    /// </summary>
    public Task<ResultUnwrapPlan> PlanAsync(
        FilePathWrapper filePath, string className, IReadOnlyList<string>? methodNames, CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException(); // TODO: implement (Step 4)
    }
}

namespace RoslynSentinel.Common.WorkspaceManagement;

/// <summary>Reports workspace load errors and overall health/status.</summary>
public interface IWorkspaceStatusReporter
{
    /// <summary>Returns structured health-component data used for status reporting.</summary>
    HealthComponents GetHealthComponents();
    /// <summary>Returns errors accumulated while loading the solution from disk.</summary>
    List<string> GetWorkspaceLoadErrors();
    /// <summary>Returns a summary of whether a solution is loaded and how large it is.</summary>
    WorkspaceStatus GetWorkspaceStatus();
}

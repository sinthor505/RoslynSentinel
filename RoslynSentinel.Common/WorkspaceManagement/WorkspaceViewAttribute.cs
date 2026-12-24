namespace RoslynSentinel.Common.WorkspaceManagement;

/// <summary>Marks an interface as a view of the workspace: it narrows what a caller sees and adds no work to the manager.</summary>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class WorkspaceViewAttribute : Attribute
{
}

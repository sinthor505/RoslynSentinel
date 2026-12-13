using RoslynSentinel.Common;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Tests.Fakes;

// Test helper: reads a file's committed text through the same wire-path resolution a tool call uses.
public static class WorkspaceTestReads
{
    public static Task<string?> ReadCommittedTextAsync(this IWorkspaceManager manager, string path) =>
        manager.GetDocumentTextAsync(manager.ResolveFromWire(path), ReadSource.Committed, CancellationToken.None);
}

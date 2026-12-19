using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced.ServerControl;

namespace RoslynSentinel.Tests.Server;

/// <summary>Builds the GetLargeResult tool over a test workspace.</summary>
public static class TestLargeResultTools
{
    public static LargeResultTools Create(IWorkspaceManager workspaceManager) =>
        new(new LargeResultReader(workspaceManager, NullLogger<LargeResultReader>.Instance));
}

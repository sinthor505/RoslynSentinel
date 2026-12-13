using System.Text.Json;

using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class PayloadWorkspaceVersionTests
{
    // The transport stamp adds the top-level workspaceVersion; payload types must not repeat it.
    [Test]
    public void PayloadTypes_DoNotSerializeWorkspaceVersion()
    {
        AssertNoWorkspaceVersion(
            new AppliedChangeSummary(ChangeId: null, AffectedFiles: [], Description: "d", DryRun: false, WorkspaceVersion: 7),
            "description");
        AssertNoWorkspaceVersion(
            new ApplyChangesResult(IsError: false, SucceededFiles: [], FailedFiles: [], Summary: "s", WorkspaceVersion: 7),
            "summary");
        AssertNoWorkspaceVersion(
            new QualifyCrefsSummary(null, [], [], "d", DryRun: false, Validated: true, WorkspaceVersion: 7, 0, 0, 0, 0, 0, 0, []),
            "description");
        AssertNoWorkspaceVersion(
            new TestCategoryAppliedSummary(null, [], [], "d", DryRun: false, Validated: true, WorkspaceVersion: 7, 0, 0, 0, 0, 0, [], []),
            "description");
        // Only the scalars matter here; the nested status records are left null.
        AssertNoWorkspaceVersion(
            new McpServerStatusResult(
                ServerPid: 1,
                ServerVersion: "v",
                ServerBuildTimeUtc: DateTime.UnixEpoch,
                ServerBinaryPath: "p",
                BinaryStaleness: null!,
                SessionHalted: false,
                IsFreshStartup: false,
                SolutionLoadStatus: default,
                ServerStartedUtc: DateTime.UnixEpoch,
                SolutionPath: null,
                ProjectCount: 0,
                WorkspaceVersion: 7,
                Breakers: null!,
                ToolSurface: null!,
                StoppedByScript: null!,
                DeclaredToolCount: 0,
                InactiveToolCount: 0,
                AllDeclaredTools: [],
                WorkspaceStale: false,
                ReloadFailure: null,
                LastLoadFailure: null),
            "serverPid");
    }

    private static void AssertNoWorkspaceVersion<T>(T payload, string knownProperty)
    {
        JsonElement json = JsonSerializer.SerializeToElement(payload, SentinelToolFactory.WireSerializerOptions);

        Assert.That(json.TryGetProperty(knownProperty, out _), Is.True, $"{typeof(T).Name}.{knownProperty}");
        Assert.That(json.TryGetProperty(TransportStamp.WorkspaceVersionKey, out _), Is.False, typeof(T).Name);
    }
}

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Tests.Support.Advanced;
using RoslynSentinel.Tools.Advanced;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Tools.Advanced;

[TestFixture]
[Category("QualityTools")]
// TODO: stays on the tool class: DescribeAdvancedToolOptionsTool has no service method (plan_tool_tests_codemod_retarget)
public class DescribeAdvancedToolOptionsToolTests
{
    private IWorkspaceManager _workspaceManager;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public void DescribeAdvancedToolOptions_KnownTool_ReturnsDescriptionWithoutError()
    {
        var tools = TestToolsAdvanced.QualityTools(_workspaceManager);

        var result = tools.DescribeAdvancedToolOptionsTool(reason: "test message", "scan");

        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData, Is.Not.Null);
        Assert.That(result.SuccessData.Description, Is.Not.Empty);
        Assert.That(result.SuccessData.HasOptionsTable, Is.True);
        Assert.That(result.SuccessData.CoveredTools, Is.Null);
    }

    [Test]
    public void DescribeAdvancedToolOptions_UnknownTool_ReturnsCoveredToolsNotError()
    {
        var tools = TestToolsAdvanced.QualityTools(_workspaceManager);

        var result = tools.DescribeAdvancedToolOptionsTool(reason: "test message", "no_such_tool");

        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData.HasOptionsTable, Is.False);
        Assert.That(result.SuccessData.CoveredTools, Does.Contain("scan"));
        Assert.That(result.Hints, Has.Count.EqualTo(1));
        Assert.That(result.Hints![0].Kind, Is.EqualTo(ResponseHintKind.Caveat));
    }
}

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests;

[TestFixture]
public class SolutionLoadTimeoutExceptionTests
{
    [Test]
    public void ToolErrorMapper_MapsToSolutionLoadTimeoutCodeAndKeepsMessage()
    {
        var ex = new SolutionLoadTimeoutException("x");
        var fake = FakeWorkspaceManager.ReadOnly();

        var result = ToolErrorMapper.ToResultError(ex, fake, "ctx");

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.SolutionLoadTimeout));
        Assert.That(result.Message, Does.Contain("x"));
    }
}

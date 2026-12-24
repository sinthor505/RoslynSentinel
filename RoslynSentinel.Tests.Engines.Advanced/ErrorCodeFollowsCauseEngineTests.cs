using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;

#pragma warning disable CS8618

using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("ErrorCodeFollowsCause")]
public class ErrorCodeFollowsCauseEngineTests
{
    private IWorkspaceManager _workspaceManager;
    private AsyncOptimizationEngine _asyncEngine;
    private LogicSimplificationEngine _logicEngine;
    private ThreadSafetyEngine _threadSafetyEngine;
    private SignatureEditEngine _signatureEditEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _asyncEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncOptimizationEngine(_workspaceManager);
        _logicEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.LogicSimplificationEngine(_workspaceManager);
        _threadSafetyEngine = Support.Advanced.TestEnginesAdvanced.ThreadSafetyEngine(_workspaceManager);
        var navigationEngine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        var validationEngine = Support.Basic.TestTools.Create<ValidationEngine>(_workspaceManager);
        _signatureEditEngine = global::RoslynSentinel.Tests.Support.Basic.TestEngines.SignatureEditEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    public async Task OptimizeIndependentAwaits_UnknownMethod_ThrowsNotFound()
    {
        SetSource("using System.Threading.Tasks; public class S { public async Task M() { await Task.Delay(1); } }");

        var ex = await Assert.ThrowsAsync<NotFoundException>(
            async () => await _asyncEngine.OptimizeIndependentAwaitsAsync("Test.cs", "Missing"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Does.Not.Contain("not found or"));
    }

    [Test]
    public async Task OptimizeIndependentAwaits_ExpressionBodiedMethod_ThrowsTargetIneligible()
    {
        SetSource("using System.Threading.Tasks; public class S { public Task<int> M() => Task.FromResult(1); }");

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(
            async () => await _asyncEngine.OptimizeIndependentAwaitsAsync("Test.cs", "M"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    public async Task ReduceBlockDepth_UnknownMethod_ThrowsNotFound()
    {
        SetSource("public class S { public void M() { } }");

        var ex = await Assert.ThrowsAsync<NotFoundException>(
            async () => await _logicEngine.ReduceBlockDepthAsync("Test.cs", "Missing"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Does.Not.Contain("not found or"));
    }

    [Test]
    public async Task ReduceBlockDepth_AbstractMethod_ThrowsTargetIneligible()
    {
        SetSource("public abstract class S { public abstract void M(); }");

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(
            async () => await _logicEngine.ReduceBlockDepthAsync("Test.cs", "M"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    public async Task MakeMethodThreadSafe_UnknownMethod_NotFoundCode()
    {
        SetSource("public class S { public void M() { } }");

        var ex = await Assert.ThrowsAsync<NotFoundException>(
            async () => await _threadSafetyEngine.MakeMethodThreadSafeAsync("Test.cs", "Missing"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Does.Not.Contain("not found or"));
    }

    [Test]
    public async Task MakeMethodThreadSafe_AbstractMethod_TargetIneligibleCode()
    {
        SetSource("public abstract class S { public abstract void M(); }");

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(
            async () => await _threadSafetyEngine.MakeMethodThreadSafeAsync("Test.cs", "M"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    public async Task AddRemoveParams_UnknownMethod_NotFoundCode()
    {
        SetSource("public class S { public void M(int a) { } }");

        var ex = await Assert.ThrowsAsync<NotFoundException>(
            async () => await _signatureEditEngine.AddRemoveParamsAsync("Test.cs", "Missing"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Does.Not.Contain("not found or"));
    }

    [Test]
    public async Task AddRemoveParams_MethodWithoutParameters_TargetIneligibleCode()
    {
        SetSource("public class S { public void M() { } }");

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(
            async () => await _signatureEditEngine.AddRemoveParamsAsync("Test.cs", "M"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }
}

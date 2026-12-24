#pragma warning disable CS8618
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("MemberRefactoringEngine")] // sentinel:auto-category
public class MemberRefactoringEngineTests
{
    private IWorkspaceManager _workspaceManager;
    private MemberEditEngine _memberEditEngine;
    private SignatureEditEngine _signatureEditEngine;
    private StaticConversionEngine _staticConversionEngine;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var navEngine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        var validationEngine = Support.Basic.TestTools.Create<ValidationEngine>(_workspaceManager);
        _memberEditEngine = global::RoslynSentinel.Tests.Support.Basic.TestEngines.MemberEditEngine(_workspaceManager);
        _signatureEditEngine = global::RoslynSentinel.Tests.Support.Basic.TestEngines.SignatureEditEngine(_workspaceManager);
        _staticConversionEngine = global::RoslynSentinel.Tests.Support.Basic.TestEngines.StaticConversionEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    public async Task MakeMethodStatic_MethodWithNoInstanceAccess_AddsStaticKeyword()
    {
        SetSource(@"
public class MathHelper
{
    public int Multiply(int a, int b) { return a * b; }
}");
        var result = await _staticConversionEngine.MakeMethodStaticAsync("Test.cs", "Multiply");
        Assert.That(result.UpdatedText, Does.Contain("static"), "Method with no instance access should receive static keyword");
        Assert.That(result.UpdatedText, Does.Contain("Multiply"), "Method name should be preserved");
    }

    [Test]
    public async Task AddRemoveParamsAsync_ArrayLastParameter_AddsModifier()
    {
        SetSource("public class Service { public void Go(int a, int[] b) {} }", "Service.cs");
        var result = await _signatureEditEngine.AddRemoveParamsAsync("Service.cs", "Go");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Engines.Core.EditApplication.EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("params int[] b"));
    }

    [Test]
    public async Task AddRemoveParamsAsync_MissingFile_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class X {}")]);
        _workspaceManager.SetTestSolution(solution);
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _signatureEditEngine.AddRemoveParamsAsync("NoFile.cs", "Foo"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [TestCase("public class S { public void Go(int a) {} }", null)]
    [TestCase("public class S { public void Go(int[,] a) {} }", null)]
    [TestCase("public class S { public void Go(string a) {} }", null)]
    [TestCase("public class S { public void Go(int[] a = null) {} }", null)]
    [TestCase("public class S { public void Go(ref int[] a) {} }", null)]
    [TestCase("public static class S { public static void Go(this int[] a) {} }", null)]
    [TestCase("public class S { public void Go(int[] a, int[] b) {} }", "a")]
    [TestCase("public class B { public virtual void Go(int[] a) {} } public class S : B { public override void Go(int[] a) {} }", null)]
    public async Task AddRemoveParams_IneligibleAdd_ThrowsTargetIneligible(string source, string? paramName)
    {
        SetSource(source);
        // The override case has two "Go" declarations; the snippet picks the override.
        var snippet = source.Contains("override") ? "public override void Go" : null;
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
            await _signatureEditEngine.AddRemoveParamsAsync("Test.cs", "Go", true, paramName, snippet));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    public async Task AddRemoveParams_UnknownParameterName_ThrowsNotFound()
    {
        SetSource("public class S { public void Go(int[] a) {} }");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _signatureEditEngine.AddRemoveParamsAsync("Test.cs", "Go", true, "zzz"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [TestCase("public class S { public void Go(params int[] a) {} }", true)]
    [TestCase("public class S { public void Go(int[] a) {} }", false)]
    public async Task AddRemoveParams_AlreadyInTargetState_ReportsItWithoutChanges(string source, bool add)
    {
        SetSource(source);
        var result = await _signatureEditEngine.AddRemoveParamsAsync("Test.cs", "Go", add);
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Engines.Core.EditApplication.EditOutcome.AlreadyInTargetState));
        Assert.That(result.Changes, Is.Empty);
    }

    [TestCase("s.Go(1, 2);")]
    [TestCase("s.Go();")]
    public async Task AddRemoveParams_RemoveWithExpandedCallInAnotherFile_ThrowsTargetIneligible(string call)
    {
        SetSources(
            ("S.cs", "public class S { public void Go(params int[] a) {} }"),
            ("C.cs", "public class C { public void Run(S s) { " + call + " } }"));
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
            await _signatureEditEngine.AddRemoveParamsAsync("S.cs", "Go", false));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    public async Task AddRemoveParams_RemoveWithExplicitArrays_AlsoStripsTheOverride()
    {
        SetSources(
            ("B.cs", "public class B { public virtual void Go(params int[] a) {} }"),
            ("D.cs", "public class D : B { public override void Go(params int[] a) {} }"),
            ("C.cs", "public class C { public void Run(D d) { d.Go(new[] { 1 }); } }"));
        var result = await _signatureEditEngine.AddRemoveParamsAsync("B.cs", "Go", false);
        Assert.That(result.Changes, Has.Count.EqualTo(2));
        Assert.That(result.Changes.Values, Has.None.Contains("params"));
    }

    private void SetSources(params (string, string)[] files) =>
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [.. files]));
}

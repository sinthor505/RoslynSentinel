using Microsoft.CodeAnalysis.CSharp;

using RoslynSentinel.Common;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("LogicOptimizationEngine")]
public class InvertBooleanLogicRewriteTests
{
    private IWorkspaceManager _workspaceManager = null!;

    [SetUp]
    public void Setup() => _workspaceManager = FakeWorkspaceManager.ReadWrite();

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    [Test]
    public async Task AssignmentTargets_AreNotNegated_AndAreReported()
    {
        var result = await InvertAsync(@"
public class Flags
{
    public bool IsActive;

    public void Set(Flags other)
    {
        IsActive = true;
        this.IsActive |= false;
        other.IsActive = true;
        Fill(out IsActive);
        if (IsActive) { }
    }

    private static void Fill(out bool value) => value = true;
}", "IsActive");

        var edit = result.Single();
        AssertParses(edit.UpdatedText);
        Assert.That(edit.UpdatedText, Does.Contain("if (!IsActive)"));
        Assert.That(edit.UpdatedText, Does.Contain("        IsActive = true;"));
        Assert.That(edit.UpdatedText, Does.Contain("this.IsActive |= false;"));
        Assert.That(edit.UpdatedText, Does.Contain("other.IsActive = true;"));
        Assert.That(edit.UpdatedText, Does.Contain("Fill(out IsActive);"));
        Assert.That(edit.Warnings, Has.Count.EqualTo(4));
    }

    [Test]
    public async Task SeveralReadsInOneFile_AreAllInverted()
    {
        var result = await InvertAsync(@"
public class Flags
{
    public bool IsActive;

    public string Read(Flags other, Flags? maybe)
    {
        var a = IsActive;
        var b = !IsActive;
        var c = this.IsActive;
        var d = other.IsActive;
        var e = maybe?.IsActive;
        var f = IsActive.ToString();
        var g = nameof(IsActive);
        return f;
    }
}", "IsActive");

        var text = result.Single().UpdatedText;
        AssertParses(text);
        Assert.That(text, Does.Contain("var a = !IsActive;"));
        Assert.That(text, Does.Contain("var b = IsActive;"));
        Assert.That(text, Does.Contain("var c = !this.IsActive;"));
        Assert.That(text, Does.Contain("var d = !other.IsActive;"));
        Assert.That(text, Does.Contain("var e = !maybe?.IsActive;"));
        Assert.That(text, Does.Contain("var f = (!IsActive).ToString();"));
        Assert.That(text, Does.Contain("var g = nameof(IsActive);"));
    }

    [Test]
    public async Task MethodName_InvertsTheCall_AndCollapsesAnExistingNegation()
    {
        var result = await InvertAsync(@"
public class Flags
{
    public bool IsReady() => true;

    public void Use(Flags other)
    {
        var a = IsReady();
        var b = !IsReady();
        var c = !other.IsReady();
    }
}", "IsReady");

        var text = result.Single().UpdatedText;
        AssertParses(text);
        Assert.That(text, Does.Contain("var a = !IsReady();"));
        Assert.That(text, Does.Contain("var b = IsReady();"));
        Assert.That(text, Does.Contain("var c = other.IsReady();"));
    }

    private async Task<List<DocumentEditResult>> InvertAsync(string source, string name)
    {
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Flags.cs", source)]));
        var result = await Battery.Advanced.TestEnginesAdvanced.LogicSimplificationEngine(_workspaceManager).InvertBooleanLogicAsync("Flags.cs", name);
        return result.ToList();
    }

    private static void AssertParses(string text) =>
        Assert.That(CSharpSyntaxTree.ParseText(text).GetDiagnostics(), Is.Empty, text);
}

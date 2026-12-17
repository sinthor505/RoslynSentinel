using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Add-side attribute tests for multi-list newAttribute text (plan_resolver_write_residue Step 7, T8 part).
/// Every attribute list in newAttribute is written in order, one list per line; an attribute the target
/// already carries is skipped without error. Uses only the existing public engine API.
/// </summary>
[TestFixture]
[Category("MemberRefactoringEngine")] // sentinel:auto-category
public class AttributeAddMultiListTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private DeclarationModifierEngine _declarationModifierEngine = null!;

    private const string BareRunSource = """
        using System;
        using System.Diagnostics;

        public class Api
        {
            public void Run() { }
        }
        """;

    private const string ObsoleteRunSource = """
        using System;
        using System.Diagnostics;

        public class Api
        {
            [Obsolete]
            public void Run() { }
        }
        """;

    private const string ConditionalRunSource = """
        using System;
        using System.Diagnostics;

        public class Api
        {
            [Conditional("X")]
            public void Run() { }
        }
        """;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        _declarationModifierEngine = provider.GetRequiredService<DeclarationModifierEngine>();
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source, string fileName = "Api.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private static List<AttributeListSyntax> RunAttributeLists(string text)
    {
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "Run");
        return method.AttributeLists.ToList();
    }

    private static List<string> RunAttributeNames(string text) =>
        RunAttributeLists(text).SelectMany(l => l.Attributes).Select(a => a.Name.ToString()).ToList();

    private static List<string> TrimmedLines(string text) =>
        text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).ToList();

    [Test]
    public async Task AddAttribute_TwoListsInNewAttribute_WritesBothInOrder()
    {
        SetSource(BareRunSource);

        var result = await _declarationModifierEngine.AddAttributeAsync("Api.cs", "Run", "[Obsolete][Conditional(\"X\")]");

        Assert.That(RunAttributeNames(result.UpdatedText), Is.EqualTo(new[] { "Obsolete", "Conditional" }));
        Assert.That(RunAttributeLists(result.UpdatedText).Select(l => l.ToString()),
            Is.EqualTo(new[] { "[Obsolete]", "[Conditional(\"X\")]" }));
        var lines = TrimmedLines(result.UpdatedText);
        Assert.That(lines, Does.Contain("[Obsolete]"), "Each list sits on its own line.");
        Assert.That(lines, Does.Contain("[Conditional(\"X\")]"), "Each list sits on its own line.");
        Assert.That(lines.IndexOf("[Obsolete]"), Is.LessThan(lines.IndexOf("[Conditional(\"X\")]")));
    }

    [TestCase("Obsolete")]
    [TestCase("[Obsolete]")]
    public async Task AddAttribute_ExactDuplicateOfExisting_IsSkippedSilently(string attributeSource)
    {
        SetSource(ObsoleteRunSource);

        var result = await _declarationModifierEngine.AddAttributeAsync("Api.cs", "Run", attributeSource);

        Assert.That(RunAttributeNames(result.UpdatedText), Is.EqualTo(new[] { "Obsolete" }));
    }

    [Test]
    public async Task AddAttribute_DuplicateWithArgumentsWhitespaceNormalised_IsSkipped()
    {
        SetSource(ConditionalRunSource);

        var result = await _declarationModifierEngine.AddAttributeAsync("Api.cs", "Run", "Conditional( \"X\" )");

        Assert.That(RunAttributeNames(result.UpdatedText), Is.EqualTo(new[] { "Conditional" }));
        Assert.That(RunAttributeLists(result.UpdatedText).Select(l => l.ToString()), Is.EqualTo(new[] { "[Conditional(\"X\")]" }));
    }

    [Test]
    public async Task AddAttribute_RepeatInsideNewAttribute_WritesOnce()
    {
        SetSource(BareRunSource);

        var result = await _declarationModifierEngine.AddAttributeAsync("Api.cs", "Run", "[Obsolete][Obsolete]");

        Assert.That(RunAttributeNames(result.UpdatedText), Is.EqualTo(new[] { "Obsolete" }));
    }

    [Test]
    public async Task AddAttribute_SecondListNotDuplicate_FirstIsDuplicate_WritesOnlyTheSecond()
    {
        SetSource(ObsoleteRunSource);

        var result = await _declarationModifierEngine.AddAttributeAsync("Api.cs", "Run", "[Obsolete][Conditional(\"X\")]");

        Assert.That(RunAttributeNames(result.UpdatedText), Is.EqualTo(new[] { "Obsolete", "Conditional" }));
    }

    [Test]
    public async Task ApplyAttributeBatch_AddTwoListsInNewAttribute_WritesBothInOrder()
    {
        SetSource(BareRunSource);

        var result = (await _declarationModifierEngine.ApplyAttributeBatchAsync(
            "Api.cs",
            [new(0, "Run", "[Obsolete][Conditional(\"X\")]", AttributeModifyAction.add, null, null, null, null)])).Edit;

        Assert.That(RunAttributeNames(result.UpdatedText), Is.EqualTo(new[] { "Obsolete", "Conditional" }));
        var lines = TrimmedLines(result.UpdatedText);
        Assert.That(lines, Does.Contain("[Obsolete]"), "Each list sits on its own line.");
        Assert.That(lines, Does.Contain("[Conditional(\"X\")]"), "Each list sits on its own line.");
        Assert.That(lines.IndexOf("[Obsolete]"), Is.LessThan(lines.IndexOf("[Conditional(\"X\")]")));
    }

    [Test]
    public async Task ApplyAttributeBatch_AddDuplicateOfExisting_IsSkippedSilently()
    {
        SetSource(ObsoleteRunSource);

        var result = (await _declarationModifierEngine.ApplyAttributeBatchAsync(
            "Api.cs",
            [new(0, "Run", "Obsolete", AttributeModifyAction.add, null, null, null, null)])).Edit;

        Assert.That(RunAttributeNames(result.UpdatedText), Is.EqualTo(new[] { "Obsolete" }));
        Assert.That(result.AppliedEditIndexes, Is.Empty, "A skipped duplicate is not reported as applied.");
    }
}

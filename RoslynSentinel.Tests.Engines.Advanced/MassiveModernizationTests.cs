using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Tools.Advanced;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("SyntaxUpgradeEngine")] // sentinel:auto-category
public class MassiveModernizationTests
{
    private IWorkspaceManager _workspaceManager;
    private BasicRefactoringEngine _refactoringEngine;
    private AdvancedRefactoringEngine _advancedRefactoringEngine;
    private SyntaxUpgradeEngine _syntaxUpgradeEngine;
    private SyntaxModernizationEngine _modernizationEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var provider = Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        _refactoringEngine = provider.GetRequiredService<BasicRefactoringEngine>();
        _advancedRefactoringEngine = provider.GetRequiredService<AdvancedRefactoringEngine>();
        _syntaxUpgradeEngine = provider.GetRequiredService<SyntaxUpgradeEngine>();

        _modernizationEngine = provider.GetRequiredService<SyntaxModernizationEngine>();

    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { (fileName, source) });
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public async Task UpgradePatternMatching_ShouldSimplifyIfStatements(int id)
    {
        SetSource($@"public class C{id} {{
            public int M(object o) {{
                if (o is string) {{ var s = (string)o; return s.Length; }}
                return 0;
            }}
        }}", $"C{id}.cs");
        var result = await _syntaxUpgradeEngine.UpgradePatternMatchingAsync($"C{id}.cs");
        Assert.That(result.UpdatedText, Contains.Substring("is string s"));
    }

    [Test]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public async Task UsePrimaryConstructors_ShouldModernizeClass(int id)
    {
        SetSource($@"public class C{id} {{
            private readonly int _x;
            public C{id}(int x) {{ _x = x; }}
            public int X => _x;
        }}", $"C{id}.cs");
        var result = await _syntaxUpgradeEngine.UpgradeToPrimaryConstructorAsync($"C{id}.cs", $"C{id}");
        Assert.That(result.UpdatedText, Contains.Substring($"class C{id}(int x)"));
    }

    [Test]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task ClassToRecord_ShouldModernize(int id)
    {
        SetSource($@"public class C{id} {{ public int Id {{ get; set; }} }}", $"C{id}.cs");
        var result = await _modernizationEngine.ClassToRecordAsync($"C{id}.cs", $"C{id}");
        Assert.That(result.UpdatedText, Contains.Substring("record C"));
    }
}

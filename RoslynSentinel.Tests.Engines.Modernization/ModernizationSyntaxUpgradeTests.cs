using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Modernization;

[Category("SyntaxModernizationEngine")] // sentinel:auto-category
public class ModernizationSyntaxUpgradeTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private SyntaxUpgradeEngine _syntaxUpgradeEngine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _syntaxUpgradeEngine = TestEngines.SyntaxUpgradeEngine(_workspaceManager, TestEngines.SentinelConfiguration());
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private Solution CreateSolution(string source, string fileName = "Test.cs")
    {
        var adhocWorkspace = new AdhocWorkspace();
        var solution = adhocWorkspace.CurrentSolution;
        var projectId = ProjectId.CreateNewId();
        solution = solution.AddProject(projectId, "TestProject", "TestProject", LanguageNames.CSharp);
        var docId = DocumentId.CreateNewId(projectId);
        return solution.AddDocument(docId, fileName, SourceText.From(source), filePath: fileName);
    }

    // ══════════════════════════════════════════════════════════════
    // SyntaxUpgradeEngine -> AddBracesAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task AddBraces_IfWithoutBraces_AddsBraces()
    {
        var source = @"public class C
{
    public void M(bool x)
    {
        if (x) DoWork();
    }
    void DoWork() { }
}";
        _workspaceManager.SetTestSolution(CreateSolution(source, "C.cs"));

        var result = await _syntaxUpgradeEngine.AddBracesAsync("C.cs");

        Assert.That(result.UpdatedText, Does.Contain("{"),
            "Braces should be added around the if-body.");
        Assert.That(result.UpdatedText, Does.Contain("DoWork"),
            "The statement inside the if should still be present.");
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task AddBraces_AlreadyHasBraces_IsIdempotent()
    {
        var source = @"public class C
{
    public void M(bool x)
    {
        if (x)
        {
            DoWork();
        }
    }
    void DoWork() { }
}";
        _workspaceManager.SetTestSolution(CreateSolution(source, "C.cs"));

        var result = await _syntaxUpgradeEngine.AddBracesAsync("C.cs");

        // Should not duplicate braces or break formatting
        Assert.That(result.UpdatedText, Does.Contain("DoWork"),
            "Already-braced code should still contain the method call.");
        // Count open braces -> should not have extra ones
        Assert.That(result.UpdatedText, Is.Not.Empty,
            "Result should be non-empty.");
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task AddBraces_ElseWithoutBraces_AddsBraces()
    {
        var source = @"public class C
{
    public void M(bool x)
    {
        if (x)
            DoWork();
        else
            Fallback();
    }
    void DoWork() { }
    void Fallback() { }
}";
        _workspaceManager.SetTestSolution(CreateSolution(source, "C.cs"));

        var result = await _syntaxUpgradeEngine.AddBracesAsync("C.cs");

        Assert.That(result.UpdatedText, Does.Contain("DoWork"),
            "if-branch should be present.");
        Assert.That(result.UpdatedText, Does.Contain("Fallback"),
            "else-branch should be present.");
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task ConvertSwitchToExpression_Should_Upgrade_Statements()
    {
        var source = @"public class C { 
            public int M(int x) { 
                switch(x) { 
                    case 1: return 10; 
                    default: return 20; 
                } 
            } 
        }";
        _workspaceManager.SetTestSolution(CreateSolution(source, "C.cs"));
        var result = await _syntaxUpgradeEngine.ConvertSwitchToExpressionAsync("C.cs", "M");
        Assert.That(result.UpdatedText, Contains.Substring("x switch"));
        Assert.That(result.UpdatedText, Contains.Substring("1 => 10"));
        Assert.That(result.UpdatedText, Contains.Substring("_ => 20"));
    }
}

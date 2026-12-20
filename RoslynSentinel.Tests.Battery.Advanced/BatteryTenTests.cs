// Battery #10 -> ValidationEngine / MetricsEngine / DiagnosticEngine / SecurityEngine
// Adds dedicated XxxEngineTests fixture classes for 4 more engine classes.
// All tests run in-memory via AdhocWorkspace (no MSBuild/project-file loading).

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Basic;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Advanced;

namespace RoslynSentinel.Tests.Battery.Advanced;

// ════════════════════════════════════════════════════════════════════════════════
// D. SecurityEngine
// ════════════════════════════════════════════════════════════════════════════════
[TestFixture]
[Category("SecurityEngine")] // sentinel:auto-category
public class SecurityEngineTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private SecurityEngine _engine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = TestEnginesAdvanced.SecurityEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    private void SetSource(string source, string fileName = "Sec.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("SecProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    public async Task AnalyzeSecurity_HardcodedPassword_DetectsHardcodedSecret()
    {
        SetSource(@"
public class Config
{
    public static string GetConnection()
    {
        string password = ""superSecret123"";
        return password;
    }
}");
        var issues = await _engine.AnalyzeSecurityAsync("Sec.cs");

        Assert.That(issues, Is.Not.Empty, "Hardcoded password variable should be flagged");
        Assert.That(issues.Any(i => i.IssueType == "HardcodedSecret"), Is.True,
            "IssueType must be HardcodedSecret");
    }

    [Test]
    public async Task AnalyzeSecurity_CleanCode_ReturnsNoIssues()
    {
        SetSource("public class Safe { public int Add(int a, int b) => a + b; }");

        var issues = await _engine.AnalyzeSecurityAsync("Sec.cs");

        Assert.That(issues, Is.Empty, "Clean code should yield no security issues");
    }

    [Test]
    public async Task CheckForSqlInjection_DynamicStringConcat_DetectsInjectionRisk()
    {
        SetSource(@"
public class Repo
{
    public void LoadData(string tableName)
    {
        ExecuteQuery(""SELECT * FROM "" + tableName);
    }
}");
        var issues = await _engine.CheckForSqlInjectionAsync("Sec.cs");

        Assert.That(issues, Is.Not.Empty, "Dynamic concat in SQL call must be flagged");
        Assert.That(issues.Any(i => i.IssueType == "PossibleSqlInjection"), Is.True,
            "IssueType must be PossibleSqlInjection");
    }
}

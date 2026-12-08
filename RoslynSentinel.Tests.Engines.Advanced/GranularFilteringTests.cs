#pragma warning disable CS8618
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("SolutionStructureEngine")] // sentinel:auto-category
public class GranularFilteringTests
{
    private IWorkspaceManager _workspaceManager;
    private SolutionStructureEngine _solutionStructureEngine;
    private MetricsEngine _metricsEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _solutionStructureEngine = Support.Basic.TestEngines.SolutionStructureEngine(_workspaceManager, Support.Basic.TestEngines.SentinelConfiguration());
        _metricsEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.MetricsEngine(_workspaceManager);

        var solution = TestSolutionBuilder.CreateSolutionWithProject("ProjectA", new[] {
            ("File1.cs", "namespace App; public class C1 {} public class C2 {}"),
            ("File2.cs", "namespace App; public class Mismatch {}")
        });
        
        var projectIdB = ProjectId.CreateNewId();
        solution = solution.AddProject(projectIdB, "ProjectB", "ProjectB", LanguageNames.CSharp);
        var documentIdB = DocumentId.CreateNewId(projectIdB);
        solution = solution.AddDocument(documentIdB, "File3.cs", "namespace App; public class C3 {}");

        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager.Dispose();
    }

    [Test]
    public async Task FindStructuralSmells_WithProjectFilter_ShouldOnlyReturnMatches()
    {
        // Act
        var allSmells = await _solutionStructureEngine.FindStructuralSmellsAsync();
        var projectASmells = await _solutionStructureEngine.FindStructuralSmellsAsync(projectName: "ProjectA");
        var projectBSmells = await _solutionStructureEngine.FindStructuralSmellsAsync(projectName: "ProjectB");

        // Assert
        Assert.That(allSmells.Count, Is.EqualTo(4), "Total smells should be 4 (1 multi, 3 mismatch)");
        Assert.That(projectASmells.Count, Is.EqualTo(3), "ProjectA should have 3 smells (1 multi, 2 mismatch)");
        Assert.That(projectBSmells.Count, Is.EqualTo(1), "ProjectB should have 1 smell (1 mismatch)");
    }

    [Test]
    [Category("StructuralSmellType")] // sentinel:auto-category
    public async Task FindStructuralSmells_WithTypeFilter_ShouldOnlyReturnSpecificType()
    {
        // Act
        var multiTypeOnly = await _solutionStructureEngine.FindStructuralSmellsAsync(typeFilter: SolutionStructureEngine.StructuralSmellType.MultiType);
        var mismatchOnly = await _solutionStructureEngine.FindStructuralSmellsAsync(typeFilter: SolutionStructureEngine.StructuralSmellType.NameMismatch);

        // Assert
        Assert.That(multiTypeOnly.Count, Is.EqualTo(1));
        Assert.That(multiTypeOnly[0], Does.Contain("[MULTI_TYPE]"));
        
        Assert.That(mismatchOnly.Count, Is.EqualTo(3));
        Assert.That(mismatchOnly[0], Does.Contain("[NAME_MISMATCH]"));
    }

    [Test]
    [Category("MetricsEngine")] // sentinel:auto-category
    [Category("ProjectMetric")] // sentinel:auto-category
    [Category("SolutionMetrics")] // sentinel:auto-category
    public async Task GetSolutionMetrics_WithProjectFilter_ShouldOnlyReturnOneProject()
    {
        // Act
        var allMetrics = await _metricsEngine.GetSolutionMetricsAsync();
        var projectAMetrics = await _metricsEngine.GetSolutionMetricsAsync(projectName: "ProjectA");

        // Assert
        Assert.That(allMetrics.Projects.Count, Is.EqualTo(2));
        Assert.That(projectAMetrics.Projects.Count, Is.EqualTo(1));
        Assert.That(projectAMetrics.Projects[0].Name, Is.EqualTo("ProjectA"));
    }
}

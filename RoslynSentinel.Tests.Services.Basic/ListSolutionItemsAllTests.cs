// Coverage for ListSolutionItemsTool(kind: all) -> see docs/current/plan-orientation-breaker.md
// section 3. This is the aggregation option the orientation breaker's tripped-state message
// points agents at as a "browse everything" alternative to guessing SearchSolutionTextTool
// patterns: it returns projects + solutionItems + every project's files and dependencies in
// one call, without requiring projectName. kind=files/dependencies without projectName return every
// project's files or dependencies, grouped by project (the same ProjectFilesAndDependencies group).

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core.Data;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
public class ListSolutionItemsAllTests
{
    private static WorkspaceServiceSet BuildTools(IWorkspaceManager workspaceManager) =>
        RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspaceManager);

    private static InMemoryWorkspace CreateContosoOrders() => InMemoryWorkspace.CreateTwoProject(
        "ContosoOrders.Core",
        [("Helper.cs", "namespace TestProj;\n\npublic static class Helper\n{\n}\n")],
        "ContosoOrders.Tests",
        [("HelperTests.cs", "namespace TestProj.Tests;\n\npublic class HelperTests\n{\n}\n")]);

    [Test]
    public async Task ListSolutionItems_KindAll_DoesNotRequireProjectNameAsync()
    {
        using var workspace = InMemoryWorkspace.Create(("ContosoOrders.Core/Helper.cs", "namespace TestProj;\n\npublic static class Helper\n{\n}\n"));
        var workspaceTools = BuildTools(workspace.Manager);

        var result = await workspaceTools.WorkspaceManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.all);

        Assert.That(ServiceError.IsError(result), Is.False);
    }

    [Test]
    public async Task ListSolutionItems_KindAll_ReturnsEveryProjectWithFilesAndDependenciesAsync()
    {
        using var workspace = CreateContosoOrders();
        var workspaceTools = BuildTools(workspace.Manager);

        var result = await workspaceTools.WorkspaceManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.all);
        Assert.That(ServiceError.IsError(result), Is.False);

        var combined = (SolutionItemsAllResult)result;

        // Two projects, as in the ContosoOrders sample solution (ContosoOrders.Core, ContosoOrders.Tests).
        Assert.That(combined.Projects, Has.Count.EqualTo(2));
        Assert.That(combined.Projects.Select(p => p.Name), Is.EquivalentTo(new[] { "ContosoOrders.Core", "ContosoOrders.Tests" }));

        Assert.That(combined.ProjectDetails, Has.Count.EqualTo(2));
        foreach (var detail in combined.ProjectDetails)
        {
            Assert.That(detail.Files, Is.Not.Empty, $"expected at least one file for project '{detail.ProjectName}'");
            Assert.That(detail.Files, Is.Unique, $"files for project '{detail.ProjectName}' must be deduped");
            Assert.That(detail.Dependencies, Is.Not.Null);
        }
    }

    // Eval run 20261109-233953-684 T2: kind=files without projectName was refused with "projectName is required".
    [Test]
    public async Task ListSolutionItems_KindFilesWithoutProjectName_ReturnsEveryProjectsFilesGroupedByProjectAsync()
    {
        using var workspace = CreateContosoOrders();
        var workspaceTools = BuildTools(workspace.Manager);

        var result = await workspaceTools.WorkspaceManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.files);

        Assert.That(ServiceError.IsError(result), Is.False);
        var groups = (List<ProjectFilesAndDependencies>)result;
        Assert.That(groups.Select(g => g.ProjectName), Is.EquivalentTo(new[] { "ContosoOrders.Core", "ContosoOrders.Tests" }));
        foreach (var group in groups)
        {
            Assert.That(group.Files, Is.Not.Null.And.Not.Empty, $"files of '{group.ProjectName}'");
            Assert.That(group.Dependencies, Is.Null, "kind=files does not ask for dependencies");
            var single = await workspaceTools.WorkspaceManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.files, projectName: group.ProjectName);
            Assert.That(group.Files, Is.EquivalentTo((List<string>)single), "the grouped files equal the single-project list");
        }
    }

    [Test]
    public async Task ListSolutionItems_KindDependenciesWithoutProjectName_ReturnsEveryProjectsDependenciesGroupedByProjectAsync()
    {
        using var workspace = CreateContosoOrders();
        var workspaceTools = BuildTools(workspace.Manager);

        var result = await workspaceTools.WorkspaceManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.dependencies);

        Assert.That(ServiceError.IsError(result), Is.False);
        var groups = (List<ProjectFilesAndDependencies>)result;
        Assert.That(groups.Select(g => g.ProjectName), Is.EquivalentTo(new[] { "ContosoOrders.Core", "ContosoOrders.Tests" }));
        Assert.That(groups.All(g => g.Dependencies is not null && g.Files is null), Is.True);
    }

    [Test]
    public async Task ListSolutionItems_KindAll_MatchesUnionOfIndividualKindsAsync()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("ContosoOrders.Core/Helper.cs", "namespace TestProj;\n\npublic static class Helper\n{\n}\n"),
            ("ContosoOrders.Core/Caller.cs", "namespace TestProj;\n\npublic class Caller\n{\n}\n"));
        var workspaceTools = BuildTools(workspace.Manager);

        var allResult = await workspaceTools.WorkspaceManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.all);
        var combined = (SolutionItemsAllResult)allResult;

        var projectsResult = await workspaceTools.WorkspaceManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.projects);
        var projectsOnly = (List<ProjectInfoEntry>)projectsResult;
        Assert.That(combined.Projects.Select(p => p.Name), Is.EquivalentTo(projectsOnly.Select(p => p.Name)));

        foreach (var project in projectsOnly)
        {
            var filesResult = await workspaceTools.WorkspaceManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.files, projectName: project.Name);
            var filesOnly = (List<string>)filesResult;
            var detail = combined.ProjectDetails.Single(d => d.ProjectName == project.Name);
            Assert.That(detail.Files, Is.EquivalentTo(filesOnly));
        }
    }
}

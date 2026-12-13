using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.CompilationWarmup;

namespace RoslynSentinel.Tests;

[TestFixture]
public class CompilationWarmupEngineTests
{
    private static readonly string SolutionRoot = Path.Combine(Path.GetTempPath(), "CompilationWarmupEngineTests");

    [Test]
    public async Task Compilations_BuildsEveryProject()
    {
        var engine = new CompilationWarmupEngine();

        var result = await engine.RunAsync(ThreeChainedSolution(), CompilationWarmupDepth.Compilations, _ => { }, CancellationToken.None);

        Assert.That(result.ProjectsCompiled, Is.EqualTo(3));
        Assert.That(result.TreesBound, Is.EqualTo(0));
    }

    [Test]
    public async Task Models_BindsEveryTree()
    {
        var engine = new CompilationWarmupEngine();

        var result = await engine.RunAsync(ThreeChainedSolution(), CompilationWarmupDepth.Models, _ => { }, CancellationToken.None);

        // Three projects with two source files each: six syntax trees, each bound once.
        Assert.That(result.TreesBound, Is.EqualTo(6));
    }

    [Test]
    public async Task DepthOff_DoesNothing()
    {
        var engine = new CompilationWarmupEngine();
        var stages = new List<CompilationWarmupState>();

        var result = await engine.RunAsync(ThreeChainedSolution(), CompilationWarmupDepth.Off, stages.Add, CancellationToken.None);

        Assert.That(result, Is.EqualTo(new CompilationWarmupResult(0, 0, 0, 0)));
        Assert.That(stages, Is.Empty);
    }

    [Test]
    public void OrderProjects_ListsReferencesFirst()
    {
        var solution = ThreeChainedSolution();

        var ordered = CompilationWarmupEngine.OrderProjects(solution).ToList();

        Assert.That(ordered, Has.Count.EqualTo(3));
        foreach (var projectId in ordered)
        {
            var project = solution.GetProject(projectId)!;
            var position = ordered.IndexOf(projectId);
            foreach (var reference in project.ProjectReferences)
            {
                var referencePosition = ordered.IndexOf(reference.ProjectId);
                Assert.That(referencePosition, Is.GreaterThanOrEqualTo(0), $"{project.Name} references a project missing from the order");
                Assert.That(referencePosition, Is.LessThan(position), $"{project.Name} must follow the project it references");
            }
        }
    }

    [Test]
    public async Task Cancelled_Throws()
    {
        var engine = new CompilationWarmupEngine();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.CatchAsync<OperationCanceledException>(async () =>
            await engine.RunAsync(ThreeChainedSolution(), CompilationWarmupDepth.Models, _ => { }, cancellation.Token));
    }

    // Declared in reverse dependency order (App -> Domain -> Core) so the ordering test is not satisfied by declaration order.
    private static Solution ThreeChainedSolution() => TestSolutionBuilder.CreateSolution(
        SolutionRoot,
        new TestProjectSpec("App", ["Domain"], TwoFiles("App")),
        new TestProjectSpec("Domain", ["Core"], TwoFiles("Domain")),
        new TestProjectSpec("Core", [], TwoFiles("Core")));

    private static IReadOnlyList<TestSourceFile> TwoFiles(string name) =>
    [
        new TestSourceFile($"{name}1.cs", $"public class {name}1 {{ }}"),
        new TestSourceFile($"{name}2.cs", $"public class {name}2 {{ }}"),
    ];
}

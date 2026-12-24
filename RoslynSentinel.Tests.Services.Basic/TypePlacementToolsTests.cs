using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Tests for TypePlacementService over an in-memory workspace: typed result fields and placement values for
/// type_consumers and suggest_type_placement, plus structured error codes for unknown projects, invalid kinds and an
/// empty project list.
/// </summary>
[TestFixture]
public class TypePlacementToolsTests
{
    private FakeWorkspaceManager _workspaceManager;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceManager.SetTestSolution(BuildSolution());
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private static Solution BuildSolution() =>
        TestSolutionBuilder.CreateSolution(
            @"C:\fake\root",
            new TestProjectSpec("ProjA", [], [new TestSourceFile("A.cs", "namespace Alpha; public class Shared { } public class Orphan { }")]),
            new TestProjectSpec("ProjB", ["ProjA"], [new TestSourceFile("B.cs", "namespace Beta; public class UsesShared { public Alpha.Shared Item = new Alpha.Shared(); }")]),
            new TestProjectSpec("ProjC", ["ProjA"], [new TestSourceFile("C.cs", "namespace Gamma; public class AlsoUsesShared { public Alpha.Shared Item = new Alpha.Shared(); }")]));

    [Test]
    [Description("type_consumers on an unknown project returns a NotFound error")]
    public async Task TypeConsumers_UnknownProject_ReturnsNotFoundError()
    {
        var tool =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.TypePlacementService>(_workspaceManager);

        var result = await TestCall.Run(() => tool.TypeConsumersAsync("NoSuchProject", kinds: null, includeTests: false, treatAsTestProjects: null, progress: null, cancellationToken: default));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Description("type_consumers with a method kind returns an InvalidArgument error")]
    public async Task TypeConsumers_InvalidKind_ReturnsInvalidArgument()
    {
        var tool =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.TypePlacementService>(_workspaceManager);

        var result = await TestCall.Run(() => tool.TypeConsumersAsync(
            "ProjA",
            kinds: [ListAllKind.method],
            includeTests: false,
            treatAsTestProjects: null,
            progress: null,
            cancellationToken: default));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    [Description("type_consumers on ProjA returns typed groups and type rows with Stays and Unused placements")]
    public async Task TypeConsumers_ValidProject_ReturnsGroupsAndTypesWithPlacementEnum()
    {
        var tool =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.TypePlacementService>(_workspaceManager);

        var result = await TestCall.Run(() => tool.TypeConsumersAsync("ProjA", kinds: null, includeTests: false, treatAsTestProjects: null, progress: null, cancellationToken: default));

        Assert.That(result.IsError, Is.False);
        var data = result.SuccessData!;
        Assert.That(data.Project, Is.EqualTo("ProjA"));
        Assert.That(data.TypeCount, Is.EqualTo(2));
        Assert.That(data.Types.Any(t => t.TypeName == "Alpha.Shared" && t.Placement == Placement.Stays), Is.True);
        Assert.That(data.Types.Any(t => t.TypeName == "Alpha.Orphan" && t.Placement == Placement.Unused), Is.True);
        Assert.That(data.Groups.Count, Is.EqualTo(2));
        Assert.That(data.Groups.Any(g => g.Placement == Placement.Stays && g.TypeCount == 1), Is.True);
        Assert.That(data.Groups.Any(g => g.Placement == Placement.Unused && g.TypeCount == 1), Is.True);
    }

    [Test]
    [Description("suggest_type_placement for two projects that both reference the shared type suggests ProjA")]
    public async Task SuggestTypePlacement_TwoProjectsReferencingShared_ReturnsShared()
    {
        var tool =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.TypePlacementService>(_workspaceManager);

        var result = await TestCall.Run(() => tool.SuggestTypePlacementAsync(
            projects: ["ProjB", "ProjC"], cancellationToken: default));

        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData!.PlacementCandidates, Is.Not.Empty);
        Assert.That(result.SuccessData!.PlacementCandidates, Does.Contain("ProjA"));
    }

    [Test]
    [Description("suggest_type_placement with an unknown project in the list returns a NotFound error")]
    public async Task SuggestTypePlacement_UnknownProject_ReturnsNotFoundError()
    {
        var tool =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.TypePlacementService>(_workspaceManager);

        var result = await TestCall.Run(() => tool.SuggestTypePlacementAsync(
            projects: ["ProjB", "NoSuchProject"], cancellationToken: default));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Description("suggest_type_placement with an empty project list returns an InvalidArgument error")]
    public async Task SuggestTypePlacement_EmptyList_ReturnsInvalidArgument()
    {
        var tool =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.TypePlacementService>(_workspaceManager);

        var result = await TestCall.Run(() => tool.SuggestTypePlacementAsync(
            projects: [], cancellationToken: default));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }
}

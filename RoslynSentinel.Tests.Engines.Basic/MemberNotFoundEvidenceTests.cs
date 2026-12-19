using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;

#pragma warning disable CS8618

using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Member(replace) and Member(remove) on an unknown name throw NotFoundException whose facts
/// name the file searched and the nearest declared members as read targets
/// (ReadTargetHint facts from MemberNotFoundDetail.DescribeAsync).
/// </summary>
[TestFixture]
[Category("MemberRefactoringEngine")] // sentinel:auto-category
public class MemberNotFoundEvidenceTests
{
    private IWorkspaceManager _workspaceManager;
    private MemberEditEngine _memberEditEngine;
    private SymbolNavigationEngine _symbolNavigationEngine;

    private const string WidgetSource = """
namespace TestProj;
public class Widget
{
    public int Count { get; set; }
    public void Render() { }
    public void RenderAll() { }
}
""";

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _symbolNavigationEngine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        _memberEditEngine = global::RoslynSentinel.Tests.Support.Basic.TestEngines.MemberEditEngine(_workspaceManager);
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { ("Widget.cs", WidgetSource) }));
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private static void AssertNearestReadTargets(NotFoundException ex)
    {
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Member));
        var reads = ex.Facts.OfType<ReadTargetHint>().ToList();
        Assert.That(reads.Select(r => r.MemberName), Does.Contain("Render"), "the nearest declared member is a read target");
        Assert.That(reads.All(r => Path.GetFileName(r.FilePath) == "Widget.cs"), Is.True, "every read target names the file searched");
    }

    [Test]
    public async Task Member_ReplaceUnknownName_NotFoundNamesFileContainerAndNearestMembers()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _memberEditEngine.ReplaceMemberAsync("Widget.cs", "Rendr", "public void Rendr() { }"));

        AssertNearestReadTargets(ex!);
    }

    [Test]
    public async Task Member_RemoveUnknownName_NotFoundNamesFileContainerAndNearestMembers()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _memberEditEngine.RemoveMemberAsync("Widget.cs", "Rendr"));

        AssertNearestReadTargets(ex!);
    }
}

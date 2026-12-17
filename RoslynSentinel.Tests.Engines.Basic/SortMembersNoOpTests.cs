using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EditApplication;

using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("MemberRefactoringEngine")]
public class SortMembersNoOpTests
{
    private FakeWorkspaceManager _workspaceManager = null!;
    private MemberEditEngine _memberEditEngine = null!;
    private SymbolNavigationEngine _symbolNavigationEngine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _symbolNavigationEngine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        _memberEditEngine = global::RoslynSentinel.Tests.Support.Basic.TestEngines.MemberEditEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    public async Task SortMembers_AlreadySorted_ReturnsAlreadyInTargetState_UnchangedText()
    {
        const string source = @"
public class Sorted
{
    private string _name;
    public void Save() { }
}
";
        SetSource(source, "Sorted.cs");

        var result = await _memberEditEngine.SortMembersAsync("Sorted.cs", "Sorted");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.AlreadyInTargetState));
        Assert.That(result.UpdatedText, Is.EqualTo(source));
    }

    [Test]
    public async Task SortMembers_RunTwice_SecondRunIsAlreadyInTargetState()
    {
        SetSource(@"
public class Repo
{
    public void Save() { }
    private string _name;
}
", "Repo.cs");

        var first = await _memberEditEngine.SortMembersAsync("Repo.cs", "Repo");
        SetSource(first.UpdatedText, "Repo.cs");

        var second = await _memberEditEngine.SortMembersAsync("Repo.cs", "Repo");

        Assert.That(first.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(second.Outcome, Is.EqualTo(EditOutcome.AlreadyInTargetState));
        Assert.That(second.UpdatedText, Is.EqualTo(first.UpdatedText));
    }
}

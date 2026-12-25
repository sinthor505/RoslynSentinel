using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Core;

/// <summary>
/// The member-read scenario map (Q31/Q34): what <c>ReadMemberSourceAsync</c> returns for the name <c>Widget</c> with
/// <c>preferredTarget</c> omitted (the strict column) and <c>class</c> (the class column).
/// </summary>
[TestFixture]
[Category("SymbolNavigationEngine")]
public class MemberReadScenarioTests
{
    private const string FileName = "Widgets.cs";

    private const string OwnConstructorsOnly = "public class Widget { public Widget() { } public Widget(int x) { } }";
    private const string OneConstructor = "public class Widget { public Widget() { } }";
    private const string NoConstructor = "public class Widget { public int Size; }";
    private const string TypeAndProperty = "public class Widget { }\npublic class Other { public int Widget { get; set; } }";
    private const string TypeAndMethod = "public class Widget { }\npublic class Other { public void Widget() { } }";
    private const string TwoArities = "public class Widget { }\npublic class Widget<T> { }";
    private const string TwoProperties = "public class A { public int Widget => 1; }\npublic class B { public int Widget => 2; }";
    private const string TopLevelAndNested = "public class Widget { }\npublic class Outer { public class Widget { } }";

    private IWorkspaceManager _workspaceManager = null!;
    private SymbolNavigationEngine _engine = null!;

    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    // Row 1: the type wins over its own constructors, and the pick is disclosed.
    [TestCase(null)]
    [TestCase(PreferredTarget.@class)]
    public async Task Row1_TypeWithOwnConstructorsOnly_ReturnsTheTypeWithSelectionAsync(PreferredTarget? preferredTarget)
    {
        var info = await ReadAsync(OwnConstructorsOnly, preferredTarget);

        Assert.That(info.Kind, Is.EqualTo("class"));
        Assert.That(info.Selection?.Rule, Is.EqualTo(SelectionRules.TypeOverOwnConstructor));
        Assert.That(info.Selection!.Others, Has.Count.EqualTo(2));
    }

    [TestCase(null)]
    [TestCase(PreferredTarget.@class)]
    public async Task Row1_TypeWithoutAConstructor_ReturnsTheTypeWithoutSelectionAsync(PreferredTarget? preferredTarget)
    {
        var info = await ReadAsync(NoConstructor, preferredTarget);

        Assert.That(info.Kind, Is.EqualTo("class"));
        Assert.That(info.Selection, Is.Null);
    }

    // Rows 2 and 3, strict column; rows 4, 5 and 6, strict column.
    [TestCase(TypeAndProperty)]
    [TestCase(TypeAndMethod)]
    [TestCase(TwoArities)]
    [TestCase(TwoProperties)]
    [TestCase(TopLevelAndNested)]
    public Task Rows2To6_Omitted_IsAmbiguousWithTwoRowsAsync(string source) => AssertAmbiguousAsync(source, null, 2);

    // Rows 4, 5 and 6, class column: two types, or no type at all.
    [TestCase(TwoArities)]
    [TestCase(TwoProperties)]
    [TestCase(TopLevelAndNested)]
    public Task Rows4To6_Class_IsAmbiguousWithTwoRowsAsync(string source) => AssertAmbiguousAsync(source, PreferredTarget.@class, 2);

    // Rows 2 and 3, class column; row 8 is row 2 with an explicit preferredTarget: class.
    [TestCase(TypeAndProperty)]
    [TestCase(TypeAndMethod)]
    public async Task Rows2And3And8_Class_ReturnsTheTypeWithSelectionAsync(string source)
    {
        var info = await ReadAsync(source, PreferredTarget.@class);

        Assert.That(info.Kind, Is.EqualTo("class"));
        Assert.That(info.MemberStartLine, Is.EqualTo(1));
        Assert.That(info.Selection?.Rule, Is.EqualTo(SelectionRules.TypeOverMembers));
        Assert.That(info.Selection!.Others, Has.Count.EqualTo(1));
    }

    // Row 7.
    [Test]
    public async Task Row7_PreferredTargetConstructor_ReturnsTheConstructorAsync()
    {
        var info = await ReadAsync(OneConstructor, PreferredTarget.constructor);

        Assert.That(info.Kind, Is.EqualTo("constructor"));
        Assert.That(info.Selection, Is.Null);
    }

    [Test]
    public async Task SnippetInsideAConstructor_Omitted_ReturnsThatConstructorAsync()
    {
        SetSource(OwnConstructorsOnly);

        var info = await _engine.ReadMemberSourceAsync(FileName, "Widget", contextSnippet: "public Widget(int x)");

        Assert.That(info!.Kind, Is.EqualTo("constructor"));
    }

    [Test]
    public async Task PreferredTargetConstructor_TwoConstructors_RowsAskForTheConstructorAsync()
    {
        SetSource(OwnConstructorsOnly);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
            async () => await _engine.ReadMemberSourceAsync(FileName, "Widget", preferredTarget: PreferredTarget.constructor));

        Assert.That(ex!.Candidates, Has.Count.EqualTo(2));
        Assert.That(ex.Candidates!.SelectMany(c => c.Selections ?? []).Select(s => s.PreferredTarget), Is.Not.Empty.And.All.EqualTo(nameof(PreferredTarget.constructor)));
    }

    [Test]
    public Task InterfaceMemberAndClassMember_Omitted_IsAmbiguousAsync()
        => AssertAmbiguousAsync("public interface IThing { void Widget(); }\npublic class Thing : IThing { public void Widget() { } }", null, 2);

    private void SetSource(string source)
        => _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(FileName, source)]));

    private async Task<SymbolNavigationEngine.MemberSourceInfo> ReadAsync(string source, PreferredTarget? preferredTarget)
    {
        SetSource(source);
        var info = await _engine.ReadMemberSourceAsync(FileName, "Widget", preferredTarget: preferredTarget);
        return info!;
    }

    private async Task AssertAmbiguousAsync(string source, PreferredTarget? preferredTarget, int rows)
    {
        SetSource(source);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
            async () => await _engine.ReadMemberSourceAsync(FileName, "Widget", preferredTarget: preferredTarget));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates, Has.Count.EqualTo(rows));
    }
}

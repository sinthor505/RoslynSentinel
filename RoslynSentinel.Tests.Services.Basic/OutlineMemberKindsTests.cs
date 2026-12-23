// Coverage for the event, indexer, operator, conversion, destructor and delegate outline kinds in GetFileOutline and ListAll.

using System.IO;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Core.Data;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WorkspaceTools")]
public class OutlineMemberKindsTests
{
    private const string ProjectCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n";

    private const string Source = """
namespace Shapes;

public delegate void TopLevelHandler(int x);

public class Money
{
    public event System.EventHandler? Changed;
    public event System.EventHandler Renamed { add { } remove { } }
    public int this[int i] => i;
    public static Money operator +(Money a, Money b) => a;
    public static implicit operator int(Money m) => 0;
    ~Money() { }
    public delegate void NestedHandler(string s);
}
""";

    private string _dir = string.Empty;
    private IWorkspaceManager _workspaceManager = null!;
    private WorkspaceReadNavigationService _impl = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "OutlineMemberKindsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "ShapeProj"));
        File.WriteAllText(Path.Combine(_dir, "ShapeProj", "ShapeProj.csproj"), ProjectCsproj);

        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _impl = TestTools.Create<WorkspaceReadNavigationService>(_workspaceManager);

        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "ShapeProj",
            Path.Combine(_dir, "ShapeProj", "ShapeProj.csproj"),
            [("Money.cs", Source, Path.Combine(_dir, "ShapeProj", "Money.cs"))]);

        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static IReadOnlyList<SolutionSymbolEntry> EntriesOf(SentinelCallToolResult<object> result) =>
        ((SymbolListResult)result.SuccessData!).Symbols;

    [Test]
    public async Task GetFileOutline_ListsTheSixKindsAsMembersOfTheirTypeAsync()
    {
        var filePath = Path.Combine(_dir, "ShapeProj", "Money.cs");

        var result = await TestCall.Run(() => _impl.GetFileOutline(reason: "test message", filePath: filePath, containingType: null, kind: ListAllKind.all));

        Assert.That(result.IsError, Is.False);
        var members = result.SuccessData!.Types.Single(t => t.Name == "Money").Members.Select(m => (m.Kind, m.Name)).ToList();
        Assert.That(members, Is.SupersetOf(new[]
        {
            ("event", "Changed"),
            ("event", "Renamed"),
            ("indexer", "this"),
            ("operator", "operator +"),
            ("conversion", "implicit operator int"),
            ("destructor", "~Money"),
            ("delegate", "NestedHandler"),
        }));
    }

    [TestCase(ListAllKind.@event, "event", "Changed")]
    [TestCase(ListAllKind.indexer, "indexer", "this")]
    [TestCase(ListAllKind.@operator, "operator", "operator +")]
    [TestCase(ListAllKind.conversion, "conversion", "implicit operator int")]
    [TestCase(ListAllKind.destructor, "destructor", "~Money")]
    [TestCase(ListAllKind.@delegate, "delegate", "NestedHandler")]
    public async Task GetFileOutline_KindFilter_KeepsOnlyThatKindAsync(ListAllKind kind, string expectedKind, string expectedName)
    {
        var filePath = Path.Combine(_dir, "ShapeProj", "Money.cs");

        var result = await TestCall.Run(() => _impl.GetFileOutline(reason: "test message", filePath: filePath, containingType: null, kind: kind));

        Assert.That(result.IsError, Is.False);
        var members = result.SuccessData!.Types.SelectMany(t => t.Members).ToList();
        Assert.That(members, Is.Not.Empty);
        Assert.That(members.All(m => m.Kind == expectedKind), Is.True);
        Assert.That(members.Select(m => m.Name), Does.Contain(expectedName));
    }

    [TestCase(ListAllKind.@event, "event", new[] { "Changed", "Renamed" })]
    [TestCase(ListAllKind.indexer, "indexer", new[] { "this" })]
    [TestCase(ListAllKind.@operator, "operator", new[] { "operator +" })]
    [TestCase(ListAllKind.conversion, "conversion", new[] { "implicit operator int" })]
    [TestCase(ListAllKind.destructor, "destructor", new[] { "~Money" })]
    [TestCase(ListAllKind.@delegate, "delegate", new[] { "TopLevelHandler", "NestedHandler" })]
    public async Task ListAll_KindFilter_ReturnsRowsOfThatKindAsync(ListAllKind kind, string expectedKind, string[] expectedNames)
    {
        var result = await TestCall.Run(() => _impl.ListAll(reason: "test message", kind: kind));

        Assert.That(result.IsError, Is.False);
        var entries = EntriesOf(result);
        Assert.That(entries.All(e => e.Kind == expectedKind), Is.True);
        Assert.That(entries.Select(e => e.Name), Is.EquivalentTo(expectedNames));
    }

    [Test]
    public async Task ListAll_Delegate_ContainerIsNamespaceOrDeclaringTypeAsync()
    {
        var result = await TestCall.Run(() => _impl.ListAll(reason: "test message", kind: ListAllKind.@delegate));

        Assert.That(result.IsError, Is.False);
        var byName = EntriesOf(result).ToDictionary(e => e.Name, e => e.Container);
        Assert.That(byName["TopLevelHandler"], Is.EqualTo("Shapes"));
        Assert.That(byName["NestedHandler"], Is.EqualTo("Money"));
    }
}

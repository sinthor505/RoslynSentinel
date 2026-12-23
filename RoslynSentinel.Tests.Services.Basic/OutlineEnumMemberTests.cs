// Coverage for enum member names in GetFileOutline and ListAll. Members are listed as Type.Member
// so a model reading the outline never retypes the member alone; ListAll's nameFilter still finds
// the row by the bare member name, and by the qualified name.

using System.IO;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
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
public class OutlineEnumMemberTests
{
    private const string ProjectCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n";
    private const string ShippingSource = "public enum ShippingKinds { Standard, Overnight, TwoDay }";

    private string _dir = string.Empty;
    private IWorkspaceManager _workspaceManager = null!;
    private WorkspaceReadNavigationService _impl = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "OutlineEnumMemberTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "ShipProj"));
        File.WriteAllText(Path.Combine(_dir, "ShipProj", "ShipProj.csproj"), ProjectCsproj);

        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _impl = TestTools.Create<WorkspaceReadNavigationService>(_workspaceManager);

        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "ShipProj",
            Path.Combine(_dir, "ShipProj", "ShipProj.csproj"),
            [("ShippingKinds.cs", ShippingSource, Path.Combine(_dir, "ShipProj", "ShippingKinds.cs"))]);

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
    public async Task GetFileOutline_EnumMembers_AreListedQualifiedAsync()
    {
        var filePath = Path.Combine(_dir, "ShipProj", "ShippingKinds.cs");

        var result = await TestCall.Run(() => _impl.GetFileOutline(reason: "test message", filePath: filePath, containingType: null, kind: ListAllKind.all));

        Assert.That(result.IsError, Is.False);
        var enumType = result.SuccessData!.Types.Single(t => t.Kind == "enum" && t.Name == "ShippingKinds");
        var members = enumType.Members.Where(s => s.Kind == "enum member").ToList();
        Assert.That(members.Select(m => m.Name), Is.EquivalentTo(new[] { "ShippingKinds.Standard", "ShippingKinds.Overnight", "ShippingKinds.TwoDay" }));
        Assert.That(enumType.Kind, Is.EqualTo("enum"));
    }

    [Test]
    public async Task ListAll_EnumMemberBareNameFilter_StillFindsQualifiedRowAsync()
    {
        var bare = await TestCall.Run(() => _impl.ListAll(reason: "test message", kind: ListAllKind.enumMember, nameFilter: "Overnight", exactMatch: true));

        Assert.That(bare.IsError, Is.False);
        var bareEntries = EntriesOf(bare);
        Assert.That(bareEntries, Has.Count.EqualTo(1));
        Assert.That(bareEntries[0].Name, Is.EqualTo("ShippingKinds.Overnight"));

        var qualified = await TestCall.Run(() => _impl.ListAll(reason: "test message", kind: ListAllKind.enumMember, nameFilter: "ShippingKinds.Overnight", exactMatch: true));

        Assert.That(qualified.IsError, Is.False);
        Assert.That(EntriesOf(qualified).Select(e => e.Name).ToList(), Is.EqualTo(new[] { "ShippingKinds.Overnight" }));
    }
}

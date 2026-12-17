// Wire shape of GetTypeInfo include=both: the named TypeInfoResult keeps the keys of the object it replaced.

using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tests;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WorkspaceTools")]
public class TypeInfoResultTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private SymbolNavigationService _impl = null!;

    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _impl = new SymbolNavigationService(
            TestTools.Create<SymbolNavigationEngine>(_workspaceManager),
            TestTools.Create<ImpactAnalyzer>(_workspaceManager),
            _workspaceManager,
            NullLogger<SymbolNavigationService>.Instance);

        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            [("Widget.cs", "public class Widget { public void Spin() { } }")]));
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public async Task Wire_KeepsHierarchyAndMembersKeys()
    {
        var result = await TestCall.Run(() => _impl.GetTypeInfo(reason: "wire shape test", typeName: "Widget"));

        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData, Is.InstanceOf<TypeInfoResult>());

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize(result.SuccessData, McpJsonUtilities.DefaultOptions));
        string[] keys = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(keys, Is.EquivalentTo(new[] { "hierarchy", "members" }));
        Assert.That(doc.RootElement.GetProperty("members").ValueKind, Is.EqualTo(JsonValueKind.Array));
    }
}

using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("McpToolSearchTools")]
public class McpToolSearchToolTests
{
    private static readonly string[] ActiveClasses = ["WorkspaceTools"];

    private static ActiveToolSurface Surface()
    {
        var none = new HashSet<string>();
        return new ActiveToolSurface("test", none, none, none, new HashSet<string>(ActiveClasses));
    }

    private static ToolRegistry Registry() =>
        new(new ServiceCollection().BuildServiceProvider(), [new ToolSurfaceStartupRequest(DeclaredToolCatalog.Instance.ToolClassTypes.ToArray())]);

    private static McpToolSearchResult Call(
        McpToolSearchMode mode,
        string? toolNames = null,
        string? nameFilter = null,
        ToolRegistry? registry = null) =>
        new McpToolSearchTools(Surface(), registry ?? Registry())
            .McpToolSearchTool("test reason", mode, toolNames, nameFilter);

    [Test]
    public void ShowList_ReturnsEveryDeclaredToolWithActiveFlag()
    {
        var result = Call(McpToolSearchMode.showList);

        var tools = result.Tools!;
        var declared = McpToolSchemaPatcher.DiscoverAllDeclaredTools(AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name?.StartsWith("RoslynSentinel", StringComparison.Ordinal) == true)
            .ToArray()).Count();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(tools, Has.Count.EqualTo(declared));
            Assert.That(tools.Single(t => t.Name == "Build").ActiveForThisMode, Is.True);
            Assert.That(tools.Single(t => t.Name == "Git").ActiveForThisMode, Is.False);
            Assert.That(tools.Single(t => t.Name == ToolSurfaceNames.SearchTool).ActiveForThisMode, Is.True);
            Assert.That(result.Schemas, Is.Null);
        }
    }

    [Test]
    public void ShowList_NameFilter_NarrowsRows()
    {
        var result = Call(McpToolSearchMode.showList, nameFilter: "gittools");

        var tools = result.Tools!;
        Assert.That(tools, Is.Not.Empty);
        Assert.That(tools.Select(t => t.ClassName), Has.All.EqualTo("GitTools"));
    }

    [Test]
    public void ShowSchemas_InactiveTool_ReturnsServedSchema()
    {
        var registry = Registry();

        var result = Call(McpToolSearchMode.showSchemas, "Git", registry: registry);

        var schema = result.Schemas!.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(schema.Name, Is.EqualTo("Git"));
            Assert.That(schema.InputSchema.GetRawText(), Is.EqualTo(registry.Find("Git")!.ProtocolTool.InputSchema.GetRawText()));
            Assert.That(schema.Active, Is.False);
            Assert.That(schema.EnabledBy, Is.Not.Null.And.Not.Empty);
            Assert.That(result.UnknownNames, Is.Null);
        }
    }

    [Test]
    public void ShowSchemas_UnknownName_ReturnsSuggestions()
    {
        var result = Call(McpToolSearchMode.showSchemas, "Buidl");

        var unknown = result.UnknownNames!.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(unknown.Name, Is.EqualTo("Buidl"));
            Assert.That(unknown.Suggestions, Does.Contain("Build"));
            Assert.That(result.Schemas, Is.Empty);
        }
    }

    [Test]
    public void ShowSchemas_MoreThanCap_Refuses()
    {
        var names = string.Join(",", Enumerable.Range(0, McpToolSearchTools.MaxSchemaNames + 1).Select(i => "Tool" + i));

        var refusal = Assert.Throws<InvalidArgumentException>(() => Call(McpToolSearchMode.showSchemas, names));

        Assert.That(refusal!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [TestCase(McpToolSearchMode.showList, "Git", null)]
    [TestCase(McpToolSearchMode.showSchemas, "Git", "Git")]
    [TestCase(McpToolSearchMode.showSchemas, null, "Git")]
    [TestCase(McpToolSearchMode.showSchemas, null, null)]
    public void WrongParameterForMode_Refuses(McpToolSearchMode mode, string? toolNames, string? nameFilter)
    {
        var refusal = Assert.Throws<InvalidArgumentException>(() => Call(mode, toolNames, nameFilter));

        Assert.That(refusal!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public void IsCallable_IsTrueForTheSearchTool_WithoutItsClassBeingActive()
    {
        Assert.That(Surface().IsCallable(ToolSurfaceNames.SearchTool), Is.True);
    }
}

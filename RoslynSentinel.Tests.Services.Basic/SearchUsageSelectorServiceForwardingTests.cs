using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>Search passes symbolKind to the usage modes.</summary>
[TestFixture]
[Category("WorkspaceTools")]
public class SearchUsageSelectorServiceForwardingTests
{
    private const string Source = """
        namespace ContosoOrders.Core;
        public class WithMethod { public void Item() { } }
        public class WithProperty { public int Item { get; set; } }
        public class Consumer
        {
            public void CallMethod(WithMethod target) { target.Item(); }
            public int ReadProperty(WithProperty target) => target.Item;
        }
        """;

    [TestCase(SymbolKindFilter.method, "CallMethod")]
    [TestCase(SymbolKindFilter.property, "ReadProperty")]
    public async Task Search_SymbolKind_ReachesUsageSearch(SymbolKindFilter symbolKind, string expectedCaller)
    {
        using var solution = ContosoOrdersInMemory.Create([("Usage.cs", Source)], []);
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(solution.Manager);

        var result = await tools.Search.Search(
            reason: "search symbolKind reaches the usage search",
            mode: SearchMode.callers,
            query: "Item",
            symbolKind: symbolKind, fileGlob: null, maxResults: 200, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default);

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (CallersSearchResult)result;
        Assert.That(data.Callers.Select(c => c.CallerMethod), Is.EqualTo(new[] { expectedCaller }));
        Assert.That((data.OtherData ?? []).Where(i => i.Source == OtherDataItem.Sources.Search), Is.Empty);
    }
}

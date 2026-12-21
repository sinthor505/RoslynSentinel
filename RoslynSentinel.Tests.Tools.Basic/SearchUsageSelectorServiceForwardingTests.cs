using RoslynSentinel.Common;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Tools.Basic;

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
        var tools = TestTools.WorkspaceTools(solution.Manager);

        var result = await TestCall.Run(() => tools.SearchSolutionTool(
            reason: "search symbolKind reaches the usage search",
            SearchMode.callers,
            query: "Item",
            symbolKind: symbolKind));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        var data = (CallersSearchResult)result.SuccessData!;
        Assert.That(data.Callers.Select(c => c.CallerMethod), Is.EqualTo(new[] { expectedCaller }));
        Assert.That((data.OtherData ?? []).Where(i => i.Source == OtherDataItem.Sources.Search), Is.Empty);
    }
}

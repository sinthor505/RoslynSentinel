// Pins that both lists of ReferencesSearchResult stay in the paged sequence.

using System.Text.Json;

using ModelContextProtocol;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Server.Advanced.Paging;
using RoslynSentinel.Services.Core.Navigation;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("WorkspaceTools")]
public class SearchResultPagingTests
{
    private static readonly List<CallerInfo> Callers = [new("Run", "Svc", "src/Svc.cs", 12, "DoWork();")];

    private static readonly List<ImplementationInfo> Implementations =
    [
        new("Impl", "src/Impl.cs", 4, "class"),
        new("Generated", null, null, "class"),
    ];

    private static readonly ListSummary Summary = SummarizeListResult.Build(new[] { "src/Svc.cs" }, p => p);

    [Test]
    public void ReferencesSearchResult_PagesBothLists()
    {
        object envelope = new { successData = new ReferencesSearchResult(Callers, Implementations, Summary) };
        var node = JsonSerializer.SerializeToNode(envelope, McpJsonUtilities.DefaultOptions)!.AsObject();

        SequenceDescriptor sequence = SequencePager.ResolveSequence(node, typeof(ReferencesSearchResult), McpJsonUtilities.DefaultOptions);

        Assert.That(sequence.Paths, Is.EqualTo(new[] { "successData.callers", "successData.implementations" }));
    }
}

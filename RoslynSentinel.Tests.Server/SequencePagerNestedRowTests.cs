using System.Text.Json;
using System.Text.Json.Nodes;

using ModelContextProtocol;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Server.Advanced.Paging;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// <see cref="SequencePager"/> nested-row expansion (budgetChars above 0): a list whose row is too big for the page is
/// replaced by the nested arrays of its rows. Hand-built envelopes; nothing here touches the marshaller.
/// </summary>
[TestFixture]
[Category("SequencePager")]
public class SequencePagerNestedRowTests
{
    private static readonly JsonSerializerOptions Wire = McpJsonUtilities.DefaultOptions;

    private const int Budget = 2000;

    // ---- helpers ----

    private sealed record NestedRowsResult
    {
        [ResultRecords]
        public List<string> Types { get; set; } = [];
    }

    private static JsonObject Rec(string prefix, int i) => new()
    {
        ["id"] = prefix + i.ToString("D4"),
        ["file"] = "src/Some/Path/File" + i.ToString("D4") + ".cs",
        ["line"] = 100 + (i % 800),
    };

    private static JsonArray Recs(string prefix, int count)
    {
        var array = new JsonArray();
        for (int i = 0; i < count; i++)
        {
            array.Add(Rec(prefix, i));
        }

        return array;
    }

    /// <summary>Rows of a types list, each with a nested members array of the given size.</summary>
    private static JsonArray TypeRows(int rows, int membersPerRow)
    {
        var array = new JsonArray();
        for (int i = 0; i < rows; i++)
        {
            array.Add(new JsonObject
            {
                ["name"] = "Type" + i,
                ["members"] = Recs("m" + i, membersPerRow),
            });
        }

        return array;
    }

    private static JsonObject Envelope(JsonObject successData) => new()
    {
        ["isError"] = false,
        ["statusMessage"] = "pinned status",
        ["successData"] = successData,
    };

    private static SequenceDescriptor Resolve(JsonObject envelope, int budgetChars, Type? type = null) =>
        SequencePager.ResolveSequence(envelope, type, Wire, budgetChars: budgetChars);

    // ---- tests ----

    [Test]
    public void OversizeRow_PagesNestedArray()
    {
        JsonObject envelope = Envelope(new JsonObject { ["types"] = TypeRows(2, 40) });

        SequenceDescriptor sequence = Resolve(envelope, Budget);

        Assert.That(sequence.Paths, Is.EqualTo(new[] { "successData.types[0].members", "successData.types[1].members" }));
        Assert.That(sequence.Order, Is.EqualTo(PagingOrder.Linear));
    }

    [Test]
    public void RowsWithinRoom_PagesTopLevelRows()
    {
        JsonObject envelope = Envelope(new JsonObject { ["types"] = TypeRows(5, 2) });

        SequenceDescriptor sequence = Resolve(envelope, 5000);

        Assert.That(sequence.Paths, Is.EqualTo(new[] { "successData.types" }));
        Assert.That(sequence.Order, Is.EqualTo(PagingOrder.Interleaved));
    }

    [Test]
    public void ResultRecordsList_OversizeRow_Expands()
    {
        JsonObject envelope = Envelope(new JsonObject { ["types"] = TypeRows(2, 40) });

        SequenceDescriptor sequence = Resolve(envelope, Budget, typeof(NestedRowsResult));

        Assert.That(sequence.Paths, Is.EqualTo(new[] { "successData.types[0].members", "successData.types[1].members" }));
        Assert.That(sequence.Order, Is.EqualTo(PagingOrder.Linear));
    }

    [Test]
    public void BaseOverBudget_DoesNotExpand()
    {
        // Each row's own text is over the budget without its nested array, so the guard keeps the list whole.
        var rows = new JsonArray();
        for (int i = 0; i < 2; i++)
        {
            rows.Add(new JsonObject
            {
                ["name"] = new string('x', 1500),
                ["members"] = Recs("m" + i, 3),
            });
        }

        JsonObject envelope = Envelope(new JsonObject { ["types"] = rows });

        SequenceDescriptor sequence = Resolve(envelope, 1000);

        Assert.That(sequence.Paths, Is.EqualTo(new[] { "successData.types" }));
        Assert.That(sequence.Order, Is.EqualTo(PagingOrder.Interleaved));
    }

    [Test]
    public void TwoLists_OnlyOversizeRowListExpands()
    {
        JsonObject envelope = Envelope(new JsonObject { ["types"] = TypeRows(2, 40), ["files"] = Recs("f", 3) });

        SequenceDescriptor sequence = Resolve(envelope, Budget);

        Assert.That(
            sequence.Paths,
            Is.EqualTo(new[] { "successData.types[0].members", "successData.types[1].members", "successData.files" }));
        Assert.That(sequence.Order, Is.EqualTo(PagingOrder.Linear));
    }
}

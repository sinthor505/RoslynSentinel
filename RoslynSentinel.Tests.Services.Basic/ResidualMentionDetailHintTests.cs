using System.Text.Json;
using System.Text.Json.Nodes;

using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// The stored-mention facts of a residual summary rendered into their GetLargeResult calls, and the wire form without them.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")]
public class ResidualMentionDetailHintTests
{
    private const string OldName = "OldName";
    private const string FakeResultId = "0123456789abcdef0123456789abcdef";

    private static readonly ResidualBucket[] AllBuckets =
    {
        ResidualBucket.Code,
        ResidualBucket.Comment,
        ResidualBucket.String,
        ResidualBucket.PathLike,
        ResidualBucket.NonSource,
    };

    // Only combined into mention paths, never written to.
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ResidualHint_" + Guid.NewGuid().ToString("N"));

    private ResidualMention Mention(string relative, int line, string text, ResidualBucket bucket, int column) =>
        new(new FilePathWrapper(Path.Combine(_root, relative), _root), line, text, bucket, column);

    private static string Key(ResidualBucket bucket) => ResidualMentionSummarizer.BucketName(bucket);

    // The same volume as ResidualMentionSummarizerTests: 1200 mentions over 30 files, buckets interleaved.
    private List<ResidualMention> VolumeMentions()
    {
        var mentions = new List<ResidualMention>();
        int bumped = 9;
        int index = 0;
        for (int f = 0; f < 30; f++)
        {
            int count = f < 3 ? 100 : (bumped-- > 0 ? 34 : 33);
            string relative = Path.Combine("src", $"f{f:D2}.cs");
            for (int k = 0; k < count; k++, index++)
            {
                string text = $"var value{index} = OldName.Call(argument);";
                mentions.Add(Mention(relative, index + 1, text, AllBuckets[index % AllBuckets.Length], text.IndexOf(OldName, StringComparison.Ordinal)));
            }
        }

        return mentions;
    }

    [Test]
    public void Summarize_DetailFacts_RenderOneGetLargeResultCallPerBucket()
    {
        var view = ResidualMentionSummarizer.Summarize(VolumeMentions(), OldName, FakeResultId);
        var dispatcher = new FactRenderDispatcher(new IFactRenderer[] { new StoredMentionsHintRenderer() });

        var hints = dispatcher.Render(view.Facts, new RenderContext(null, _ => true));

        Assert.That(hints, Has.Count.EqualTo(AllBuckets.Length));
        foreach (var (bucket, hint) in AllBuckets.Zip(hints))
        {
            Assert.That(hint.Tool, Is.EqualTo("GetLargeResult"), Key(bucket));
            Assert.That(hint.Arguments, Is.EqualTo(new Dictionary<string, string>
            {
                ["resultId"] = FakeResultId,
                ["path"] = WirePaths.ToWire(ResidualMentionSummarizer.DetailPath(bucket)),
            }), Key(bucket));
        }
    }

    [Test]
    public void Serialize_WithDetailId_WritesNoDetailsOrFactsKey()
    {
        var mentions = new List<ResidualMention>
    {
        Mention("a.cs", 3, "var x = OldName;", ResidualBucket.Code, 8),
        Mention("c.md", 1, "OldName docs", ResidualBucket.NonSource, 0),
    };

        var view = ResidualMentionSummarizer.Summarize(mentions, OldName, FakeResultId);
        var root = JsonNode.Parse(JsonSerializer.Serialize(view, ModelContextProtocol.McpJsonUtilities.DefaultOptions))!.AsObject();

        Assert.That(view.Facts.Cast<StoredMentionsHint>().Select(fact => (fact.Bucket, fact.ResultId)),
            Is.EqualTo(new[] { ("code", FakeResultId), ("nonSource", FakeResultId) }));
        Assert.That(root.ContainsKey("details"), Is.False);
        Assert.That(root.ContainsKey("facts"), Is.False);
    }

    [Test]
    public void Serialize_VolumeCase_StaysUnderEightThousandChars()
    {
        var json = JsonSerializer.Serialize(ResidualMentionSummarizer.Summarize(VolumeMentions(), OldName, FakeResultId), ModelContextProtocol.McpJsonUtilities.DefaultOptions);

        TestContext.Out.WriteLine($"residualMentions wire length for 1200 mentions: {json.Length}");
        Assert.That(json.Length, Is.LessThan(8000));
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The ResidualMentionSummarizerTests cases that depend on the detail hints, which are GetLargeResult calls: only a
/// process with the server assembly renders them.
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

    // The hint catalog force-loads only Tools.*; GetLargeResult is declared by the server assembly.
    [OneTimeSetUp]
    public void LoadServerToolAssembly() => _ = typeof(LargeResultTools).Assembly;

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
    public void Summarize_DetailHints_AreExactlyFetchCallForEachBucketPath()
    {
        var view = ResidualMentionSummarizer.Summarize(VolumeMentions(), OldName, FakeResultId);

        Assert.That(view.Details, Is.Not.Null);
        foreach (var bucket in AllBuckets)
        {
            string hint = view.Details![Key(bucket)];
            Assert.That(hint, Is.EqualTo(LargeResultHints.FetchCall(FakeResultId, path: ResidualMentionSummarizer.DetailPath(bucket))), Key(bucket));
            Assert.That(hint, Does.Contain(FakeResultId));
        }
    }

    [Test]
    public void Serialize_WithDetailId_WritesCamelCaseBucketKeysUnderDetails()
    {
        var mentions = new List<ResidualMention>
    {
        Mention("a.cs", 3, "var x = OldName;", ResidualBucket.Code, 8),
        Mention("c.md", 1, "OldName docs", ResidualBucket.NonSource, 0),
    };

        var json = JsonSerializer.Serialize(ResidualMentionSummarizer.Summarize(mentions, OldName, FakeResultId), ModelContextProtocol.McpJsonUtilities.DefaultOptions);
        var root = JsonNode.Parse(json)!.AsObject();

        var details = root["details"]!.AsObject();
        Assert.That(details.Select(p => p.Key), Is.EquivalentTo(new[] { "code", "nonSource" }));
        Assert.That(details["nonSource"]!.GetValue<string>(), Does.Contain(FakeResultId));
    }

    // Here because the detail hints count towards the size and only render in full with the server assembly loaded.
    [Test]
    public void Serialize_VolumeCase_StaysUnderEightThousandChars()
    {
        var json = JsonSerializer.Serialize(ResidualMentionSummarizer.Summarize(VolumeMentions(), OldName, FakeResultId), ModelContextProtocol.McpJsonUtilities.DefaultOptions);

        TestContext.Out.WriteLine($"residualMentions wire length for 1200 mentions: {json.Length}");
        Assert.That(json.Length, Is.LessThan(8000));
    }
}

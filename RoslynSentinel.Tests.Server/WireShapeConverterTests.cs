using System.Text.Json.Nodes;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Server;

// Reads the goldens under Resources\Golden\wire. A golden is a header line, then JSON blocks separated by a
// <<BLOCK>> line, then a final newline. Shaped goldens are the single-data form of their default counterparts.
[TestFixture]
public sealed class WireShapeConverterTests
{
    private const string BlockSeparator = "<<BLOCK>>";
    private const string ShapedPrefix = "Shape.";

    // Shaped goldens with no default counterpart compared here: paged, oversize and path-mapped bodies.
    private static readonly string[] ExcludedShapedNames =
    [
        "Big.Paged.GetLargeResult.page2",
        "Omit.GoldenOversize",
        "Omit.GetLargeResult.path",
    ];

    [Test]
    public void ShapedGoldens_ConvertToDefaultKeys()
    {
        string folder = GoldenFolder();
        var compared = new List<string>();

        foreach (string shapedPath in Directory.GetFiles(folder, ShapedPrefix + "*.txt"))
        {
            string name = Path.GetFileNameWithoutExtension(shapedPath)[ShapedPrefix.Length..];
            if (ExcludedShapedNames.Contains(name))
            {
                continue;
            }

            string defaultPath = Path.Combine(folder, name + ".txt");
            Assert.That(File.Exists(defaultPath), Is.True, name);

            List<string> shapedBlocks = ReadBlocks(shapedPath);
            List<string> defaultBlocks = ReadBlocks(defaultPath);
            Assert.That(shapedBlocks, Has.Count.EqualTo(defaultBlocks.Count), name);

            for (int i = 0; i < shapedBlocks.Count; i++)
            {
                JsonNode? converted = JsonNode.Parse(WireShapeConverter.ToDefaultShape(shapedBlocks[i]));
                JsonNode? expected = JsonNode.Parse(defaultBlocks[i]);
                Assert.That(JsonNode.DeepEquals(converted, expected), Is.True, name + " block " + i);
            }

            compared.Add(name);
        }

        Assert.That(compared, Is.Not.Empty);
    }

    [Test]
    public void DefaultGoldens_PassThroughUnchanged()
    {
        string folder = GoldenFolder();
        List<string> defaultFiles = Directory.GetFiles(folder, "*.txt")
            .Where(file => !Path.GetFileName(file).StartsWith(ShapedPrefix, StringComparison.Ordinal))
            .ToList();

        Assert.That(defaultFiles, Has.Count.GreaterThan(50));

        foreach (string file in defaultFiles)
        {
            foreach (string block in ReadBlocks(file))
            {
                Assert.That(WireShapeConverter.ToDefaultShape(block), Is.EqualTo(block), Path.GetFileName(file));
            }
        }
    }

    private static string GoldenFolder() =>
        Path.Combine(RepoRootLocator.Find(AppContext.BaseDirectory), "RoslynSentinel.Tests.Server", "Resources", "Golden", "wire");

    // Drops the header line and the one final newline, then splits on the block separator lines.
    private static List<string> ReadBlocks(string path)
    {
        string text = File.ReadAllText(path).Replace("\r\n", "\n");
        string body = text[(text.IndexOf('\n') + 1)..];
        if (body.EndsWith('\n'))
        {
            body = body[..^1];
        }

        return body.Split("\n" + BlockSeparator + "\n").ToList();
    }
}

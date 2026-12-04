using System.Diagnostics;
using System.Text;
using System.Text.Json;

using Microsoft.CodeAnalysis.CSharp;

using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Measurement report for the outline walk (plan_get_file_outline_nesting_filters_signatures, T14).
/// Explicit: run on demand only. Reports the walk time baseline; asserts no threshold.
/// Step 9b adds the size part (flat vs nested JSON) to this test.
/// </summary>
[TestFixture]
[Category("Measurement")]
public class OutlineMeasurementTests
{
    private const int TimedPasses = 3;

    [Test]
    [Explicit("Measurement report; run on demand")]
    public void Report_RealFileSizesAndWalkTime()
    {
        var root = FindRepoRoot(TestContext.CurrentContext.TestDirectory);
        var files = EnumerateProductionSources(root);
        Assert.That(files.Count, Is.GreaterThan(0));

        // Read every file up front so file IO is not part of the timed passes.
        var texts = files.Select(p => File.ReadAllText(p)).ToList();

        WalkAll(texts); // warm-up pass, not reported

        var passMs = new List<long>();
        var declarations = 0;
        for (var pass = 1; pass <= TimedPasses; pass++)
        {
            var stopwatch = Stopwatch.StartNew();
            declarations = WalkAll(texts);
            stopwatch.Stop();
            passMs.Add(stopwatch.ElapsedMilliseconds);
            TestContext.Out.WriteLine($"walk pass {pass}: {stopwatch.ElapsedMilliseconds} ms");
        }

        var sorted = passMs.OrderBy(ms => ms).ToList();
        var median = sorted[sorted.Count / 2];
        TestContext.Out.WriteLine(
            $"walk time baseline: median {median} ms over {TimedPasses} passes, {texts.Count} files, {declarations} declarations");

        // Size part (Step 9b): flat List<OutlineItem> JSON vs nested OutlineGroupResult JSON, same source.
        ReportSize(root, "RoslynSentinel.Services.Engines.Basic/Navigation/WorkspaceReadNavigationService.cs");
        ReportSize(root, ResolveEngineFile(root));

        Assert.That(texts.Count, Is.GreaterThan(0));
        Assert.That(declarations, Is.GreaterThan(0));
    }

    private static string FindRepoRoot(string start)
    {
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
        {
            if (dir.GetFiles("*.slnx").Length > 0)
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"No *.slnx file found above '{start}'.");
    }

    private static List<string> EnumerateProductionSources(string root)
    {
        return Directory.EnumerateDirectories(root, "RoslynSentinel.*")
            .Where(dir => !Path.GetFileName(dir).Contains("Tests", StringComparison.Ordinal))
            .SelectMany(dir => Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            .Where(path => !IsExcluded(path))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsExcluded(string path)
    {
        var normalised = path.Replace('/', '\\');
        return normalised.Contains("\\Worktree\\", StringComparison.OrdinalIgnoreCase)
            || normalised.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase)
            || normalised.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase);
    }

    private static int WalkAll(IReadOnlyList<string> texts)
    {
        var total = 0;
        foreach (var text in texts)
        {
            var tree = CSharpSyntaxTree.ParseText(text);
            total += OutlineWalker.ExtractDeclarations(tree.GetRoot()).Count;
        }

        return total;
    }

    [Test]
    public void NestedJson_IsAtLeast20PercentSmaller_SyntheticClass()
    {
        const string typeName = "SyntheticOutlineSizeTypeName01";
        Assert.That(typeName.Length, Is.EqualTo(30));

        var code = BuildSyntheticClass(typeName, 60);
        var (flat, nested) = SerializeLengths(code);
        TestContext.Out.WriteLine($"synthetic: flat {flat} nested {nested} ratio {(double)nested / flat:F3}");

        Assert.That(nested, Is.LessThanOrEqualTo(0.8 * flat),
            $"nested JSON {nested} chars is not at least 20% smaller than flat JSON {flat} chars");
    }

    private static string BuildSyntheticClass(string typeName, int memberCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("namespace Sample");
        builder.AppendLine("{");
        builder.AppendLine($"    public class {typeName}");
        builder.AppendLine("    {");
        for (var i = 1; i <= memberCount; i++)
        {
            builder.AppendLine($"        public void Method{i:D2}() {{ }}");
        }

        builder.AppendLine("    }");
        builder.AppendLine("}");
        return builder.ToString();
    }

    /// <summary>Serialized lengths (chars) of the flat item list and the nested group result for one source text, both JsonSerializerDefaults.Web.</summary>
    private static (int Flat, int Nested) SerializeLengths(string text)
    {
        var entries = OutlineWalker.ExtractDeclarations(CSharpSyntaxTree.ParseText(text).GetRoot());
        var flatItems = entries.Select(entry => entry.Item).ToList();
        var nested = OutlineGrouper.Group(entries);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        return (JsonSerializer.Serialize(flatItems, options).Length,
            JsonSerializer.Serialize(nested, options).Length);
    }

    private static void ReportSize(string root, string relativePath)
    {
        var text = File.ReadAllText(Path.Combine(root, relativePath));
        var (flat, nested) = SerializeLengths(text);
        TestContext.Out.WriteLine($"size {relativePath}: flat {flat} nested {nested} ratio {(double)nested / flat:F3}");
    }

    /// <summary>MemberRefactoringEngine.cs when it exists; otherwise the largest production source (named in the output).</summary>
    private static string ResolveEngineFile(string root)
    {
        const string preferred = "RoslynSentinel.Engines.Engines.Basic/MemberRefactoringEngine.cs";
        if (File.Exists(Path.Combine(root, preferred)))
        {
            return preferred;
        }

        var largest = EnumerateProductionSources(root)
            .OrderByDescending(path => new FileInfo(path).Length)
            .First();
        var relative = Path.GetRelativePath(root, largest).Replace('\\', '/');
        TestContext.Out.WriteLine($"size fallback: {preferred} not found; using largest production file {relative}");
        return relative;
    }
}

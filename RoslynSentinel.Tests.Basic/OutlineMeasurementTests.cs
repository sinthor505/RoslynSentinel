using System.Diagnostics;

using Microsoft.CodeAnalysis.CSharp;

using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tests.Basic;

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
}

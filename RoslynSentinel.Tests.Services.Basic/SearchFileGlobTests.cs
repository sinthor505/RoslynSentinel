using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// <c>Search</c> fileGlob in the usage and attribute modes (results and per-file counts are filtered; a glob that
/// removes every hit says so and offers the call without it), and brace globs whose alternative ends in <c>**</c>.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WorkspaceTools")]
public class SearchFileGlobTests
{
    private const string FileA = "ContosoOrders.Core/GlobProbeA.cs";
    private const string FileB = "ContosoOrders.Core/GlobProbeB.cs";

    private const string SourceA =
        "namespace ContosoOrders.Core;" + "\n" +
        "public interface IGlobProbe { void Ping(); }" + "\n" +
        "public sealed class GlobMarkerAttribute : System.Attribute { }" + "\n" +
        "[GlobMarker]" + "\n" +
        "public class GlobProbeImplA : IGlobProbe { public void Ping() { } }" + "\n" +
        "public class GlobCallerA { public void Go(IGlobProbe probe) { probe.Ping(); } }" + "\n";

    private const string SourceB =
        "namespace ContosoOrders.Core;" + "\n" +
        "[GlobMarker]" + "\n" +
        "public class GlobProbeImplB : IGlobProbe { public void Ping() { } }" + "\n" +
        "public class GlobCallerB { public void Go(IGlobProbe probe) { probe.Ping(); } }" + "\n";

    private sealed record Harness(ContosoOrdersInMemory Solution, WorkspaceServiceSet Tools) : IDisposable
    {
        public void Dispose() => Solution.Dispose();
    }

    private static Harness CreateHarness()
    {
        var solution = ContosoOrdersInMemory.Create(
            [(Path.GetFileName(FileA), SourceA), (Path.GetFileName(FileB), SourceB)],
            []);
        return new Harness(solution, WorkspaceServiceSet.Create(solution.Manager));
    }

    private static Task<object> SearchAsync(Harness h, SearchMode mode, string query, string? fileGlob) => h.Tools.Search.Search(
        reason: "search fileGlob regression", mode: mode, query: query, fileGlob: fileGlob, maxResults: 200,
        symbolKind: SymbolKindFilter.any, containerName: mode == SearchMode.attribute ? null : "IGlobProbe",
        containingNamespace: null, projectName: null, exactMatch: true,
        filePath: mode == SearchMode.attribute ? null : h.Solution.PathOf(FileA), contextSnippet: null, lineBefore: null,
        lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default);

    private static (int Rows, ListSummary? Summary, IReadOnlyList<IEngineHint> Facts) Read(object result) => result switch
    {
        CallersSearchResult callers => (callers.Callers.Count, callers.Summary, callers.Facts),
        ImplementationsSearchResult implementations => (implementations.Implementations.Count, implementations.Summary, implementations.Facts),
        ReferencesSearchResult references => (references.Callers.Count + references.Implementations.Count, references.Summary, references.Facts),
        SymbolRelationshipsResult relationships => (relationships.Relationships?.Count ?? -1, null, relationships.Facts),
        _ => throw new AssertionException($"Unexpected result type {result.GetType().Name}."),
    };

    [TestCase(SearchMode.references, "Ping", 4)]
    [TestCase(SearchMode.callers, "Ping", 2)]
    [TestCase(SearchMode.implementations, "Ping", 2)]
    [TestCase(SearchMode.attribute, "GlobMarker", 2)]
    public async Task Search_WithFileGlob_KeepsOnlyMatchingFilesAndRecountsThem(SearchMode mode, string query, int allHits)
    {
        using var h = CreateHarness();

        var all = Read(await SearchAsync(h, mode, query, fileGlob: null));
        var filtered = Read(await SearchAsync(h, mode, query, fileGlob: "**/GlobProbeB.cs"));

        Assert.That(all.Rows, Is.EqualTo(allHits), "control: both files hold hits without a glob.");
        Assert.That(filtered.Rows, Is.EqualTo(allHits / 2));
        if (filtered.Summary is { } summary)
        {
            Assert.That(summary.TotalCount, Is.EqualTo(allHits / 2));
            Assert.That(summary.FileCount, Is.EqualTo(1));
            Assert.That(summary.TruncatedFileCount, Is.Zero);
            Assert.That(summary.ByFile.Single().Count, Is.EqualTo(allHits / 2));
        }

        Assert.That(filtered.Facts.OfType<RetryInputsHint>().Where(f => f.Remove.Contains("fileGlob")), Is.Empty,
            "a glob that leaves hits offers no retry without it.");
    }

    [TestCase(SearchMode.references, "Ping")]
    [TestCase(SearchMode.callers, "Ping")]
    [TestCase(SearchMode.implementations, "Ping")]
    [TestCase(SearchMode.attribute, "GlobMarker")]
    public async Task Search_WithFileGlobExcludingEveryHit_OffersTheCallWithoutTheGlob(SearchMode mode, string query)
    {
        using var h = CreateHarness();

        var result = Read(await SearchAsync(h, mode, query, fileGlob: "**/NoSuchFile.cs"));

        Assert.That(result.Rows, Is.Zero);
        var retry = result.Facts.OfType<RetryInputsHint>().Single(f => f.Remove.Contains("fileGlob"));
        Assert.That(retry.Set, Is.Empty);
        Assert.That(retry.FirstHit, Does.Contain("GlobProbe"), "the retry is verified: it names an excluded hit.");
    }

    [TestCase(SearchMode.callers, "Ping")]
    [TestCase(SearchMode.attribute, "GlobMarker")]
    public async Task Search_WithMalformedFileGlob_Throws(SearchMode mode, string query)
    {
        using var h = CreateHarness();

        await Assert.ThrowsAsync<GlobSyntaxException>(() => SearchAsync(h, mode, query, fileGlob: "{OnlyOne}/*.cs"));
    }

    [Test]
    public void SearchGlob_BraceAlternativesEndingInDoubleStar_MatchTheSameFilesAsTheSingleGlobs()
    {
        var root = Path.Combine(Path.GetTempPath(), "globroot");
        var files = new[] { "A/Direct.cs", "A/Sub/Deep.cs", "B/Direct.cs", "B/Sub/Deep.cs", "C/Direct.cs" }
            .Select(relative => new FilePathWrapper(Path.Combine(root, relative), root))
            .ToList();

        List<FilePathWrapper> Matching(params string[] globs) => files.Where(f => globs.Any(g => SearchGlob.Matches(f, g))).ToList();

        var single = Matching("A/**/*.cs", "B/**/*.cs");

        Assert.That(single, Has.Count.EqualTo(4), "control: each single glob reaches files directly in its folder.");
        Assert.That(Matching("{A/**,B/**}/*.cs"), Is.EqualTo(single));
    }

    [TestCase("{A/**}/*.cs")]
    [TestCase("{A,B/*.cs")]
    [TestCase("A,B}/*.cs")]
    public void SearchGlob_MalformedBraces_Throw(string glob)
    {
        Assert.Throws<GlobSyntaxException>(() => SearchGlob.EnsureValid(glob));
    }
}

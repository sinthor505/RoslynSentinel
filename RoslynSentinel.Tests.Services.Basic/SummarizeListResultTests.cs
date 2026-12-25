using RoslynSentinel.Services.Core.Navigation;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Per-file counts and truncation of the list summary that travels as <c>summary.byFile</c>.
/// </summary>
[TestFixture]
public class SummarizeListResultTests
{
    private static readonly string[] Paths =
    [
        @"c:\repo\A.cs", @"c:\repo\A.cs", @"c:\repo\A.cs",
        @"c:\repo\B.cs", @"c:\repo\B.cs",
        @"c:\repo\C.cs",
    ];

    [Test]
    public void Build_TruncatedFileList_StillCountsEveryFile()
    {
        var many = Enumerable.Range(0, 25).Select(i => $@"c:\repo\File{i}.cs").ToList();
        var summary = SummarizeListResult.Build(many, p => p, maxFilesShown: 20);

        Assert.That(summary.TotalCount, Is.EqualTo(25));
        Assert.That(summary.FileCount, Is.EqualTo(25));
        Assert.That(summary.ByFile, Has.Count.EqualTo(20));
        Assert.That(summary.TruncatedFileCount, Is.EqualTo(5));
    }

    [Test]
    public void ByFile_StillCarriesPerFileCounts_SortedByCountDescending()
    {
        var summary = SummarizeListResult.Build(Paths, p => p);

        Assert.That(summary.ByFile.Select(f => (f.FilePath, f.Count)),
            Is.EqualTo(new[] { (@"c:\repo\A.cs", 3), (@"c:\repo\B.cs", 2), (@"c:\repo\C.cs", 1) }));
    }
}

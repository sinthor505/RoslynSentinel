using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.Rename;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>The solution scan with bound code hits dropped.</summary>
[TestFixture]
[Category("RenameSymbol")]
public class ResidualMentionScannerBoundHitTests
{
    private const string FileName = "Sample.cs";

    [Test]
    public async Task BoundCodeHit_IsDropped_StringCommentUnboundKept()
    {
        const string source = @"
public class C
{
    int Declared(int value)
    {
        return value;
    }

    // value in a comment
    string Text() => ""value"";

    void Unbound()
    {
        value = 1;
    }
}
";

        var mentions = await ScanAsync(source);

        Assert.That(
            mentions.Select(m => (m.LineNumber, m.Bucket)),
            Is.EqualTo(new[] { (9, ResidualBucket.Comment), (10, ResidualBucket.String), (14, ResidualBucket.Code) }));
    }

    [Test]
    public async Task BoundAndStringOnOneLine_KeepsTheString()
    {
        const string source = @"
public class C
{
    string M(int value) { var copy = value; return ""value""; }
}
";

        var mentions = await ScanAsync(source);

        Assert.That(mentions.Select(m => (m.LineNumber, m.Bucket)), Is.EqualTo(new[] { (4, ResidualBucket.String) }));
    }

    private static async Task<List<ResidualMention>> ScanAsync(string source)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, source));
        var solution = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);

        return await ResidualMentionScanner.ScanAsync(solution, null, "value", isNamespace: false, dropBoundCodeHits: true, CancellationToken.None);
    }
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Tests.Common;

// A file linked into two projects has one document per project; edits must reach every one of them.
[TestFixture]
public class LinkedDocumentsTests
{
    private const string OriginalShared = "public static class Shared { public static void Foo() { } }";
    private const string EditedShared = "public static class Shared { public static void Bar() { } }";
    private const string Consumer = "public static class Consumer { public static void Use() { Shared.Foo(); } }";

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "LinkedDocumentsTests");
    private static readonly string SharedPath = Path.Combine(Root, "Shared.cs");

    // Two unrelated projects link Shared.cs. ProjectA is added first, so it holds the first document of the path, and
    // only ProjectB has a caller of Shared.Foo.
    private static Solution BuildSolution() => TestSolutionBuilder.CreateSolution(
        Root,
        new TestProjectSpec("ProjectA", [], [new TestSourceFile("Shared.cs", OriginalShared, SharedPath)]),
        new TestProjectSpec("ProjectB", [],
        [
            new TestSourceFile("Shared.cs", OriginalShared, SharedPath),
            new TestSourceFile("Consumer.cs", Consumer),
        ]));

    private static async Task<List<string>> SharedTextsAsync(Solution solution)
    {
        var texts = new List<string>();
        foreach (var documentId in solution.GetDocumentIdsWithFilePath(SharedPath))
        {
            var text = await solution.GetDocument(documentId)!.GetTextAsync();
            texts.Add(text.ToString());
        }

        return texts;
    }

    [Test]
    public async Task WithText_UpdatesEveryDocumentOfThePath()
    {
        var solution = BuildSolution();

        var update = LinkedDocuments.WithText(solution, SharedPath, SourceText.From(EditedShared));

        Assert.That(await SharedTextsAsync(update.Solution), Is.EqualTo(new[] { EditedShared, EditedShared }));
        Assert.That(update.ProjectIds, Is.EquivalentTo(solution.ProjectIds));
    }

    [Test]
    public async Task ValidationCandidate_LinkedFile_BothProjectsSeeTheEdit()
    {
        var solution = BuildSolution();
        var changes = new Dictionary<FilePathWrapper, string> { [SharedPath] = EditedShared };

        var result = await ValidationEngine.ValidateChangesAgainstBaselineAsync(solution, solution, changes);

        Assert.That(result.Report.IsError, Is.True);
        Assert.That(result.Report.Diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "CS0117" }),
            "removing Foo breaks only ProjectB, whose copy of the file is not the first one");
        Assert.That(await SharedTextsAsync(result.Candidate), Is.EqualTo(new[] { EditedShared, EditedShared }));
    }
}

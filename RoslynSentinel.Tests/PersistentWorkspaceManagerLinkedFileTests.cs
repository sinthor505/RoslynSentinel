using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Tests;

// The committed solution of the REAL PersistentWorkspaceManager must follow a linked file in every project that
// links it. The in-memory fold and the remove-by-path call are not reachable through a fake.
[TestFixture]
public class PersistentWorkspaceManagerLinkedFileTests
{
    private const string OriginalShared = "public static class Shared { public static void Foo() { } }";
    private const string EditedShared = "public static class Shared { public static void Bar() { } }";

    private string _root = null!;
    private string _sharedPath = null!;

    [SetUp]
    public void Setup()
    {
        _root = Path.Combine(ScratchRoot.Resolve(), "linked-file-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _sharedPath = Path.Combine(_root, "Shared.cs");
        File.WriteAllText(_sharedPath, OriginalShared);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Test]
    public async Task WriteAndRemove_LinkedFile_AllDocumentsFollow()
    {
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        manager.SetTestSolution(TestSolutionBuilder.CreateSolution(
            _root,
            new TestProjectSpec("ProjectA", [], [new TestSourceFile("Shared.cs", OriginalShared, _sharedPath)]),
            new TestProjectSpec("ProjectB", [], [new TestSourceFile("Shared.cs", OriginalShared, _sharedPath)])));

        await File.WriteAllTextAsync(_sharedPath, EditedShared);
        await manager.ApplyInMemoryDocumentUpdatesAsync([_sharedPath], CancellationToken.None);

        var texts = new List<string>();
        foreach (var documentId in manager.CurrentSolution!.GetDocumentIdsWithFilePath(_sharedPath))
        {
            var text = await manager.CurrentSolution.GetDocument(documentId)!.GetTextAsync();
            texts.Add(text.ToString());
        }

        Assert.That(texts, Is.EqualTo(new[] { EditedShared, EditedShared }));

        await manager.RemoveDocumentByPathAsync(_sharedPath);

        Assert.That(manager.CurrentSolution!.GetDocumentIdsWithFilePath(_sharedPath), Is.Empty);
        Assert.That(manager.CurrentSolution.Projects.SelectMany(p => p.Documents), Is.Empty);
    }
}

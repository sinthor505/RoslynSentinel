using System.Text;

using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests;

// The test double is the real workspace manager over InMemoryFileSystem (plan_pwm_test_double_real_hub).
[TestFixture]
public class FakeWorkspaceManagerFileSystemTests
{
    private const string Original = "class C { }";

    private const string Updated = "class C { int F; }";

    // Never created: the double must not need it on disk.
    private string _root = "";

    private string _file = "";

    [SetUp]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "RoslynSentinelFakeFs", Guid.NewGuid().ToString("n"));
        _file = Path.Combine(_root, "P", "C.cs");
    }

    private FakeWorkspaceManager Loaded(params string[] projectNames)
    {
        var projects = projectNames
            .Select(name => new TestProjectSpec(name, [], [new TestSourceFile("C.cs", Original, _file)]))
            .ToArray();
        var workspace = FakeWorkspaceManager.ReadWrite();
        workspace.SolutionPath = Path.Combine(_root, "S.sln");
        workspace.SetTestSolution(TestSolutionBuilder.CreateSolution(_root, projects));
        return workspace;
    }

    private Task ApplyAsync(FakeWorkspaceManager workspace, string text) =>
        workspace.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [new FilePathWrapper(_file)] = text });

    [Test]
    public async Task Apply_WritesNothingToDisk()
    {
        using var workspace = Loaded("P");

        await ApplyAsync(workspace, Updated);

        Assert.That(Directory.Exists(_root), Is.False);
        Assert.That(workspace.ReadStoredText(_file), Is.EqualTo(Updated));
    }

    [Test]
    public async Task Delete_IsRememberedOverTheSeededDocument()
    {
        using var workspace = Loaded("P");
        Assert.That(workspace.ReadStoredText(_file), Is.EqualTo(Original));

        await workspace.ApplyProposedChangesAsync([], deletePaths: [new FilePathWrapper(_file)]);

        Assert.That(workspace.ReadStoredText(_file), Is.Null);
    }

    [Test]
    public async Task Apply_ToALinkedFile_UpdatesEveryDocument()
    {
        using var workspace = Loaded("P", "Q");

        await ApplyAsync(workspace, Updated);

        var solution = await workspace.GetCurrentSolutionAsync(CancellationToken.None);
        var texts = new List<string>();
        foreach (var id in solution.GetDocumentIdsWithFilePath(_file))
        {
            texts.Add((await solution.GetDocument(id)!.GetTextAsync()).ToString());
        }

        Assert.That(texts, Is.EqualTo(new[] { Updated, Updated }));
    }

    [Test]
    public void SetTestSolution_ReportsLoaded()
    {
        using var workspace = FakeWorkspaceManager.ReadWrite();
        Assert.That(workspace.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.NotLoaded));

        workspace.SetTestSolution(TestSolutionBuilder.CreateEmptySolution());

        Assert.That(workspace.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.Loaded));
    }

    [Test]
    public async Task Write_WithByteOrderMark_KeepsTheMark()
    {
        using var workspace = Loaded("P");
        await workspace.Files.WriteAllTextAsync(new FilePathWrapper(_file), Original, new UTF8Encoding(true), CancellationToken.None);

        await ApplyAsync(workspace, Updated);

        Assert.That(workspace.Files.HasUtf8Bom(_file), Is.True);
        Assert.That(workspace.ReadStoredText(_file), Is.EqualTo(Updated));
    }
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tests;

/// <summary>
/// <see cref="FileMoveMemory"/> (record, chain, case, clear) and the moved-path branch of the candidate overload of
/// <see cref="FileNotFoundMessage.Compose"/> (root-cause fix 4, eval run 20261112-151531-550 T8-T12). The tests at the end pin the
/// typed facts of the moved-path branch and of the branches it must not change.
/// </summary>
[TestFixture]
// Not parallel: these tests use FileMoveMemory.Shared, which every LoadSolutionAsync in another fixture clears (a record would vanish mid-test).
[NonParallelizable]
[Category("MessageTextSubject")] // the shared message builder's wording is the subject under test (ratchet exemption)
[Category("WorkspaceTools")] // sentinel:auto-category
public class FileMoveMemoryTests
{
    private static readonly IReadOnlyList<FileCandidate> NoCandidates = [];

    // A rooted directory that does not exist, so no disk branch fires. Unique per run: FileMoveMemory.Shared is process-wide.
    private static readonly string Dir = Path.Combine(Path.GetTempPath(), "fmm_" + Guid.NewGuid().ToString("N"), "src");

    private static string P(string name) => Path.Combine(Dir, name);

    // ── FileMoveMemory ────────────────────────────────────────────────────────

    [Test]
    public void Record_ThenTryGetCurrentPath_ReturnsNewPathAndTool()
    {
        var memory = new FileMoveMemory();
        memory.Record(P("Calc.cs"), P("StandardCalc.cs"), "RenameSymbol");

        var found = memory.TryGetCurrentPath(P("Calc.cs"), out var current, out var tool);

        Assert.That(found, Is.True);
        Assert.That(current, Is.EqualTo(P("StandardCalc.cs")));
        Assert.That(tool, Is.EqualTo("RenameSymbol"));
    }

    [Test]
    public void TryGetCurrentPath_UnknownPathOrNewPath_ReturnsFalse()
    {
        var memory = new FileMoveMemory();
        memory.Record(P("Calc.cs"), P("StandardCalc.cs"), "RenameSymbol");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.TryGetCurrentPath(P("Other.cs"), out _, out _), Is.False);
            Assert.That(memory.TryGetCurrentPath(P("StandardCalc.cs"), out _, out _), Is.False, "the new path was not moved");
            Assert.That(memory.TryGetCurrentPath("", out _, out _), Is.False);
        }
    }

    [Test]
    public void TryGetCurrentPath_Chain_FollowsToTheEndAndNamesTheFirstTool()
    {
        var memory = new FileMoveMemory();
        memory.Record(P("A.cs"), P("B.cs"), "RenameSymbol");
        memory.Record(P("B.cs"), P("C.cs"), "SyncTypeAndFilename");

        var fromA = memory.TryGetCurrentPath(P("A.cs"), out var currentFromA, out var toolFromA);
        var fromB = memory.TryGetCurrentPath(P("B.cs"), out var currentFromB, out var toolFromB);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(fromA, Is.True);
            Assert.That(currentFromA, Is.EqualTo(P("C.cs")));
            Assert.That(toolFromA, Is.EqualTo("RenameSymbol"));
            Assert.That(fromB, Is.True);
            Assert.That(currentFromB, Is.EqualTo(P("C.cs")));
            Assert.That(toolFromB, Is.EqualTo("SyncTypeAndFilename"));
        }
    }

    [Test]
    public void Record_MoveBackToAnEarlierPath_DoesNotLoop()
    {
        var memory = new FileMoveMemory();
        memory.Record(P("A.cs"), P("B.cs"), "RenameSymbol");
        memory.Record(P("B.cs"), P("A.cs"), "RenameSymbol");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.TryGetCurrentPath(P("A.cs"), out _, out _), Is.False, "the file is at A again");
            Assert.That(memory.TryGetCurrentPath(P("B.cs"), out var current, out _), Is.True);
            Assert.That(current, Is.EqualTo(P("A.cs")));
        }
    }

    [Test]
    public void TryGetCurrentPath_IgnoresCase()
    {
        var memory = new FileMoveMemory();
        memory.Record(P("Calc.cs"), P("StandardCalc.cs"), "RenameSymbol");

        var found = memory.TryGetCurrentPath(P("CALC.CS").ToUpperInvariant(), out var current, out _);

        Assert.That(found, Is.True);
        Assert.That(current, Is.EqualTo(P("StandardCalc.cs")).IgnoreCase);
    }

    [Test]
    public void Clear_ForgetsEveryMove()
    {
        var memory = new FileMoveMemory();
        memory.Record(P("Calc.cs"), P("StandardCalc.cs"), "RenameSymbol");

        memory.Clear();

        Assert.That(memory.TryGetCurrentPath(P("Calc.cs"), out _, out _), Is.False);
    }

    [Test]
    public void Record_SamePathOrBlank_IsIgnored()
    {
        var memory = new FileMoveMemory();
        memory.Record(P("Calc.cs"), P("CALC.cs"), "RenameSymbol");
        memory.Record("", P("X.cs"), "RenameSymbol");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.TryGetCurrentPath(P("Calc.cs"), out _, out _), Is.False);
            Assert.That(memory.TryGetCurrentPath(P("X.cs"), out _, out _), Is.False);
        }
    }

    // Cleared on a (re)load: LoadSolutionAsync calls FileMoveMemory.Shared.Clear(); the contract it relies on is Clear on the shared instance.
    [Test]
    public void Shared_IsOneProcessWideInstance_AndClearEmptiesIt()
    {
        var oldPath = P("SharedOld_" + Guid.NewGuid().ToString("N") + ".cs");
        FileMoveMemory.Shared.Record(oldPath, P("SharedNew.cs"), "RenameSymbol");
        Assert.That(FileMoveMemory.Shared.TryGetCurrentPath(oldPath, out _, out _), Is.True);

        FileMoveMemory.Shared.Clear();

        Assert.That(FileMoveMemory.Shared.TryGetCurrentPath(oldPath, out _, out _), Is.False);
    }

    // ── DocumentLookup.FindMovedTo (the new path must still be a loaded document) ──

    private static Solution SolutionWithDocument(string filePath)
    {
        var project = new AdhocWorkspace().AddProject("P", LanguageNames.CSharp);
        return project.AddDocument(Path.GetFileName(filePath), SourceText.From("public class X { }"), filePath: filePath).Project.Solution;
    }

    [Test]
    public void FindMovedTo_NewPathIsALoadedDocument_ReturnsItWithTheTool()
    {
        var oldPath = P("MovedOld_" + Guid.NewGuid().ToString("N") + ".cs");
        var newPath = P("MovedNew_" + Guid.NewGuid().ToString("N") + ".cs");
        FileMoveMemory.Shared.Record(oldPath, newPath, "RenameSymbol");

        var moved = DocumentLookup.FindMovedTo(SolutionWithDocument(newPath), oldPath);

        Assert.That(moved, Is.Not.Null);
        Assert.That(moved!.Value.NewPath, Is.EqualTo(newPath));
        Assert.That(moved.Value.ToolName, Is.EqualTo("RenameSymbol"));
    }

    [Test]
    public void FindMovedTo_NewPathIsNotALoadedDocument_ReturnsNull()
    {
        var oldPath = P("GoneOld_" + Guid.NewGuid().ToString("N") + ".cs");
        var newPath = P("GoneNew_" + Guid.NewGuid().ToString("N") + ".cs");
        FileMoveMemory.Shared.Record(oldPath, newPath, "RenameSymbol");

        var moved = DocumentLookup.FindMovedTo(SolutionWithDocument(P("Unrelated.cs")), oldPath);

        Assert.That(moved, Is.Null, "a stale record must not send the caller to a file that is gone");
    }

    [Test]
    public void TryGetDocument_MovedPath_DescribeNamesTheNewPath()
    {
        var oldPath = P("LookupOld_" + Guid.NewGuid().ToString("N") + ".cs");
        var newPath = P("LookupNew_" + Guid.NewGuid().ToString("N") + ".cs");
        FileMoveMemory.Shared.Record(oldPath, newPath, "SyncTypeAndFilename");

        var result = DocumentLookup.TryGetDocument(SolutionWithDocument(newPath), new FilePathWrapper(oldPath));

        Assert.That(result.IsFound, Is.False);
        Assert.That(result.Describe(), Does.Contain($"was moved to '{newPath}' by an earlier SyncTypeAndFilename call in this session"));
    }

    private static FileNotFoundHintKey[] Keys(FileNotFoundText result) =>
        result.Facts.Cast<FileNotFoundHint>().Select(h => h.Key).ToArray();

    private static FileNotFoundHint[] Hints(FileNotFoundText result) => result.Facts.Cast<FileNotFoundHint>().ToArray();

    [Test]
    public void Compose_MovedPath_MovedByServerFactCarriesTheNewPath()
    {
        var result = FileNotFoundMessage.Compose(P("Calc.cs"), NoCandidates, 3, movedToPath: P("StandardCalc.cs"), movedByTool: "RenameSymbol");

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.MovedByServer }));
        Assert.That(Hints(result)[0].Path, Is.EqualTo(P("StandardCalc.cs")));
        Assert.That(result.Message, Does.Contain(P("Calc.cs")));
        Assert.That(result.Message, Does.Contain(P("StandardCalc.cs")));
        Assert.That(result.Message, Does.Contain("RenameSymbol"));
    }

    [Test]
    public void Compose_MovedPathByAnotherTool_StillMovedByServerFactAndNamesTheTool()
    {
        var result = FileNotFoundMessage.Compose(P("Calc.cs"), NoCandidates, 3, movedToPath: P("StandardCalc.cs"), movedByTool: "SyncTypeAndFilename");

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.MovedByServer }));
        Assert.That(Hints(result)[0].Path, Is.EqualTo(P("StandardCalc.cs")));
        Assert.That(result.Message, Does.Contain("SyncTypeAndFilename"));
    }

    [Test]
    public void Compose_MovedPath_DropsCandidateFactsAndTheCandidateListing()
    {
        IReadOnlyList<FileCandidate> candidates = [new FileCandidate(P("Similar.cs"), 1, false)];

        var result = FileNotFoundMessage.Compose(P("Calc.cs"), candidates, 3, movedToPath: P("StandardCalc.cs"), movedByTool: "RenameSymbol");

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.MovedByServer }));
        Assert.That(result.Message, Does.Not.Contain("Similar.cs"));
    }

    [Test]
    public void Compose_NotMovedNoCandidates_NoSimilarNameFact()
    {
        var result = FileNotFoundMessage.Compose(P("Calc.cs"), NoCandidates, 3);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
        Assert.That(result.Message, Does.Contain(P("Calc.cs")));
    }

    [Test]
    public void Compose_NotMovedWithCandidate_CandidateFactCarriesThePath()
    {
        IReadOnlyList<FileCandidate> candidates = [new FileCandidate(P("Similar.cs"), 1, false)];

        var result = FileNotFoundMessage.Compose(P("Calc.cs"), candidates, 2);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.Candidate }));
        Assert.That(Hints(result)[0].Path, Is.EqualTo(P("Similar.cs")));
    }

    [Test]
    public void Compose_OnlyOneOfMovedPathAndToolGiven_NoMovedFact()
    {
        var plain = FileNotFoundMessage.Compose(P("Calc.cs"), NoCandidates, 3);
        var pathOnly = FileNotFoundMessage.Compose(P("Calc.cs"), NoCandidates, 3, movedToPath: P("StandardCalc.cs"));
        var toolOnly = FileNotFoundMessage.Compose(P("Calc.cs"), NoCandidates, 3, movedByTool: "RenameSymbol");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Keys(pathOnly), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
            Assert.That(pathOnly.Message, Is.EqualTo(plain.Message));
            Assert.That(Keys(toolOnly), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
            Assert.That(toolOnly.Message, Is.EqualTo(plain.Message));
        }
    }
}

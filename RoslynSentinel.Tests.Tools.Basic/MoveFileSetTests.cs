using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Tools.Basic;

// Tool-level tests for the multi-file MoveFile set path (plan Step 16, rows T16.1-T16.11). Same fixture style as MoveFileTests: tests that
// move, undo or record effects use a real PersistentWorkspaceManager over a TestSolutionFixture copy of ContosoOrders (Core and Tests);
// refusals and dry runs use SeededContosoOrders.
// Refusals are structured (ErrorCode, StructuredDetail) and leave every file as it was.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WholeFileWriteTools")]
public sealed class MoveFileSetTests
{
    private const string CoreFolder = "ContosoOrders.Core";
    private const string TestsFolder = "ContosoOrders.Tests";

    private static async Task<PersistentWorkspaceManager> LoadAsync(TestSolutionFixture fixture, params (string RelativePath, string Content)[] seeds)
    {
        var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        foreach (var (relativePath, content) in seeds)
        {
            await fixture.AddFileToSolution(manager, relativePath, content, reloadSolution: false);
        }
        await manager.LoadSolutionAsync(fixture.SolutionPath, null, TestSolutionFixture.LoadTimeout);
        return manager;
    }

    // NOTE: stays on WholeFileWriteTools: a test reflects over MoveFileTool (typeof/nameof/GetMethod), so plan_tool_tests_codemod_retarget did not retarget this file.
    private static WholeFileWriteTools BuildTools(IWorkspaceManager manager, WorkspaceTools workspaceTools)
    {
        var diffEngine = Support.Basic.TestEngines.DiffEngine();
        var validationEngine = Support.Basic.TestEngines.ValidationEngine(manager, diffEngine, NullLogger<ValidationEngine>.Instance);
        return Support.Basic.TestTools.WholeFileWriteTools(manager, workspaceTools, validationEngine, diffEngine, NullLogger<WholeFileWriteTools>.Instance, Support.Basic.TestEngines.SymbolNavigationEngine(manager, NullLogger<SymbolNavigationEngine>.Instance));
    }

    private static WholeFileWriteTools BuildTools(IWorkspaceManager manager) => BuildTools(manager, Support.Basic.TestTools.WorkspaceTools(manager));

    // Calls MoveFile with one list of pairs (a set of one is a single move).
    private static Task<SentinelCallToolResult<NamespaceChangeView>> MoveSetAsync(WholeFileWriteTools tools, IEnumerable<(string Source, string Destination)> pairs, MoveFileNamespaceHandling handling, bool dryRun = false, bool addProjectReferences = false, bool movableSubsetOnly = false)
    {
        var moves = pairs.Select(pair => new FileMovePair { SourcePath = pair.Source, DestinationPath = pair.Destination }).ToList();
        return TestCall.Run(() => tools.MoveFileTool(reason: "test message", moves, handling, dryRun, addProjectReferences, movableSubsetOnly: movableSubsetOnly));
    }

    private static string PathIn(TestSolutionFixture fixture, params string[] segments) =>
        Path.Combine(new[] { fixture.SolutionDirectory }.Concat(segments).ToArray());

    private static void AssertRefused(SentinelCallToolResult<NamespaceChangeView> result, string expectedCode, params string[] expectedFragments)
    {
        Assert.That(result.IsError, Is.True, "The move should have been refused.");
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(expectedCode));
        foreach (var fragment in expectedFragments)
        {
            Assert.That(result.ErrorData.Message, Does.Contain(fragment));
        }

        // Facts and options only: no policy words (CLAUDE.md, tool error text).
        Assert.That(result.ErrorData.Message, Does.Not.Contain("MUST"));
        Assert.That(result.ErrorData.Message, Does.Not.Contain("stop").IgnoreCase);
        Assert.That(result.ErrorData.Message, Does.Not.Contain("do not").IgnoreCase);
    }

    // Sum of error-severity compiler diagnostics over every project of the committed solution.
    private static async Task<int> CountErrorsAsync(IWorkspaceManager manager)
    {
        var solution = await manager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var count = 0;
        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync();
            if (compilation is not null)
            {
                count += compilation.GetDiagnostics().Count(diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
            }
        }

        return count;
    }

    // The effects are recorded through ToolCallContext.Current, so a call context must be set before the MoveFile call.
    private static void StartMoveCall()
    {
        var context = new OperationContext("agent-1", "coder", "MoveFile", "move the set", 0) { SessionId = "session-1" };
        context.AssignOperationId("b2d4f6a8");
        OperationContext.Set(context);
    }

    // Three files that form one cluster: two classes that reference each other, and one partial class split across two of the files.
    // Written into the Tests project before the solution loads, so the files are part of the workspace from the start.
    private static List<(string Source, string Destination)> WriteClusterFiles(TestSolutionFixture fixture)
    {
        var testsFolder = PathIn(fixture, TestsFolder);
        foreach (var (name, text) in ClusterSources)
        {
            File.WriteAllText(Path.Combine(testsFolder, name), text);
        }

        return ClusterSources.Select(file => (Path.Combine(testsFolder, file.Name), PathIn(fixture, CoreFolder, "Cluster", file.Name))).ToList();
    }

    private static readonly (string Name, string Text)[] ClusterSources =
    [
        ("ClusterLeft.cs", "namespace ContosoOrders.Tests;\r\n\r\npublic class ClusterLeft\r\n{\r\n    public ClusterRight? Peer { get; set; }\r\n}\r\n"),
        ("ClusterRight.cs", "namespace ContosoOrders.Tests;\r\n\r\npublic class ClusterRight\r\n{\r\n    public ClusterLeft? Peer { get; set; }\r\n}\r\n\r\npublic partial class ClusterPart\r\n{\r\n    public ClusterLeft? Left { get; set; }\r\n}\r\n"),
        ("ClusterPart.cs", "namespace ContosoOrders.Tests;\r\n\r\npublic partial class ClusterPart\r\n{\r\n    public int Count { get; set; }\r\n}\r\n"),
    ];

    private static string CamelCaseOf(string propertyName) => char.ToLowerInvariant(propertyName[0]) + propertyName[1..];

    // Heavy fixture: the compile gate over a cross-project move with one ChangeId for three files is chokepoint behaviour, so a real manager is needed.
    [Test]
    public async Task MoveCluster_MutuallyReferencingTypesAndPartialClass_CrossProject_OneCall_SucceedsAsync()
    {
        using var fixture = new TestSolutionFixture();
        var pairs = WriteClusterFiles(fixture);
        using var manager = await LoadAsync(fixture);
        var tools = BuildTools(manager);
        var errorsBefore = await CountErrorsAsync(manager);

        var result = await MoveSetAsync(tools, pairs, MoveFileNamespaceHandling.keep);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData!.ChangeId, Is.Not.Null.And.Not.Empty, "One change covers the whole set.");
        foreach (var (source, destination) in pairs)
        {
            Assert.That(File.Exists(source), Is.False, $"The source is gone: {source}");
            Assert.That(File.Exists(destination), Is.True, $"The destination exists: {destination}");
        }

        Assert.That(await CountErrorsAsync(manager), Is.LessThanOrEqualTo(errorsBefore), "The move adds no compiler error.");
    }

    [Test]
    public async Task MoveSameClusterFileByFile_StillRefusedAsync()
    {
        // Regression pin: moving one member of the cluster on its own still breaks the build, so the compile gate refuses it.
        using var seeded = SeededContosoOrders.Create(ClusterSources.Select(file => ("ContosoOrders.Tests/" + file.Name, file.Text)).ToArray());
        var source = seeded.PathOf("ContosoOrders.Tests/ClusterLeft.cs");
        var destination = seeded.PathOf("ContosoOrders.Core/Cluster/ClusterLeft.cs");

        var result = await MoveSetAsync(BuildTools(seeded.Manager), [(source, destination)], MoveFileNamespaceHandling.keep);

        AssertRefused(result, FailureCode.ValidationFailed);
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [Test]
    public async Task MoveSet_EligibilityFailure_LeavesEverythingUntouchedAsync()
    {
        using var seeded = SeededContosoOrders.Create(("docs/Good.txt", "good\r\n"));
        var missing = seeded.PathOf("docs/Missing.txt");
        var binary = seeded.PathOf("docs/Binary.txt");
        var nonUtf8 = seeded.PathOf("docs/NotUtf8.txt");
        var good = seeded.PathOf("docs/Good.txt");
        File.WriteAllBytes(binary, [0x50, 0x4B, 0x00, 0x00, 0x01, 0x02]);
        File.WriteAllBytes(nonUtf8, [0x80, 0x81, 0xFE, 0xFF]);
        var pairs = new[]
        {
            (missing, seeded.PathOf("docs/archive/Missing.txt")),
            (binary, seeded.PathOf("docs/archive/Binary.txt")),
            (nonUtf8, seeded.PathOf("docs/archive/NotUtf8.txt")),
            (good, seeded.PathOf("docs/archive/Good.txt")),
        };

        var result = await MoveSetAsync(BuildTools(seeded.Manager), pairs, MoveFileNamespaceHandling.keep);

        // Two distinct reasons among the offenders (not found, not text), so the set reports the shared ineligible code.
        AssertRefused(result, FailureCode.TargetIneligible);
        var offenders = result.ErrorData!.StructuredDetail!.OfType<MoveOffender>().ToList();
        Assert.That(offenders, Has.Count.EqualTo(3), "Every offender is listed, and the good file is not one of them.");
        Assert.That(offenders.Select(offender => Path.GetFileName(offender.Path)), Is.EquivalentTo(new[] { "Missing.txt", "Binary.txt", "NotUtf8.txt" }));
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied, the good file included.");
    }

    [Test]
    public async Task MoveSet_DestinationInNoLoadedProject_RefusesAsync()
    {
        // The planner's text is a plain string (CheckProjectsAndCollectFactsAsync), so the stable fragment is the tool name it names.
        using var seeded = SeededContosoOrders.Create(("ContosoOrders.Core/Loose.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class Loose\r\n{\r\n}\r\n"));
        var source = seeded.PathOf("ContosoOrders.Core/Loose.cs");
        var destination = seeded.PathOf("loose/Lost.cs");

        var result = await MoveSetAsync(BuildTools(seeded.Manager), [(source, destination)], MoveFileNamespaceHandling.keep);

        AssertRefused(result, FailureCode.InvalidArgument, "LoadSolution");
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    // Heavy fixture: undoing one change that restored N files is chokepoint behaviour, so the real manager and workspace tools are needed.
    [Test]
    public async Task UndoChange_RestoresWholeSetAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = await LoadAsync(fixture);
        var workspaceTools = Support.Basic.TestTools.WorkspaceTools(manager);
        var tools = BuildTools(manager, workspaceTools);
        var pairs = new List<(string Source, string Destination)>();
        var originals = new Dictionary<string, byte[]>();
        for (var i = 0; i < 5; i++)
        {
            await fixture.AddFileToSolution(manager, Path.Combine("docs", "UndoSet", $"File{i}.txt"), $"file {i}\r\n");
            var source = PathIn(fixture, "docs", "UndoSet", $"File{i}.txt");
            originals[source] = File.ReadAllBytes(source);
            pairs.Add((source, PathIn(fixture, "docs", "UndoSetMoved", $"File{i}.txt")));
        }

        var moved = await MoveSetAsync(tools, pairs, MoveFileNamespaceHandling.keep);
        Assert.That(moved.IsError, Is.False, moved.ErrorData?.Message);

        var undone = await TestCall.Run(() => workspaceTools.UndoChangeTool(reason: "test message", moved.SuccessData!.ChangeId!));

        Assert.That(undone.IsError, Is.False, undone.ErrorData?.Message);
        foreach (var (source, destination) in pairs)
        {
            Assert.That(File.ReadAllBytes(source), Is.EqualTo(originals[source]), $"The original bytes are back: {source}");
            Assert.That(File.Exists(destination), Is.False, $"The destination is gone: {destination}");
        }
    }

    // Heavy fixture: the folder removal follows a real apply and the undo restores through the real chokepoint.
    [Test]
    public async Task MoveFolderPair_RemovesEmptiedSourceFolders_UndoChangeRestoresFolderAndFilesAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = await LoadAsync(fixture, (Path.Combine("docs", "FolderGone", "One.md"), "# One\r\n"), (Path.Combine("docs", "FolderGone", "Nested", "Two.md"), "# Two\r\n"));
        var workspaceTools = Support.Basic.TestTools.WorkspaceTools(manager);
        var tools = BuildTools(manager, workspaceTools);
        var source = PathIn(fixture, "docs", "FolderGone");
        var destination = PathIn(fixture, "docs", "FolderLanded");
        var oneBytes = File.ReadAllBytes(Path.Combine(source, "One.md"));
        var twoBytes = File.ReadAllBytes(Path.Combine(source, "Nested", "Two.md"));

        var moved = await MoveSetAsync(tools, [(source, destination)], MoveFileNamespaceHandling.keep);

        Assert.That(moved.IsError, Is.False, moved.ErrorData?.Message);
        Assert.That(File.Exists(Path.Combine(destination, "Nested", "Two.md")), Is.True, "The files landed at the destination.");
        Assert.That(Directory.Exists(Path.Combine(source, "Nested")), Is.False, "The emptied subfolder is removed.");
        Assert.That(Directory.Exists(source), Is.False, "The emptied source folder is removed.");
        // TODO: SIGNAL-GAP: removed, left-in-place and would-remove folder facts differ only by message text (WholeFileWriteService.ResolveSourceFolderFacts); a typed fact code would replace these text checks.
        Assert.That((moved.SuccessData!.OtherData ?? []).Select(finding => finding.Message), Has.Some.Contain("removed the source folder"));
        Assert.That((moved.SuccessData!.OtherData ?? []).Select(finding => finding.Message), Has.None.Contain("is left in place"));

        var undone = await TestCall.Run(() => workspaceTools.UndoChangeTool(reason: "test message", moved.SuccessData!.ChangeId!));

        Assert.That(undone.IsError, Is.False, undone.ErrorData?.Message);
        Assert.That(File.ReadAllBytes(Path.Combine(source, "One.md")), Is.EqualTo(oneBytes), "The folder and its file are back.");
        Assert.That(File.ReadAllBytes(Path.Combine(source, "Nested", "Two.md")), Is.EqualTo(twoBytes), "The subfolder and its file are back.");
        Assert.That(File.Exists(Path.Combine(destination, "One.md")), Is.False, "The moved copies are deleted by the undo.");
        Assert.That(File.Exists(Path.Combine(destination, "Nested", "Two.md")), Is.False);
    }

    [Test]
    public async Task MoveFolderPair_FolderStillHoldingSomething_IsKeptAsync()
    {
        // A pre-existing empty subfolder is not one the move emptied, so it stays and keeps its parent; the subfolder the move did empty is removed.
        using var fixture = new TestSolutionFixture();
        using var manager = await LoadAsync(fixture, (Path.Combine("docs", "FolderKeep", "One.md"), "# One\r\n"), (Path.Combine("docs", "FolderKeep", "Nested", "Two.md"), "# Two\r\n"));
        var source = PathIn(fixture, "docs", "FolderKeep");
        Directory.CreateDirectory(Path.Combine(source, "AlreadyEmpty"));

        var result = await MoveSetAsync(BuildTools(manager), [(source, PathIn(fixture, "docs", "FolderKept"))], MoveFileNamespaceHandling.keep);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(Directory.Exists(Path.Combine(source, "AlreadyEmpty")), Is.True, "A folder the move did not empty stays.");
        Assert.That(Directory.Exists(source), Is.True, "The parent of a kept folder stays.");
        Assert.That(Directory.Exists(Path.Combine(source, "Nested")), Is.False, "The subfolder the move emptied is removed.");
        Assert.That((result.SuccessData!.OtherData ?? []).Select(finding => finding.Message), Has.Some.Contain("is left in place"));
    }

    [Test]
    public async Task MoveFolderPair_DryRun_ReportsFolderRemovalWithoutRemovingAsync()
    {
        using var seeded = SeededContosoOrders.Create(("docs/FolderDry/One.md", "# One\r\n"));
        var source = seeded.PathOf("docs/FolderDry");

        var result = await MoveSetAsync(BuildTools(seeded.Manager), [(source, seeded.PathOf("docs/FolderDryMoved"))], MoveFileNamespaceHandling.keep, dryRun: true);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "A dry run applies nothing.");
        Assert.That(Directory.Exists(source), Is.True, "A dry run removes nothing.");
        Assert.That((result.SuccessData!.OtherData ?? []).Select(finding => finding.Message), Has.Some.Contain("would remove the source folder"));
    }

    // Heavy fixture: the verbatim bytes are only observable through the real write chokepoint (same reason as MoveFileTests byte tests).
    [Test]
    public async Task MoveSet_CrlfLfBom_ByteIdenticalAsync()
    {
        using var fixture = new TestSolutionFixture();
        var files = new (string Name, string Text)[]
        {
            ("crlf.txt", "first\r\nsecond\r\n"),
            ("lf.txt", "first\nsecond\n"),
            ("bom.txt", "﻿first\r\nsecond\n"),
        };
        using var manager = await LoadAsync(fixture, files.Select(file => (Path.Combine("docs", "EolSet", file.Name), file.Text)).ToArray());
        var tools = BuildTools(manager);
        var pairs = new List<(string Source, string Destination)>();
        var originals = new Dictionary<string, byte[]>();
        foreach (var (name, text) in files)
        {
            var source = PathIn(fixture, "docs", "EolSet", name);
            originals[source] = File.ReadAllBytes(source);
            pairs.Add((source, PathIn(fixture, "docs", "EolSetMoved", name)));
        }

        var result = await MoveSetAsync(tools, pairs, MoveFileNamespaceHandling.keep);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        foreach (var (source, destination) in pairs)
        {
            Assert.That(File.Exists(source), Is.False, $"The source is gone: {source}");
            Assert.That(File.ReadAllBytes(destination), Is.EqualTo(originals[source]), $"The destination holds the original bytes: {destination}");
        }
    }

    // Heavy fixture: FileMoveMemory and the committed FileMoved effects are written by the chokepoint after the real apply, so a real manager is needed.
    [Test]
    public async Task MoveSet_RecordsFileMoveMemoryAndEffectPerPairAsync()
    {
        using var fixture = new TestSolutionFixture();
        var stems = new[] { "Alpha", "Beta", "Gamma" };
        using var manager = await LoadAsync(fixture, stems.Select(stem => (Path.Combine("docs", "Memory", $"{stem}.txt"), $"{stem}\r\n")).ToArray());
        var tools = BuildTools(manager);
        var pairs = new List<(string Source, string Destination)>();
        foreach (var stem in stems)
        {
            pairs.Add((PathIn(fixture, "docs", "Memory", $"{stem}.txt"), PathIn(fixture, "docs", "MemoryMoved", $"{stem}.txt")));
        }

        StartMoveCall();
        var result = await MoveSetAsync(tools, pairs, MoveFileNamespaceHandling.keep);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        foreach (var (source, destination) in pairs)
        {
            Assert.That(FileMoveMemory.Shared.TryGetCurrentPath(source, out var currentPath, out var toolName), Is.True, $"The move of {source} is remembered.");
            Assert.That(currentPath, Is.EqualTo(Path.GetFullPath(destination)));
            Assert.That(toolName, Is.EqualTo("MoveFile"));
        }

        var fileMoved = stems.Sum(stem => manager.EditAttribution.EditEffects.FindFileMovesByNewFileStem(stem).Count);
        Assert.That(fileMoved, Is.EqualTo(3), "One FileMoved effect per pair.");
    }

    [Test]
    public async Task DryRun_ReturnsExpandedPairs_WritesNothingAsync()
    {
        using var seeded = SeededContosoOrders.Create(("docs/DryFolder/One.md", "# One\r\n"), ("docs/DryFolder/Nested/Two.md", "# Two\r\n"));
        var source = seeded.PathOf("docs/DryFolder");
        var destination = seeded.PathOf("docs/DryDest");

        var result = await MoveSetAsync(BuildTools(seeded.Manager), [(source, destination)], MoveFileNamespaceHandling.keep, dryRun: true);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData!.DryRun, Is.True);
        var affected = result.SuccessData.AffectedFiles.Select(file => file.Absolute).ToList();
        Assert.That(affected, Has.Count.EqualTo(4), "Both paths of each of the two expanded files are listed.");
        Assert.That(affected.Count(path => path.EndsWith("One.md", StringComparison.Ordinal)), Is.EqualTo(2));
        Assert.That(affected.Count(path => path.EndsWith("Two.md", StringComparison.Ordinal)), Is.EqualTo(2));
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "A dry run applies nothing.");
        Assert.That(Directory.Exists(destination), Is.False, "The destination was not created.");
    }

    [Test]
    public async Task NamespaceHandling_CopyAndObsoleteWithTwoFiles_IsInvalidArgumentAsync()
    {
        using var seeded = SeededContosoOrders.Create(("ContosoOrders.Core/TwoA.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class TwoA\r\n{\r\n}\r\n"), ("ContosoOrders.Core/TwoB.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class TwoB\r\n{\r\n}\r\n"));
        var first = seeded.PathOf("ContosoOrders.Core/TwoA.cs");
        var second = seeded.PathOf("ContosoOrders.Core/TwoB.cs");

        var result = await MoveSetAsync(
            BuildTools(seeded.Manager),
            [(first, seeded.PathOf("ContosoOrders.Core/Moved/TwoA.cs")), (second, seeded.PathOf("ContosoOrders.Core/Moved/TwoB.cs"))],
            MoveFileNamespaceHandling.copyAndObsolete);

        AssertRefused(result, FailureCode.InvalidArgument);
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [Test]
    public async Task NamespaceHandling_Update_SetsFolderNamespaces_UpdatesCallers_OneUndoRestoresEverythingAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = await LoadAsync(fixture);
        var workspaceTools = Support.Basic.TestTools.WorkspaceTools(manager);
        var tools = BuildTools(manager, workspaceTools);
        await fixture.AddFileToSolution(manager, Path.Combine(CoreFolder, "UpdateOne.cs"), "namespace ContosoOrders.Core;\r\n\r\npublic class UpdateOne\r\n{\r\n}\r\n");
        await fixture.AddFileToSolution(manager, Path.Combine(CoreFolder, "UpdateTwo.cs"), "namespace ContosoOrders.Core;\r\n\r\npublic class UpdateTwo\r\n{\r\n}\r\n");
        await fixture.AddFileToSolution(manager, Path.Combine(CoreFolder, "UpdateCaller.cs"), "namespace ContosoOrders.Core;\r\n\r\npublic class UpdateCaller\r\n{\r\n    public UpdateOne? One { get; set; }\r\n\r\n    public UpdateTwo? Two { get; set; }\r\n}\r\n");
        var pairs = new List<(string Source, string Destination)>
        {
            (PathIn(fixture, CoreFolder, "UpdateOne.cs"), PathIn(fixture, CoreFolder, "Moved", "UpdateOne.cs")),
            (PathIn(fixture, CoreFolder, "UpdateTwo.cs"), PathIn(fixture, CoreFolder, "Moved", "UpdateTwo.cs")),
        };
        var caller = PathIn(fixture, CoreFolder, "UpdateCaller.cs");
        var originals = pairs.Select(pair => pair.Source).Append(caller).ToDictionary(path => path, path => File.ReadAllBytes(path));
        var errorsBefore = await CountErrorsAsync(manager);

        var result = await MoveSetAsync(tools, pairs, MoveFileNamespaceHandling.update);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData!.ChangeId, Is.Not.Null.And.Not.Empty, "One change covers the moves and the namespace update.");
        foreach (var (source, destination) in pairs)
        {
            Assert.That(File.Exists(source), Is.False, $"The source is gone: {source}");
            Assert.That(File.ReadAllText(destination), Does.Contain("namespace ContosoOrders.Core.Moved;"), $"The namespace matches the folder: {destination}");
        }

        Assert.That(File.ReadAllText(caller), Does.Contain("ContosoOrders.Core.Moved"), "The caller outside the set follows the moved types.");
        Assert.That(result.SuccessData.AffectedFiles.Select(file => file.Absolute), Does.Contain(Path.GetFullPath(caller)).IgnoreCase, "The rewritten caller is among the affected files.");
        Assert.That(await CountErrorsAsync(manager), Is.LessThanOrEqualTo(errorsBefore), "The update adds no compiler error.");

        var undone = await TestCall.Run(() => workspaceTools.UndoChangeTool(reason: "test message", result.SuccessData.ChangeId!));

        Assert.That(undone.IsError, Is.False, undone.ErrorData?.Message);
        foreach (var (path, bytes) in originals)
        {
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes), $"One undo restores the original bytes: {path}");
        }

        foreach (var (_, destination) in pairs)
        {
            Assert.That(File.Exists(destination), Is.False, $"The destination is gone: {destination}");
        }
    }

    [Test]
    public async Task NamespaceHandling_Update_FilesExpectingDifferentNamespaces_MovesEachToItsFolderNamespaceAsync()
    {
        using var seeded = SeededContosoOrders.Create(
            ("ContosoOrders.Core/SplitA.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class SplitA\r\n{\r\n    public SplitB? Other { get; set; }\r\n}\r\n"),
            ("ContosoOrders.Core/SplitB.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class SplitB\r\n{\r\n    public SplitA? Other { get; set; }\r\n}\r\n"),
            ("ContosoOrders.Core/SplitCaller.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class SplitCaller\r\n{\r\n    public SplitA? A { get; set; }\r\n\r\n    public SplitB? B { get; set; }\r\n}\r\n"));
        var first = seeded.PathOf("ContosoOrders.Core/SplitA.cs");
        var second = seeded.PathOf("ContosoOrders.Core/SplitB.cs");
        var caller = seeded.PathOf("ContosoOrders.Core/SplitCaller.cs");
        var firstDestination = seeded.PathOf("ContosoOrders.Core/MovedA/SplitA.cs");
        var secondDestination = seeded.PathOf("ContosoOrders.Core/MovedB/SplitB.cs");
        var errorsBefore = await CountErrorsAsync(seeded.Manager);

        var result = await MoveSetAsync(BuildTools(seeded.Manager), [(first, firstDestination), (second, secondDestination)], MoveFileNamespaceHandling.update);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var firstText = await seeded.Manager.ReadCommittedTextAsync(firstDestination);
        var secondText = await seeded.Manager.ReadCommittedTextAsync(secondDestination);
        var callerText = await seeded.Manager.ReadCommittedTextAsync(caller);
        Assert.That(firstText, Is.Not.Null, "The first moved document is in the committed workspace.");
        Assert.That(secondText, Is.Not.Null, "The second moved document is in the committed workspace.");
        Assert.That(callerText, Is.Not.Null, "The caller is in the committed workspace.");
        Assert.That(firstText, Does.Contain("namespace ContosoOrders.Core.MovedA;"));
        Assert.That(firstText, Does.Contain("using ContosoOrders.Core.MovedB;"), "Each moved file gets a using for the other's namespace.");
        Assert.That(secondText, Does.Contain("namespace ContosoOrders.Core.MovedB;"));
        Assert.That(secondText, Does.Contain("using ContosoOrders.Core.MovedA;"));
        Assert.That(callerText, Does.Contain("ContosoOrders.Core.MovedA").And.Contain("ContosoOrders.Core.MovedB"), "The caller outside the set gets both namespaces.");
        Assert.That(await CountErrorsAsync(seeded.Manager), Is.LessThanOrEqualTo(errorsBefore), "The update adds no compiler error.");
    }

    [Test]
    public async Task NamespaceHandling_Update_PlannerRefusal_CarriesAKeepRetryThatMovesTheFileAsync()
    {
        using var seeded = SeededContosoOrders.Create(("ContosoOrders.Core/NestedNs.cs", "namespace ContosoOrders\r\n{\r\n    namespace Core\r\n    {\r\n        public class NestedNs\r\n        {\r\n        }\r\n    }\r\n}\r\n"));
        var source = seeded.PathOf("ContosoOrders.Core/NestedNs.cs");
        var destination = seeded.PathOf("ContosoOrders.Core/MovedNested/NestedNs.cs");
        var tools = BuildTools(seeded.Manager);

        var result = await MoveSetAsync(tools, [(source, destination)], MoveFileNamespaceHandling.update);

        AssertRefused(result, FailureCode.TargetIneligible);
        var retry = result.ErrorData!.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Set["namespaceHandling"], Is.EqualTo(nameof(MoveFileNamespaceHandling.keep)));
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");

        var retried = await MoveSetAsync(tools, [(source, destination)], Enum.Parse<MoveFileNamespaceHandling>(retry.Set["namespaceHandling"]));

        Assert.That(retried.IsError, Is.False, retried.ErrorData?.Message);
        // The manager is in memory: the move shows in the committed workspace, not on the disk copies.
        Assert.That(await seeded.Manager.ReadCommittedTextAsync(destination), Is.Not.Null, "The retried call moves the file.");
    }

    [Test]
    public async Task NamespaceHandling_Update_PlannerRefusal_WhenKeepBreaksTheBuild_OffersNoKeepRetryAsync()
    {
        using var seeded = SeededContosoOrders.Create(
            ("ContosoOrders.Core/NestedNs.cs", "namespace ContosoOrders\r\n{\r\n    namespace Core\r\n    {\r\n        public class NestedNs\r\n        {\r\n        }\r\n    }\r\n}\r\n"),
            ("ContosoOrders.Core/NestedUser.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class NestedUser\r\n{\r\n    public NestedNs? Item { get; set; }\r\n}\r\n"));
        var source = seeded.PathOf("ContosoOrders.Core/NestedNs.cs");
        var destination = seeded.PathOf("ContosoOrders.Tests/MovedNested/NestedNs.cs");
        var tools = BuildTools(seeded.Manager);

        var result = await MoveSetAsync(tools, [(source, destination)], MoveFileNamespaceHandling.update);

        AssertRefused(result, FailureCode.TargetIneligible);
        Assert.That(result.ErrorData!.Facts.OfType<RetryInputsHint>(), Is.Empty);

        var kept = await MoveSetAsync(tools, [(source, destination)], MoveFileNamespaceHandling.keep);

        AssertRefused(kept, FailureCode.ValidationFailed);
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [Test]
    public async Task NamespaceHandling_Update_DryRun_PlansWithoutWritingAsync()
    {
        using var seeded = SeededContosoOrders.Create(("ContosoOrders.Core/UpdateDry.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class UpdateDry\r\n{\r\n}\r\n"));
        var source = seeded.PathOf("ContosoOrders.Core/UpdateDry.cs");
        var destination = seeded.PathOf("ContosoOrders.Core/MovedDry/UpdateDry.cs");

        var result = await MoveSetAsync(BuildTools(seeded.Manager), [(source, destination)], MoveFileNamespaceHandling.update, dryRun: true);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData!.DryRun, Is.True);
        Assert.That(result.SuccessData.Description, Does.Contain("ContosoOrders.Core.MovedDry"));
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "A dry run applies nothing.");
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task NamespaceHandling_Update_ReportsStaleMentions(bool dryRun)
    {
        using var seeded = SeededContosoOrders.Create(("ContosoOrders.Core/UpdateNamed.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class UpdateNamed\r\n{\r\n    public const string Key = \"ContosoOrders.Core.UpdateNamed\";\r\n}\r\n"));
        var source = seeded.PathOf("ContosoOrders.Core/UpdateNamed.cs");
        var destination = seeded.PathOf("ContosoOrders.Core/MovedNamed/UpdateNamed.cs");

        var result = await MoveSetAsync(BuildTools(seeded.Manager), [(source, destination)], MoveFileNamespaceHandling.update, dryRun: dryRun);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData!.ResidualMentions?.ByBucket, Does.ContainKey("string"));
        Assert.That(result.SuccessData.ResidualMentions!.Examples["string"].Select(example => example.Path), Has.Some.EndsWith("MovedNamed/UpdateNamed.cs"));
    }

    [Test]
    public async Task NamespaceHandling_Keep_ReportsNoMentions()
    {
        using var seeded = SeededContosoOrders.Create(("ContosoOrders.Core/KeptNamed.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class KeptNamed\r\n{\r\n    public const string Key = \"ContosoOrders.Core.KeptNamed\";\r\n}\r\n"));
        var source = seeded.PathOf("ContosoOrders.Core/KeptNamed.cs");
        var destination = seeded.PathOf("ContosoOrders.Core/MovedKept/KeptNamed.cs");

        var result = await MoveSetAsync(BuildTools(seeded.Manager), [(source, destination)], MoveFileNamespaceHandling.keep, dryRun: true);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData!.ResidualMentions, Is.Null);
    }

    // Three Core files to move to Tests: two free, one used by a Core file that stays (SubsetStayer). Tests references Core, not the other way round, so Core cannot see Tests.
    private static readonly (string Name, string Text)[] SubsetSources =
    [
        ("SubsetFreeA.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class SubsetFreeA\r\n{\r\n}\r\n"),
        ("SubsetFreeB.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class SubsetFreeB\r\n{\r\n}\r\n"),
        ("SubsetPinned.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class SubsetPinned\r\n{\r\n}\r\n"),
        ("SubsetStayer.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class SubsetStayer\r\n{\r\n    public SubsetPinned? Pinned { get; set; }\r\n}\r\n"),
    ];

    private static (string RelativePath, string Content)[] SubsetSeeds() => SubsetSources.Select(file => ("ContosoOrders.Core/" + file.Name, file.Text)).ToArray();

    private static List<(string Source, string Destination)> SubsetPairs(Func<string, string> pathOf, params string[] names)
        => names.Select(name => (pathOf("ContosoOrders.Core/" + name), pathOf("ContosoOrders.Tests/Moved/" + name))).ToList();

    [Test]
    public async Task MovableSubsetOnly_MovesSubsetAndListsLeftBehindAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = await LoadAsync(fixture, SubsetSeeds());
        var pairs = SubsetPairs(relative => PathIn(fixture, relative.Split('/')), "SubsetFreeA.cs", "SubsetFreeB.cs", "SubsetPinned.cs");

        var result = await MoveSetAsync(BuildTools(manager), pairs, MoveFileNamespaceHandling.keep, addProjectReferences: true, movableSubsetOnly: true);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(File.Exists(pairs[0].Destination) && File.Exists(pairs[1].Destination), Is.True, "The two free files moved.");
        Assert.That(File.Exists(pairs[0].Source) || File.Exists(pairs[1].Source), Is.False, "The free sources are gone.");
        Assert.That(File.Exists(pairs[2].Source), Is.True, "The pinned file stayed.");
        Assert.That(File.Exists(pairs[2].Destination), Is.False, "The pinned file was not written to its destination.");
        var left = result.SuccessData!.LeftBehind!.Single();
        Assert.That(left.File, Does.EndWith("SubsetPinned.cs"));
        Assert.That(left.BlockerCount, Is.EqualTo(1));
        var blocker = left.Blockers.Single();
        Assert.That(blocker.Kind, Is.EqualTo(MoveBlockerKind.ReferencedFrom));
        Assert.That(blocker.OtherFile, Does.EndWith("SubsetStayer.cs"));
        Assert.That(blocker.TypeName, Does.EndWith("SubsetPinned"));
    }

    [Test]
    public async Task MovableSubsetOnly_DryRun_WritesNothingAsync()
    {
        using var seeded = SeededContosoOrders.Create(SubsetSeeds());
        var pairs = SubsetPairs(seeded.PathOf, "SubsetFreeA.cs", "SubsetFreeB.cs", "SubsetPinned.cs");

        var result = await MoveSetAsync(BuildTools(seeded.Manager), pairs, MoveFileNamespaceHandling.keep, dryRun: true, addProjectReferences: true, movableSubsetOnly: true);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData!.DryRun, Is.True);
        Assert.That(result.SuccessData.LeftBehind!.Select(l => l.File), Has.Some.EndsWith("SubsetPinned.cs"));
        Assert.That(pairs.Select(pair => pair.Source), Has.All.Matches<string>(File.Exists), "Every source is still there.");
        Assert.That(pairs.Select(pair => pair.Destination), Has.None.Matches<string>(File.Exists), "No destination was written.");
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "A dry run applies nothing.");
    }

    [Test]
    public async Task MovableSubsetOnly_NothingMovable_RefusesWithRowsAsync()
    {
        using var seeded = SeededContosoOrders.Create(SubsetSeeds());
        var pairs = SubsetPairs(seeded.PathOf, "SubsetPinned.cs");

        var result = await MoveSetAsync(BuildTools(seeded.Manager), pairs, MoveFileNamespaceHandling.keep, addProjectReferences: true, movableSubsetOnly: true);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        var blocker = result.ErrorData.StructuredDetail!.OfType<MoveBlocker>().Single();
        Assert.That(blocker.Kind, Is.EqualTo(MoveBlockerKind.ReferencedFrom));
        Assert.That(blocker.MovedFile, Does.EndWith("SubsetPinned.cs"));
        Assert.That(blocker.OtherFile, Does.EndWith("SubsetStayer.cs"));
        Assert.That(result.ErrorData.Facts.OfType<RetryInputsHint>(), Is.Empty, "The blocker is a concrete reason; no retry changes it.");
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [Test]
    public async Task MovableSubsetOnly_WithoutAddProjectReferences_RefusesWithRetryAsync()
    {
        using var seeded = SeededContosoOrders.Create(SubsetSeeds());
        var pairs = SubsetPairs(seeded.PathOf, "SubsetFreeA.cs");

        var result = await MoveSetAsync(BuildTools(seeded.Manager), pairs, MoveFileNamespaceHandling.keep, movableSubsetOnly: true);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        var retry = result.ErrorData.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Set[MoveFileParameterNames.AddProjectReferences], Is.EqualTo("true"));
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    // Core holds one file that two other Core files use; moving it to Tests (which references Core) would need Core -> Tests, a cycle.
    [Test]
    public async Task CycleRefusal_ListsEveryBlockerAndSubsetRetryAsync()
    {
        using var seeded = SeededContosoOrders.Create(
            ("ContosoOrders.Core/CyclePinned.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class CyclePinned\r\n{\r\n}\r\n"),
            ("ContosoOrders.Core/CycleUserA.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class CycleUserA\r\n{\r\n    public CyclePinned? Pinned { get; set; }\r\n}\r\n"),
            ("ContosoOrders.Core/CycleUserB.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class CycleUserB\r\n{\r\n    public CyclePinned? Pinned { get; set; }\r\n}\r\n"));
        var pairs = new List<(string Source, string Destination)> { (seeded.PathOf("ContosoOrders.Core/CyclePinned.cs"), seeded.PathOf("ContosoOrders.Tests/Moved/CyclePinned.cs")) };

        var result = await MoveSetAsync(BuildTools(seeded.Manager), pairs, MoveFileNamespaceHandling.keep, addProjectReferences: true);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        var blockers = result.ErrorData.StructuredDetail!.OfType<MoveBlocker>().ToList();
        Assert.That(blockers, Has.Count.EqualTo(2));
        Assert.That(blockers.Select(b => b.Kind), Has.All.EqualTo(MoveBlockerKind.ReferencedFrom));
        Assert.That(blockers.Select(b => b.MovedFile), Has.All.EndsWith("CyclePinned.cs"));
        Assert.That(blockers.Select(b => b.OtherFile), Has.Some.EndsWith("CycleUserA.cs").And.Some.EndsWith("CycleUserB.cs"));
        var retry = result.ErrorData.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Set[MoveFileParameterNames.MovableSubsetOnly], Is.EqualTo("true"));
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    // Reflection pin: the constants that name the parameters in findings must match the tool's real parameter and the wire (camelCase) names.
    [Test]
    public void MoveFileParameterNames_MatchTheToolsActualParameterNames()
    {
        var method = typeof(WholeFileWriteTools).GetMethod(nameof(WholeFileWriteTools.MoveFileTool));
        Assert.That(method, Is.Not.Null, "MoveFileTool exists.");
        var movesParameter = method!.GetParameters().SingleOrDefault(parameter => parameter.Name == "moves");
        Assert.That(movesParameter, Is.Not.Null, "The tool takes a parameter named moves.");
        Assert.That(movesParameter!.ParameterType, Is.EqualTo(typeof(List<FileMovePair>)));
        Assert.That(method.GetParameters().Select(parameter => parameter.Name), Does.Contain(MoveFileParameterNames.MovableSubsetOnly), "The constant names the tool's movableSubsetOnly parameter.");

        var sourceProperty = typeof(FileMovePair).GetProperty(nameof(FileMovePair.SourcePath));
        var destinationProperty = typeof(FileMovePair).GetProperty(nameof(FileMovePair.DestinationPath));
        Assert.That(sourceProperty, Is.Not.Null);
        Assert.That(destinationProperty, Is.Not.Null);
        Assert.That(CamelCaseOf(sourceProperty!.Name), Is.EqualTo(MoveFileParameterNames.SourcePath));
        Assert.That(CamelCaseOf(destinationProperty!.Name), Is.EqualTo(MoveFileParameterNames.DestinationPath));
    }
}

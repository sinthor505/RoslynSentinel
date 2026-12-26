using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.GitOps;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Basic;

// MoveFile with namespaceHandling copyAndObsolete on a .cs file (slice 14-5, MoveFileCopyAndObsolete): the checks and the best-effort caller migration of
// slices 14-1..14-4 run, then the copy, the [Obsolete]-marked original and the migrated callers are applied as one compile-gated change set (one operation blob,
// one changeId). Tests about blobs, undo and BOM/EOL bytes run on a real PersistentWorkspaceManager over a TestSolutionFixture copy of ContosoOrders;
// refusals, dry runs and description/compile-state tests run on SeededContosoOrders. Layout used: types in ContosoOrders.Core/Legacy (namespace
// ContosoOrders.Core.Legacy) are copied to ContosoOrders.Core/Modern (ContosoOrders.Core.Modern); callers live in ContosoOrders.Core/Consumers. A generated
// Gen/Api.g.cs file is never rewritten, so a caller that passes the new type to its Take(Legacy.Widget) cannot move and stays on the old type.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WholeFileWriteTools")]
public sealed class MoveFileCopyAndObsoleteTests
{
    private const string CoreFolder = "ContosoOrders.Core";
    private const string OldNamespace = "ContosoOrders.Core.Legacy";
    private const string NewNamespace = "ContosoOrders.Core.Modern";

    private static async Task<PersistentWorkspaceManager> LoadAsync(TestSolutionFixture fixture)
    {
        var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath, null, TestSolutionFixture.LoadTimeout);
        await RecordedRestore.ForAsync(fixture.SolutionPath);
        return manager;
    }

    private static WholeFileWriteService BuildTools(IWorkspaceManager manager, WorkspaceServiceSet workspaceTools)
    {
        var diffEngine = Support.Basic.TestEngines.DiffEngine();
        var validationEngine = Support.Basic.TestEngines.ValidationEngine(manager, diffEngine, NullLogger<ValidationEngine>.Instance);
        return Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(RoslynSentinel.Tests.Support.Basic.TestTools.ToolContainer(manager), manager, validationEngine, diffEngine, NullLogger<WholeFileWriteService>.Instance, Support.Basic.TestEngines.SymbolNavigationEngine(manager, NullLogger<SymbolNavigationEngine>.Instance));
    }

    private static WholeFileWriteService BuildTools(IWorkspaceManager manager) => BuildTools(manager,RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager));

    private static string PathIn(TestSolutionFixture fixture, params string[] segments) =>
        Path.Combine(new[] { fixture.SolutionDirectory }.Concat(segments).ToArray());

    private static string PathIn(SeededContosoOrders seeded, params string[] segments) => seeded.PathOf(Path.Combine(segments));

    // Lines joined with the given line ending plus a final one, so the seeded text does not depend on this file's own line endings.
    private static string Join(string eol, params string[] lines) => string.Join(eol, lines) + eol;

    private static string WidgetText(string eol = "\r\n") => Join(eol, $"namespace {OldNamespace};", "", "public class Widget", "{", "    public int Size;", "}");

    private static string CallerText(string name, string eol = "\r\n") =>
        Join(eol, $"using {OldNamespace};", "", "namespace ContosoOrders.Core.Consumers;", "", $"public class {name}", "{", "    public Widget Item = new Widget();", "}");

    private static string StuckText() =>
        Join("\r\n", $"using {OldNamespace};", "", "namespace ContosoOrders.Core.Consumers;", "", "public class Stuck", "{", "    public void Run()", "    {", "        ContosoOrders.Core.Gen.Api.Take(new Widget());", "    }", "}");

    private static string GeneratedApiText() =>
        Join("\r\n", "namespace ContosoOrders.Core.Gen;", "", "public static class Api", "{", $"    public static void Take({OldNamespace}.Widget widget)", "    {", "    }", "}");

    // Writes the files to disk (relative to the solution directory), then reloads the solution once and acknowledges the external changes.
    private static async Task SeedAsync(TestSolutionFixture fixture, IWorkspaceManager manager, params (string Relative, string Content)[] files)
    {
        foreach (var (relative, content) in files)
        {
            await fixture.AddFileToSolution(manager, relative, content, reloadSolution: false);
        }

        await manager.LoadSolutionAsync(fixture.SolutionPath, null, TestSolutionFixture.LoadTimeout);
        await RecordedRestore.ForAsync(fixture.SolutionPath);
        manager.Drift.ClearExternalFileChanges();
    }

    private static async Task<IReadOnlyList<Diagnostic>> CompileCoreAsync(IWorkspaceManager manager)
    {
        var solution = await manager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var project = solution.Projects.Single(candidate => candidate.Name == CoreFolder);
        var compilation = await project.GetCompilationAsync();
        return compilation!.GetDiagnostics();
    }

    private static List<Diagnostic> ErrorsOf(IEnumerable<Diagnostic> diagnostics) => diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToList();

    private static string FileOf(Diagnostic diagnostic) => Path.GetFileName(diagnostic.Location.SourceTree?.FilePath ?? string.Empty);

    // True when the three bytes at the offset are the UTF-8 BOM (EF BB BF).
    private static bool HasBomAt(byte[] bytes, int offset) =>
        bytes.Length >= offset + 3 && bytes[offset] == 0xEF && bytes[offset + 1] == 0xBB && bytes[offset + 2] == 0xBF;

    private static void AssertRefused(ResultError error, string expectedCode, params string[] expectedFragments)
    {
        Assert.That(error.ErrorCode, Is.EqualTo(expectedCode));
        foreach (var fragment in expectedFragments)
        {
            Assert.That(error.Message, Does.Contain(fragment));
        }

        // Facts and options only: no policy words (CLAUDE.md, tool error text).
        Assert.That(error.Message, Does.Not.Contain("MUST"));
        Assert.That(error.Message, Does.Not.Contain("stop").IgnoreCase);
        Assert.That(error.Message, Does.Not.Contain("do not").IgnoreCase);
    }

    private static void AssertKeepOffered(ResultError error)
    {
        var retry = error.Facts!.OfType<RetryInputsHint>().Single(hint => hint.Set.ContainsKey("namespaceHandling"));
        Assert.That(retry.Set["namespaceHandling"], Is.EqualTo("keep"));
    }

    private static void AssertKeepNotOffered(ResultError error) =>
        Assert.That(error.Facts!.OfType<RetryInputsHint>().Where(hint => hint.Set.ContainsKey("namespaceHandling")), Is.Empty);

    private static Task<NamespaceChangeView> MoveAsync(
        WholeFileWriteService tools, (string Source, string Destination)[] pairs, MoveFileNamespaceHandling handling, bool dryRun = false) =>
        tools.MoveFileTool(reason: "test message", moves: pairs.Select(pair => new FileMovePair { SourcePath = pair.Source, DestinationPath = pair.Destination }).ToList(), namespaceHandling: handling, dryRun: dryRun);

    private static string OperationsFolder(TestSolutionFixture fixture) => Path.Combine(fixture.SolutionDirectory, ".roslynsentinel", "operations");

    private static int OperationBlobCount(TestSolutionFixture fixture) =>
        Directory.Exists(OperationsFolder(fixture)) ? Directory.GetFiles(OperationsFolder(fixture), "*.json").Length : 0;

    private static Task<NamespaceChangeView> CopyAsync(WholeFileWriteService tools, string source, string destination) =>
        tools.MoveFileTool(reason: "test message", moves: [new FileMovePair { SourcePath = source, DestinationPath = destination }], namespaceHandling: MoveFileNamespaceHandling.copyAndObsolete);

    [Test]
    public async Task CopyAndObsolete_TwoCallers_MigratesOneAndListsTheOtherWithItsErrorAsync()
    {
        using var seeded = SeededContosoOrders.Create(
            (Path.Combine(CoreFolder, "Legacy", "Widget.cs"), WidgetText()),
            (Path.Combine(CoreFolder, "Gen", "Api.g.cs"), GeneratedApiText()),
            (Path.Combine(CoreFolder, "Consumers", "Good.cs"), CallerText("Good")),
            (Path.Combine(CoreFolder, "Consumers", "Stuck.cs"), StuckText()));
        var manager = seeded.Manager;
        var tools = BuildTools(manager);
        var errorsBefore = ErrorsOf(await CompileCoreAsync(manager)).Count;
        var source = PathIn(seeded, CoreFolder, "Legacy", "Widget.cs");
        var destination = PathIn(seeded, CoreFolder, "Modern", "Widget.cs");

        var result = await CopyAsync(tools, source, destination);

        Assert.That(ServiceError.IsError(result), Is.False);
        var summary = result;
        Assert.That(summary.Status, Is.EqualTo("applied"));
        Assert.That(summary.ChangeId, Is.Not.Null.And.Not.Empty);
        Assert.That(summary.AffectedFiles.Select(file => Path.GetFileName(file.Absolute)), Is.EquivalentTo(new[] { "Widget.cs", "Widget.cs", "Good.cs" }), "The copy, the original and the one migrated caller.");
        Assert.That(summary.Description, Does.Contain("Good.cs (Using"), "The migrated caller is listed with its mode.");
        Assert.That(summary.Description, Does.Contain("Stuck.cs:").And.Contain("CS1503"), "The remaining caller is listed with its first reference line and the blocking error id.");

        Assert.That(await manager.ReadCommittedTextAsync(PathIn(seeded, CoreFolder, "Consumers", "Good.cs")), Does.Contain($"using {NewNamespace};").And.Not.Contain("Legacy"));
        Assert.That(await manager.ReadCommittedTextAsync(PathIn(seeded, CoreFolder, "Consumers", "Stuck.cs")), Is.EqualTo(StuckText()), "The remaining caller is unchanged.");

        // The compile state of the applied solution: no new error, and the remaining caller only warns about the [Obsolete] type.
        var diagnostics = await CompileCoreAsync(manager);
        Assert.That(ErrorsOf(diagnostics).Count, Is.EqualTo(errorsBefore), string.Join(" | ", ErrorsOf(diagnostics).Select(diagnostic => $"{diagnostic.Id} {FileOf(diagnostic)} {diagnostic.GetMessage()}")));
        var stuckWarnings = diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning && FileOf(diagnostic) == "Stuck.cs").Select(diagnostic => diagnostic.Id).Distinct().ToList();
        Assert.That(stuckWarnings, Is.EqualTo(new[] { "CS0618" }));
        Assert.That(diagnostics.Where(diagnostic => FileOf(diagnostic) == "Good.cs" && diagnostic.Id == "CS0618"), Is.Empty, "The migrated caller no longer uses the obsolete type.");
    }

    [Test]
    public async Task CopyAndObsolete_DestinationInTheSameNamespace_IsRefusedAndWritesNothingAsync()
    {
        using var seeded = SeededContosoOrders.Create((Path.Combine(CoreFolder, "Legacy", "Same.cs"), Join("\r\n", $"namespace {OldNamespace};", "", "public class Same", "{", "}")));
        var tools = BuildTools(seeded.Manager);
        var source = PathIn(seeded, CoreFolder, "Legacy", "Same.cs");
        var destination = PathIn(seeded, CoreFolder, "Legacy", "SameMoved.cs");

        var result = await ServiceError.ExpectAsync(() => CopyAsync(tools, source, destination));

        AssertRefused(result, FailureCode.InvalidArgument, OldNamespace);
        AssertKeepOffered(result);
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");

        // The offered retry is the same call with namespaceHandling keep, and it goes through.
        var retried = await MoveAsync(tools, [(source, destination)], MoveFileNamespaceHandling.keep);
        Assert.That(ServiceError.IsError(retried), Is.False);
        // The seeded manager is in memory, so the move is read from its committed solution, not the disk copies.
        var committed = await seeded.Manager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var paths = committed.Projects.SelectMany(project => project.Documents).Select(document => document.FilePath).ToList();
        Assert.That(paths, Does.Contain(destination).And.Not.Contain(source));
    }

    [Test]
    public async Task CopyAndObsolete_WithMovableSubsetOnly_OffersTheKeepRetryWithTheSubsetOffAsync()
    {
        using var seeded = SeededContosoOrders.Create((Path.Combine(CoreFolder, "Legacy", "Widget.cs"), WidgetText()));
        var tools = BuildTools(seeded.Manager);
        var source = PathIn(seeded, CoreFolder, "Legacy", "Widget.cs");
        var destination = PathIn(seeded, CoreFolder, "Modern", "Widget.cs");

        var result = await ServiceError.ExpectAsync(() => tools.MoveFileTool(reason: "test message", moves: [new FileMovePair { SourcePath = source, DestinationPath = destination }], namespaceHandling: MoveFileNamespaceHandling.copyAndObsolete, movableSubsetOnly: true));

        AssertRefused(result, FailureCode.InvalidArgument);
        var retry = result.Facts!.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Set["namespaceHandling"], Is.EqualTo("keep"));
        Assert.That(retry.Set["movableSubsetOnly"], Is.EqualTo("false"));
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");

        var retried = await MoveAsync(tools, [(source, destination)], MoveFileNamespaceHandling.keep);
        Assert.That(ServiceError.IsError(retried), Is.False);
    }

    [Test]
    public async Task CopyAndObsolete_WithMovableSubsetOnlyAndKeepWouldBreakTheBuild_OffersNoRetryAsync()
    {
        using var seeded = SeededContosoOrders.Create(
            (Path.Combine(CoreFolder, "Legacy", "Widget.cs"), WidgetText()),
            (Path.Combine(CoreFolder, "Consumers", "Good.cs"), CallerText("Good")));
        var tools = BuildTools(seeded.Manager);
        var source = PathIn(seeded, CoreFolder, "Legacy", "Widget.cs");
        var destination = PathIn(seeded, CoreFolder, "Modern", "Widget.txt");

        var result = await ServiceError.ExpectAsync(() => tools.MoveFileTool(reason: "test message", moves: [new FileMovePair { SourcePath = source, DestinationPath = destination }], namespaceHandling: MoveFileNamespaceHandling.copyAndObsolete, movableSubsetOnly: true));

        AssertRefused(result, FailureCode.InvalidArgument);
        Assert.That(result.Facts!.OfType<RetryInputsHint>(), Is.Empty);
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [Test]
    public async Task CopyAndObsolete_TypePartialAcrossFiles_IsRefusedAndWritesNothingAsync()
    {
        var partOne = Join("\r\n", $"namespace {OldNamespace};", "", "public partial class Split", "{", "    public int One;", "}");
        var partTwo = Join("\r\n", $"namespace {OldNamespace};", "", "public partial class Split", "{", "    public int Two;", "}");
        using var seeded = SeededContosoOrders.Create(
            (Path.Combine(CoreFolder, "Legacy", "Split.cs"), partOne),
            (Path.Combine(CoreFolder, "Legacy", "Split.Other.cs"), partTwo));
        var tools = BuildTools(seeded.Manager);
        var source = PathIn(seeded, CoreFolder, "Legacy", "Split.cs");
        var destination = PathIn(seeded, CoreFolder, "Modern", "Split.cs");

        var result = await ServiceError.ExpectAsync(() => CopyAsync(tools, source, destination));

        AssertRefused(result, FailureCode.TargetIneligible, "partial", "Split.Other.cs");
        AssertKeepOffered(result);
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [Test]
    public async Task CopyAndObsolete_DestinationExists_IsRefusedByTheGenericValidationAsync()
    {
        using var seeded = SeededContosoOrders.Create(
            (Path.Combine(CoreFolder, "Legacy", "Taken.cs"), Join("\r\n", $"namespace {OldNamespace};", "", "public class Taken", "{", "}")),
            (Path.Combine(CoreFolder, "Modern", "Taken.cs"), Join("\r\n", $"namespace {NewNamespace};", "", "public class Elsewhere", "{", "}")));
        var tools = BuildTools(seeded.Manager);
        var source = PathIn(seeded, CoreFolder, "Legacy", "Taken.cs");
        var destination = PathIn(seeded, CoreFolder, "Modern", "Taken.cs");

        var result = await ServiceError.ExpectAsync(() => CopyAsync(tools, source, destination));

        AssertRefused(result, FailureCode.InvalidArgument, "already exists");
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [Test]
    public async Task CopyAndObsolete_NoCallers_CopiesTheTextMarksTheOriginalAndWritesOneOperationBlobAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = await LoadAsync(fixture);
        var tools = BuildTools(manager);
        var text = Join("\r\n", $"namespace {OldNamespace};", "", "public class Solo", "{", "    public int Value => 1;", "}");
        await SeedAsync(fixture, manager, (Path.Combine(CoreFolder, "Legacy", "Solo.cs"), text));
        var source = PathIn(fixture, CoreFolder, "Legacy", "Solo.cs");
        var destination = PathIn(fixture, CoreFolder, "Modern", "Solo.cs");

        var result = await CopyAsync(tools, source, destination);

        Assert.That(ServiceError.IsError(result), Is.False);
        var summary = result;
        Assert.That(summary.ChangeId, Is.Not.Null.And.Not.Empty);
        Assert.That(summary.Description, Does.Contain("Copied").And.Contain(NewNamespace).And.Contain("no caller file referenced them"));
        var copy = File.ReadAllText(destination);
        Assert.That(copy, Does.Contain($"namespace {NewNamespace};").And.Contain("public class Solo").And.Not.Contain("Legacy").And.Not.Contain("Obsolete"));
        var original = File.ReadAllText(source);
        Assert.That(original, Does.Contain($"[System.Obsolete(\"Use {NewNamespace}.Solo\")]").And.Contain($"namespace {OldNamespace};"));

        Assert.That(OperationBlobCount(fixture), Is.EqualTo(1), "One operation blob for the whole change.");
        var blobPath = OperationBlobWriter.FindBlobPath(summary.ChangeId!, fixture.SolutionDirectory);
        Assert.That(blobPath, Is.Not.Null);
        Assert.That(Path.GetFileName(blobPath!), Does.StartWith("copy_and_obsolete_file_"));
        Assert.That(File.ReadAllText(blobPath!), Does.Contain("Solo.cs"));

        // A copy leaves the source in place, so Git(status) must not offer the "moved by MoveFile" hint that reads the move_file blobs.
        Assert.That(GitStatusRenameHints.ReadMovePairs(fixture.SolutionDirectory, fixture.SolutionDirectory), Is.Empty);
    }

    [Test]
    public async Task CopyAndObsolete_ThenUndoChange_RestoresTheSourceAndCallersAndRemovesTheCopyAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = await LoadAsync(fixture);
        var workspaceTools =RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);
        var tools = BuildTools(manager, workspaceTools);
        await SeedAsync(fixture, manager,
            (Path.Combine(CoreFolder, "Legacy", "Widget.cs"), WidgetText()),
            (Path.Combine(CoreFolder, "Consumers", "Good.cs"), CallerText("Good")));
        var source = PathIn(fixture, CoreFolder, "Legacy", "Widget.cs");
        var destination = PathIn(fixture, CoreFolder, "Modern", "Widget.cs");
        var caller = PathIn(fixture, CoreFolder, "Consumers", "Good.cs");
        var applied = await CopyAsync(tools, source, destination);
        Assert.That(ServiceError.IsError(applied), Is.False);
        Assert.That(File.ReadAllText(caller), Does.Contain(NewNamespace), "The caller was migrated before the undo.");

        var undone = await workspaceTools.WorkspaceFileEdit.UndoChange(reason: "test message", changeId: applied.ChangeId!);

        Assert.That(ServiceError.IsError(undone), Is.False);
        Assert.That(File.ReadAllText(source), Is.EqualTo(WidgetText()), "The original is back exactly.");
        Assert.That(File.ReadAllText(caller), Is.EqualTo(CallerText("Good")), "The migrated caller is back exactly.");
        Assert.That(File.Exists(destination), Is.False, "The copy is removed.");
    }

    [Test]
    public async Task CopyAndObsolete_CallersWithBomAndWithLf_KeepTheirBomAndLineEndingsAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = await LoadAsync(fixture);
        var tools = BuildTools(manager);
        await SeedAsync(fixture, manager,
            (Path.Combine(CoreFolder, "Legacy", "Widget.cs"), WidgetText()),
            (Path.Combine(CoreFolder, "Consumers", "BomCaller.cs"), "﻿" + CallerText("BomCaller")),
            (Path.Combine(CoreFolder, "Consumers", "LfCaller.cs"), CallerText("LfCaller", "\n")));
        var bomPath = PathIn(fixture, CoreFolder, "Consumers", "BomCaller.cs");
        var lfPath = PathIn(fixture, CoreFolder, "Consumers", "LfCaller.cs");

        var result = await CopyAsync(tools, PathIn(fixture, CoreFolder, "Legacy", "Widget.cs"), PathIn(fixture, CoreFolder, "Modern", "Widget.cs"));

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(result.Description, Does.Contain("BomCaller.cs (").And.Contain("LfCaller.cs ("), "Both callers migrated.");
        var bomBytes = File.ReadAllBytes(bomPath);
        Assert.That(HasBomAt(bomBytes, 0), Is.True, "The BOM is kept.");
        Assert.That(HasBomAt(bomBytes, 3), Is.False, "The BOM is written once, not twice.");
        Assert.That(File.ReadAllText(bomPath), Does.Contain($"using {NewNamespace};").And.Contain("\r\n"), "The CRLF caller migrated and keeps CRLF.");
        var lfBytes = File.ReadAllBytes(lfPath);
        Assert.That(Array.IndexOf(lfBytes, (byte)'\r'), Is.EqualTo(-1), "The LF caller gains no CR.");
        Assert.That(HasBomAt(lfBytes, 0), Is.False, "No BOM appears on the LF caller.");
        Assert.That(File.ReadAllText(lfPath), Does.Contain($"using {NewNamespace};"));
    }

    [Test]
    public async Task CopyAndObsolete_SourceWithBom_KeepsTheBomOnceInTheCopyAndTheOriginalAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = await LoadAsync(fixture);
        var tools = BuildTools(manager);
        await SeedAsync(fixture, manager, (Path.Combine(CoreFolder, "Legacy", "BomWidget.cs"), "﻿" + Join("\r\n", $"namespace {OldNamespace};", "", "public class BomWidget", "{", "}")));
        var source = PathIn(fixture, CoreFolder, "Legacy", "BomWidget.cs");
        var destination = PathIn(fixture, CoreFolder, "Modern", "BomWidget.cs");

        var result = await CopyAsync(tools, source, destination);

        Assert.That(ServiceError.IsError(result), Is.False);
        foreach (var path in new[] { source, destination })
        {
            var bytes = File.ReadAllBytes(path);
            Assert.That(HasBomAt(bytes, 0), Is.True, $"{Path.GetFileName(path)} keeps the BOM.");
            Assert.That(HasBomAt(bytes, 3), Is.False, $"{Path.GetFileName(path)} has the BOM once.");
        }
    }

    [Test]
    public async Task CopyAndObsolete_TypeWithStaticFields_IsListedAsHavingStateTwiceAsync()
    {
        using var seeded = SeededContosoOrders.Create((Path.Combine(CoreFolder, "Legacy", "Tally.cs"), Join("\r\n", $"namespace {OldNamespace};", "", "public class Tally", "{", "    public static int Count;", "}")));
        var tools = BuildTools(seeded.Manager);

        var result = await CopyAsync(tools, PathIn(seeded, CoreFolder, "Legacy", "Tally.cs"), PathIn(seeded, CoreFolder, "Modern", "Tally.cs"));

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(result.Description, Does.Contain("own static state: Tally"));
    }

    // Counts the instance-form compiles (the chokepoint wrapper's compile gate goes through ValidateChangesWithCandidateAsync). The migration compiles through the
    // static ValidationEngine entry point, which this spy does not see: a count of 0 here means the wrapper added no compile on top of the migration's own.
    private sealed class CountingValidationEngine : ValidationEngine
    {
        private int _compiles;

        public CountingValidationEngine(IWorkspaceManager workspaceManager)
            : base(workspaceManager, Support.Basic.TestEngines.DiffEngine(), NullLogger<ValidationEngine>.Instance)
        {
        }

        public int Compiles => Volatile.Read(ref _compiles);

        public override Task<ValidationCandidateResult> ValidateChangesWithCandidateAsync(IReadOnlyDictionary<FilePathWrapper, string> fileChanges, IReadOnlyCollection<FilePathWrapper>? removePaths = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _compiles);
            return base.ValidateChangesWithCandidateAsync(fileChanges, removePaths, cancellationToken);
        }
    }

    private static WholeFileWriteService BuildToolsWith(IWorkspaceManager manager, ValidationEngine validationEngine) =>
       Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(RoslynSentinel.Tests.Support.Basic.TestTools.ToolContainer(manager), manager, validationEngine, Support.Basic.TestEngines.DiffEngine(), NullLogger<WholeFileWriteService>.Instance, Support.Basic.TestEngines.SymbolNavigationEngine(manager, NullLogger<SymbolNavigationEngine>.Instance));

    [Test]
    public async Task CopyAndObsolete_Success_AddsNoSecondCompileOnTopOfTheMigrationsAsync()
    {
        using var seeded = SeededContosoOrders.Create(
            (Path.Combine(CoreFolder, "Legacy", "Widget.cs"), WidgetText()),
            (Path.Combine(CoreFolder, "Consumers", "Good.cs"), CallerText("Good")));
        var manager = seeded.Manager;
        var spy = new CountingValidationEngine(manager);
        var tools = BuildToolsWith(manager, spy);

        var result = await CopyAsync(tools, PathIn(seeded, CoreFolder, "Legacy", "Widget.cs"), PathIn(seeded, CoreFolder, "Modern", "Widget.cs"));

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(spy.Compiles, Is.EqualTo(0), "The migration already compiled this exact set; the chokepoint wrapper must not compile it again.");
        Assert.That(await manager.ReadCommittedTextAsync(PathIn(seeded, CoreFolder, "Consumers", "Good.cs")), Does.Contain($"using {NewNamespace};"));
        Assert.That(await manager.ReadCommittedTextAsync(PathIn(seeded, CoreFolder, "Modern", "Widget.cs")), Does.Contain($"namespace {NewNamespace};"));
    }

    [Test]
    public async Task ValidateAndApply_PreValidatedAgainstTheCommittedSolution_SkipsTheCompileAndAnotherSolutionStillCompilesAsync()
    {
        using var seeded = SeededContosoOrders.Create((Path.Combine(CoreFolder, "Legacy", "Widget.cs"), WidgetText()));
        var manager = seeded.Manager;
        var spy = new CountingValidationEngine(manager);
        var committed = await manager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var broken = new DocumentChangeSet { [PathIn(seeded, CoreFolder, "Modern", "Broken.cs")] = Join("\r\n", $"namespace {NewNamespace};", "", "public class Broken", "{", "    public int Value = ;", "}") };

        var skipped = await Support.Basic.TestEngines.ValidateAndApplyService(manager).ValidateAndApplyAsync(spy, manager, NullLogger.Instance, broken, "spy_test", dryRun: true, preValidatedAgainst: committed);

        Assert.That(skipped.DryRun, Is.True, "The caller vouched for the text, so the wrapper trusts it while the committed solution is unchanged.");
        Assert.That(spy.Compiles, Is.EqualTo(0));

        // The workspace moved on (a different Solution instance): the vouching is void and the wrapper compiles and refuses as before.
        var moved = committed.Projects.First().AddDocument("Spacer.cs", "class Spacer { }").Project.Solution;
        var refused = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Support.Basic.TestEngines.ValidateAndApplyService(manager).ValidateAndApplyAsync(spy, manager, NullLogger.Instance, broken, "spy_test", dryRun: true, preValidatedAgainst: moved));

        Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(spy.Compiles, Is.EqualTo(1));

        var unvouched = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Support.Basic.TestEngines.ValidateAndApplyService(manager).ValidateAndApplyAsync(spy, manager, NullLogger.Instance, broken, "spy_test", dryRun: true));

        Assert.That(unvouched.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed), "Without the parameter every caller compiles as before.");
        Assert.That(spy.Compiles, Is.EqualTo(2));
    }

    [Test]
    public async Task CopyAndObsolete_CopyThatBreaksTheBuild_IsRefusedAsValidationFailedAndWritesNothingAsync()
    {
        // Modern already declares Widget in another file, so the copy duplicates it (CS0101) in the base set.
        using var seeded = SeededContosoOrders.Create(
            (Path.Combine(CoreFolder, "Legacy", "Widget.cs"), WidgetText()),
            (Path.Combine(CoreFolder, "Modern", "Existing.cs"), Join("\r\n", $"namespace {NewNamespace};", "", "public class Widget", "{", "}")));
        var spy = new CountingValidationEngine(seeded.Manager);
        var tools = BuildToolsWith(seeded.Manager, spy);
        var source = PathIn(seeded, CoreFolder, "Legacy", "Widget.cs");
        var destination = PathIn(seeded, CoreFolder, "Modern", "Widget.cs");

        var result = await ServiceError.ExpectAsync(() => CopyAsync(tools, source, destination));

        AssertRefused(result, FailureCode.ValidationFailed);
        AssertKeepOffered(result);
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    // Refusals of the checks (no type, several namespaces) and of the edits (nested blocks, global namespace next to other members, a self-qualified own type),
    // each for a move that compiles with the namespaces kept.
    [TestCase("namespace ContosoOrders.Core.Legacy;\r\n", TestName = "NoTopLevelType")]
    [TestCase("namespace ContosoOrders.Core.Legacy { public class A1 { } }\r\nnamespace ContosoOrders.Core.Other { public class B1 { } }\r\n", TestName = "SeveralNamespaces")]
    [TestCase("namespace ContosoOrders.Core { namespace Legacy { public class Nest { } } }\r\n", TestName = "NestedNamespaceBlocks")]
    [TestCase("public class Loose1 { }\r\nnamespace ContosoOrders.Core.Other { }\r\n", TestName = "GlobalNamespaceNextToOtherMembers")]
    [TestCase("namespace ContosoOrders.Core.Legacy;\r\n\r\npublic class Selfy { public ContosoOrders.Core.Legacy.Selfy Next = null!; }\r\n", TestName = "SelfQualifiedOwnType")]
    public async Task CopyAndObsolete_IneligibleSource_OffersTheKeepRetryAsync(string text)
    {
        using var seeded = SeededContosoOrders.Create((Path.Combine(CoreFolder, "Legacy", "Odd.cs"), text));
        var tools = BuildTools(seeded.Manager);

        var result = await ServiceError.ExpectAsync(() => CopyAsync(tools, PathIn(seeded, CoreFolder, "Legacy", "Odd.cs"), PathIn(seeded, CoreFolder, "Modern", "Odd.cs")));

        AssertRefused(result, FailureCode.TargetIneligible);
        AssertKeepOffered(result);
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [Test]
    public async Task CopyAndObsolete_PartiallyQualifiedNamespaceName_OffersTheKeepRetryAsync()
    {
        using var seeded = SeededContosoOrders.Create(
            (Path.Combine(CoreFolder, "Legacy", "Sub", "Thing.cs"), Join("\r\n", $"namespace {OldNamespace}.Sub;", "", "public class Thing", "{", "}")),
            (Path.Combine(CoreFolder, "Legacy", "Holder.cs"), Join("\r\n", $"namespace {OldNamespace};", "", "public class Holder", "{", "    public Sub.Thing Item = new Sub.Thing();", "}")));
        var tools = BuildTools(seeded.Manager);

        var result = await ServiceError.ExpectAsync(() => CopyAsync(tools, PathIn(seeded, CoreFolder, "Legacy", "Holder.cs"), PathIn(seeded, CoreFolder, "Modern", "Holder.cs")));

        AssertRefused(result, FailureCode.TargetIneligible);
        AssertKeepOffered(result);
    }

    [Test]
    public async Task CopyAndObsolete_SourceOutsideTheSolution_OffersTheKeepRetryAsync()
    {
        using var seeded = SeededContosoOrders.Create((Path.Combine("docs", "Stray.cs"), Join("\r\n", "namespace ContosoOrders.Docs;", "", "public class Stray", "{", "}")));
        var tools = BuildTools(seeded.Manager);

        var result = await ServiceError.ExpectAsync(() => CopyAsync(tools, PathIn(seeded, "docs", "Stray.cs"), PathIn(seeded, CoreFolder, "Modern", "Stray.cs")));

        AssertKeepOffered(result);
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [Test]
    public async Task CopyAndObsolete_DryRun_OffersTheKeepRetryAndTheDryRunRetryWritesNothingAsync()
    {
        using var seeded = SeededContosoOrders.Create((Path.Combine(CoreFolder, "Legacy", "Widget.cs"), WidgetText()));
        var tools = BuildTools(seeded.Manager);
        var source = PathIn(seeded, CoreFolder, "Legacy", "Widget.cs");
        var destination = PathIn(seeded, CoreFolder, "Modern", "Widget.cs");

        var result = await ServiceError.ExpectAsync(() => MoveAsync(tools, [(source, destination)], MoveFileNamespaceHandling.copyAndObsolete, dryRun: true));

        AssertRefused(result, FailureCode.InvalidArgument);
        AssertKeepOffered(result);
        var retried = await MoveAsync(tools, [(source, destination)], MoveFileNamespaceHandling.keep, dryRun: true);
        Assert.That(ServiceError.IsError(retried), Is.False);
        Assert.That(seeded.Manager.Files.FileExists(destination), Is.False);
    }

    [Test]
    public async Task CopyAndObsolete_TwoFiles_OffersTheKeepRetryForTheSetAsync()
    {
        using var seeded = SeededContosoOrders.Create(
            (Path.Combine(CoreFolder, "Legacy", "First.cs"), Join("\r\n", $"namespace {OldNamespace};", "", "public class First", "{", "}")),
            (Path.Combine(CoreFolder, "Legacy", "Second.cs"), Join("\r\n", $"namespace {OldNamespace};", "", "public class Second", "{", "}")));
        var tools = BuildTools(seeded.Manager);

        var result = await ServiceError.ExpectAsync(() => MoveAsync(tools,
        [(PathIn(seeded, CoreFolder, "Legacy", "First.cs"), PathIn(seeded, CoreFolder, "Modern", "First.cs")), (PathIn(seeded, CoreFolder, "Legacy", "Second.cs"), PathIn(seeded, CoreFolder, "Modern", "Second.cs"))],
        MoveFileNamespaceHandling.copyAndObsolete));

        AssertRefused(result, FailureCode.InvalidArgument);
        AssertKeepOffered(result);
    }

    [Test]
    public async Task CopyAndObsolete_KeepWouldBreakTheBuild_OffersNoKeepRetryAsync()
    {
        // A .txt destination takes the type out of the compilation, so the caller breaks with namespaceHandling keep as well.
        using var seeded = SeededContosoOrders.Create(
            (Path.Combine(CoreFolder, "Legacy", "Widget.cs"), WidgetText()),
            (Path.Combine(CoreFolder, "Consumers", "Good.cs"), CallerText("Good")));
        var tools = BuildTools(seeded.Manager);
        var source = PathIn(seeded, CoreFolder, "Legacy", "Widget.cs");
        var destination = PathIn(seeded, CoreFolder, "Modern", "Widget.txt");

        var result = await ServiceError.ExpectAsync(() => CopyAsync(tools, source, destination));

        AssertRefused(result, FailureCode.InvalidArgument);
        AssertKeepNotOffered(result);
        var kept = await ServiceError.CaptureAsync(() => MoveAsync(tools, [(source, destination)], MoveFileNamespaceHandling.keep));
        Assert.That(kept, Is.Not.Null, "The withheld retry really is refused.");
    }

    [Test]
    public async Task CopyAndObsolete_DestinationInNoProject_OffersNoKeepRetryAsync()
    {
        using var seeded = SeededContosoOrders.Create((Path.Combine(CoreFolder, "Legacy", "Widget.cs"), WidgetText()));
        var tools = BuildTools(seeded.Manager);
        var source = PathIn(seeded, CoreFolder, "Legacy", "Widget.cs");
        var destination = PathIn(seeded, "docs", "Widget.cs");

        var result = await ServiceError.ExpectAsync(() => CopyAsync(tools, source, destination));

        AssertRefused(result, FailureCode.InvalidArgument);
        AssertKeepNotOffered(result);
        var kept = await ServiceError.CaptureAsync(() => MoveAsync(tools, [(source, destination)], MoveFileNamespaceHandling.keep));
        Assert.That(kept, Is.Not.Null, "The withheld retry really is refused.");
    }
}

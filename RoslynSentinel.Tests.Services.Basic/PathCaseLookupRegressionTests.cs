// Regression coverage for blocker blocking_error_path_lookup_case_sensitive_drive_letter_replacesnippet_file_not_found.
//
// The solution is loaded through a LOWERCASED path (Windows: the lowercased spelling is the same
// file, so MSBuild opens it; the workspace then holds lowercased document paths), and each tool is
// then called with a differently-cased spelling of the same file. Before the fix every tool below
// answered "File not found" / errorCode "Exception", because the lookup compared paths with a
// case-sensitive `==` on the string produced by FilePathWrapper's implicit conversion.
//
// Two spellings are exercised: a mixed-case directory (any OS) and an uppercased drive letter
// (Windows only - skipped elsewhere, where drive letters do not exist).

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WorkspaceTools")] // sentinel:auto-category
public class PathCaseLookupRegressionTests
{
    public enum PathSpelling
    {
        /// <summary>Directory part case-flipped, drive letter left matching the loaded solution.</summary>
        MixedCaseDirectory,

        /// <summary>Everything matches the loaded (lowercased) solution except an UPPERCASED drive letter.</summary>
        UpperDriveLetter,
    }

    private sealed record Harness(
        TestSolutionFixture Fixture,
        PersistentWorkspaceManager Workspace,
        WorkspaceServiceSet Tools,
        WholeFileWriteService WriteTools) : IDisposable
    {
        public void Dispose()
        {
            Workspace.Dispose();
            Fixture.Dispose();
        }
    }

    private static async Task<Harness> CreateHarnessAsync()
    {
        var fixture = new TestSolutionFixture();
        var workspace = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);

        // Windows paths are case-insensitive, so loading through the lowercased spelling is the
        // blocker's exact repro (workspace document paths are lowercased). Elsewhere a lowercased
        // path would not exist, so load the real one and rely on the mixed-case spelling alone.
        var loadPath = OperatingSystem.IsWindows() ? fixture.SolutionPath.ToLowerInvariant() : fixture.SolutionPath;
        // Full/parallel runs contend on MSBuild loads and the 30 s default flakes under load, so use the fixture's 120 s timeout.
        await workspace.LoadSolutionAsync(loadPath, null, TestSolutionFixture.LoadTimeout);

        var provider = TestTools.ToolContainer(workspace);
        var tools = new RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet(WorkspaceHealthMisc: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.WorkspaceManagement.WorkspaceHealthMiscService>(provider), WorkspaceBuildTest: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.BuildTest.WorkspaceBuildTestService>(provider), WorkspaceFileEdit: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.FileEdits.WorkspaceFileEditService>(provider), WorkspaceManagement: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.WorkspaceManagement.WorkspaceManagementService>(provider), WorkspaceReadNavigation: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.Navigation.WorkspaceReadNavigationService>(provider), Search: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.Navigation.SearchService>(provider));
        var writeTools = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(provider);
        return new Harness(fixture, workspace, tools, writeTools);
    }

    private const string CoreStatusFile = "ContosoOrders.Core/OrderStatus.cs";

    // The read-only and refused-before-write tests need no MSBuild load: the lookup rules (DocumentLookup) are the same on the fake.
    // The tests that write (including the two-spellings batch, where both edits land) and the bare-name/full-path refusal
    // keep the real manager and a solution loaded through a lowercased path.
    private static SeededContosoOrders CreateInMemory(params (string Path, string Content)[] extraFiles) =>
        SeededContosoOrders.Create(
            [(CoreStatusFile, "namespace ContosoOrders.Core;\r\n\r\npublic enum OrderStatus\r\n{\r\n    Pending = 0,\r\n}\r\n"), .. extraFiles]);

    private static string RealPath(Harness h, params string[] relative)
        => Path.Combine([h.Fixture.SolutionDirectory, .. relative]);

    /// <summary>Spells <paramref name="realPath"/> the way <paramref name="spelling"/> says, or ignores the test.</summary>
    private static string Spell(PathSpelling spelling, string realPath)
    {
        switch (spelling)
        {
            case PathSpelling.MixedCaseDirectory:
                {
                    var directory = Path.GetDirectoryName(realPath)!;
                    var flipped = directory.Length > 1
                        ? char.ToLowerInvariant(directory[0]) + directory[1..].ToUpperInvariant()
                        : directory;
                    return Path.Combine(flipped, Path.GetFileName(realPath));
                }

            case PathSpelling.UpperDriveLetter:
                {
                    if (!OperatingSystem.IsWindows())
                    {
                        Assert.Ignore("Drive letters exist only on Windows.");
                    }

                    // Everything lowercased (== the loaded solution's spelling) except the drive letter.
                    var lowered = realPath.ToLowerInvariant();
                    return char.ToUpperInvariant(lowered[0]) + lowered[1..];
                }

            default:
                throw new ArgumentOutOfRangeException(nameof(spelling));
        }
    }

    private static async Task<string> FirstLineAsync(string path)
        => (await File.ReadAllTextAsync(path)).Split('\n')[0].TrimEnd('\r');

    [TestCase(PathSpelling.MixedCaseDirectory)]
    [TestCase(PathSpelling.UpperDriveLetter)]
    public async Task ReplaceSnippet_Single_MisCasedPath_FindsDocumentAndWritesAsync(PathSpelling spelling)
    {
        using var h = await CreateHarnessAsync();
        var real = RealPath(h, "ContosoOrders.Core", "OrderStatus.cs");
        var anchor = await FirstLineAsync(real);

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "path case regression single",
            action: ProposedChangeAction.apply,
            filePath: Spell(spelling, real),
            oldContent: anchor,
            newContent: anchor + " // single-touched"));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.ErrorCode + ": " + result.ErrorData?.Message);
        Assert.That(await File.ReadAllTextAsync(real), Does.Contain("// single-touched"));
    }

    [TestCase(PathSpelling.MixedCaseDirectory)]
    [TestCase(PathSpelling.UpperDriveLetter)]
    public async Task ReplaceSnippet_Batch_MisCasedPaths_FindsDocumentsAndWritesAsync(PathSpelling spelling)
    {
        using var h = await CreateHarnessAsync();
        var realA = RealPath(h, "ContosoOrders.Core", "OrderStatus.cs");
        var realB = RealPath(h, "ContosoOrders.Core", "OrderLine.cs");
        var anchorA = await FirstLineAsync(realA);
        var anchorB = await FirstLineAsync(realB);

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "path case regression batch",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = Spell(spelling, realA), OldContent = anchorA, NewContent = anchorA + " // batch-a" },
                new SnippetEdit { FilePath = Spell(spelling, realB), OldContent = anchorB, NewContent = anchorB + " // batch-b" },
            ]));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.ErrorCode + ": " + result.ErrorData?.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await File.ReadAllTextAsync(realA), Does.Contain("// batch-a"));
            Assert.That(await File.ReadAllTextAsync(realB), Does.Contain("// batch-b"));
        }
    }

    [Test]
    public async Task ReplaceSnippet_Batch_SameFileUnderTwoSpellings_AppliesBothEditsOnceAsync()
    {
        using var h = await CreateHarnessAsync();
        var real = RealPath(h, "ContosoOrders.Core", "OrderStatus.cs");
        var anchor = await FirstLineAsync(real);

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "path case regression same file two spellings",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = real, OldContent = anchor, NewContent = anchor + " // one" },
                new SnippetEdit { FilePath = Spell(PathSpelling.MixedCaseDirectory, real), OldContent = "Pending = 0,", NewContent = "Pending = 0, // two" },
            ]));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.ErrorCode + ": " + result.ErrorData?.Message);
        var text = await File.ReadAllTextAsync(real);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(text.Split("// one").Length - 1, Is.EqualTo(1), "the first edit must land exactly once");
            Assert.That(text.Split("// two").Length - 1, Is.EqualTo(1), "the second edit must land exactly once");
            Assert.That(text, Does.Contain("Pending = 0, // two"));
        }
    }

    [Test]
    public async Task ReplaceSnippet_Batch_BareNameAndFullPathForOneFile_IsRefusedUnchangedAsync()
    {
        using var h = await CreateHarnessAsync();
        var real = RealPath(h, "ContosoOrders.Core", "OrderStatus.cs");
        var original = await File.ReadAllTextAsync(real);
        var anchor = await FirstLineAsync(real);

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "path case regression bare name and full path for one file",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = "OrderStatus.cs", OldContent = anchor, NewContent = anchor + " // bare" },
                new SnippetEdit { FilePath = real, OldContent = "Pending = 0,", NewContent = "Pending = 0, // full" },
            ]));

        Assert.That(result.IsError, Is.True, "a bare name and a full path to one file must be refused");
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(await File.ReadAllTextAsync(real), Is.EqualTo(original), "a refused batch must not write anything");
    }

    [Test]
    public async Task ReplaceSnippet_BareNameMatchingTwoDocuments_IsAmbiguousNotFirstWinsAsync()
    {
        using var h = CreateInMemory(("ContosoOrders.Tests/OrderStatus.cs", "class DuplicateNameHolder { }"));

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(h.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "path case regression bare duplicate name",
            action: ProposedChangeAction.apply,
            filePath: "OrderStatus.cs",
            oldContent: "Pending = 0",
            newContent: "Pending = 0 // must-not-land"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData.Message, Does.Contain("ContosoOrders.Tests").And.Contain("ContosoOrders.Core"),
            "the error must name the candidate files so the caller can retry with a full path");
        Assert.That(h.Manager.WorkspaceVersion, Is.Zero);
    }

    [TestCase(PathSpelling.MixedCaseDirectory)]
    [TestCase(PathSpelling.UpperDriveLetter)]
    [Category("WholeFileWriteTools")] // sentinel:auto-category
    public async Task ApplyDiff_DiffFormat_MisCasedPath_FindsDocumentAndWritesAsync(PathSpelling spelling)
    {
        using var h = await CreateHarnessAsync();
        var real = RealPath(h, "ContosoOrders.Core", "OrderStatus.cs");

        var result = await TestCall.Run(() => h.WriteTools.ApplyDiffTool(
            reason: "path case regression ApplyDiff",
            changesetFormat: ChangesetFormat.diff,
            action: ProposedChangeAction.apply,
            filePath: Spell(spelling, real),
            unifiedDiff: ThreeLineDiff("diff-touched")));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.ErrorCode + ": " + result.ErrorData?.Message);
        Assert.That(await File.ReadAllTextAsync(real), Does.Contain("// diff-touched"));
    }

    [TestCase(PathSpelling.MixedCaseDirectory)]
    [TestCase(PathSpelling.UpperDriveLetter)]
    [Category("WholeFileWriteTools")] // sentinel:auto-category
    public async Task ApplyUnifiedDiff_MisCasedPath_FindsDocumentAndWritesAsync(PathSpelling spelling)
    {
        using var h = await CreateHarnessAsync();
        var real = RealPath(h, "ContosoOrders.Core", "OrderStatus.cs");

        var result = await TestCall.Run(() => h.WriteTools.ApplyUnifiedDiffTool(
            reason: "path case regression ApplyUnifiedDiff",
            action: ProposedChangeAction.apply,
            filePath: Spell(spelling, real),
            unifiedDiff: ThreeLineDiff("unified-touched")));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.ErrorCode + ": " + result.ErrorData?.Message);
        Assert.That(await File.ReadAllTextAsync(real), Does.Contain("// unified-touched"));
    }

    // OrderStatus.cs starts: "namespace ContosoOrders.Core;", "", "public enum OrderStatus".
    private static string ThreeLineDiff(string marker) =>
        "--- a/OrderStatus.cs\n+++ b/OrderStatus.cs\n@@ -1,3 +1,3 @@\n namespace ContosoOrders.Core;\n \n-public enum OrderStatus\n+public enum OrderStatus // " + marker + "\n";

    [TestCase(PathSpelling.MixedCaseDirectory)]
    [TestCase(PathSpelling.UpperDriveLetter)]
    public async Task Search_SymbolMode_MisCasedFilePath_ResolvesAsync(PathSpelling spelling)
    {
        using var h = CreateInMemory();
        var real = h.PathOf(CoreStatusFile);

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(h.Manager).Search.Search(
            reason: "path case regression Search symbol",
            mode: SearchMode.symbol,
            query: "OrderStatus",
            filePath: Spell(spelling, real), fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.ErrorCode + ": " + result.ErrorData?.Message);
    }

    [TestCase(PathSpelling.MixedCaseDirectory)]
    [TestCase(PathSpelling.UpperDriveLetter)]
    public async Task Search_ReferencesMode_MisCasedFilePath_ResolvesAsync(PathSpelling spelling)
    {
        using var h = CreateInMemory();
        var real = h.PathOf(CoreStatusFile);

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(h.Manager).Search.Search(
            reason: "path case regression Search references",
            mode: SearchMode.callers,
            query: "OrderStatus",
            filePath: Spell(spelling, real),
            contextSnippet: "public enum OrderStatus", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.ErrorCode + ": " + result.ErrorData?.Message);
    }

    [TestCase(PathSpelling.MixedCaseDirectory)]
    [TestCase(PathSpelling.UpperDriveLetter)]
    [Category("DiscoveryEngine")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    [Category("SymbolRelationshipImpl")] // sentinel:auto-category
    public async Task FindReferences_MisCasedFilePath_ResolvesAsync(PathSpelling spelling)
    {
        using var h = CreateInMemory();
        var real = h.PathOf(CoreStatusFile);
        var impl = TestTools.Create<SymbolRelationshipService>(h.Manager);

        var result = await TestCall.Run(() => impl.FindReferences(
            reason: "path case regression FindReferences",
            symbolName: "OrderStatus",
            kind: FindReferencesKind.callers,
            filePath: Spell(spelling, real),
            contextSnippet: "public enum OrderStatus"));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.ErrorCode + ": " + result.ErrorData?.Message);
    }

    [Test]
    [Category("DiscoveryEngine")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    [Category("SymbolRelationshipImpl")] // sentinel:auto-category
    public async Task FindReferences_FileNotInSolution_ReportsNotFoundNotExceptionAsync()
    {
        using var h = CreateInMemory();
        var missing = h.PathOf("ContosoOrders.Core/DoesNotExist.cs");
        var impl = TestTools.Create<SymbolRelationshipService>(h.Manager);

        var result = await TestCall.Run(() => impl.FindReferences(
            reason: "path case regression missing file",
            symbolName: "OrderStatus",
            kind: FindReferencesKind.callers,
            filePath: missing,
            contextSnippet: "public enum OrderStatus"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound),
            "a file missing from the solution is a NotFound, not a raw 'Exception'");
    }

    // GetDiagnosticsTool(scope: file) + a solution-relative path: the implicit string -> FilePathWrapper
    // conversion is root-less, so a tool must resolve the wire path with ResolveFromWire first.
    [Test]
    [Category("DiagnosticEngine")] // sentinel:auto-category
    public async Task GetFileDiagnostics_RelativePath_ResolvesOnlyViaResolveFromWireAsync()
    {
        using var h = CreateInMemory();
        var engine = TestEngines.DiagnosticEngine(h.Manager);
        var relative = Path.Combine("ContosoOrders.Core", "OrderStatus.cs");

        await Assert.ThrowsAsync<NotFoundException>(async () => await engine.GetFileDiagnosticsAsync(relative),
            "a relative string converted implicitly stays unrooted and can never match a document path");

        FilePathWrapper resolved = h.Manager.ResolveFromWire(relative);
        var result = await engine.GetFileDiagnosticsAsync(resolved);
        Assert.That(result, Is.Not.Null);
    }
}

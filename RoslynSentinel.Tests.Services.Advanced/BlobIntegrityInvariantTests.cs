// The blob-integrity invariant: an apply that writes files and returns a changeId must have a
// blob that UndoChangeTool can resolve.
//
// Run 20260910-013550-398 (A3) violated it across five tools at once -> WrapRangeTool, ExtractMembersTool,
// SyncInterfaceTool, InlineSymbolTool and MoveTypeTool all passed slashed operation names ("WrapRangeTool/region"),
// Path.Combine resolved the blob into a non-existent subdirectory, the write threw, and
// ValidateAndApplyHelper discarded the result. Each tool reported status:"applied" with a
// confident undo instruction and no blob on disk.
//
// Driven across all five tools rather than the one the original report named, because this is the
// third recorded UndoChangeTool gap (cf. project_synctypeandfilename_undolastapply_blocker) and the
// class of bug is what needs covering. Each case gives its tool a source it can change and requires a
// changeId, so no case can pass by the tool declining.
// The blob is written by ValidateAndApplyService from the apply result, so an in-memory workspace with a
// temp solution root (blobs go under it) is enough.

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Services.Advanced.Refactoring;
using RoslynSentinel.Tools.Core.Envelope;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Advanced;

[TestFixture]
[Category("AdvancedRefactoringTools")] // sentinel:auto-category
public class BlobIntegrityInvariantTests
{
    private const string ProbeSource = """
        namespace BlobProbe;

        public class OrderProbe
        {
            public int Total()
            {
                var value = 1;
                return value;
            }
        }

        public class SecondProbe
        {
        }
        """;

    private InMemoryWorkspace _workspace;
    private AdvancedRefactoringService _advancedRefactoringTools;
    private string _targetFile;

    private void CreateWorkspace(string fileName, string source)
    {
        _workspace = InMemoryWorkspace.Create((fileName, source));
        // Blobs are written under GetSolutionRoot(); without a solution path every blob write is skipped and the invariant is vacuous.
        _workspace.Manager.SolutionPath = _workspace.PathOf("BlobProbe.sln");
        _advancedRefactoringTools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(_workspace.Manager);
        _targetFile = _workspace.PathOf(fileName);
    }

    [TearDown]
    public void TearDown()
    {
        var root = _workspace?.Manager.GetSolutionRoot();
        _workspace?.Dispose();
        _workspace = null!;
        if (root is not null && Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The invariant itself: the apply issued a changeId and that changeId is redeemable.
    /// </summary>
    // Generic over TSuccess: this repo's ongoing de-genericization (see
    // docs/current/blockers/blocking_error_membershaped_success_types_not_unified.md) is moving
    // tools one at a time from SentinelCallToolResult<object> to SentinelCallToolResult
    // <AppliedChangeSummary>, so the five tools this invariant covers no longer share one exact
    // return type. Both shapes carry AppliedChangeSummary as (or via) Data, so a single
    // generic assertion covers either without duplicating the cast logic per shape.
    private void AssertChangeIdIsRedeemable<TSuccess>(SentinelCallToolResult<TSuccess> result, string toolName)
    {
        var changeId = (result.SuccessData as AppliedChangeSummary)?.ChangeId;
        Assert.That(changeId, Is.Not.Null.And.Not.Empty,
            $"{toolName} must change the probe source and issue a changeId. IsError={result.IsError}; Code={result.Code}; Message={result.Message}");

        Assert.That(
            OperationBlobWriter.FindBlobPath(changeId, _workspace.Manager.GetSolutionRoot()),
            Is.Not.Null,
            $"{toolName} returned changeId '{changeId}' but UndoChange cannot resolve a blob for it. " +
            "Either the blob write failed silently, or the operation name contains a character that " +
            "can't appear in a filename (the A3 defect - see OperationBlobWriterTests).");
    }

    [Test]
    public async Task WrapRange_IssuedChangeIdResolvesToABlobAsync()
    {
        CreateWorkspace("OrderProbe.cs", ProbeSource);
        var lines = ProbeSource.Split('\n');
        var firstBodyLine = Array.FindIndex(lines, l => l.Contains("var value")) + 1;

        var result = await TestCall.Run(() => _advancedRefactoringTools.WrapRangeTool(
            reason: "test message", filePath: _targetFile, startLine: firstBodyLine, endLine: firstBodyLine + 1,
            wrapper: WrapRangeWrapper.region, name: "TestRegion", dryRun: false));

        AssertChangeIdIsRedeemable(result, "WrapRange");
    }

    [Test]
    public async Task MoveType_IssuedChangeIdResolvesToABlobAsync()
    {
        CreateWorkspace("OrderProbe.cs", ProbeSource);

        var result = await TestCall.Run(() => _advancedRefactoringTools.MoveTypeTool(
            reason: "test message", filePath: _targetFile, typeName: "SecondProbe", destination: "ownFile", dryRun: false));

        AssertChangeIdIsRedeemable(result, "MoveType");
    }

    [Test]
    public async Task ExtractMembers_IssuedChangeIdResolvesToABlobAsync()
    {
        CreateWorkspace("BlobExtractProbe.cs",
            "public class BlobExtractProbe { public int Value() { return 1; } public void Run() { } }\n");

        var result = await TestCall.Run(() => _advancedRefactoringTools.ExtractMembersTool(
            reason: "test message", filePath: _targetFile, className: "BlobExtractProbe", newType: ExtractAsType.@interface,
            newTypeName: "IExtractedForTest", dryRun: false));

        AssertChangeIdIsRedeemable(result, "ExtractMembers");
    }

    [Test]
    public async Task SyncInterface_IssuedChangeIdResolvesToABlobAsync()
    {
        // A solution-declared interface and an implementing class with one extra public member, so the sync has real work to do.
        CreateWorkspace("BlobSyncProbe.cs",
            "public interface IBlobSyncProbe { void A(); }\npublic class BlobSyncProbeImpl : IBlobSyncProbe { public void A() { } public void B() { } }\n");

        var result = await TestCall.Run(() => _advancedRefactoringTools.SyncInterfaceTool(
            reason: "test message", filePath: _targetFile, interfaceName: "IBlobSyncProbe", action: SyncInterfaceAction.sync,
            className: "BlobSyncProbeImpl", dryRun: false));

        AssertChangeIdIsRedeemable(result, "SyncInterface");
    }

    [Test]
    public async Task Inline_IssuedChangeIdResolvesToABlobAsync()
    {
        CreateWorkspace("OrderProbe.cs", ProbeSource);

        var result = await TestCall.Run(() => _advancedRefactoringTools.InlineSymbolTool(
            reason: "test message", filePath: _targetFile, targetName: "value", kind: InlineKind.variable, dryRun: false));

        AssertChangeIdIsRedeemable(result, "Inline");
    }

    [Test]
    public async Task EverySlashedOperationNameHasBeenRenamed()
    {
        // The rename half of the A3 fix (sanitization at the sink is the other half, covered by
        // OperationBlobWriterTests). Pinned as a test because the literals are easy to copy from a
        // neighbouring call site, which is how there came to be seventeen of them.
        var toolsSource = Path.Combine(
            FindRepoRoot(), "RoslynSentinel.Services.Advanced", "Refactoring", "AdvancedRefactoringService.cs");
        Assert.That(File.Exists(toolsSource), Is.True, $"expected source at {toolsSource}");

        var offenders = File.ReadAllLines(toolsSource)
            .Select((line, index) => (line, number: index + 1))
            .Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.line, "\"[A-Za-z]+/[a-zA-Z]+\""))
            .Select(x => $"line {x.number}: {x.line.Trim()}")
            .ToList();

        Assert.That(offenders, Is.Empty,
            "operation names must not contain '/': it becomes a directory separator in the blob " +
            "filename. Use '_' instead.\n" + string.Join("\n", offenders));
    }

    private static string FindRepoRoot()
    {
        return RepoRootLocator.Find(AppContext.BaseDirectory);
    }
}

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// In-memory (FakeWorkspaceManager) tests; split out of BatteryTwentyFourTests so they cannot leak files into the bin dir.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class SyncTypeAndFilenameTests
{
    private static readonly string SimpleSource = Sources.Order;

    private const string MismatchedSource = "namespace TestProj;\n\npublic class HelperResult\n{\n    public bool Ok { get; set; }\n}\n\npublic class MainService\n{\n    public int Id { get; set; }\n}\n";

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task SyncTypeAndFilename_FileAlreadyMatchingItsType_SucceedsWithoutChangeAndLeavesFileUnchanged()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", SimpleSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.SyncTypeAndFilename(reason: "test message", filePath: workspace.PathOf("Order.cs"), targetTypeName: "Order")); // Sources.Order declares several top-level types; name the one matching the file
        Assert.That(result.IsError, Is.False);
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(SimpleSource));
    }

    // Regression test for blocking_error_synctypeandfilename_wrong_type_undolastapply_no_reversible_items.md
    // Symptom 1: without targetTypeName, SyncTypeAndFilenameTool picked whichever type happened to be
    // declared first, not necessarily the one the caller actually wanted. This reproduces that
    // shape - targetTypeName must be able to select the LAST-declared type.
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task SyncTypeAndFilename_TargetTypeName_SelectsNonFirstDeclaredTypeAsync()
    {
        using var workspace = InMemoryWorkspace.Create(("Mismatched.cs", MismatchedSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.SyncTypeAndFilename(reason: "test message", filePath: workspace.PathOf("Mismatched.cs"), targetTypeName: "MainService"));
        Assert.That(!result.IsError, Is.True, $"Expected rename to succeed; error: {result.ErrorData?.Message}");
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.AffectedFiles, Has.Some.Matches<FilePathWrapper>(p => p.Absolute.Contains("MainService.cs")), "Should target MainService (explicitly named), not HelperResult (first-declared).");
    }

    // A file with several top-level types and no targetTypeName is ambiguous: one candidate per type, nothing written.
    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task SyncTypeAndFilename_TwoTopLevelTypes_NoName_IsAmbiguousAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create(("Mismatched.cs", MismatchedSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.SyncTypeAndFilename(reason: "test message", filePath: workspace.PathOf("Mismatched.cs")));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates, Has.Count.EqualTo(2));
        Assert.That(candidates.Select(c => c.Line), Is.EquivalentTo(new[] { 3, 8 }));
        Assert.That(candidates[0].Signature, Does.Contain("HelperResult"));
        Assert.That(candidates[1].Signature, Does.Contain("MainService"));
        Assert.That(workspace.ReadText("Mismatched.cs"), Is.EqualTo(MismatchedSource));
    }

    // Naming the first-declared type works too; the choice is the caller's, not declaration order.
    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task SyncTypeAndFilename_TwoTopLevelTypes_NamedType_RenamesFile()
    {
        using var workspace = InMemoryWorkspace.Create(("Mismatched.cs", MismatchedSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.SyncTypeAndFilename(reason: "test message", filePath: workspace.PathOf("Mismatched.cs"), targetTypeName: "HelperResult"));
        Assert.That(result.IsError, Is.False);
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.AffectedFiles, Has.Some.Matches<FilePathWrapper>(p => p.Absolute.Contains("HelperResult.cs")));
    }

    // Companion negative case: an unknown targetTypeName must fail with an actionable error naming
    // the types that actually exist in the file, not silently fall back to the first-declared type.
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task SyncTypeAndFilename_UnknownTargetTypeName_ReturnsActionableErrorAsync()
    {
        using var workspace = InMemoryWorkspace.Create(("Mismatched.cs", MismatchedSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.SyncTypeAndFilename(reason: "test message", filePath: workspace.PathOf("Mismatched.cs"), targetTypeName: "DoesNotExist"));
        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.Message, Does.Contain("DoesNotExist"));
        Assert.That(result.ErrorData!.Message, Does.Contain("HelperResult"));
        Assert.That(result.ErrorData!.Message, Does.Contain("MainService"));
    }

    // An existing file at the rename target must be refused as TargetIneligible with a next step, and must not be
    // overwritten. The in-memory workspace root is never created on disk, so the colliding file is written there
    // directly (same directory as the document) and removed in finally.
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task SyncTypeAndFilename_TargetFileAlreadyExists_FailsWithTargetIneligibleAsync()
    {
        const string wrongSource = "namespace TestProj;\n\npublic class Right\n{\n    public int Id { get; set; }\n}\n";
        using var workspace = InMemoryWorkspace.Create(("Wrong.cs", wrongSource));
        var rootDir = Path.GetDirectoryName(workspace.PathOf("Wrong.cs"))!;
        var rightPath = Path.Combine(rootDir, "Right.cs");
        try
        {
            Directory.CreateDirectory(rootDir);
            File.WriteAllText(rightPath, "existing content");
            var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
            var result = await TestCall.Run(() => tools.SyncTypeAndFilename(reason: "test message", filePath: workspace.PathOf("Wrong.cs")));
            Assert.That(result.IsError, Is.True);
            Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
            Assert.That(result.ErrorData!.Message, Does.Contain("refusing to overwrite"));
            Assert.That(result.ErrorData!.Message, Does.Contain("targetTypeName"));
            Assert.That(File.ReadAllText(rightPath), Is.EqualTo("existing content"), "The existing file must not be overwritten.");
        }
        finally
        {
            if (Directory.Exists(rootDir))
            {
                Directory.Delete(rootDir, recursive: true);
            }
        }
    }
}

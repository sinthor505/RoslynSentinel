using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// plan_resolver_writing_tools Step 17: ValidateAndApplyService refuses a change set that creates a file (null pre-image) whose bare name
// equals a loaded document's, unless the caller passes createsFiles: true. Change sets that delete or remove a path (renames, moves) are
// not checked. The first three tests call the service directly (dry run, so nothing is written); the fourth runs the real MoveFile tool.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WholeFileWriteTools")]
public sealed class ValidateAndApplyGuardTests
{
    private const string ExistingSource = "namespace Guard;\r\n\r\npublic class Widget\r\n{\r\n}\r\n";
    private const string NewSource = "namespace Guard;\r\n\r\npublic class WidgetTwo\r\n{\r\n}\r\n";

    private static Task<ApplyOutcome> DryRunAsync(InMemoryWorkspace workspace, string newPath, bool createsFiles)
    {
        var validationEngine = Support.Basic.TestTools.Create<ValidationEngine>(workspace.Manager);
        return Support.Basic.TestEngines.ValidateAndApplyService(workspace.Manager).ValidateAndApplyAsync(
            validationEngine, workspace.Manager, NullLogger<ValidationEngine>.Instance,
            new DocumentChangeSet { { newPath, NewSource } }, "GuardTest", dryRun: true, createsFiles: createsFiles);
    }

    [Test]
    public async Task NewFileWithNameOfExistingDocument_IsRefusedAsync()
    {
        using var workspace = InMemoryWorkspace.Create((Path.Combine("Existing", "Widget.cs"), ExistingSource));

        var validationEngine = Support.Basic.TestTools.Create<ValidationEngine>(workspace.Manager);
        var refusal = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Support.Basic.TestEngines.ValidateAndApplyService(workspace.Manager).WriteValidatedAsync(
            validationEngine, workspace.Manager, NullLogger<ValidationEngine>.Instance,
            new DocumentChangeSet { { workspace.PathOf(Path.Combine("Other", "Widget.cs")), NewSource } }, "GuardTest", dryRun: true, createsFiles: false));

        Assert.That(refusal.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(refusal.Facts.OfType<RoslynSentinel.Engines.Core.NotFound.ExistingFileNameHint>().Count(), Is.EqualTo(1));
    }

    [Test]
    public async Task NewFileWithUniqueName_IsAllowedAsync()
    {
        using var workspace = InMemoryWorkspace.Create((Path.Combine("Existing", "Widget.cs"), ExistingSource));

        var outcome = await DryRunAsync(workspace, workspace.PathOf(Path.Combine("Other", "Gadget.cs")), createsFiles: false);

        Assert.That(outcome.Error, Is.Null, outcome.Error?.Message);
    }

    [Test]
    public async Task CreatesFilesTrue_AllowsSameNameAsync()
    {
        using var workspace = InMemoryWorkspace.Create((Path.Combine("Existing", "Widget.cs"), ExistingSource));

        var outcome = await DryRunAsync(workspace, workspace.PathOf(Path.Combine("Other", "Widget.cs")), createsFiles: true);

        Assert.That(outcome.Error, Is.Null, outcome.Error?.Message);
    }

    [Test]
    public async Task MoveFile_ToSameBareNameElsewhere_StillWorksAsync()
    {
        // Another document already has the bare name Dup.cs; moving a Dup.cs into a new folder keeps that name and must still go through.
        const string movedText = "namespace ContosoOrders.Core;\r\n\r\npublic class DupMoved\r\n{\r\n}\r\n";
        const string otherText = "namespace ContosoOrders.Core;\r\n\r\npublic class DupOther\r\n{\r\n}\r\n";
        using var seeded = SeededContosoOrders.Create(
            ("ContosoOrders.Core/Dup.cs", movedText),
            ("ContosoOrders.Core/Other/Dup.cs", otherText));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(seeded.Manager);
        var destination = seeded.PathOf("ContosoOrders.Core/Sub/Dup.cs");

        var result = await TestCall.Run(() => tools.MoveFileTool(reason: "test message", moves: [new FileMovePair { SourcePath = seeded.PathOf("ContosoOrders.Core/Dup.cs"), DestinationPath = destination }], namespaceHandling: MoveFileNamespaceHandling.keep));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(await seeded.Manager.ReadCommittedTextAsync(destination), Is.EqualTo(movedText));
    }
}

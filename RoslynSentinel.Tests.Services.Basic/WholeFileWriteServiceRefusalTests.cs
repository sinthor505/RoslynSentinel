// Service-level refusals of WholeFileWriteService.ApplyDiffTool. The tool wrapper turns these refusals into ErrorData, so the
// typed EditRefusedException (ErrorCode and StructuredDetail) is only visible when the service is called directly. Both tests
// run on InMemoryWorkspace (FakeWorkspaceManager): the old content is read from the workspace and the change is validated
// without a solution on disk.

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WholeFileWriteTools")]
public class WholeFileWriteServiceRefusalTests
{
    private const string TargetRelativePath = "ContosoOrders.Core/Order.cs";

    private const string ValidSource = "namespace ContosoOrders.Core;\r\n\r\npublic class Order\r\n{\r\n    public int Id { get; set; }\r\n}\r\n";

    // Does not compile: a field initialised with nothing.
    private const string NonCompilingSource = "namespace ContosoOrders.Core;\r\n\r\npublic class Order\r\n{\r\n    public int Id { get; set; }\r\n    public int Broken = ;\r\n}\r\n";

    // Same fixture as ApplyDiffSizeGuardTests: a files-format fragment of one line shrinks it by far more than 50%.
    private static readonly string TargetContent = string.Join("\r\n",
        "namespace ContosoOrders.Core;",
        "",
        "public class Order",
        "{",
        "    public int Id { get; set; }",
        "    public string Name { get; set; } = \"\";",
        "    public decimal Total { get; set; }",
        "    public int Quantity { get; set; }",
        "}",
        "");

    // Throw site: ApplyUnifiedDiffTool validate (WholeFileWriteService.cs). It is the only validate path that passes the
    // compiler diagnostics as StructuredDetail; the files-format validate path only carries unchecked findings.
    [Test]
    public async Task ApplyDiff_ValidateFails_KeepsDiagnosticsAsDetail()
    {
        using var workspace = InMemoryWorkspace.Create((TargetRelativePath, ValidSource));
        var service = Support.Basic.TestTools.WholeFileWriteService(workspace.Manager);
        const string brokenDiff = "--- ContosoOrders.Core/Order.cs\n+++ ContosoOrders.Core/Order.cs\n@@ -1,6 +1,6 @@\n namespace ContosoOrders.Core;\n \n public class Order\n {\n-    public int Id { get; set; }\n+    public int Broken = ;\n }\n";

        var ex = await Assert.ThrowsAsync<EditRefusedException>(async () => await service.ApplyUnifiedDiffTool(
            reason: "test message", action: ProposedChangeAction.validate, filePath: workspace.PathOf(TargetRelativePath), unifiedDiff: brokenDiff));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(ex.StructuredDetail, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public async Task ApplyDiff_LargeShrink_IsEditRefusedWithItsCode()
    {
        using var workspace = InMemoryWorkspace.Create((TargetRelativePath, TargetContent));
        var service = Support.Basic.TestTools.WholeFileWriteService(workspace.Manager);
        var changes = new Dictionary<string, string> { [workspace.PathOf(TargetRelativePath)] = "using System;\n" };

        var ex = await Assert.ThrowsAsync<EditRefusedException>(async () => await service.ApplyDiffTool(
            reason: "test message", ChangesetFormat.files, ProposedChangeAction.apply, changes: changes));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.ConfirmationRequired));
    }
}

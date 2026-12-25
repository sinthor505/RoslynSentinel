// Regression coverage for the write-path chokepoint (ApplyProposedChangesAsync, shared by
// WriteFileTool/ApplyDiffTool/ApplyUnifiedDiffTool -> see docs/current/project_write_path_chokepoint_unified.md):
// when a pre-apply compile check rejects a change, the returned error message must go through
// CompilerErrorLookupHelper, not leak the raw ValidationResult.Diagnostics.ToJson() blob. WriteFileTool
// shipped with the raw-JSON message for a while (fixed 2026-09-05, commit 3a4c521) because nothing
// asserted on rejection-message *content* -> CompilerErrorLookupHelperTests.cs unit-tests the helper
// itself but never calls a tool, and CreateFileDeleteFileTests.cs calls WriteFileTool but every
// validation-adjacent case there uses validateOnApply:false or only asserts on ErrorCode. This file
// closes that gap for all three mutating tools sharing the chokepoint.

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Common.ResultContract;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("SymbolNavigationEngine")] // sentinel:auto-category
[Category("WholeFileWriteTools")] // sentinel:auto-category
public class MutatingToolRejectionMessageTests
{
    private const string HelperFileContent = """
        namespace TestProj;

        public static class Helper
        {
            public static string Format(string value) => value;
        }
        """;

    private const string CallerFileContent = """
        namespace TestProj;

        public class Caller
        {
            public string Describe(string value) => Helper.Format(value);
        }
        """;

    // Renames Helper.Format -> Helper.FormatValue without updating Caller's call site, the exact
    // cross-file rename-desync shape from the sequential-edit-habit theory (CS1061).
    private const string HelperFileContentRenamed = """
        namespace TestProj;

        public static class Helper
        {
            public static string FormatValue(string value) => value;
        }
        """;

    private static WorkspaceServiceSet BuildTools(IWorkspaceManager workspaceManager) =>
        RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspaceManager);

    private static void AssertRoutedThroughLookupHelper(ResultError? error)
    {
        Assert.That(error, Is.Not.Null, "the rename-desync edit should be rejected by pre-apply validation");
        Assert.That(error!.Message, Does.Not.Contain("\"Id\":"),
            "must not leak the raw ValidationResult.Diagnostics.ToJson() blob to the model");
        Assert.That(error!.Message, Does.Not.Contain("\"Severity\":"),
            "must not leak the raw ValidationResult.Diagnostics.ToJson() blob to the model");
        Assert.That(error!.Message, Does.Contain("does not contain a definition"),
            "should surface CompilerErrorLookupHelper's human-readable CS1061 guidance");
    }

    [Test]
    public async Task WriteFile_IntroducesCompileError_RejectsWithLookupHelperGuidanceNotRawJson()
    {
        using var workspace = InMemoryWorkspace.Create(("ContosoOrders.Core/Helper.cs", HelperFileContent), ("ContosoOrders.Core/Caller.cs", CallerFileContent));
        var workspaceTools = BuildTools(workspace.Manager);
        var diffEngine = TestEngines.DiffEngine();
        var validationEngine = TestEngines.ValidationEngine(workspace.Manager, diffEngine, NullLogger<ValidationEngine>.Instance);
        WholeFileWriteService wholeFileWriteTools = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(RoslynSentinel.Tests.Support.Basic.TestTools.ToolContainer(workspace.Manager), workspace.Manager, validationEngine, diffEngine, NullLogger<WholeFileWriteService>.Instance, TestEngines.SymbolNavigationEngine(workspace.Manager, NullLogger<SymbolNavigationEngine>.Instance));

        var helperPath = workspace.PathOf("ContosoOrders.Core/Helper.cs");
        var result = await ServiceError.CaptureAsync(() => wholeFileWriteTools.WriteFileTool(reason: "test message", operation: WriteFileOperation.ReplaceFile, filePath: helperPath, content: HelperFileContentRenamed));

        AssertRoutedThroughLookupHelper(result);
    }

    [Test]
    public async Task ApplyDiff_FilesFormat_IntroducesCompileError_RejectsWithLookupHelperGuidanceNotRawJson()
    {
        using var workspace = InMemoryWorkspace.Create(("ContosoOrders.Core/Helper.cs", HelperFileContent), ("ContosoOrders.Core/Caller.cs", CallerFileContent));
        var workspaceTools = BuildTools(workspace.Manager);
        var diffEngine = TestEngines.DiffEngine();
        var validationEngine = TestEngines.ValidationEngine(workspace.Manager, diffEngine, NullLogger<ValidationEngine>.Instance);
        WholeFileWriteService wholeFileWriteTools = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(RoslynSentinel.Tests.Support.Basic.TestTools.ToolContainer(workspace.Manager), workspace.Manager, validationEngine, diffEngine, NullLogger<WholeFileWriteService>.Instance, TestEngines.SymbolNavigationEngine(workspace.Manager, NullLogger<SymbolNavigationEngine>.Instance));

        var helperPath = workspace.PathOf("ContosoOrders.Core/Helper.cs");
        var changes = new Dictionary<string, string>
        {
            [helperPath] = HelperFileContentRenamed
        };
        var result = await ServiceError.CaptureAsync(() => wholeFileWriteTools.ApplyDiffTool(reason: "test message", changesetFormat: ChangesetFormat.files, action: ProposedChangeAction.apply, changes: changes));

        AssertRoutedThroughLookupHelper(result);
    }

    [Test]
    public async Task ApplyUnifiedDiff_IntroducesCompileError_RejectsWithLookupHelperGuidanceNotRawJson()
    {
        using var workspace = InMemoryWorkspace.Create(("ContosoOrders.Core/Helper.cs", HelperFileContent), ("ContosoOrders.Core/Caller.cs", CallerFileContent));
        var workspaceTools = BuildTools(workspace.Manager);
        var diffEngine = TestEngines.DiffEngine();
        var validationEngine = TestEngines.ValidationEngine(workspace.Manager, diffEngine, NullLogger<ValidationEngine>.Instance);
        WholeFileWriteService wholeFileWriteTools = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(RoslynSentinel.Tests.Support.Basic.TestTools.ToolContainer(workspace.Manager), workspace.Manager, validationEngine, diffEngine, NullLogger<WholeFileWriteService>.Instance, TestEngines.SymbolNavigationEngine(workspace.Manager, NullLogger<SymbolNavigationEngine>.Instance));

        var helperPath = workspace.PathOf("ContosoOrders.Core/Helper.cs");
        var unifiedDiff =
            "--- Helper.cs\n+++ Helper.cs\n" +
            "@@ -1,5 +1,5 @@\n" +
            " namespace TestProj;\n" +
            " \n" +
            " public static class Helper\n" +
            "-{\n" +
            "-    public static string Format(string value) => value;\n" +
            "+{\n" +
            "+    public static string FormatValue(string value) => value;\n" +
            " }\n";

        var result = await ServiceError.CaptureAsync(() => wholeFileWriteTools.ApplyUnifiedDiffTool(reason: "test message", action: ProposedChangeAction.apply, filePath: helperPath, unifiedDiff: unifiedDiff));

        AssertRoutedThroughLookupHelper(result);
    }
}

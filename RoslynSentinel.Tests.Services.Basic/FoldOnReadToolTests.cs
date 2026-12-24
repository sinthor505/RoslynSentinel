// DTO-EXEMPT: test fixture class, not a DTO.
using System.Text.Json;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Workspace;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

// Fold-on-read through WorkspaceReadNavigationService (plan_stale_read_guard_followups 9e/9f-2): text-mode SearchSolutionText folds
// queued disk text BEFORE it reads. The tool-level half (ReadFile, GetMethodSource) is in Tests.Tools.Basic.
// Each test uses a real PersistentWorkspaceManager rooted in its own temp directory.
[TestFixture]
public class FoldOnReadToolTests
{
    private const string Original = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";
    private const string AgentId = "agent-fold-reader";

    private string _root;

    [SetUp]
    public void Setup()
    {
        OperationContext.Set(new OperationContext(AgentId, null, "ReadFile", null, 0));
        _root = Path.Combine(Path.GetTempPath(), "FoldOnReadTool_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string FileIn(string name) => Path.Combine(_root, name);

    private static Solution SolutionWith(string file, string text)
    {
        var project = new AdhocWorkspace().AddProject("FoldOnReadTool", LanguageNames.CSharp);
        return project.AddDocument(Path.GetFileName(file), SourceText.From(text), filePath: file).Project.Solution;
    }

    // The document holds `documentText` in memory; the test writes whatever disk should hold before calling the service.
    private PersistentWorkspaceManager NewManager(string file, string documentText)
    {
        var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        manager.EolModeOverride = EolMode.Crlf;
        manager.SetTestSolution(SolutionWith(file, documentText));
        manager.SetTestSolutionRoot(_root);
        return manager;
    }

    [Test]
    [CancelAfter(30000)]
    public async Task SearchText_QueuedPendingChange_FindsNewTextImmediately()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original + "// FoldedMarker\r\n");
        using var manager = NewManager(file, Original);
        manager.AddPendingChangeForTest(file);
        var readNav = Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        var result = await TestCall.Run(() => readNav.SearchSolutionText(reason: "test fold queued pending text search", pattern: "FoldedMarker"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(JsonSerializer.Serialize(result.SuccessData), Does.Contain("FoldedMarker"));
        Assert.That(manager.IsPendingChangeForTest(file), Is.False);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task SearchText_NothingPending_RunsNoFold()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original + "// FoldedMarker\r\n");
        using var manager = NewManager(file, Original);
        var versionBefore = manager.WorkspaceVersion;
        var readNav = Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        var result = await TestCall.Run(() => readNav.SearchSolutionText(reason: "test fold nothing pending text search", pattern: "FoldedMarker"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(manager.WorkspaceVersion, Is.EqualTo(versionBefore));
    }
}

// Battery #24 -> RefactoringStructuralTools
// Tests all ~65 public methods of RefactoringStructuralTools in-memory via TestSolutionBuilder.
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Services.Advanced.Refactoring;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Advanced;

[TestFixture]
public class BatteryTwentyFourTests
{
    private IWorkspaceManager _workspaceManager;
    private RefactoringStructuralService _refactoringStructuralTools;
    private RefactoringSignatureService _refactoringSignatureTools;
    private RefactoringExtractionDocsService _refactoringExtractionDocsTools;
    private AdvancedRefactoringService _advTools;
    private static readonly string SimpleSource = Sources.Order;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();

        _refactoringStructuralTools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(_workspaceManager);
        _refactoringSignatureTools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(_workspaceManager);
        _refactoringExtractionDocsTools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringExtractionDocsService>(_workspaceManager);
        _advTools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private void SetMultiFile(params (string name, string content)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }

    // --- UsingDirectiveTool ---
    [Test]
    [Category("RefactoringExtractionDocsTools")] // sentinel:auto-category
    public async Task UsingDirective_Add_DiffChangesOnlyTheUsingDirective()
    {
        // Adding a using formats only the new directive, so a formatting quirk elsewhere in the file stays as it was.
        const string misindentedSource = "namespace TestProj;\r\n\r\npublic class Order\r\n{\r\n  public int OrderId { get; set; }\r\n}\r\n";
        SetSource(misindentedSource, "Order.cs");

        var result = await TestCall.Run(() => _refactoringExtractionDocsTools.UsingDirective(reason: "test message", filePath: "Order.cs", operation: AddRemoveViewAction.add, namespaceName: "System.Linq", autoStage: true));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var diffLines = ((AppliedChangeSummary)result.SuccessData!).Diff!.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var added = diffLines.Where(line => line.StartsWith('+') && !line.StartsWith("+++") && line.Trim() != "+");
        var removed = diffLines.Where(line => line.StartsWith('-') && !line.StartsWith("---"));
        Assert.That(added, Is.EqualTo(new[] { "+using System.Linq;" }));
        Assert.That(removed, Is.Empty);
        var committed = await _workspaceManager.ReadCommittedTextAsync("Order.cs");
        Assert.That(committed, Does.Contain("using System.Linq;"));
        Assert.That(committed, Does.Contain("\r\n  public int OrderId { get; set; }\r\n"));
    }

    private (string Dir, string SourcePath) SetPathAwareSolution(string dirName, params (string Name, string Content)[] files)
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), dirName);
        if (System.IO.Directory.Exists(dir))
        {
            System.IO.Directory.Delete(dir, recursive: true);
        }
        System.IO.Directory.CreateDirectory(dir);
        var docs = files.Select(f => (f.Name, f.Content, System.IO.Path.Combine(dir, f.Name))).ToArray();
        foreach (var doc in docs)
        {
            System.IO.File.WriteAllText(doc.Item3, doc.Content);
        }
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", System.IO.Path.Combine(dir, "TestProj.csproj"), docs);
        _workspaceManager.SetTestSolution(solution);
        return (dir, System.IO.Path.Combine(dir, "Refactor.cs"));
    }

    private async Task<string> ReadCommittedText(string fileName)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var doc = solution.Projects.SelectMany(p => p.Documents).Single(d => d.Name == fileName);
        return (await doc.GetTextAsync()).ToString();
    }

    /// <summary>
    /// Compiler errors and warnings of the committed solution, one "Severity Id File" line each. Used to check that a
    /// keep-mode forwarder leaves the solution building and to record which warnings a deprecated wrapper produces.
    /// </summary>
    private async Task<List<string>> GetCommittedDiagnosticsAsync()
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var lines = new List<string>();
        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync(CancellationToken.None);
            foreach (var diagnostic in compilation!.GetDiagnostics().Where(d => d.Severity >= Microsoft.CodeAnalysis.DiagnosticSeverity.Warning))
            {
                var file = System.IO.Path.GetFileName(diagnostic.Location.SourceTree?.FilePath ?? string.Empty);
                lines.Add($"{diagnostic.Severity} {diagnostic.Id} {file}");
            }
        }
        return lines;
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ChangeAccessibility_StampsIncreasingWorkspaceVersion()
    {
        SetSource(SimpleSource, "Order.cs");
        var versionBeforeAnyMutation = _workspaceManager.WorkspaceVersion;
        var first = await TestCall.Run(() => _refactoringSignatureTools.ChangeAccessibility(reason: "test message", filePath: "Order.cs", targetName: "OrderId", accessibility: AccessibilityLevel.@internal, autoStage: true));
        var firstSummary = (AppliedChangeSummary)first.SuccessData!;
        Assert.That(firstSummary.WorkspaceVersion, Is.Not.Null);
        Assert.That(firstSummary.WorkspaceVersion, Is.GreaterThan(versionBeforeAnyMutation));
        var second = await TestCall.Run(() => _refactoringSignatureTools.ChangeAccessibility(reason: "test message", filePath: "Order.cs", targetName: "CustomerName", accessibility: AccessibilityLevel.@internal, autoStage: true));
        var secondSummary = (AppliedChangeSummary)second.SuccessData!;
        Assert.That(secondSummary.WorkspaceVersion, Is.GreaterThan(firstSummary.WorkspaceVersion!), "A second mutation must stamp a strictly higher version than the first.");
    }

    // NOTE: ValidateChangesAsync adds the renamed file as a brand-new document into the candidate
    // solution without removing the original document at the old path first, which used to make
    // pre-validation see the same (unique) type declared in two documents at once and fail with a
    // duplicate-declaration error on every real rename. Fixed by threading an explicit
    // `removePaths` list through ValidateChangesAsync/ValidateAndApplyHelper so the tool layer can
    // tell validation which old-path document to drop from the candidate before compiling (see
    // SyncTypeAndFilenameTool's `removePaths: [filePath]` call and
    // SyncTypeAndFilename_RealRename_SucceedsAndRemovesOldDocument below). This dryRun test still
    // asserts the one thing dryRun is responsible for regardless: no destructive action (old-file
    // delete) has occurred, even if validation were to fail for some other reason.
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task SyncTypeAndFilename_DryRun_NeverDeletesOriginalFileAsync()
    {
        const string mismatchedSource = "namespace TestProj;\n\npublic class Widget\n{\n    public int Id { get; set; }\n}\n";
        var tempDir = Path.Combine(Path.GetTempPath(), "SyncTypeAndFilenameTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var oldPath = Path.Combine(tempDir, "Mismatched.cs");
            var newPath = Path.Combine(tempDir, "Widget.cs");
            File.WriteAllText(oldPath, mismatchedSource);
            var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", Path.Combine(tempDir, "TestProj.csproj"), [("Mismatched.cs", mismatchedSource, oldPath)]);
            _workspaceManager.SetTestSolution(solution);
            var result = await TestCall.Run(() => _refactoringStructuralTools.SyncTypeAndFilename(reason: "test message", filePath: oldPath, dryRun: true));
            Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
            var currentSolution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
            Assert.That(currentSolution.GetDocumentIdsWithFilePath(oldPath), Is.Not.Empty, "dryRun must never delete the original document.");
            Assert.That(currentSolution.GetDocumentIdsWithFilePath(newPath), Is.Empty, "dryRun must never add the renamed document.");
            if (!result.IsError)
            {
                var data = (AppliedChangeSummary)result.SuccessData!;
                Assert.That(data.DryRun, Is.True);
            }
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    // Real success-path regression test for the removePaths fix above: a mismatched filename vs.
    // unique type declaration, non-dryRun, through the actual ValidateAndApplyAsync path (unlike
    // SyncTypeAndFilename_ValidFile_ReturnsString above, which short-circuits on
    // EditOutcome.CannotEdit before ever reaching validation).
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task SyncTypeAndFilename_RealRename_SucceedsAndRemovesOldDocument()
    {
        const string mismatchedSource = "namespace TestProj;\n\npublic class Widget\n{\n    public int Id { get; set; }\n}\n";
        var tempDir = Path.Combine(Path.GetTempPath(), "SyncTypeAndFilenameTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var oldPath = Path.Combine(tempDir, "Mismatched.cs");
            var newPath = Path.Combine(tempDir, "Widget.cs");
            File.WriteAllText(oldPath, mismatchedSource);
            var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", Path.Combine(tempDir, "TestProj.csproj"), [("Mismatched.cs", mismatchedSource, oldPath)]);
            _workspaceManager.SetTestSolution(solution);
            var result = await TestCall.Run(() => _refactoringStructuralTools.SyncTypeAndFilename(reason: "test message", filePath: oldPath));
            Assert.That(!result.IsError, Is.True, $"Expected rename to succeed; error: {result.ErrorData?.Message}");
            var currentSolution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
            Assert.That(currentSolution.GetDocumentIdsWithFilePath(oldPath), Is.Empty, "Old path must not remain tracked as a Document after the rename, or the type would be seen as declared twice.");
            Assert.That(currentSolution.GetDocumentIdsWithFilePath(newPath), Is.Not.Empty, "New path must be tracked as a Document after the rename.");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    // --- MakeMethodStatic ---
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task MakeMethodStatic_ValidMethod_ReturnsString()
    {
        var source = "namespace TestProj;\n\npublic class Order\n{\n    public int Twice(int x)\n    {\n        return x * 2;\n    }\n}\n";
        SetSource(source, "Order.cs");
        var result = await TestCall.Run(() => _refactoringStructuralTools.ModifyModifier(reason: "test message", filePath: "Order.cs", targetName: "Twice", modifier: NonAccessibilityModifier.@static, action: AddRemoveAction.add, autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.Status, Is.EqualTo("applied"));
        Assert.That(summary.AffectedFiles.Select(f => f.ToString()), Does.Contain("Order.cs"));
        var text = await ReadCommittedText("Order.cs");
        Assert.That(text, Does.Contain("public static int Twice(int x)"));
        Assert.That(text, Does.Not.Contain("public int Twice(int x)"));
    }

    // --- ExtractConstant ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task ExtractConstant_WithLiteralSnippet_AppliesConstant()
    {
        const string src = @"namespace TestProj; public class C { public string GetLabel() { return ""hello""; } }";
        SetSource(src, "C.cs");
        var result = await TestCall.Run(() => _advTools.IntroduceSymbolTool(reason: "test message", filePath: "C.cs", contextSnippet: @"""hello""", newName: "HelloLabel", newType: IntroduceAsType.@constant, returnDiff: true));
        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        Assert.That(System.Text.Json.JsonSerializer.Serialize(result), Does.Contain("const string HelloLabel"));
    }

}
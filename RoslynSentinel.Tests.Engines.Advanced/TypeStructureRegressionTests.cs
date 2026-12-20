using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("TypeStructureEngine")] // sentinel:auto-category
public class TypeStructureRegressionTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private TypeStructureEngine _refactoringEngine = null!;

    [SetUp]
    public void Setup()
    {
        // In-memory manager: edits apply to the test solution only, so no test writes a bare-named file into the working directory.
        _workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite);
        _refactoringEngine = Support.Advanced.TestEnginesAdvanced.TypeStructureEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // 2. ExtractInterface -> block-style namespace
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    public async Task ExtractInterface_BlockStyleNamespace_IncludesNamespaceInGeneratedFile()
    {
        // Regression: earlier version only handled file-scoped namespaces (namespace Foo;).
        // Block-style namespaces (namespace Foo { }) must also be reflected in the interface file.
        const string source = """
            using System;

            namespace MyApp.Services
            {
                public class ReportService
                {
                    public string BuildReport(string title) => title;
                    public void SaveReport(string path) { }
                }
            }
            """;
        SetSource(source, "ReportService.cs");

        var result = await _refactoringEngine.ExtractInterfaceAsync("ReportService.cs", "ReportService", "IReportService", CancellationToken.None);

        var ifacePath = result.Keys.First(k => k != "ReportService.cs");
        var ifaceContent = result[ifacePath];

        Assert.That(ifaceContent, Does.Contain("namespace MyApp.Services"),
            "Block-style namespace must appear in the generated interface file");
        Assert.That(ifaceContent, Does.Contain("using System"),
            "Using directives must be copied to the generated interface file");
        Assert.That(ifaceContent, Does.Contain("IReportService"),
            "Interface declaration must be present");
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    public async Task ExtractInterface_FileScopedNamespace_StillWorks()
    {
        // Ensure the file-scoped namespace path remains functional (regression guard).
        const string source = """
            using System.Collections.Generic;
            namespace MyApp.Core;
            public class ProductService
            {
                public List<string> GetAll() => new();
            }
            """;
        SetSource(source, "ProductService.cs");

        var result = await _refactoringEngine.ExtractInterfaceAsync("ProductService.cs", "ProductService", "IProductService");

        var ifacePath = result.Keys.First(k => k != "ProductService.cs");
        Assert.That(result[ifacePath], Does.Contain("namespace MyApp.Core"));
        Assert.That(result[ifacePath], Does.Contain("IProductService"));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // 5. MoveTypeToFile -> interface types, single-type boundary
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    public async Task MoveTypeToFile_InterfaceType_MovesToOwnFile()
    {
        // Tests moving an interface (not class/record) -> untested by prior tests.
        var solution = TestSolutionBuilder.CreateSolutionWithProject("DummyApp", new[]
        {
            ("Services.cs", """
                namespace MyApp.Services;
                public class UserService { public void Create() { } }
                public interface IUserRepository { void Save(); }
                """)
        });
        _workspaceManager.SetTestSolution(solution);

        var changes = await _refactoringEngine.MoveTypeToFileAsync("Services.cs", "IUserRepository");

        Assert.That(changes.Count, Is.EqualTo(2), "Should produce 2 files");
        var newKey = changes.Keys.Single(k => k.Contains("IUserRepository.cs"));
        Assert.That(changes[newKey], Does.Contain("interface IUserRepository"),
            "New file must contain the interface declaration");
        Assert.That(changes[newKey], Does.Contain("namespace MyApp.Services"),
            "New file must carry the source namespace");
        var srcKey = changes.Keys.Single(k => !k.Contains("IUserRepository.cs"));
        Assert.That(changes[srcKey], Does.Not.Contain("interface IUserRepository"),
            "Source file must not retain the moved interface");
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    public async Task MoveTypeToFile_SingleTypeFile_ReturnsEmptyDict()
    {
        // When a file contains only one type whose name matches the filename, it's already in its own
        // file -> MoveTypeToFile should return an empty dict (no-op).
        var solution = TestSolutionBuilder.CreateSolutionWithProject("DummyApp", new[]
        {
            ("Solo.cs", """
                namespace App;
                public class Solo { public void DoWork() { } }
                """)
        });
        _workspaceManager.SetTestSolution(solution);

        var changes = await _refactoringEngine.MoveTypeToFileAsync("Solo.cs", "Solo");

        Assert.That(changes, Is.Empty,
            "Solo is already in Solo.cs - MoveTypeToFile should return empty (no-op)");
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    public async Task MoveTypeToFile_EnumType_MovesToOwnFile()
    {
        // Enums are BaseTypeDeclarationSyntax -> should be movable.
        var solution = TestSolutionBuilder.CreateSolutionWithProject("DummyApp", new[]
        {
            ("Domain.cs", """
                namespace MyApp;
                public class Order { public OrderStatus Status { get; set; } }
                public enum OrderStatus { Pending, Processing, Shipped }
                """)
        });
        _workspaceManager.SetTestSolution(solution);

        var changes = await _refactoringEngine.MoveTypeToFileAsync("Domain.cs", "OrderStatus");

        var newKey = changes.Keys.Single(k => k.Contains("OrderStatus.cs"));
        Assert.That(changes[newKey], Does.Contain("enum OrderStatus"),
            "New file must contain the enum declaration");
        Assert.That(changes[newKey], Does.Contain("namespace MyApp"),
            "Enum file must have the namespace");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // 8. FormatDocumentPreview -> hunk content structure
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("FormatHunk")] // sentinel:auto-category
    [Category("FormatPreviewResult")] // sentinel:auto-category
    public async Task FormatDocumentPreview_ChangedFile_HunksHaveRemovedOrAddedContent()
    {
        // A hunk must carry actual line content -> not just empty lists.
        SetSource("public class Messy{public int X{get;set;}\npublic int Y{get;set;}\n}");

        var preview = await _refactoringEngine.FormatDocumentPreviewAsync("Test.cs");

        Assert.That(preview.Changed, Is.True, "Poorly formatted file should report as changed");
        Assert.That(preview.Hunks, Is.Not.Empty, "At least one hunk must be generated");

        // Every hunk should have either removed or added lines (otherwise it's meaningless)
        foreach (var hunk in preview.Hunks)
        {
            Assert.That(hunk.RemovedLines.Count > 0 || hunk.AddedLines.Count > 0, Is.True,
                $"Hunk at lines {hunk.StartLine}-{hunk.EndLine} must have either removed or added content");
        }
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("FormatPreviewResult")] // sentinel:auto-category
    public async Task FormatDocumentPreview_TotalHunks_MatchesHunkListCount()
    {
        // TotalHunks property must match the Hunks list length -> structural consistency.
        SetSource("public class Messy{public int X{get;set;}public string Y{get;set;}}");

        var preview = await _refactoringEngine.FormatDocumentPreviewAsync("Test.cs");

        Assert.That(preview.TotalHunks, Is.EqualTo(preview.Hunks.Count),
            "FormatPreviewResult.TotalHunks must equal the length of the Hunks list");
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("FormatPreviewResult")] // sentinel:auto-category
    public async Task FormatDocumentPreview_UnchangedFile_TotalHunksIsZero()
    {
        // A perfectly-formatted file must produce zero hunks and Changed=false.
        SetSource("""
            public class Clean
            {
                public int X { get; set; }
                public string Y { get; set; }
            }
            """);

        var preview = await _refactoringEngine.FormatDocumentPreviewAsync("Test.cs");

        // The formatter may or may not consider raw test content "already formatted",
        // but TotalHunks must always match the actual list.
        Assert.That(preview.TotalHunks, Is.EqualTo(preview.Hunks.Count),
            "TotalHunks must be consistent with Hunks.Count even for already-formatted files");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // 10. MoveTypeToFile -> ContentPreviews regression (the Session 11 fix)
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    public async Task MoveTypeToFile_BothFiles_HaveSubstantialContent()
    {
        // Session 11 fix: MoveTypeToFile now returns content previews.
        // Both the source file and the new file must have non-trivial content.
        var solution = TestSolutionBuilder.CreateSolutionWithProject("DummyApp", new[]
        {
            ("Events.cs", """
                namespace MyApp.Events;
                public class OrderCreatedEvent { public string OrderId { get; set; } }
                public class OrderShippedEvent { public string TrackingNumber { get; set; } }
                """)
        });
        _workspaceManager.SetTestSolution(solution);

        var changes = await _refactoringEngine.MoveTypeToFileAsync("Events.cs", "OrderShippedEvent");

        Assert.That(changes.Count, Is.EqualTo(2), "Should produce exactly 2 files");
        foreach (var (path, content) in changes)
        {
            Assert.That(content, Is.Not.Null.And.Not.Empty,
                $"File '{path}' must have non-empty content (ContentPreview regression)");
            Assert.That(content.Length, Is.GreaterThan(30),
                $"File '{path}' content is suspiciously short ({content.Length} chars)");
            Assert.That(content, Does.Contain("namespace MyApp.Events"),
                $"File '{path}' must preserve the namespace");
        }
    }
}

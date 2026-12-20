using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Tests for the 5 new tools added in Session 10:
/// ConvertPropertySafe, InterpolateStringSafe, FindCallersSafe,
/// FindImplementationsSafe, FormatDocumentPreview, GetDiagnosticsSummary.
/// </summary>
[TestFixture]
[Category("SymbolNavigationEngine")] // sentinel:auto-category
public class NewToolTests
{
    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private SymbolNavigationEngine _symbolNavigationEngine;
    private BasicRefactoringEngine _refactoringEngine;
    private DiagnosticEngine _diagnosticEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        _config = provider.GetRequiredService<SentinelConfiguration>();
        _symbolNavigationEngine = provider.GetRequiredService<SymbolNavigationEngine>();
        _refactoringEngine = provider.GetRequiredService<BasicRefactoringEngine>();
        _diagnosticEngine = provider.GetRequiredService<DiagnosticEngine>();
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private void SetMultipleFiles(params (string name, string content)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }

    // ──────────────────────────────────────────────────────────────────────────
    // FindCallersSafe
    // ──────────────────────────────────────────────────────────────────────────

    [Test]
    [Category("CallerInfo")] // sentinel:auto-category
    public async Task FindCallersSafe_ReturnsCallSites()
    {
        SetMultipleFiles(
            ("Greeter.cs", """
                public class Greeter
                {
                    public string Greet(string name) => $"Hi {name}";
                }
                """),
            ("App.cs", """
                public class App
                {
                    private readonly Greeter _g = new();
                    public void Run() { var msg = _g.Greet("World"); }
                }
                """));

        var callers = await _symbolNavigationEngine.FindCallersAsync("Greeter.cs", "Greet");

        Assert.That(callers, Is.Not.Empty, "Should find at least one call site");
        Assert.That(callers.Any(c => c.CallerMethod == "Run"), Is.True, "Run() should be listed as a caller");
    }

    [Test]
    public async Task FindCallersSafe_UnreferencedMethod_ReturnsEmpty()
    {
        SetSource("""
            public class Foo
            {
                public void Orphan() { }
            }
            """);

        var callers = await _symbolNavigationEngine.FindCallersAsync("Test.cs", "Orphan");

        Assert.That(callers, Is.Empty, "Unreferenced method should have no callers");
    }

    // ──────────────────────────────────────────────────────────────────────────
    // FindImplementationsSafe
    // ──────────────────────────────────────────────────────────────────────────

    [Test]
    [Category("ImplementationInfo")] // sentinel:auto-category
    public async Task FindImplementationsSafe_ReturnsImplementations()
    {
        SetMultipleFiles(
            ("IFoo.cs", """
                public interface IFoo
                {
                    void DoWork();
                }
                """),
            ("FooImpl.cs", """
                public class FooImpl : IFoo
                {
                    public void DoWork() { }
                }
                """));

        var impls = await _symbolNavigationEngine.FindImplementationsForMemberAsync("IFoo.cs", "DoWork");

        Assert.That(impls, Is.Not.Empty, "Should find at least one implementation");
        Assert.That(impls.Any(i => i.TypeName.Contains("FooImpl")), Is.True,
            "FooImpl.DoWork should be in the results");
    }

    [Test]
    public async Task FindImplementationsSafe_NoImplementations_ReturnsEmpty()
    {
        SetSource("""
            public interface IBar
            {
                void SomethingUnimplemented();
            }
            """);

        var impls = await _symbolNavigationEngine.FindImplementationsForMemberAsync("Test.cs", "SomethingUnimplemented");

        Assert.That(impls, Is.Empty, "Interface member with no implementations returns empty list");
    }

    // ──────────────────────────────────────────────────────────────────────────
    // FormatDocumentPreview
    // ──────────────────────────────────────────────────────────────────────────

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("FormatPreviewResult")] // sentinel:auto-category
    public async Task FormatDocumentPreview_UnformattedFile_ReturnsHunks()
    {
        // Deliberately messy indentation
        SetSource(
"public class Messy{\npublic int X{get;set;}\npublic int Y{get;set;}\n}");

        var preview = await _refactoringEngine.FormatDocumentPreviewAsync("Test.cs");

        Assert.That(preview.Changed, Is.True, "Poorly-formatted file should show as changed");
        Assert.That(preview.Hunks, Is.Not.Empty, "There should be at least one hunk");
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("FormatPreviewResult")] // sentinel:auto-category
    public async Task FormatDocumentPreview_AlreadyFormatted_ReturnsNoChanges()
    {
        SetSource("""
            public class Clean
            {
                public int X { get; set; }
            }
            """);

        var preview = await _refactoringEngine.FormatDocumentPreviewAsync("Test.cs");

        // The formatter may or may not consider this already perfect, but at minimum it should not throw
        Assert.That(preview.Hunks.Count(), Is.Zero, "Already-formatted file must produce no hunks");
    }

    // ──────────────────────────────────────────────────────────────────────────
    // GetDiagnosticsSummary
    // ──────────────────────────────────────────────────────────────────────────

    [Test]
    [Category("DiagnosticEngine")] // sentinel:auto-category
    [Category("DiagnosticSummary")] // sentinel:auto-category
    public async Task GetDiagnosticsSummary_WellFormedFile_ReturnsZeroErrors()
    {
        SetSource("""
            public class Ok
            {
                public int Add(int a, int b) => a + b;
            }
            """);

        var summary = await _diagnosticEngine.GetFileDiagnosticsAsync("Test.cs");

        Assert.That(summary.Errors, Is.Zero, "Well-formed file should have no errors");
    }

    [Test]
    [Category("DiagnosticEngine")] // sentinel:auto-category
    [Category("DiagnosticSummary")] // sentinel:auto-category
    public async Task GetDiagnosticsSummary_GroupsByDiagnosticId()
    {
        // Source with two undefined-symbol errors
        SetSource("""
            public class Broken
            {
                public void Foo()
                {
                    var x = UndefinedSymbol1;
                    var y = UndefinedSymbol2;
                }
            }
            """);

        var summary = await _diagnosticEngine.GetSolutionDiagnosticsAsync();

        // We just verify the summary struct is usable and has Data
        Assert.That(summary.Errors, Is.EqualTo(2));
        Assert.That(summary.Details.Select(d => d.Id), Is.EqualTo(new[] { "CS0103", "CS0103" }));
    }
}

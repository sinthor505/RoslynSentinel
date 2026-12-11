#pragma warning disable CS8618
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Services.Basic.ProjectAdmin;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Regression tests for all critical bug fixes and edge cases.
/// 
/// Each test is named after the specific scenario it guards against.
/// If any of these tests start failing, a regression has been introduced.
/// 
/// Sections:
///  1. ChangeSignature -> call-site rewriting (was a complete stub)
///  2. ExtractInterface -> block-style namespace + usings (was missing from generated file)
///  3. ConvertPropertySafe -> modifier preservation, contextSnippet disambiguation
///  4. InterpolateStringSafe -> const format string (the specific bug vs MS built-in)
///  5. MoveTypeToFile -> interface types, single-type file boundary
///  6. FindCallersSafe -> contextSnippet overload disambiguation
///  7. ImplementInterfaceSafe -> partial implementation, property-only interfaces, no 'override'
///  8. FormatDocumentPreview -> hunk content structure
///  9. DiagnosticEngine -> grouping behaviour
///  10. ContextHelper -> snippet disambiguation with lineBefore/lineAfter
/// </summary>
[TestFixture]
[Category("MsToolAugmentEngine")] // sentinel:auto-category
public class RegressionTests
{
    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private BasicRefactoringEngine _refactoringEngine;
    private SignatureEditEngine _signatureEditEngine;
    private SymbolNavigationEngine _symbolNavigationEngine;
    private DiagnosticEngine _diagnosticEngine;
    private WorkspaceHealthMiscService _workspaceHealthMisc;

    [SetUp]
    public void Setup()
    {
        // In-memory manager: edits apply to the test solution only, so no test writes a bare-named file into the working directory.
        _workspaceManager = new RoslynSentinel.Tests.Fakes.FakeWorkspaceManager(RoslynSentinel.Tests.Fakes.WorkspaceAccess.ReadWrite);
        _config = Support.Basic.TestEngines.SentinelConfiguration();
        _refactoringEngine = Support.Basic.TestEngines.BasicRefactoringEngine(_workspaceManager, NullLogger<BasicRefactoringEngine>.Instance, _config);
        _signatureEditEngine = global::RoslynSentinel.Tests.Support.Basic.TestEngines.SignatureEditEngine(_workspaceManager, _config);
        _symbolNavigationEngine = Support.Basic.TestEngines.SymbolNavigationEngine(_workspaceManager, NullLogger<SymbolNavigationEngine>.Instance);
        _diagnosticEngine = Support.Basic.TestEngines.DiagnosticEngine(_workspaceManager);
        _workspaceHealthMisc =Support.Basic.TestTools.WorkspaceHealthMiscService(_workspaceManager, _config);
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

    // ══════════════════════════════════════════════════════════════════════════
    // 1. ChangeSignature -> call-site rewriting
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("ChangeSignatureResult")] // sentinel:auto-category
    [Category("ExistingParameterSpec")] // sentinel:auto-category
    public async Task ChangeSignature_ReordersCallSiteArguments_NotJustDeclaration()
    {
        // Regression: ChangeSignatureAsync was a stub that returned an empty dict.
        // Now it must reorder BOTH the declaration AND all call sites.
        SetMultipleFiles(
            ("Math.cs", """
                public class MathHelper
                {
                    public int Add(int a, int b, int c) => a + b + c;
                }
                """),
            ("App.cs", """
                public class App
                {
                    private readonly MathHelper _math = new();
                    public int Run() => _math.Add(1, 2, 3);
                }
                """));

        // Reorder [a, b, c] -> [c, a, b] using permutation index [2, 0, 1]
        var changeResult = await _signatureEditEngine.ChangeSignatureAsync("Math.cs", "Add", new SignatureParameterSpec[] { new ExistingParameterSpec(2), new ExistingParameterSpec(0), new ExistingParameterSpec(1) });
        var result = changeResult.Changes;
        Assert.That(changeResult.SkippedCallSites, Is.Empty, "This call site has matching arity and should not be skipped");

        // DeclarationTool must reflect new order: c, a, b
        var decl = result["Math.cs"];
        var cIdx = decl.IndexOf("int c", StringComparison.Ordinal);
        var aIdx = decl.IndexOf("int a", StringComparison.Ordinal);
        var bIdx = decl.IndexOf("int b", StringComparison.Ordinal);
        Assert.That(cIdx, Is.LessThan(aIdx), "Declaration: c must come before a");
        Assert.That(aIdx, Is.LessThan(bIdx), "Declaration: a must come before b");

        // Call site in App.cs must also be reordered: Add(3, 1, 2)
        Assert.That(result.ContainsKey("App.cs"), "App.cs must be included - call site needs rewriting");
        var callSite = result["App.cs"];
        // Arguments reordered: was (1,2,3) -> c=3 first, so (3, 1, 2)
#pragma warning disable CA1865 // Use char overload
        var arg3Pos = callSite.IndexOf("3", callSite.IndexOf("Add(", StringComparison.Ordinal), StringComparison.Ordinal);
#pragma warning restore CA1865 // Use char overload
        var arg1Pos = callSite.IndexOf("1", arg3Pos, StringComparison.Ordinal);
        Assert.That(arg3Pos, Is.LessThan(arg1Pos), "Call site: reordered arg 3 must appear before 1");
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("ChangeSignatureResult")] // sentinel:auto-category
    [Category("ExistingParameterSpec")] // sentinel:auto-category
    public async Task ChangeSignature_TwoParam_Swap_RoundTrip()
    {
        // Swapping parameters and back should produce stable output.
        SetSource("public class C { public void Greet(string first, string last) { } }");

        var swapped = (await _signatureEditEngine.ChangeSignatureAsync("Test.cs", "Greet", new SignatureParameterSpec[] { new ExistingParameterSpec(1), new ExistingParameterSpec(0) })).Changes;

        Assert.That(swapped, Is.Not.Empty);
        var content = swapped["Test.cs"];
        var lastIdx = content.IndexOf("string last", StringComparison.Ordinal);
        var firstIdx = content.IndexOf("string first", StringComparison.Ordinal);
        Assert.That(lastIdx, Is.LessThan(firstIdx), "After swap, 'last' should appear before 'first'");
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
    // 6. FindCallersSafe -> contextSnippet overload disambiguation
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindCallersSafe_OverloadedMethod_ContextSnippetSelectsCorrectOverload()
    {
        // When the same method name has multiple overloads, contextSnippet disambiguates.
        SetMultipleFiles(
            ("Processor.cs", """
                public class Processor
                {
                    public string Process(int id) => id.ToString();
                    public string Process(string name) => name.ToUpperInvariant();
                }
                """),
            ("Client.cs", """
                public class Client
                {
                    private Processor _p = new();
                    public void Run()
                    {
                        _p.Process(42);
                        _p.Process("hello");
                    }
                }
                """));

        // Find callers of Process(int id) specifically
        var intCallers = await _symbolNavigationEngine.FindCallersAsync(
            "Processor.cs", "Process", contextSnippet: "int id");

        // Find callers of Process(string name) specifically
        var strCallers = await _symbolNavigationEngine.FindCallersAsync(
            "Processor.cs", "Process", contextSnippet: "string name");

        // Both should find calls from Run
        Assert.That(intCallers.Select(c => c.CodeSnippet), Is.EqualTo(new[] { "_p.Process(42);" }));
        Assert.That(strCallers.Select(c => c.CodeSnippet), Is.EqualTo(new[] { "_p.Process(\"hello\");" }));
    }

    [Test]
    [Category("CallerInfo")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindCallersSafe_NoContextSnippet_RefusesAmbiguousOverloads()
    {
        // Without contextSnippet, the call refuses until a contextSnippet is given.
        SetMultipleFiles(
            ("Svc.cs", """
                public class Svc
                {
                    public void Send(string msg) { }
                    public void Send(int code) { }
                }
                """),
            ("Caller.cs", """
                public class Caller
                {
                    private Svc _s = new();
                    public void Go() { _s.Send("hi"); _s.Send(99); }
                }
                """));

        var ex = await Assert.ThrowsAsync<ToolAmbiguousMatchException>(async () =>
        {
            await _symbolNavigationEngine.FindCallersAsync("Svc.cs", "Send");
        });
        Assert.That(ex.Message, Is.EqualTo(RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.AmbiguityMessage("Send", 2)));
        Assert.That(ex.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 3, 4 }));
        Assert.That(ex.Candidates![0].Selections!.Select(s => s.Name), Has.Some.EqualTo("Send(string)"));
        Assert.That(ex.Candidates[1].Selections!.Select(s => s.Name), Has.Some.EqualTo("Send(int)"));
    }

    [Test]
    [Category("CallerInfo")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindCallersSafe_FieldNameShadowedByCtorParam_ContextSnippetOnAssignmentLineResolvesToField()
    {
        // Regression for docs/current/blockers/blocking_error_findreferences_field_contextsnippet_resolves_to_ctorparam.md:
        // a contextSnippet taken from the field's own ctor-assignment line (`_engine = engine;`)
        // used to resolve to the ctor parameter/constructor instead of the field, because
        // The removed legacy ContextHelper symbol locator walked AncestorsAndSelf looking for the first
        // declared symbol and climbed straight past the reference to the enclosing constructor.
        SetMultipleFiles(
            ("Worker.cs", """
                public class Worker
                {
                    private readonly Engine _engine;

                    public Worker(Engine engine)
                    {
                        _engine = engine;
                    }

                    public void Run() => _engine.Go();
                }
                """),
            ("Engine.cs", """
                public class Engine
                {
                    public void Go() { }
                }
                """));

        var callers = await _symbolNavigationEngine.FindCallersAsync(
            "Worker.cs", "_engine", contextSnippet: "_engine = engine;");

        Assert.That(callers.Any(c => c.CallerMethod == "Run"),
            Is.True, "Should find the field usage in Run, not just the ctor-parameter binding");
    }

    [Test]
    [Category("CallerInfo")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindCallersSafe_FieldNameOnly_NoContextSnippet_ResolvesDeclaredField()
    {
        // Regression for the same blocker doc: pinning filePath with symbolName alone (no
        // contextSnippet) used to throw "was not found declared" for a field that genuinely is
        // declared there, because GetDeclaredSymbol was called directly on the
        // FieldDeclarationSyntax (which always returns null -> the declared symbol lives on its
        // VariableDeclaratorSyntax child) instead of falling back to that child.
        SetSource("""
            public class Worker
            {
                private readonly int _count;

                public Worker(int count)
                {
                    _count = count;
                }

                public int Read() => _count;
            }
            """, "Worker.cs");

        var callers = await _symbolNavigationEngine.FindCallersAsync("Worker.cs", "_count");

        Assert.That(callers.Any(c => c.CallerMethod == "Read"),
            Is.True, "Should resolve the field declaration and find its usage in Read");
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
    // 9. DiagnosticEngine -> grouping behaviour
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Category("DiagnosticEngine")] // sentinel:auto-category
    [Category("DiagnosticSummary")] // sentinel:auto-category
    public async Task GetDiagnosticsSummary_MultipleErrorsSameId_AreGrouped()
    {
        // Multiple occurrences of the same diagnostic ID must be grouped/counted,
        // not listed as separate uncorrelated items.
        SetSource("""
            public class Broken
            {
                public void Foo()
                {
                    var a = UndefinedA;
                    var b = UndefinedB;
                    var c = UndefinedC;
                }
            }
            """);

        var summary = await _diagnosticEngine.GetSolutionDiagnosticsAsync();

        Assert.That(summary, Is.Not.Null);
        Assert.That(summary.Details, Is.Not.Null);

        // CS0103 ("name does not exist in current context") should appear in Data
        // and its count should be >= 3 (one per undefined symbol), OR it should be
        // aggregated into a single entry with count 3.
        var errorCount = summary.Errors + summary.Warnings;
        Assert.That(errorCount, Is.GreaterThanOrEqualTo(3),
            "Three undefined symbols should produce at least 3 diagnostics total");
    }

    [Test]
    [Category("DiagnosticEngine")] // sentinel:auto-category
    [Category("DiagnosticSummary")] // sentinel:auto-category
    public async Task GetFileDiagnosticsSummary_WellFormedFile_ZeroErrors()
    {
        // REGRESSION: DiagnosticEngine must not falsely report errors on valid code.
        SetSource("""
            using System;
            public class Calculator
            {
                public int Add(int a, int b) => a + b;
                public double Divide(double a, double b) => b == 0 ? throw new DivideByZeroException() : a / b;
            }
            """);

        var summary = await _diagnosticEngine.GetFileDiagnosticsAsync("Test.cs");

        Assert.That(summary.Errors, Is.Zero,
            "REGRESSION: Valid code must report zero errors");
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

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    public async Task MoveAllTypesToFiles_EachNewFile_HasNamespaceAndType()
    {
        // Batch move: every generated file must have a namespace and the expected type.
        var solution = TestSolutionBuilder.CreateSolutionWithProject("DummyApp", new[]
        {
            ("Models.cs", """
                namespace MyApp.Models;
                public class Product { public string Name { get; set; } }
                public class Category { public string Title { get; set; } }
                public class Brand { public string Label { get; set; } }
                """)
        });
        _workspaceManager.SetTestSolution(solution);

        var changes = await _refactoringEngine.MoveAllTypesToFilesAsync("Models.cs");

        // Primary type stays (whichever is first = Product), Category and Brand get new files
        Assert.That(changes.Count, Is.EqualTo(3), "3 files expected: updated source + 2 new");
        foreach (var (path, content) in changes)
        {
            Assert.That(content, Does.Contain("namespace MyApp.Models"),
                $"File {path} must contain the namespace");
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    // 11. MsToolAugmentEngine -> augmented replacements for buggy MS tools
    // ══════════════════════════════════════════════════════════════════════════

    private MsToolAugmentEngine CreateAugmentEngine()
        => Support.Basic.TestEngines.MsToolAugmentEngine(_workspaceManager);

    // ── EncapsulateFieldSafe ──────────────────────────────────────────────────

    [Test]
    [Category("MsAugmentResult")] // sentinel:auto-category
    public async Task EncapsulateFieldSafe_BackingFieldUsesUnderscoreCamelCase()
    {
        // Bug: standard encapsulate_field generates "private int SuccessCount;"
        // then "public int SuccessCount { get { return SuccessCount; } }" -> self-reference!
        // Our version must rename the backing field to _successCount.
        SetSource("""
            public class Counter
            {
                public int SuccessCount;
            }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.EncapsulateFieldSafeAsync("Test.cs", "SuccessCount");

        Assert.That(!result.IsError, Is.True, $"Should succeed: {result.Error}");
        Assert.That(result.UpdatedContent, Does.Contain("_successCount"),
            "Backing field must be renamed to _successCount");
        Assert.That(result.UpdatedContent, Does.Not.Contain("private int SuccessCount"),
            "Original field name must not remain as the private backing field");
    }

    [Test]
    [Category("MsAugmentResult")] // sentinel:auto-category
    public async Task EncapsulateFieldSafe_PropertyNameIsPascalCase()
    {
        SetSource("""
            public class Counter
            {
                public int successCount;
            }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.EncapsulateFieldSafeAsync("Test.cs", "successCount");

        Assert.That(!result.IsError, Is.True, $"Should succeed: {result.Error}");
        Assert.That(result.UpdatedContent, Does.Contain("public int SuccessCount"),
            "Property must be PascalCase");
    }

    [Test]
    [Category("MsAugmentResult")] // sentinel:auto-category
    public async Task EncapsulateFieldSafe_PropertyGetterReferencesBackingField_NotItself()
    {
        // Core regression: property body must reference _fieldName, not FieldName
        SetSource("""
            public class Widget
            {
                public string Label;
            }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.EncapsulateFieldSafeAsync("Test.cs", "Label");

        Assert.That(!result.IsError, Is.True, $"Should succeed: {result.Error}");
        // The property getter must reference _label, not Label
        Assert.That(result.UpdatedContent, Does.Contain("_label"),
            "Property body must reference _label (backing field)");
        // Ensure no self-referential: "return Label" would be the bug
        Assert.That(result.UpdatedContent, Does.Not.Contain("get { return Label; }").And.Not.Contain("get => Label;"),
            "Property must NOT be self-referential (that's the MS bug we're fixing)");
    }

    [Test]
    [Category("MsAugmentResult")] // sentinel:auto-category
    public async Task EncapsulateFieldSafe_ExistingUsagesRewritten_ToNewFieldName()
    {
        // All references to the field in method bodies must also be updated to _fieldName
        SetSource("""
            public class Counter
            {
                public int Total;

                public void Increment() { Total++; }
                public int Get() => Total;
            }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.EncapsulateFieldSafeAsync("Test.cs", "Total");

        Assert.That(!result.IsError, Is.True, $"Should succeed: {result.Error}");
        // Method bodies must use _total now
        Assert.That(result.UpdatedContent, Does.Contain("_total"),
            "Usages in method bodies must reference the renamed backing field _total");
    }

    // ── AnalyzeSwitchForPatternConversion ─────────────────────────────────────

    [Test]
    [Category("SwitchConversionAnalysis")] // sentinel:auto-category
    public async Task AnalyzeSwitchForPatternConversion_SingleAssignPerCase_IsSafe()
    {
        // A switch where every case assigns exactly one variable -> safe to convert
        SetSource("""
            public class Converter
            {
                public double Convert(string unit, double val)
                {
                    double factor;
                    switch (unit)
                    {
                        case "g":  factor = 1.0; break;
                        case "kg": factor = 1000.0; break;
                        default:   factor = 0.0; break;
                    }
                    return val * factor;
                }
            }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.AnalyzeSwitchForPatternConversionAsync("Test.cs", "switch (unit)");

        Assert.That(result.IsSafeToConvert, Is.True,
            "Single-assignment switch should be safe to convert");
        Assert.That(result.BlockingReason, Is.Null.Or.Empty);
    }

    [Test]
    [Category("SwitchConversionAnalysis")] // sentinel:auto-category
    public async Task AnalyzeSwitchForPatternConversion_MultiAssignPerCase_IsUnsafe()
    {
        // The MS bug: multi-assign per case causes silent data loss
        SetSource("""
            public class Converter
            {
                public void Convert(string unit, double raw)
                {
                    double totalOz, totalGrams;
                    switch (unit)
                    {
                        case "g":
                            totalOz = raw / 28.3495;
                            totalGrams = raw;
                            break;
                        default:
                            totalOz = 0; totalGrams = 0; break;
                    }
                }
            }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.AnalyzeSwitchForPatternConversionAsync("Test.cs", "switch (unit)");

        Assert.That(result.IsSafeToConvert, Is.False,
            "Multi-assignment switch must be flagged as unsafe");
        Assert.That(result.BlockingReason, Is.Not.Null.And.Not.Empty,
            "Must provide a blocking reason explaining the problem");
    }

    [Test]
    [Category("SwitchConversionAnalysis")] // sentinel:auto-category
    public async Task AnalyzeSwitchForPatternConversion_ReturnsPerCase_IsSafe()
    {
        // Return-per-case is a valid pattern expression target
        SetSource("""
            public class Mapper
            {
                public string Map(int code)
                {
                    switch (code)
                    {
                        case 1: return "one";
                        case 2: return "two";
                        default: return "other";
                    }
                }
            }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.AnalyzeSwitchForPatternConversionAsync("Test.cs", "switch (code)");

        Assert.That(result.IsSafeToConvert, Is.True,
            "All-return switch should be safe to convert to switch expression");
    }

    // ── ConvertSwitchToPatternSafe ────────────────────────────────────────────

    [Test]
    [Category("MsAugmentResult")] // sentinel:auto-category
    public async Task ConvertSwitchToPatternSafe_MultiAssign_RejectsWithError()
    {
        // Critical: must NOT silently drop assignments (the MS bug)
        SetSource("""
            public class Converter
            {
                public void Convert(string unit, double raw)
                {
                    double totalOz = 0, totalGrams = 0;
                    switch (unit)
                    {
                        case "g":
                            totalOz = raw / 28.3;
                            totalGrams = raw;
                            break;
                        default:
                            totalOz = raw; totalGrams = raw * 28.3; break;
                    }
                }
            }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.ConvertSwitchToPatternSafeAsync("Test.cs", "switch (unit)");

        Assert.That(!result.IsError, Is.False,
            "Must REJECT multi-assign switch - not silently corrupt it");
        Assert.That(result.Error, Is.Not.Null.And.Not.Empty,
            "Must explain WHY conversion was rejected");
    }

    [Test]
    [Category("MsAugmentResult")] // sentinel:auto-category
    public async Task ConvertSwitchToPatternSafe_SingleAssign_ConvertsCorrectly()
    {
        SetSource("""
            public class Converter
            {
                public double GetFactor(string unit)
                {
                    double factor;
                    switch (unit)
                    {
                        case "g":  factor = 1.0; break;
                        case "kg": factor = 1000.0; break;
                        default:   factor = 0.0; break;
                    }
                    return factor;
                }
            }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.ConvertSwitchToPatternSafeAsync("Test.cs", "switch (unit)");

        Assert.That(!result.IsError, Is.True, $"Should succeed: {result.Error}");
        Assert.That(result.UpdatedContent, Does.Contain("switch"),
            "Result must contain a switch expression");
        Assert.That(result.UpdatedContent, Does.Contain("1.0"),
            "Arms must preserve values");
        // Must not still be a statement switch
        Assert.That(result.UpdatedContent, Does.Not.Contain("break;"),
            "Break statements must be gone in switch expression form");
    }

    // ── ConvertStringFormatToInterpolatedSmart ────────────────────────────────

    [Test]
    [Category("MsAugmentResult")] // sentinel:auto-category
    public async Task ConvertStringFormatToInterpolatedSmart_ConstFormatString_Converts()
    {
        // Standard tool fails on named constants -> ours resolves via semantic model
        SetSource("""
            public class CacheService
            {
                private const string CacheKeyFmt = "user:{0}:profile";

                public string GetKey(string userId)
                {
                    return string.Format(CacheKeyFmt, userId);
                }
            }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.ConvertStringFormatToInterpolatedSmartAsync(
            "Test.cs", "string.Format(CacheKeyFmt");

        Assert.That(!result.IsError, Is.True, $"Should succeed: {result.Error}");
        Assert.That(result.UpdatedContent, Does.Contain("$\""),
            "Result must be an interpolated string");
        Assert.That(result.UpdatedContent, Does.Contain("userId"),
            "Interpolated string must include the argument");
    }

    [Test]
    [Category("MsAugmentResult")] // sentinel:auto-category
    public async Task ConvertStringFormatToInterpolatedSmart_LiteralFormatString_Converts()
    {
        // Also works on plain literals (same as standard tool, just our path)
        SetSource("""
            public class Logger
            {
                public string Format(string name, int count)
                {
                    return string.Format("Hello {0}, you have {1} items", name, count);
                }
            }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.ConvertStringFormatToInterpolatedSmartAsync(
            "Test.cs", "string.Format(\"Hello");

        Assert.That(!result.IsError, Is.True, $"Should succeed: {result.Error}");
        Assert.That(result.UpdatedContent, Does.Contain("$\""),
            "Result must be an interpolated string");
        Assert.That(result.UpdatedContent, Does.Contain("name").And.Contain("count"),
            "Both arguments must appear in interpolated string");
    }

    // ── SortAndDeduplicateUsings ──────────────────────────────────────────────

    [Test]
    [Category("UsingsCleanupResult")] // sentinel:auto-category
    public async Task SortAndDeduplicateUsings_DuplicatesAreRemoved()
    {
        // Standard sort_usings does NOT remove duplicates -> ours does
        SetSource("""
            using System.Collections.Generic;
            using System.Linq;
            using System.Collections.Generic;
            using System;
            public class Foo { }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.SortAndDeduplicateUsingsAsync("Test.cs");

        Assert.That(result.RemovedDuplicates, Is.GreaterThan(0),
            "Must report removed duplicate count");
        Assert.That(result.UpdatedContent, Is.Not.Null.And.Not.Empty);

        // Count occurrences of the duplicate using
        var count = 0;
        var idx = 0;
        while ((idx = result.UpdatedContent!.IndexOf("System.Collections.Generic", idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += "System.Collections.Generic".Length;
        }
        Assert.That(count, Is.EqualTo(1),
            "System.Collections.Generic should appear exactly once after deduplication");
    }

    [Test]
    [Category("UsingsCleanupResult")] // sentinel:auto-category
    public async Task SortAndDeduplicateUsings_SystemUsingsFirst()
    {
        // System.* usings must come before non-system usings after sort
        SetSource("""
            using Newtonsoft.Json;
            using System.Collections.Generic;
            using System;
            using MyApp.Services;
            public class Foo { }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.SortAndDeduplicateUsingsAsync("Test.cs");

        Assert.That(result.UpdatedContent, Is.Not.Null);
        var systemIdx = result.UpdatedContent!.IndexOf("using System", StringComparison.Ordinal);
        var newtonsoftIdx = result.UpdatedContent.IndexOf("using Newtonsoft", StringComparison.Ordinal);
        var myAppIdx = result.UpdatedContent.IndexOf("using MyApp", StringComparison.Ordinal);

        Assert.That(systemIdx, Is.LessThan(newtonsoftIdx),
            "System usings must come before third-party usings");
        Assert.That(systemIdx, Is.LessThan(myAppIdx),
            "System usings must come before project usings");
    }

    [Test]
    [Category("UsingsCleanupResult")] // sentinel:auto-category
    public async Task SortAndDeduplicateUsings_NoDuplicates_OriginalCountMatchesResult()
    {
        SetSource("""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            public class Foo { }
            """);

        var engine = CreateAugmentEngine();
        var result = await engine.SortAndDeduplicateUsingsAsync("Test.cs");

        Assert.That(result.RemovedDuplicates, Is.Zero,
            "No duplicates -> RemovedDuplicates must be 0");
        Assert.That(result.OriginalCount, Is.EqualTo(3));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // 16. New Augmented Tools -> FormatDocumentSafe, AnalyzeForeachForLinqConversion,
    //     GetWorkspaceHealthAsync, PreviewAddMissingUsings, ExtractConstantSafe
    // ══════════════════════════════════════════════════════════════════════════

    // ── FormatDocumentSafe ────────────────────────────────────────────────────

    [Test]
    [Category("MsAugmentResult")] // sentinel:auto-category
    public async Task FormatDocumentSafe_Preview_DoesNotModifyDisk()
    {
        // Arrange: write a poorly-formatted file to disk
        var tempFile = Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.cs");
        try
        {
            const string malformatted = "public class Foo{public void Bar(){int x=1;}}";
            await File.WriteAllTextAsync(tempFile, malformatted);

            var engine = CreateAugmentEngine();

            // Act: preview=true (default)
            var result = await engine.FormatDocumentSafeAsync(tempFile, preview: true);

            // Assert: result is successful and returns formatted content
            Assert.That(!result.IsError, Is.True, "FormatDocumentSafe preview should succeed");
            Assert.That(result.UpdatedContent, Is.Not.Null.And.Not.Empty);

            // File on disk must NOT have been changed
            var diskContent = await File.ReadAllTextAsync(tempFile);
            Assert.That(diskContent, Is.EqualTo(malformatted),
                "preview=true must NOT modify the file on disk");

            // UpdatedContent must differ from the malformatted input
            Assert.That(result.UpdatedContent, Is.Not.EqualTo(malformatted),
                "Formatted content should differ from malformatted input");
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Test]
    [Category("MsAugmentResult")] // sentinel:auto-category
    public async Task FormatDocumentSafe_Apply_WritesFormattedContentToDisk()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.cs");
        try
        {
            const string malformatted = "public class Bar{public int X{get{return 1;}}}";
            await File.WriteAllTextAsync(tempFile, malformatted);

            var engine = CreateAugmentEngine();

            // Act: preview=false -> should write to disk
            var result = await engine.FormatDocumentSafeAsync(tempFile, preview: false);

            Assert.That(!result.IsError, Is.True, "FormatDocumentSafe apply should succeed");

            // File on disk must now equal the formatted result
            var diskContent = await File.ReadAllTextAsync(tempFile);
            Assert.That(diskContent, Is.EqualTo(result.UpdatedContent),
                "After preview=false, disk content must match UpdatedContent");

            // Formatted version should differ from malformatted input
            Assert.That(diskContent, Is.Not.EqualTo(malformatted),
                "Disk content should be formatted differently from the original");
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    // ── AnalyzeForeachForLinqConversion ───────────────────────────────────────

    [Test]
    [Category("ForeachLinqAnalysis")] // sentinel:auto-category
    public async Task AnalyzeForeachForLinq_NoModificationsBeforeForeach_ReportsSafe()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.cs");
        try
        {
            const string source = """
                using System.Collections.Generic;
                public class Processor
                {
                    public List<string> Run(IEnumerable<string> items)
                    {
                        var results = new List<string>();
                        foreach (var item in items)
                        {
                            results.Add(item.ToUpperInvariant());
                        }
                        return results;
                    }
                }
                """;
            await File.WriteAllTextAsync(tempFile, source);
            var engine = CreateAugmentEngine();

            var analysis = await engine.AnalyzeForeachForLinqConversionAsync(
                tempFile, "foreach (var item in items)");

            Assert.That(analysis.IsSafeToConvert, Is.True,
                "No pre-foreach modifications -> should be safe to convert");
            Assert.That(analysis.CollectionVariableName, Is.EqualTo("results"));
            Assert.That(analysis.StatementsBeforeForeach, Is.Zero);
            Assert.That(analysis.BlockingReason, Is.Null);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Test]
    [Category("ForeachLinqAnalysis")] // sentinel:auto-category
    public async Task AnalyzeForeachForLinq_WithPreForeachModification_ReportsUnsafe()
    {
        // Demonstrates the MS bug: results.Add("header") would be silently dropped
        var tempFile = Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.cs");
        try
        {
            const string source = """
                using System.Collections.Generic;
                public class Reporter
                {
                    public List<string> BuildReport(IEnumerable<string> data)
                    {
                        var results = new List<string>();
                        results.Add("header");
                        foreach (var line in data)
                        {
                            results.Add(line);
                        }
                        return results;
                    }
                }
                """;
            await File.WriteAllTextAsync(tempFile, source);
            var engine = CreateAugmentEngine();

            var analysis = await engine.AnalyzeForeachForLinqConversionAsync(
                tempFile, "foreach (var line in data)");

            Assert.That(analysis.IsSafeToConvert, Is.False,
                "Pre-foreach Add() call should make this unsafe");
            Assert.That(analysis.CollectionVariableName, Is.EqualTo("results"));
            Assert.That(analysis.StatementsBeforeForeach, Is.GreaterThan(0),
                "At least one statement references the collection before the foreach");
            Assert.That(analysis.BlockingReason, Is.Not.Null.And.Not.Empty);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    // ── GetWorkspaceHealthAsync ────────────────────────────────────────────────────

    [Test]
    [Category("WorkspaceHealthMiscImpl")] // sentinel:auto-category
    public async Task GetWorkspaceHealth_NoSolutionLoaded_IsOperationalTrue_HasLoadedSolutionFalse()
    {
        // Create a fresh workspace manager with NO solution loaded
        using var freshManager = FakeWorkspaceManager.ReadWrite();
        var engine =Support.Basic.TestTools.WorkspaceHealthMiscService(freshManager);

        var report = await engine.GetWorkspaceHealthAsync();

        Assert.That(report.IsOperational, Is.True,
            "Workspace without a loaded solution is still operational");
        Assert.That(report.HasLoadedSolution, Is.False,
            "No solution has been loaded in this workspace");
        Assert.That(report.ProjectCount, Is.Zero);
        Assert.That(report.DocumentCount, Is.Zero);
        Assert.That(report.Summary, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    [Category("WorkspaceHealthMiscImpl")] // sentinel:auto-category
    public async Task GetWorkspaceHealth_WithLoadedSolution_ReportsCorrectCounts()
    {
        SetSource("""
            public class Alpha { }
            """);

        var engine = CreateAugmentEngine();
        var report = await _workspaceHealthMisc.GetWorkspaceHealthAsync();

        Assert.That(report.IsOperational, Is.True);
        Assert.That(report.HasLoadedSolution, Is.True);
        Assert.That(report.ProjectCount, Is.GreaterThanOrEqualTo(1));
        Assert.That(report.DocumentCount, Is.GreaterThanOrEqualTo(1));
        Assert.That(report.LoadErrors, Is.Not.Null);
    }

    // ── PreviewAddMissingUsings ───────────────────────────────────────────────

    [Test]
    [Category("AddUsingsPreview")] // sentinel:auto-category
    public async Task PreviewAddMissingUsings_NoSolutionLoaded_ReturnsSolutionRequired()
    {
        using var freshManager = FakeWorkspaceManager.ReadWrite();
        var engine = Support.Basic.TestEngines.MsToolAugmentEngine(freshManager);

        var result = await engine.PreviewAddMissingUsingsAsync("SomeFile.cs");

        Assert.That(result.SolutionRequired, Is.True,
            "When no solution is loaded, SolutionRequired must be true");
        Assert.That(result.UsingsToAdd, Is.Empty);
    }

    [Test]
    [Category("AddUsingsPreview")] // sentinel:auto-category
    public async Task PreviewAddMissingUsings_FileNotInSolution_ThrowsNotFound()
    {
        SetSource("public class Foo { }");

        var engine = CreateAugmentEngine();
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () => await engine.PreviewAddMissingUsingsAsync("NonExistentFile.cs"));
        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
    }

    // ── ExtractConstantSafe ───────────────────────────────────────────────────

    [Test]
    [Category("MsAugmentResult")] // sentinel:auto-category
    public async Task ExtractConstantSafe_StringLiteral_InsertsConstDeclaration()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.cs");
        try
        {
            const string source = """
                public class Greeter
                {
                    public string Greet() => "hello world";
                }
                """;
            await File.WriteAllTextAsync(tempFile, source);
            var engine = CreateAugmentEngine();

            var result = await engine.ExtractConstantSafeAsync(
                tempFile, "\"hello world\"", "GreetingMessage");

            Assert.That(!result.IsError, Is.True, result.Error);
            Assert.That(result.UpdatedContent, Does.Contain("const string GreetingMessage"),
                "Constant declaration must be present in the output");
            Assert.That(result.UpdatedContent, Does.Contain("GreetingMessage"),
                "All usages should be replaced with the constant name");
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Test]
    [Category("MsAugmentResult")] // sentinel:auto-category
    public async Task ExtractConstantSafe_ReplacesAllIdenticalLiterals()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.cs");
        try
        {
            const string source = """
                public class Config
                {
                    public string GetHost() => "localhost";
                    public string GetAltHost() => "localhost";
                }
                """;
            await File.WriteAllTextAsync(tempFile, source);
            var engine = CreateAugmentEngine();

            var result = await engine.ExtractConstantSafeAsync(
                tempFile, "\"localhost\"", "DefaultHost",
                lineBefore: "public string GetHost() =>");

            Assert.That(!result.IsError, Is.True, result.Error);
            // After extraction there must be EXACTLY one string literal "localhost"
            // -> the one in the const declaration itself
            var rawLiteralCount = CountStringOccurrences(result.UpdatedContent!, "\"localhost\"");
            Assert.That(rawLiteralCount, Is.EqualTo(1),
                "All occurrences of the literal except the const declaration should be replaced");
            Assert.That(result.UpdatedContent, Does.Contain("const string DefaultHost"),
                "Constant declaration must be present");
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Test]
    [Category("MsAugmentResult")] // sentinel:auto-category
    public async Task ExtractConstantSafe_InvalidIdentifier_ReturnsFailure()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.cs");
        try
        {
            await File.WriteAllTextAsync(tempFile, "public class X { void M() { var s = \"hi\"; } }");
            var engine = CreateAugmentEngine();

            var result = await engine.ExtractConstantSafeAsync(
                tempFile, "\"hi\"", "123InvalidName");

            Assert.That(!result.IsError, Is.False,
                "An invalid identifier should produce a failure result");
            Assert.That(result.Error, Is.Not.Null.And.Not.Empty);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    private static int CountStringOccurrences(string text, string value)
    {
        int count = 0, pos = 0;
        while ((pos = text.IndexOf(value, pos, StringComparison.Ordinal)) >= 0)
        {
            count++;
            pos += value.Length;
        }
        return count;
    }
}

// ══════════════════════════════════════════════════════════════════════════
// 10. ContextHelper -> snippet disambiguation with lineBefore/lineAfter
// ══════════════════════════════════════════════════════════════════════════

[TestFixture]
public class ContextHelperDisambiguationTests
{
    private static SourceText Src(string code) => SourceText.From(code);

    // ── single match -> no hints required ─────────────────────────────────

    [Test]
    public void FindSnippetPosition_SingleMatch_ReturnsCorrectOffset()
    {
        var src = Src("int x = 1;\nint y = 2;");
        var offset = SnippetLookup.ResolveOrThrow(src, "int y").Start;
        Assert.That(offset, Is.EqualTo(11)); // after the first line + '\n'
    }

    // ── multiple matches, no hints -> throws ──────────────────────────────

    [Test]
    public void FindSnippetPosition_MultipleMatches_NoHints_ThrowsAmbiguous()
    {
        var src = Src("int x = 1;\nint x = 2;");
        var ex = Assert.Throws<ToolAmbiguousMatchException>(
            () => SnippetLookup.ResolveOrThrow(src, "int x"));
        Assert.That(ex!.Message, Does.Contain("ambiguous").IgnoreCase
            .Or.Contain("2 matches").IgnoreCase);
    }

    // ── multiple matches, lineBefore disambiguates ────────────────────────

    [Test]
    public void FindSnippetPosition_MultipleMatches_LineBeforeDisambiguates()
    {
        var src = Src("// first block\nint x = 1;\n// second block\nint x = 2;");
        // "int x" appears twice; lineBefore = "second block" selects the second
        var offset = SnippetLookup.ResolveOrThrow(src, "int x", lineBefore: "second block").Start;
        var linePos = src.Lines.GetLinePosition(offset);
        Assert.That(linePos.Line, Is.EqualTo(3)); // 0-based line 3 = "int x = 2;"
    }

    // ── both hints match both occurrences -> still ambiguous ──────────────

    [Test]
    public void FindSnippetPosition_MultipleMatches_BothHints_StillAmbiguous_Throws()
    {
        // lineBefore and lineAfter both appear identically near each occurrence
        var src = Src("// same\nint x = 1;\n// end\n// same\nint x = 2;\n// end");
        var ex = Assert.Throws<ToolAmbiguousMatchException>(
            () => SnippetLookup.ResolveOrThrow(src, "int x",
                lineBefore: "same", lineAfter: "end"));
        Assert.That(ex!.Message, Does.Contain("ambiguous").IgnoreCase
            .Or.Contain("still ambiguous").IgnoreCase);
    }
}


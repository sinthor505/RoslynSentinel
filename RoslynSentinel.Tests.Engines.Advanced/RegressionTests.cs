#pragma warning disable CS8618
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.SnippetMatching;

using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Advanced;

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
    private ChangeSignatureEngine _changeSignatureEngine;
    private SymbolNavigationEngine _symbolNavigationEngine;
    private DiagnosticEngine _diagnosticEngine;

    [SetUp]
    public void Setup()
    {
        // In-memory manager: edits apply to the test solution only, so no test writes a bare-named file into the working directory.
        _workspaceManager = new RoslynSentinel.Tests.Fakes.FakeWorkspaceManager(RoslynSentinel.Tests.Fakes.WorkspaceAccess.ReadWrite);
        var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        _config = provider.GetRequiredService<SentinelConfiguration>();
        _refactoringEngine = provider.GetRequiredService<BasicRefactoringEngine>();
        _changeSignatureEngine = provider.GetRequiredService<ChangeSignatureEngine>();
        _symbolNavigationEngine = provider.GetRequiredService<SymbolNavigationEngine>();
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

    // ══════════════════════════════════════════════════════════════════════════
    // 11. MsToolAugmentEngine -> augmented replacements for buggy MS tools
    // ══════════════════════════════════════════════════════════════════════════

    private CodeAugmentEngine CreateAugmentEngine()
        => Support.Advanced.TestEnginesAdvanced.CodeAugmentEngine(_workspaceManager);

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

    // ── PreviewAddMissingUsings ───────────────────────────────────────────────

    [Test]
    [Category("AddUsingsPreview")] // sentinel:auto-category
    public async Task PreviewAddMissingUsings_NoSolutionLoaded_ReturnsSolutionRequired()
    {
        using var freshManager = FakeWorkspaceManager.ReadWrite();
        var engine = Support.Advanced.TestEnginesAdvanced.CodeAugmentEngine(freshManager);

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
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await engine.PreviewAddMissingUsingsAsync("NonExistentFile.cs"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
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


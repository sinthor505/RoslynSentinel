#pragma warning disable CS8618
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

using Sources = RoslynSentinel.Tests.Support.Sources;

namespace RoslynSentinel.Tests.Engines.Modernization;

[TestFixture]
[Category("PatternConversionAnalysisEngine")] // sentinel:auto-category
public class PatternConversionAnalysisEngineTests
{
    private IWorkspaceManager _workspaceManager;
    private PatternConversionAnalysisEngine _engine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.Create<PatternConversionAnalysisEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private static string MakeTempFile() => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".cs");

    // -- AnalyzeSwitchForPatternConversion -----------------------------------

    [Test]
    public async Task AnalyzeSwitchForPatternConversion_WithSwitchStatement_ReturnsAnalysis()
    {
        SetSource(Sources.RichOrderService);
        var result = await _engine.AnalyzeSwitchForPatternConversionAsync("Test.cs", "switch (status)");
        Assert.That(result.TotalCases, Is.GreaterThan(0));
    }

    [Test]
    public async Task AnalyzeSwitchForPatternConversion_NonExistentFile_ThrowsNotFound()
    {
        SetSource("public class C {}");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.AnalyzeSwitchForPatternConversionAsync("NonExistent.cs", "switch (x)"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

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

        var result = await _engine.AnalyzeSwitchForPatternConversionAsync("Test.cs", "switch (unit)");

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

        var result = await _engine.AnalyzeSwitchForPatternConversionAsync("Test.cs", "switch (unit)");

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

        var result = await _engine.AnalyzeSwitchForPatternConversionAsync("Test.cs", "switch (code)");

        Assert.That(result.IsSafeToConvert, Is.True,
            "All-return switch should be safe to convert to switch expression");
    }

    [Test]
    public async Task AnalyzeSwitchForPatternConversion_SnippetOnNonSwitch_BlockingReasonNamesFoundKind()
    {
        const string source = @"
public class C
{
    public void M()
    {
        int x = 1;
    }
}";
        SetSource(source, "C.cs");

        var analysis = await _engine.AnalyzeSwitchForPatternConversionAsync("C.cs", "int x = 1;", null, null);

        Assert.That(analysis.BlockingReason, Does.Contain("no switch statement is there"));
        Assert.That(analysis.BlockingReason, Does.Contain("LocalDeclarationStatement"));
    }

    // -- AnalyzeForeachForLinqConversion -------------------------------------

    [Test]
    public async Task AnalyzeForeachForLinqConversion_SnippetOnNonForeach_BlockingReasonNamesFoundKind()
    {
        const string source = @"
public class C
{
    public void M()
    {
        int x = 1;
    }
}";
        SetSource(source, "C.cs");

        var analysis = await _engine.AnalyzeForeachForLinqConversionAsync("C.cs", "int x = 1;", null, null);

        Assert.That(analysis.BlockingReason, Does.Contain("no foreach statement is there"));
        Assert.That(analysis.BlockingReason, Does.Contain("LocalDeclarationStatement"));
    }

    [Test]
    public async Task AnalyzeForeachForLinqConversion_SnippetNoMatch_KeepsFacts()
    {
        // Sixty long lines: the closest window alone exceeds the message budget, so the candidate is shortened (CandidateTruncated).
        var padding = new string('x', 200);
        var longLines = Enumerable.Range(0, 60).Select(i => $"        var value{i} = Compute(\"{padding}\");").ToArray();
        var fileLines = (string[])longLines.Clone();
        fileLines[30] = "        var value30 = Compute(\"changed in the file\");";
        var snippetLines = (string[])longLines.Clone();
        snippetLines[10] = "        var value10 = Compute(\"changed in the snippet\");";
        var source = "public class C\n{\n    public void M()\n    {\n" + string.Join("\n", fileLines) + "\n    }\n}\n";
        SetSource(source, "C.cs");

        var analysis = await _engine.AnalyzeForeachForLinqConversionAsync("C.cs", string.Join("\n", snippetLines), null, null);

        Assert.That(analysis.Facts.OfType<SnippetHint>().Select(h => h.Key), Does.Contain(SnippetHintKey.CandidateTruncated));
    }

    [Test]
    public async Task AnalyzeForeachForLinqConversion_WithForeach_ReturnsAnalysis()
    {
        SetSource(Sources.RichOrderService);
        var path = MakeTempFile();
        await File.WriteAllTextAsync(path, Sources.RichOrderService);
        try
        {
            var result = await _engine.AnalyzeForeachForLinqConversionAsync(path, "foreach (var i in");
            Assert.That(result.CollectionVariableName, Is.EqualTo("items"), "the foreach was found and analyzed");
        }
        finally { File.Delete(path); }
    }

    [Test]
    public async Task AnalyzeForeachForLinqConversion_NonExistentFile_ThrowsNotFound()
    {
        SetSource("public class C {}");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.AnalyzeForeachForLinqConversionAsync("NonExistent.cs", "foreach"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Description("Pattern from ShoppingOptimizationService.cs: foreach with storeDetails[k]=v - .Add not present")]
    [Category("ForeachLinqAnalysis")] // sentinel:auto-category
    public async Task AnalyzeForeach_DictionaryIndexAssignmentInForEach_ReportsNoAddCalls()
    {
        // Pattern from OptimizeAsync method -> not a List.Add() pattern
        const string source = @"
using System;
using System.Collections.Generic;
public class ShoppingOpt
{
    public void LoadStores()
    {
        var storeDetails = new Dictionary<Guid, string>();
        var assignedStoreIds = new HashSet<Guid>();
        foreach (Guid storeId in assignedStoreIds)
        {
            var store = ""storeName"";
            if (store != null)
            {
                storeDetails[storeId] = store;
            }
        }
    }
}";
        var tempFile = MakeTempFile();
        await File.WriteAllTextAsync(tempFile, source);
        try
        {
            var result = await _engine.AnalyzeForeachForLinqConversionAsync(
                tempFile, "foreach (Guid storeId in assignedStoreIds)");

            // No .Add() calls means it can't be auto-converted
            Assert.That(result.IsSafeToConvert, Is.False,
                "Dictionary assignment in foreach has no .Add() - not a LINQ candidate");
            Assert.That(result.BlockingReason, Does.Contain("No .Add()").Or.Contain("Add"),
                "Should explain the absence of .Add() calls");
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Test]
    [Description("Pattern from AllergenDetectionService: simple foreach + .Add - safe to convert")]
    [Category("ForeachLinqAnalysis")] // sentinel:auto-category
    public async Task AnalyzeForeach_SimpleForEachWithAdd_SafeToConvert()
    {
        // Simple pattern: declare list, foreach, add -> no modifications between decl and foreach
        const string source = @"
using System.Collections.Generic;
public class AllergenService
{
    public List<string> GetNames(List<string> inputs)
    {
        var results = new List<string>();
        foreach (var input in inputs)
        {
            results.Add(input.ToUpperInvariant());
        }
        return results;
    }
}";
        var tempFile = MakeTempFile();
        await File.WriteAllTextAsync(tempFile, source);
        try
        {
            var result = await _engine.AnalyzeForeachForLinqConversionAsync(
                tempFile, "foreach (var input in inputs)");

            Assert.That(result.IsSafeToConvert, Is.True,
                "Simple foreach + .Add with no pre-modifications is safe to convert to LINQ");
            Assert.That(result.CollectionVariableName, Is.EqualTo("results"),
                "Should identify 'results' as the collection variable");
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Test]
    [Description("Unsafe pattern: collection modified before foreach - standard tool would silently drop pre-modifications")]
    [Category("ForeachLinqAnalysis")] // sentinel:auto-category
    public async Task AnalyzeForeach_CollectionModifiedBeforeForeach_NotSafeToConvert()
    {
        // This is the CRITICAL BUG the analyzer prevents:
        // pre-adding "header" before the foreach -> standard tool drops it silently
        const string source = @"
using System.Collections.Generic;
public class ReportBuilder
{
    public List<string> Build(List<string> items)
    {
        var lines = new List<string>();
        lines.Add(""HEADER"");   // pre-modification
        foreach (var item in items)
        {
            lines.Add(item);
        }
        return lines;
    }
}";
        var tempFile = MakeTempFile();
        await File.WriteAllTextAsync(tempFile, source);
        try
        {
            var result = await _engine.AnalyzeForeachForLinqConversionAsync(
                tempFile, "foreach (var item in items)");

            Assert.That(result.IsSafeToConvert, Is.False,
                "CRITICAL: Collection modified before foreach - standard tool drops 'HEADER' silently");
            Assert.That(result.StatementsBeforeForeach, Is.GreaterThan(0),
                "Should count the pre-foreach modification statement(s)");
            Assert.That(result.BlockingReason, Does.Contain("HEADER").Or.Contain("lines"),
                "BlockingReason should reference the pre-modification");
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Test]
    [Category("ForeachLinqAnalysis")] // sentinel:auto-category
    public async Task AnalyzeForeachForLinq_NoModificationsBeforeForeach_ReportsSafe()
    {
        var tempFile = MakeTempFile();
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

            var analysis = await _engine.AnalyzeForeachForLinqConversionAsync(
                tempFile, "foreach (var item in items)");

            Assert.That(analysis.IsSafeToConvert, Is.True,
                "No pre-foreach modifications -> should be safe to convert");
            Assert.That(analysis.CollectionVariableName, Is.EqualTo("results"));
            Assert.That(analysis.StatementsBeforeForeach, Is.Zero);
            Assert.That(analysis.BlockingReason, Is.Null);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Test]
    [Category("ForeachLinqAnalysis")] // sentinel:auto-category
    public async Task AnalyzeForeachForLinq_WithPreForeachModification_ReportsUnsafe()
    {
        // Demonstrates the MS bug: results.Add("header") would be silently dropped
        var tempFile = MakeTempFile();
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

            var analysis = await _engine.AnalyzeForeachForLinqConversionAsync(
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
            File.Delete(tempFile);
        }
    }
}

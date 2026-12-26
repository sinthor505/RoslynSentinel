#pragma warning disable CS8618
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Modernization;

// ════════════════════════════════════════════════════════════════════════════════
// B. AnalyzeForeachForLinqConversion -> advanced edge cases
// ════════════════════════════════════════════════════════════════════════════════
[TestFixture]
[Category("ForeachLinqAnalysis")] // sentinel:auto-category
[Category("PatternConversionAnalysisEngine")] // sentinel:auto-category
public class AnalyzeForeachAdvancedTests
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

    // GetTempFileName would create (and leak) a .tmp file next to the .cs.
    private static string MakeTempFile() => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".cs");
    private static void SafeDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }

    [Test]
    [Description("Non-existent file path -> ToolNotFoundException (NotFound), not a safe-to-convert result")]
    public async Task AnalyzeForeach_FileNotFound_ThrowsNotFound()
    {
        var nonExistent = Path.Combine(Path.GetTempPath(), "GhostFile_" + Guid.NewGuid() + ".cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(
            async () => await _engine.AnalyzeForeachForLinqConversionAsync(nonExistent, "foreach"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Description("File exists but snippet is not present -> IsSafeToConvert=false with a context error")]
    public async Task AnalyzeForeach_SnippetNotFoundInFile_ReturnsCleanError()
    {
        var tempFile = MakeTempFile();
        try
        {
            await File.WriteAllTextAsync(tempFile, """
                public class C
                {
                    public void M() { }
                }
                """);

            var result = await _engine.AnalyzeForeachForLinqConversionAsync(
                tempFile, "foreach (var x in doesNotExistCollection)");

            Assert.That(result.IsSafeToConvert, Is.False,
                "Snippet absent from file must not claim safe-to-convert");
            Assert.That(result.BlockingReason, Does.Contain("contextSnippet was not found"),
                "BlockingReason must explain the snippet could not be located");
        }
        finally { SafeDelete(tempFile); }
    }

    [Test]
    [Description("Foreach body adds to two different collections -> cannot pick a single conversion target")]
    public async Task AnalyzeForeach_MultipleAddTargets_ReportsConflict()
    {
        var tempFile = MakeTempFile();
        try
        {
            await File.WriteAllTextAsync(tempFile, """
                using System.Collections.Generic;
                public class Splitter
                {
                    public void Split(List<int> all, List<int> evens, List<int> odds)
                    {
                        foreach (var n in all)
                        {
                            evens.Add(n);
                            odds.Add(n);
                        }
                    }
                }
                """);

            var result = await _engine.AnalyzeForeachForLinqConversionAsync(
                tempFile, "foreach (var n in all)");

            Assert.That(result.IsSafeToConvert, Is.False,
                "Adding to two collections in one loop cannot be a single-target LINQ conversion");
            Assert.That(result.BlockingReason,
                Does.Contain("evens").Or.Contain("odds").Or.Contain("Multiple"),
                "BlockingReason must identify the conflicting collection targets");
        }
        finally { SafeDelete(tempFile); }
    }

    [Test]
    [Description("Collection is a class field (not a local variable) -> IsSafeToConvert=true with a guidance note")]
    public async Task AnalyzeForeach_CollectionIsFieldNotLocal_ReturnsSafeWithNote()
    {
        var tempFile = MakeTempFile();
        try
        {
            await File.WriteAllTextAsync(tempFile, """
                using System.Collections.Generic;
                public class EventLog
                {
                    private readonly List<string> _events = new();

                    public void RecordAll(List<string> incoming)
                    {
                        foreach (var e in incoming)
                        {
                            _events.Add(e);
                        }
                    }
                }
                """);

            var result = await _engine.AnalyzeForeachForLinqConversionAsync(
                tempFile, "foreach (var e in incoming)");

            // Implementation: when the collection has no local-variable declaration in the same block,
            // declIndex=-1 -> returns IsSafeToConvert=true with a note to use standard tool.
            Assert.That(result.IsSafeToConvert, Is.True,
                "No local pre-modification to block - should report safe to convert");
            Assert.That(result.CollectionVariableName, Is.EqualTo("_events"),
                "Must correctly identify '_events' as the Add() target collection");
        }
        finally { SafeDelete(tempFile); }
    }
}

// ════════════════════════════════════════════════════════════════════════════════
// C. SwitchConversionAdvanced -> AnalyzeSwitchForPatternConversion
// ════════════════════════════════════════════════════════════════════════════════
[TestFixture]
[Category("PatternConversionAnalysisEngine")] // sentinel:auto-category
[Category("SwitchConversionAnalysis")] // sentinel:auto-category
public class SwitchConversionAdvancedTests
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

    // ── AnalyzeSwitchForPatternConversion ───────────────────────────────────────

    [Test]
    [Description("File not in workspace -> Analyze throws ToolNotFoundException with ErrorCode NotFound")]
    public async Task AnalyzeSwitchForPattern_FileNotInWorkspace_ThrowsNotFound()
    {
        SetSource("public class C { public void M() { } }"); // loaded as "Test.cs"

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.AnalyzeSwitchForPatternConversionAsync(
            "NotInWorkspace.cs", "switch (x)"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Description("Snippet not present in file -> Analyze returns IsSafeToConvert=false with context error")]
    public async Task AnalyzeSwitchForPattern_SnippetNotFound_ReturnsError()
    {
        SetSource("public class C { public void M() { } }");

        var result = await _engine.AnalyzeSwitchForPatternConversionAsync(
            "Test.cs", "switch (ghostVariable)");

        Assert.That(result.IsSafeToConvert, Is.False,
            "Missing snippet must not claim safe-to-convert");
        Assert.That(result.BlockingReason, Does.Contain("contextSnippet was not found"),
            "BlockingReason must explain the snippet is not found");
    }

    [Test]
    [Description("All cases are throw statements - Analyze correctly reports safe (throws have no assignments)")]
    public async Task AnalyzeSwitchForPattern_ThrowPerCase_ReportedAsSafe()
    {
        SetSource("""
            public class ErrorMapper
            {
                public void Validate(int code)
                {
                    switch (code)
                    {
                        case 0: throw new System.ArgumentException("zero");
                        case 1: throw new System.InvalidOperationException("one");
                        default: throw new System.NotSupportedException("other");
                    }
                }
            }
            """);

        var result = await _engine.AnalyzeSwitchForPatternConversionAsync(
            "Test.cs", "switch (code)");

        // ThrowStatementSyntax nodes contain no AssignmentExpressionSyntax.
        // The multi-assignment counter finds 0 assignments per case -> reports safe.
        Assert.That(result.IsSafeToConvert, Is.True,
            "Throw-per-case switch has no multi-assignments - Analyze must report safe");
        Assert.That(result.BlockingReason, Is.Null.Or.Empty,
            "No blocking reason should be set for a structurally clean throw switch");
    }
}

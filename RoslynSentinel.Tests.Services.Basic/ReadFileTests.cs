// ReadFileTool -> WorkspaceTools. Zero coverage before this file (GetTestCoverageMap flagged
// branches: document == null, startLine/endLine slicing, out-of-range slice, offload threshold).
// Whole-file and line-range success data is FileSourceResult; a member read returns MemberSourceViewResult.

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
[NonParallelizable]
public class ReadFileTests
{
    private FakeWorkspaceManager _workspaceManager;
    private WorkspaceServiceSet _tools;
    private string _documentPath;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        _documentPath = Path.Combine(Path.GetTempPath(), "ReadFileTests_" + Guid.NewGuid().ToString("N"), "Foo.cs");

        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "line1\nline2\nline3\nline4\nline5\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        _tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        InlineBudgetOptions.Configure([]); // static state: restore the stock budget for whatever test runs next
        ReadFilePagingOptions.Configure([]);
        _workspaceManager?.Dispose();
    }

    [Test]
    public async Task ReadFile_WholeFile_ReturnsFullSourceAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath));

        Assert.That(!result.IsError, Is.True);
        var data = (FileSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("line1"));
        Assert.That(data.Source, Does.Contain("line5"));
        Assert.That(data.TotalLines, Is.EqualTo(6));
    }

    [Test]
    public async Task ReadFile_FileNotInSolution_ReturnsFileNotFoundAsync()
    {
        var missingPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "DoesNotExist.cs");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: missingPath));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("NotFound"));
    }

    [Test]
    public async Task ReadFile_FileOnDiskButNotTrackedAsDocument_FallsBackToDiskReadAsync()
    {
        // Mirrors CreateFileTool writing a file that PersistentWorkspaceManager's in-memory sync
        // never turns into a Roslyn Document (any non-.cs file, or a .cs file outside every
        // project's globs) -> ReadFileTool must still be able to see it, matching what CreateFileTool wrote.
        var onDiskOnlyPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "OnDiskOnly.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(onDiskOnlyPath)!);
        var content = "not part of the solution, but present on disk";
        await File.WriteAllTextAsync(onDiskOnlyPath, content);

        try
        {
            var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: onDiskOnlyPath));

            Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
            Assert.That(((FileSourceResult)result.SuccessData!).Source, Is.EqualTo(content));
        }
        finally
        {
            File.Delete(onDiskOnlyPath);
        }
    }

    [Test]
    public async Task ReadFile_WithLineRange_ReturnsRequestedSliceAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, startLine: 2, endLine: 3));

        Assert.That(!result.IsError, Is.True);
        var data = (FileSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("line2"));
        Assert.That(data.Source, Does.Contain("line3"));
        Assert.That(data.Source, Does.Not.Contain("line4"));
        Assert.That(data.StartLine, Is.EqualTo(2));
        Assert.That(data.EndLine, Is.EqualTo(3));
    }

    [Test]
    public async Task ReadFile_ShowLineEndingsNone_OmitsLineEndingsAndKeepsSourceVerbatimAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath));

        Assert.That(result.IsError, Is.False);
        var data = (FileSourceResult)result.SuccessData!;
        Assert.That(data.LineEndings, Is.Null);
        Assert.That(data.Source, Is.EqualTo("line1\nline2\nline3\nline4\nline5\n"));
    }

    [Test]
    public async Task ReadFile_ShowLineEndingsSummary_WholeFile_AddsLineEndingsAndKeepsSourceVerbatimAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, showLineEndings: LineEndingDisplay.Summary));

        Assert.That(result.IsError, Is.False);
        var data = (FileSourceResult)result.SuccessData!;
        Assert.That(data.LineEndings, Does.Contain("uniform LF"));
        Assert.That(data.Source, Is.EqualTo("line1\nline2\nline3\nline4\nline5\n"));
    }

    [Test]
    public async Task ReadFile_ShowLineEndingsSummary_WithLineRange_DescribesWholeFileAndKeepsSliceVerbatimAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, startLine: 2, endLine: 3, showLineEndings: LineEndingDisplay.Summary));

        Assert.That(result.IsError, Is.False);
        var data = (FileSourceResult)result.SuccessData!;
        Assert.That(data.LineEndings, Does.Contain("LF=5"));
        Assert.That(data.Source, Is.EqualTo("line2\nline3\n"));
    }

    [Test]
    public async Task ReadFile_ShowLineEndingsAll_WholeFile_AnnotatesSourceAndSaysNotVerbatimAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, showLineEndings: LineEndingDisplay.All));

        Assert.That(result.IsError, Is.False);
        var data = (FileSourceResult)result.SuccessData!;
        Assert.That(data.LineEndings, Is.Not.Null);
        Assert.That(data.Source, Does.Contain("line1<LF>").And.Contain("line5<LF>"));
        var readNotes = data.OtherData!.Where(item => item.Source == "ReadFile").ToList();
        Assert.That(readNotes, Has.Count.EqualTo(1));
        // TODO SIGNAL-GAP: ReadFile note has no typed kind; the 'not verbatim' text is its only marker (WorkspaceFileEditService.ReadFile)
        Assert.That(readNotes[0].Message, Does.Contain("not verbatim"));
    }

    [Test]
    public async Task ReadFile_ShowLineEndingsAll_WithLineRange_AnnotatesOnlyTheSliceAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, startLine: 2, endLine: 3, showLineEndings: LineEndingDisplay.All));

        Assert.That(result.IsError, Is.False);
        var source = ((FileSourceResult)result.SuccessData!).Source;
        Assert.That(source, Does.Contain("line2<LF>").And.Contain("line3<LF>"));
        Assert.That(source, Does.Not.Contain("line1").And.Not.Contain("line4"));
    }

    [Test]
    public async Task ReadFile_ShowLineEndingsSummary_WithMemberName_ReturnsInvalidArgumentAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Run", showLineEndings: LineEndingDisplay.Summary));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("startLine/endLine"));
    }

    [Test]
    public async Task ReadFile_StartLineBeyondEndOfFile_ReturnsInvalidArgumentAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, startLine: 100, endLine: 200));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task ReadFile_LargerThanThreshold_ReturnsFirstPageWithNextStartLineAsync()
    {
        var bigDocPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "Big.cs");
        var bigSource = string.Concat(Enumerable.Range(0, 2000).Select(i => $"var line{i} = {i};\n"));
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[] { ("Big.cs", bigSource, bigDocPath) });
        _workspaceManager.SetTestSolution(solution);
        _workspaceManager.SolutionPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "Test.sln");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: bigDocPath));

        Assert.That(result.IsError, Is.False);
        var data = (FileSourceResult)result.SuccessData!;
        AssertCutAtWholeLine(data, bigSource, expectedStartLine: 1);
        Assert.That(data.TotalLines, Is.EqualTo(2001));
        Assert.That(data.OtherData, Is.Null);
    }

    // A cut page: a prefix of the expected text ending on a line break, within the budget, naming the next line.
    private static void AssertCutAtWholeLine(FileSourceResult data, string expectedFromStartLine, int expectedStartLine)
    {
        Assert.That(data.StartLine, Is.EqualTo(expectedStartLine));
        Assert.That(data.NextStartLine, Is.EqualTo(data.EndLine + 1));
        Assert.That(expectedFromStartLine, Does.StartWith(data.Source));
        Assert.That(data.Source.Length, Is.LessThan(expectedFromStartLine.Length));
        Assert.That(data.Source, Does.EndWith("\n"));
        Assert.That(data.Source.Count(c => c == '\n'), Is.EqualTo(data.EndLine - data.StartLine + 1));
        Assert.That(ContentBudget.WireLength(data.Source), Is.LessThanOrEqualTo(LargeResultHelper.BudgetChars(InlineBudgetClass.Default)));
    }

    [Test]
    public async Task ReadFile_NoSolutionLoaded_OverBudgetFile_ReturnsFirstPageWithNextStartLineAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ReadFileNoSolutionBig_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var filePath = Path.Combine(tempDir, "Big.cs");
        var content = string.Concat(Enumerable.Range(0, 2000).Select(i => $"var line{i} = {i};\n"));
        Assert.That(content.Length, Is.GreaterThan(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)), "fixture sanity");

        try
        {
            await File.WriteAllTextAsync(filePath, content);

            var result = await TestCall.Run(() => BuildToolsWithoutSolution().WorkspaceFileEdit.ReadFile(reason: "test message", filePath: filePath));

            Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
            AssertCutAtWholeLine((FileSourceResult)result.SuccessData!, content, expectedStartLine: 1);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task ReadFile_PagingDisabled_OverBudgetRead_ReturnsWholeSourceWithoutNextStartLineAsync()
    {
        var lines = Enumerable.Range(0, 2000).Select(i => $"var line{i} = {i};\n").ToList();
        var content = string.Concat(lines);
        Assert.That(content.Length, Is.GreaterThan(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)), "fixture sanity");
        UseDocumentSource(content);
        var tempDir = Path.Combine(Path.GetTempPath(), "ReadFilePagingOff_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var diskPath = Path.Combine(tempDir, "Big.cs");

        try
        {
            await File.WriteAllTextAsync(diskPath, content);
            ReadFilePagingOptions.Configure([ReadFilePagingOptions.DisabledSetting.Flag!]);

            var whole = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath));
            var range = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, startLine: 11, endLine: 1500));
            var noSolution = await TestCall.Run(() => BuildToolsWithoutSolution().WorkspaceFileEdit.ReadFile(reason: "test message", filePath: diskPath));

            var wholeData = (FileSourceResult)whole.SuccessData!;
            Assert.That(wholeData.Source, Is.EqualTo(content));
            Assert.That(wholeData.NextStartLine, Is.Null);
            var rangeData = (FileSourceResult)range.SuccessData!;
            Assert.That(rangeData.Source, Is.EqualTo(string.Concat(lines.Skip(10).Take(1490))));
            Assert.That(rangeData.EndLine, Is.EqualTo(1500));
            Assert.That(rangeData.NextStartLine, Is.Null);
            var noSolutionData = (FileSourceResult)noSolution.SuccessData!;
            Assert.That(noSolutionData.Source, Is.EqualTo(content));
            Assert.That(noSolutionData.NextStartLine, Is.Null);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task ReadFile_LongFirstLine_IsReturnedAloneWithNoticeAsync()
    {
        var longLine = "// " + new string('x', 2 * LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)) + "\n";
        UseDocumentSource(longLine + "after\n");

        var data = (FileSourceResult)(await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath))).SuccessData!;

        Assert.That(data.Source, Is.EqualTo(longLine));
        Assert.That(data.Notice, Is.EqualTo(ReadNotice.LineExceedsBudget));
        Assert.That(data.NextStartLine, Is.EqualTo(2));
        Assert.That(data.OtherData!.Select(i => i.Source), Does.Contain(nameof(ReadNotice.LineExceedsBudget)));
    }

    [Test]
    public async Task ReadFile_LongMidFileLine_ContinuationPassesItAsync()
    {
        var longLine = "// " + new string('x', 2 * LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)) + "\n";
        UseDocumentSource("a\nb\n" + longLine + "after\n");

        var first = (FileSourceResult)(await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath))).SuccessData!;
        var second = (FileSourceResult)(await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, startLine: first.NextStartLine))).SuccessData!;
        var third = (FileSourceResult)(await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, startLine: second.NextStartLine))).SuccessData!;

        Assert.That(first.Source, Is.EqualTo("a\nb\n"));
        Assert.That(first.Notice, Is.Null);
        Assert.That(first.NextStartLine, Is.EqualTo(3));
        Assert.That(second.Source, Is.EqualTo(longLine));
        Assert.That(second.Notice, Is.EqualTo(ReadNotice.LineExceedsBudget));
        Assert.That(second.NextStartLine, Is.EqualTo(4));
        Assert.That(second.OtherData!.Select(i => i.Fact).OfType<ReadTargetHint>().Single().StartLine, Is.EqualTo(4));
        Assert.That(third.Source, Is.EqualTo("after\n"));
        Assert.That(third.Notice, Is.Null);
        Assert.That(third.NextStartLine, Is.Null);
    }

    [Test]
    public async Task ReadFile_ShowLineEndingsAll_OverBudget_CutsAnnotatedLinesAndNamesTheNextLineAsync()
    {
        const int lineCount = 2000;
        UseDocumentSource(string.Concat(Enumerable.Range(1, lineCount).Select(i => $"var line{i} = {i};\n")));

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, showLineEndings: LineEndingDisplay.All));

        Assert.That(result.IsError, Is.False);
        var data = (FileSourceResult)result.SuccessData!;
        Assert.That(data.EndLine, Is.LessThan(lineCount));
        Assert.That(data.NextStartLine, Is.EqualTo(data.EndLine + 1));
        Assert.That(data.Source.Split("<LF>").Length - 1, Is.EqualTo(data.EndLine), "one marker per returned line");
        Assert.That(data.Source, Does.Not.Contain("<EOF>"));
        Assert.That(ContentBudget.WireLength(data.Source), Is.LessThanOrEqualTo(LargeResultHelper.BudgetChars(InlineBudgetClass.Default)));
    }

    [Test]
    public async Task ReadFile_RangeLargerThanInlineBudget_IsCutAtAWholeLineAsync()
    {
        // 820 lines of code-like content (~60 chars per line), more than the inline budget even for the requested range.
        var bigDocPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "BigRanged.cs");
        var lines = new List<string>();
        for (int i = 0; i < 820; i++)
        {
            // Lines with code-like content, ~60 chars each, including special chars.
            lines.Add($"var x{i:000} = GetValue<int>(\"{i} value\") + someFunc(x < 100 && y > 50);\n");
        }
        var bigSource = string.Concat(lines);
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[] { ("BigRanged.cs", bigSource, bigDocPath) });
        _workspaceManager.SetTestSolution(solution);
        _workspaceManager.SolutionPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "Test.sln");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: bigDocPath, startLine: 11, endLine: 800));

        Assert.That(result.IsError, Is.False);
        var data = (FileSourceResult)result.SuccessData!;
        AssertCutAtWholeLine(data, string.Concat(lines.Skip(10).Take(790)), expectedStartLine: 11);
        Assert.That(data.EndLine, Is.LessThan(800));
        Assert.That(data.OtherData, Is.Null);
        // Only delivery sets the envelope flag; a cut read reports what remains through nextStartLine.
        Assert.That(result.HasMoreData, Is.False);
    }

    [Test]
    public async Task ReadFile_RangeUnderBudget_IsReturnedUnchangedAsync()
    {
        // Create a document with ~820 lines, request a small range 1-20 that easily fits.
        var bigDocPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "BigSmallRange.cs");
        var lines = new List<string>();
        for (int i = 0; i < 820; i++)
        {
            lines.Add($"var x{i:000} = GetValue<int>(\"{i} value\") + someFunc(x < 100 && y > 50);\n");
        }
        var bigSource = string.Concat(lines);
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[] { ("BigSmallRange.cs", bigSource, bigDocPath) });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: bigDocPath, startLine: 1, endLine: 20));

        Assert.That(!result.IsError, Is.True);
        var data = (FileSourceResult)result.SuccessData!;

        // Should not be shortened (range fits easily).
        Assert.That(data.EndLine, Is.EqualTo(20));
        Assert.That(data.OtherData, Is.Null);
    }

    [Test]
    public async Task ReadFile_ShortenedRange_ContinuationCallReturnsTheNextLinesAsync()
    {
        // Request lines 1-800, which will be shortened. Then call again with startLine = previousEndLine + 1
        // and verify the first line of the second call is the next sequential line after the first call's last line.
        var bigDocPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "BigContinuation.cs");
        var lines = new List<string>();
        for (int i = 0; i < 820; i++)
        {
            lines.Add($"// Line {i:000}: x < y && z > 0 \"quoted\" test\n");
        }
        var bigSource = string.Concat(lines);
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[] { ("BigContinuation.cs", bigSource, bigDocPath) });
        _workspaceManager.SetTestSolution(solution);
        _workspaceManager.SolutionPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "Test.sln");

        // First call: request 1-800, should be shortened.
        var result1 = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: bigDocPath, startLine: 1, endLine: 800));
        Assert.That(!result1.IsError, Is.True);
        var data1 = (FileSourceResult)result1.SuccessData!;
        var firstEndLine = data1.EndLine;
        var source1 = data1.Source;

        // Extract line numbers from first result's last content line (e.g., "// Line 295: ...")
        var lines1 = source1.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var lastLineContent = lines1.Last();
        var lastLineMatch = System.Text.RegularExpressions.Regex.Match(lastLineContent, @"Line (\d+):");
        Assert.That(lastLineMatch.Success, "Should extract line number from last line of first result");
        int lastLineNumber = int.Parse(lastLineMatch.Groups[1].Value);

        // Second call: request from firstEndLine + 1 onwards.
        var result2 = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: bigDocPath, startLine: firstEndLine + 1, endLine: 820));
        Assert.That(!result2.IsError, Is.True);
        var data2 = (FileSourceResult)result2.SuccessData!;
        var source2 = data2.Source;

        // Extract the first line's line number from second result.
        var lines2 = source2.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var firstLineContent = lines2.First();
        var firstLineMatch = System.Text.RegularExpressions.Regex.Match(firstLineContent, @"Line (\d+):");
        Assert.That(firstLineMatch.Success, "Should extract line number from first line of second result");
        int firstLineNumber = int.Parse(firstLineMatch.Groups[1].Value);

        // The line numbers should be consecutive (one after the other).
        Assert.That(firstLineNumber, Is.EqualTo(lastLineNumber + 1), "Continuation should provide the next sequential line");
    }

    // Deliberately no SetTestSolution: CurrentSolution stays null, so ResolveFromWire returns NoSolutionLoaded.
    private WorkspaceServiceSet BuildToolsWithoutSolution() =>
        RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(FakeWorkspaceManager.ReadOnly());

    [Test]
    public async Task ReadFile_NoSolutionLoadedAndRootedPath_ReadsFromDiskWithExplanationAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ReadFileNoSolution_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var filePath = Path.Combine(tempDir, "TestFile.cs");
        var content = "using System;\npublic class Foo { }\n";

        try
        {
            await File.WriteAllTextAsync(filePath, content);

            var toolsWithoutSolution = BuildToolsWithoutSolution();
            var result = await TestCall.Run(() => toolsWithoutSolution.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: filePath));

            Assert.That(!result.IsError, Is.True);
            var data = (FileSourceResult)result.SuccessData!;
            var explanations = data.OtherData!.Where(item => item.Source == "ReadFile").ToList();

            Assert.That(data.Source, Is.EqualTo(content));
            Assert.That(explanations, Has.Count.EqualTo(1));
            // TODO SIGNAL-GAP: no-solution explanation has no typed kind; the 'No solution is loaded' text is its only marker (WorkspaceFileEditService.ReadFileWithoutSolutionAsync)
            Assert.That(explanations[0].Message, Does.Contain("No solution is loaded"));
            Assert.That(explanations[0].Fact, Is.EqualTo(new RoslynSentinel.Common.NotFound.SolutionNotLoadedHint(RoslynSentinel.Common.NotFound.SolutionNotLoadedHintKey.NotLoaded)));
        }
        finally
        {
            try
            {
                File.Delete(filePath);
                Directory.Delete(tempDir);
            }
            catch { }
        }
    }

    [Test]
    public async Task ReadFile_NoSolutionLoaded_ShowLineEndingsSummary_ReportsCrlfAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ReadFileNoSolutionEol_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var filePath = Path.Combine(tempDir, "CrlfFile.cs");

        try
        {
            await File.WriteAllTextAsync(filePath, "line1\r\nline2\r\n");

            var toolsWithoutSolution = BuildToolsWithoutSolution();
            var result = await TestCall.Run(() => toolsWithoutSolution.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: filePath, showLineEndings: LineEndingDisplay.Summary));

            Assert.That(result.IsError, Is.False);
            var data = (FileSourceResult)result.SuccessData!;
            Assert.That(data.LineEndings, Does.Contain("CRLF"));
            Assert.That(data.Source, Is.EqualTo("line1\r\nline2\r\n"));
        }
        finally
        {
            try
            {
                File.Delete(filePath);
                Directory.Delete(tempDir);
            }
            catch { }
        }
    }

    [Test]
    public async Task ReadFile_NoSolutionLoaded_ShowLineEndingsAll_AnnotatesCrlfAndSaysNotVerbatimAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ReadFileNoSolutionEol_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var filePath = Path.Combine(tempDir, "CrlfFile.cs");

        try
        {
            await File.WriteAllTextAsync(filePath, "line1\r\nline2\r\n");

            var toolsWithoutSolution = BuildToolsWithoutSolution();
            var result = await TestCall.Run(() => toolsWithoutSolution.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: filePath, showLineEndings: LineEndingDisplay.All));

            Assert.That(result.IsError, Is.False);
            var data = (FileSourceResult)result.SuccessData!;
            Assert.That(data.LineEndings, Is.Not.Null);
            Assert.That(data.Source, Does.Contain("line1<CRLF>").And.Contain("line2<CRLF>"));
            var readNotes = data.OtherData!.Where(item => item.Source == "ReadFile").ToList();
            Assert.That(readNotes, Has.Count.EqualTo(1));
            // TODO SIGNAL-GAP: the no-solution explanation and the line-ending note are one ReadFile item; only their text tells them apart (WorkspaceFileEditService.ReadFileWithoutSolutionAsync)
            Assert.That(readNotes[0].Message, Does.Contain("not verbatim"));
            Assert.That(readNotes[0].Message, Does.Contain("No solution is loaded"));
        }
        finally
        {
            try
            {
                File.Delete(filePath);
                Directory.Delete(tempDir);
            }
            catch { }
        }
    }

    [Test]
    public async Task ReadFile_NoSolutionLoaded_ShowLineEndingsNone_OmitsLineEndingsAndKeepsCrlfVerbatimAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ReadFileNoSolutionEol_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var filePath = Path.Combine(tempDir, "CrlfFile.cs");

        try
        {
            await File.WriteAllTextAsync(filePath, "line1\r\nline2\r\n");

            var toolsWithoutSolution = BuildToolsWithoutSolution();
            var result = await TestCall.Run(() => toolsWithoutSolution.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: filePath));

            Assert.That(result.IsError, Is.False);
            var data = (FileSourceResult)result.SuccessData!;
            Assert.That(data.LineEndings, Is.Null);
            Assert.That(data.Source, Is.EqualTo("line1\r\nline2\r\n"));
        }
        finally
        {
            try
            {
                File.Delete(filePath);
                Directory.Delete(tempDir);
            }
            catch { }
        }
    }

    [Test]
    public async Task ReadFile_NoSolutionLoadedAndRelativePath_StillReportsSolutionNotLoadedAsync()
    {
        var toolsWithoutSolution = BuildToolsWithoutSolution();
        var result = await TestCall.Run(() => toolsWithoutSolution.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: "Foo.cs"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded));
    }

    [Test]
    public async Task NoSolutionGateFollowsConfiguredDefault()
    {
        // The gate reads the live budget, so capture the stock threshold before Configure changes it.
        var stockThreshold = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);
        InlineBudgetOptions.Configure([$"{InlineBudgetOptions.BudgetCharsSetting.Flag}={2 * InlineBudgetOptions.StockBudgetChars}"]);
        var configuredThreshold = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);
        Assert.That(configuredThreshold, Is.GreaterThan(stockThreshold), "fixture sanity: the configured default must raise the threshold");

        // A file strictly between the stock and the configured threshold: over the stock gate, under the configured one.
        var fileLength = (stockThreshold + configuredThreshold) / 2;
        var content = new string('/', fileLength - 1) + "\n";
        Assert.That(content.Length, Is.GreaterThan(stockThreshold));
        Assert.That(content.Length, Is.LessThanOrEqualTo(configuredThreshold));

        var tempDir = Path.Combine(Path.GetTempPath(), "ReadFileNoSolutionGate_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var filePath = Path.Combine(tempDir, "Wide.cs");

        try
        {
            await File.WriteAllTextAsync(filePath, content);

            var toolsWithoutSolution = BuildToolsWithoutSolution();
            var result = await TestCall.Run(() => toolsWithoutSolution.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: filePath));

            Assert.That(result.IsError, Is.False);
            Assert.That(((FileSourceResult)result.SuccessData!).Source, Is.EqualTo(content));
        }
        finally
        {
            try
            {
                File.Delete(filePath);
                Directory.Delete(tempDir);
            }
            catch { }
        }
    }

    private void UseDocumentSource(string source)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", source, _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    public async Task ReadFile_MemberNameOnly_ReturnsOnlyThatMemberSourceAsync()
    {
        UseDocumentSource("public class Alpha\n{\n    public int Keep() => 1;\n    public int Other() => 2;\n}\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Keep"));

        Assert.That(result.IsError, Is.False);
        var view = (MemberSourceViewResult)result.SuccessData!;
        Assert.That(view.Member.Name, Is.EqualTo("Keep"));
        Assert.That(view.Member.Source, Does.Contain("public int Keep()"));
        Assert.That(view.Member.Source, Does.Not.Contain("Other"));
    }

    [Test]
    public async Task ReadFile_MemberNameWithContainerName_ReturnsMethodFromNamedContainerAsync()
    {
        UseDocumentSource(
            "public class First\n{\n    public int Value() => 1;\n}\n\n" +
            "public class Second\n{\n    public int Value() => 2;\n}\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Value", containerName: "Second"));

        Assert.That(result.IsError, Is.False);
        var view = (MemberSourceViewResult)result.SuccessData!;
        Assert.That(view.Member.Source, Does.Contain("=> 2"));
        Assert.That(view.Member.Source, Does.Not.Contain("=> 1"));
    }

    [Test]
    public async Task ReadFile_MemberNameCombinedWithStartLine_ReturnsInvalidArgumentAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, startLine: 1, memberName: "Keep"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task ReadFile_UnknownMemberName_ReturnsErrorWithoutRawExceptionAsync()
    {
        UseDocumentSource("public class Alpha\n{\n    public int Keep() => 1;\n}\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "DoesNotExist"));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData!.Message;
        Assert.That(message, Is.Not.Null.And.Not.Empty);
        Assert.That(message, Does.Not.Contain("Exception"));
        Assert.That(message, Does.Not.Contain("   at "));
    }

    [Test]
    public async Task ReadFile_ContainerHoldsNoSuchMember_SingleCandidateElsewhere_RefusesWithTheTypeThatDeclaresItAsync()
    {
        UseDocumentSource("public class First\n{\n    public int Value() => 1;\n}\n\npublic class Second\n{\n    public int Other() => 2;\n}\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Value", containerName: "Second"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData!.StructuredDetail, Has.Count.EqualTo(1));
        var candidate = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().Single();
        Assert.That(candidate.ContainingType, Is.EqualTo("First"));
        Assert.That(candidate.Line, Is.EqualTo(3));
        Assert.That(candidate.Selections!.Select(s => s.ContainerName), Does.Contain("First"));
        var target = result.ErrorData!.Facts.OfType<RoslynSentinel.Engines.Core.NotFound.ReadTargetHint>().Single();
        Assert.That(target.StartLine, Is.EqualTo(3));
        Assert.That(target.EndLine, Is.EqualTo(3));
    }

    [Test]
    public async Task ReadFile_RefusalRetryHints_BothWorkAsync()
    {
        UseDocumentSource("public class First\n{\n    public int Value() => 1;\n}\n\npublic class Second\n{\n    public int Other() => 2;\n}\n");

        var refusal = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Value", containerName: "Second"));
        Assert.That(refusal.IsError, Is.True);
        var match = System.Text.RegularExpressions.Regex.Match(refusal.ErrorData!.Message, @"lines (\d+)(?:-(\d+))?");
        Assert.That(match.Success, Is.True, refusal.ErrorData!.Message);
        var start = int.Parse(match.Groups[1].Value);
        var end = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : start;

        var memberRetry = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Value", containerName: "First"));
        Assert.That(memberRetry.IsError, Is.False);
        var view = (MemberSourceViewResult)memberRetry.SuccessData!;
        Assert.That(view.Member.Source, Does.Contain("=> 1"));

        var rangeRetry = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, startLine: start, endLine: end));
        Assert.That(rangeRetry.IsError, Is.False);
        Assert.That(((FileSourceResult)rangeRetry.SuccessData!).Source, Does.Contain("Value()"));
    }

    [Test]
    public async Task ReadFile_MemberInTwoOtherTypes_RefusalListsBothWithARetryEachAsync()
    {
        UseDocumentSource(
            "public class First\n{\n    public int Value() => 1;\n}\n\n" +
            "public class Second\n{\n    public int Other() => 2;\n}\n\n" +
            "public class Third\n{\n    public int Value() => 3;\n}\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Value", containerName: "Second"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.StructuredDetail, Has.Count.EqualTo(2));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates.Select(c => c.ContainingType), Is.EquivalentTo(new[] { "First", "Third" }));
        Assert.That(candidates.Select(c => c.Line), Is.EquivalentTo(new[] { 3, 13 }));
        Assert.That(candidates.Select(c => c.Selections?.Count ?? 0), Is.All.GreaterThan(0), "each row carries a ready retry");
        Assert.That(candidates.Select(c => c.Selections!.Any(s => s.ContainerName == c.ContainingType)), Is.All.True, "each row retries with its own type as the container");
    }

    [Test]
    public async Task ReadFile_ContainerNotInFile_RefusesAndListsDeclaredTypesAsync()
    {
        UseDocumentSource("public class First\n{\n    public int Value() => 1;\n}\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Value", containerName: "Nope"));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData!.Message;
        Assert.That(message, Does.Contain("No type named 'Nope'"));
        Assert.That(message, Does.Contain("Types declared here"));
    }

    [Test]
    public async Task ReadFile_MemberDeclaredNowhere_WithContainer_PointsAtGetFileOutlineAsync()
    {
        UseDocumentSource("public class First\n{\n    public int Value() => 1;\n}\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Missing", containerName: "First"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData!.StructuredDetail, Is.Null.Or.Empty);
        var facts = result.ErrorData!.Facts;
        Assert.That(facts.OfType<RoslynSentinel.Common.NotFound.DeclarationNotFoundHint>().Select(h => (h.Key, h.FilePath)),
            Does.Contain((RoslynSentinel.Common.NotFound.DeclarationNotFoundHintKey.NoSimilarName, _documentPath)));
        Assert.That(facts.OfType<RoslynSentinel.Engines.Core.NotFound.ReadTargetHint>().Where(h => h.MemberName is null).Select(h => h.FilePath),
            Does.Contain(_documentPath));
    }

    [Test]
    public async Task ReadFile_GenericContainerSpellings_BothResolveAsync()
    {
        UseDocumentSource("public class Box<T>\n{\n    public T Get() => default!;\n}\n\npublic class Other\n{\n    public int Get() => 1;\n}\n");

        var plain = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Get", containerName: "Box"));
        Assert.That(plain.IsError, Is.False);
        var plainView = (MemberSourceViewResult)plain.SuccessData!;
        Assert.That(plainView.Member.Source, Does.Contain("default!"));

        var spelled = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Get", containerName: "Box<T>"));
        Assert.That(spelled.IsError, Is.False);
        var spelledView = (MemberSourceViewResult)spelled.SuccessData!;
        Assert.That(spelledView.Member.Source, Does.Contain("default!"));
        Assert.That(spelledView.Member.Source, Does.Not.Contain("=> 1"));
    }

    [Test]
    public async Task ReadFile_ContainerNameCaseDiffers_IsNotFoundAsync()
    {
        UseDocumentSource(
            "public class First\n{\n    public int Value() => 1;\n}\n\n" +
            "public class Second\n{\n    public int Value() => 2;\n}\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Value", containerName: "second"));

        // Container matching is case-sensitive: a wrong-case container matches nothing.
        Assert.That(result.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ReadFile_OverloadsInsideTheNamedContainer_StillAmbiguousAsync()
    {
        UseDocumentSource("public class A\n{\n    public void Run(int x) { }\n    public void Run(string s) { }\n}\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Run", containerName: "A"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }

    [Test]
    public async Task ReadFile_DottedContainer_ResolvesByLastSegmentAsync()
    {
        UseDocumentSource(
            "public class Outer\n{\n    public class Inner\n    {\n        public int Value() => 1;\n    }\n}\n\n" +
            "public class Other\n{\n    public int Value() => 2;\n}\n");

        var dotted = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Value", containerName: "Outer.Inner"));
        Assert.That(dotted.IsError, Is.False);
        Assert.That(((MemberSourceViewResult)dotted.SuccessData!).Member.Source, Does.Contain("=> 1"));

        var plain = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Value", containerName: "Inner"));
        Assert.That(plain.IsError, Is.False);
        Assert.That(((MemberSourceViewResult)plain.SuccessData!).Member.Source, Does.Contain("=> 1"));
    }

    [Test]
    public async Task ReadFile_WrongDottedContainer_RefusesAsync()
    {
        UseDocumentSource(
            "public class Outer\n{\n    public class Inner\n    {\n        public int Value() => 1;\n    }\n}\n\n" +
            "public class Other\n{\n    public int Value() => 2;\n}\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Value", containerName: "Outer.Missing"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData!.Message, Does.Contain("Types declared here"));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates, Has.Count.EqualTo(2));
        Assert.That(candidates.Select(c => c.Line), Is.EquivalentTo(new[] { 5, 11 }));
    }

    [Test]
    public async Task ReadFile_ContainerNotInFile_StillWorksWithoutContainerAsync()
    {
        UseDocumentSource(
            "public class Outer\n{\n    public class Inner\n    {\n        public int Value() => 1;\n    }\n}\n\n" +
            "public class Other\n{\n    public int Value() => 2;\n}\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Value"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }

    private static string WriteOnDiskTextFile(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), "ReadFileEol_" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, content);
        return path;
    }

    [Test]
    public async Task ReadFile_MixedLineEndingsOnDisk_ReturnsOneReadFileFindingAsync()
    {
        // Lines: CRLF, LF, CRLF, CRLF -> CRLF dominant, line 2 is the only mismatch.
        var path = WriteOnDiskTextFile("a\r\nb\nc\r\nd\r\n");
        try
        {
            var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: path));

            Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
            var readNotes = ((FileSourceResult)result.SuccessData!).OtherData!.Where(item => item.Source == "ReadFile").ToList();
            Assert.That(readNotes, Has.Count.EqualTo(1));
            // TODO SIGNAL-GAP: mixed-ending item has no count field; its '(CRLF): 2' text is the only carrier (WorkspaceFileEditService.ReadFile)
            Assert.That(readNotes[0].Message, Does.Contain("(CRLF): 2"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task ReadFile_UniformLineEndingsOnDisk_ReturnsNoFindingsAsync()
    {
        var path = WriteOnDiskTextFile("a\r\nb\r\nc\r\n");
        try
        {
            var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: path));

            Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
            Assert.That(((FileSourceResult)result.SuccessData!).OtherData, Is.Null);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task ReadFile_MixedLineEndingsOnDiskWithLineRange_StillReturnsReadFileFindingAsync()
    {
        var path = WriteOnDiskTextFile("a\r\nb\nc\r\nd\r\n");
        try
        {
            var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: path, startLine: 1, endLine: 2));

            Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
            var readNotes = ((FileSourceResult)result.SuccessData!).OtherData!.Where(item => item.Source == "ReadFile").ToList();
            Assert.That(readNotes, Has.Count.EqualTo(1));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task ReadFile_MemberNameNamingAType_ReturnsTheWholeTypeSourceAsync()
    {
        UseDocumentSource("public class Alpha\n{\n    public int Keep() => 1;\n    public int Other() => 2;\n}\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Alpha"));

        Assert.That(result.IsError, Is.False);
        var view = (MemberSourceViewResult)result.SuccessData!;
        Assert.That(view.Member.Name, Is.EqualTo("Alpha"));
        Assert.That(view.Member.Kind, Is.EqualTo("class"));
        Assert.That(view.Member.Source, Does.Contain("public class Alpha"));
        Assert.That(view.Member.Source, Does.Contain("public int Keep()"));
        Assert.That(view.Member.Source, Does.Contain("public int Other()"));
    }

    [Test]
    public async Task ReadFile_MemberNameSharedByTypeAndConstructor_PreferredTargetClass_ReturnsTypeAsync()
    {
        UseDocumentSource("public class Order { public Order() { } public int Id; }\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Order", preferredTarget: PreferredTarget.@class));

        Assert.That(result.IsError, Is.False);
        var view = (MemberSourceViewResult)result.SuccessData!;
        Assert.That(view.Member.Kind, Is.EqualTo("class"));
        Assert.That(view.Member.Source, Does.Contain("public int Id;"));
    }

    [Test]
    public async Task ReadFile_MemberNameSharedByTypeAndConstructor_PreferredTargetConstructor_ReturnsConstructorWithHint()
    {
        UseDocumentSource("public class Order { public Order() { } public int Id; }\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Order", preferredTarget: PreferredTarget.constructor));

        Assert.That(result.IsError, Is.False);
        var view = (MemberSourceViewResult)result.SuccessData!;
        Assert.That(view.Member.Kind, Is.EqualTo("constructor"));
        // TODO SIGNAL-GAP: the preferredTarget hint has no typed field; only the MemberSource note text carries it (Engines.Basic production)
        Assert.That(((MemberSourceViewResult)result.SuccessData!).OtherData!.Any(item => item.Source == "MemberSource" && item.Message.Contains("preferredTarget: class")), Is.True);
    }

    [Test]
    public async Task ReadFile_MemberNameOfClassWithTwoConstructors_AmbiguityNamesReadFileOptionsAndPreferredTargetClass()
    {
        UseDocumentSource("public class Order { public Order() { } public Order(int id) { } public int Id; }\n");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, memberName: "Order", preferredTarget: PreferredTarget.constructor));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var message = result.ErrorData!.Message;
        Assert.That(message, Does.Contain(RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.AmbiguityMessage("Order", 2)));
        Assert.That(message, Does.Contain("preferredTarget: class"));
        Assert.That(result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().Count(), Is.EqualTo(2));
    }
}

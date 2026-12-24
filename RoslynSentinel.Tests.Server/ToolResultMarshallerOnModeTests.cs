using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol;
using ModelContextProtocol.Server;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.Paging;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// plan_wire_result_marshaller.md Step 4: <see cref="ToolResultMarshaller"/> in mode <c>on</c> (fit, store the full
/// envelope, add the <c>largeResult</c> pointer), the Envelope store and its second reader
/// (<see cref="SubAgentEvalResult.ResolveOffloadedResult"/>), and the hooked-tool registry the filter's miss detector reads.
/// </summary>
[TestFixture]
[Category("SentinelToolFactory")]
[NonParallelizable]
public class ToolResultMarshallerOnModeTests
{
    private static readonly JsonSerializerOptions Wire = McpJsonUtilities.DefaultOptions;
    private static readonly MethodInfo AnyMethod = typeof(ToolResultMarshallerOnModeTests).GetMethod(nameof(AnyMethodTarget), BindingFlags.NonPublic | BindingFlags.Static)!;

    private string _root = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "rs-marshal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        InlineBudgetOptions.Configure([]); // static state: restore the stock budget for whatever test runs next
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void AnyMethodTarget()
    {
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, exception, formatter(state, exception)));
    }

    public sealed class OnModeProbeData
    {
        public List<string> Notes { get; set; } = [];

        [ResultRecords]
        public List<string> Records { get; set; } = [];
    }

    private ToolResultMarshaller On(string? solutionRoot, ILogger<ToolResultMarshaller>? logger = null) =>
        new(logger ?? NullLogger<ToolResultMarshaller>.Instance, () => solutionRoot, () => ResultMarshallerMode.On);

    private static string FullText(object result) =>
        JsonSerializer.Serialize(result, Wire.GetTypeInfo(typeof(object)));

    private static async Task<object?> MarshalAsync(ToolResultMarshaller marshaller, object? result) =>
        await marshaller.MarshalAsync("Probe", AnyMethod, result, typeof(object), Wire, TestContext.CurrentContext.CancellationToken);

    private static SentinelCallToolResult<object> BigSearch(int count) =>
        new()
        {
            IsError = false,
            SuccessData = new
            {
                literalResults = new List<string>(),
                regexResults = Enumerable.Range(1, count)
                    .Select(i => new { filePath = $"RoslynSentinel.Common/File{i}.cs", line = i, preview = $"var value{i} = Compute({i}); // café" })
                    .ToList(),
                otherData = new List<OtherDataItem>
                {
                    new("PinnedStatus", "pinned status message", FindingSeverity.Info),
                    new("PinnedWarning", "pinned warning", FindingSeverity.Caution),
                },
            },
            HasMoreData = false,
        };

    private string? StoredFileFor(string resultId) =>
        Directory.Exists(Path.Combine(_root, ".roslynsentinel", "largeresults"))
            ? Directory.EnumerateFiles(Path.Combine(_root, ".roslynsentinel", "largeresults"), $"largeresult_*_{resultId}.json").SingleOrDefault()
            : null;

    // ---- small results: identical to pass-through ----

    [Test]
    public async Task On_ResultThatFits_IsByteIdenticalToPassthrough_AndStoresNothing()
    {
        var small = BigSearch(5);
        var passthrough = new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance);

        object? onText = await MarshalAsync(On(_root), small);
        object? passthroughText = await passthrough.MarshalAsync("Probe", AnyMethod, small, typeof(object), Wire, TestContext.CurrentContext.CancellationToken);

        Assert.That(onText, Is.TypeOf<string>());
        Assert.That(onText, Is.EqualTo(passthroughText));
        Assert.That(onText, Is.EqualTo(FullText(small)));
        Assert.That(Directory.Exists(Path.Combine(_root, ".roslynsentinel")), Is.False);
    }

    [Test]
    public async Task On_ContentShapes_AreStillReturnedUnchanged()
    {
        string bigString = new('x', 40_000);

        object? marshalled = await MarshalAsync(On(_root), bigString);

        Assert.That(marshalled, Is.SameAs(bigString), "a string result is the tool's own text; the filter backstop handles its size");
    }

    [Test]
    public async Task On_OverBudgetResultWithANonObjectRoot_IsReturnedAsFullText()
    {
        var list = Enumerable.Range(1, 2_000).Select(i => "entry " + i).ToList();

        object? marshalled = await MarshalAsync(On(_root), list);

        Assert.That(marshalled, Is.EqualTo(FullText(list)));
        Assert.That(Directory.Exists(Path.Combine(_root, ".roslynsentinel")), Is.False);
    }

    // ---- over budget: fit, store, pointer ----

    // TODO: On_OverBudget_ReturnsTheFittedEnvelopeWithAnEnvelopePointer_AndStoresTheFullText,
    // On_TwoLargeLists_BothAppearInTheFirstPage_WithTheCursorAndMessage and On_ADictionaryOfStrings_HasNoSequence_AndKeepsTheFitPath
    // fail when this fixture runs alone: they assert the full GetLargeResult call text, but LargeResultHints.FetchCall renders
    // the bare tool name until ToolSurfaceHooks.Install sets the catalog factory, which only other fixtures call here.

    [Test]
    public async Task On_OverBudget_ReturnsTheFittedEnvelopeWithAnEnvelopePointer_AndStoresTheFullText()
    {
        var big = BigSearch(400);
        string fullText = FullText(big);
        Assert.That(fullText.Length, Is.GreaterThan(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)), "fixture sanity");

        object? marshalled = await MarshalAsync(On(_root), big);

        Assert.That(marshalled, Is.TypeOf<string>());
        string text = (string)marshalled!;
        Assert.That(text.Length, Is.LessThanOrEqualTo(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)), "fitted result plus pointer stays under the filter threshold");

        var envelope = JsonNode.Parse(text)!.AsObject();
        Assert.That(envelope.First().Key, Is.EqualTo("largeResult"), "the pointer leads the envelope so a model reads it first");
        Assert.That(envelope["isError"]!.GetValue<bool>(), Is.False);
        Assert.That(
            envelope["successData"]!["otherData"]!.AsArray().Select(i => i!["source"]!.GetValue<string>()),
            Is.EqualTo(new[] { "PinnedStatus", "PinnedWarning" }),
            "the items outside the cut list stay whole");

        var pointer = envelope["largeResult"]!.AsObject();
        Assert.That(pointer["resultType"]!.GetValue<string>(), Is.EqualTo("Envelope"));
        Assert.That(pointer["writtenToFile"]!.GetValue<bool>(), Is.True);
        string resultId = pointer["resultId"]!.GetValue<string>();
        Assert.That(resultId, Has.Length.EqualTo(32));
        Assert.That(pointer["sizeBytes"]!.GetValue<long>(), Is.GreaterThan(fullText.Length - 1));

        // Sequence-paged: the pointer carries the page cursor, not omitted[].
        Assert.That(pointer.ContainsKey("omitted"), Is.False, "sequence pages write no omitted entry");
        int returned = pointer["returned"]!.GetValue<int>();
        Assert.That(returned, Is.InRange(1, 399));
        Assert.That(pointer["nextOffset"]!.GetValue<int>(), Is.EqualTo(returned));
        Assert.That(pointer["totalRecords"]!.GetValue<int>(), Is.EqualTo(400), "the sequence total");
        Assert.That(envelope["successData"]!["literalResults"]!.AsArray(), Is.Empty);
        Assert.That(envelope["successData"]!["regexResults"]!.AsArray(), Has.Count.EqualTo(returned));
        string message = pointer["message"]!.GetValue<string>();
        Assert.That(message, Is.EqualTo($"INCOMPLETE: {returned} of 400 records returned. Call {LargeResultHints.FetchCall(resultId, offset: returned)} for the next page."));
        Assert.That(message, Does.Contain("GetLargeResult").And.Contain(resultId).And.Contain($"offset: {returned}"));

        // The store holds the FULL wire text, as an Envelope wrapper, plus the sequence the first page was built from.
        string? stored = StoredFileFor(resultId);
        Assert.That(stored, Is.Not.Null, "file under .roslynsentinel/largeresults named by the usual convention");
        var wrapper = JsonNode.Parse(File.ReadAllText(stored!))!.AsObject();
        Assert.That(wrapper["Type"]!.GetValue<string>(), Is.EqualTo("Envelope"), "stored files use the shared options: PascalCase wrapper keys, enum by name");
        Assert.That(JsonNode.DeepEquals(wrapper["Data"], JsonNode.Parse(fullText)), Is.True);
        Assert.That(wrapper.ContainsKey("Omitted"), Is.False);
        var sequence = wrapper["Sequence"]!.AsObject();
        Assert.That(sequence["Kind"]!.GetValue<string>(), Is.EqualTo("Lists"));
        Assert.That(sequence["Order"]!.GetValue<string>(), Is.EqualTo("Interleaved"));
        Assert.That(sequence["Paths"]!.AsArray().Select(p => p!.GetValue<string>()), Is.EqualTo(new[] { "successData.regexResults" }), "the empty literalResults list no longer joins the default sequence");
        var descriptor = wrapper["Sequence"].Deserialize<SequenceDescriptor>(SharedJsonOptions.Default)!;
        Assert.That(descriptor.Kind, Is.EqualTo(SequenceKind.Lists));
        Assert.That(descriptor.Paths, Is.EqualTo(sequence["Paths"]!.AsArray().Select(p => p!.GetValue<string>())));
    }

    [Test]
    public async Task On_OverBudgetSequencePage_SetsSizeCharsToTheFullTextLength_AndSizeBytesIsNoSmaller()
    {
        var big = BigSearch(400);
        string fullText = FullText(big);

        var (_, pointer, _) = await MarshalPagedAsync(big);

        Assert.That(pointer.ContainsKey("returned"), Is.True, "sequence path: the pointer carries the page cursor");
        long sizeChars = pointer["sizeChars"]!.GetValue<long>();
        long sizeBytes = pointer["sizeBytes"]!.GetValue<long>();
        Assert.That(sizeChars, Is.EqualTo(fullText.Length), "sizeChars counts the full wire text, not the first page");
        Assert.That(sizeChars, Is.LessThanOrEqualTo(sizeBytes), "UTF-8 bytes are never fewer than UTF-16 chars");
    }

    [Test]
    public async Task On_ADeclaredRecordsHintOnTheRuntimeSuccessDataType_IsUsed_AndNotInferred()
    {
        var data = new OnModeProbeData
        {
            Notes = Enumerable.Range(1, 100).Select(i => "note " + i).ToList(),
            Records = Enumerable.Range(1, 300).Select(i => "record number " + i + " with some padding text" + new string('-', 40)).ToList(),
        };
        var result = new SentinelCallToolResult<OnModeProbeData> { IsError = false, SuccessData = data };
        Assert.That(FullText(result).Length, Is.GreaterThan(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)), "fixture sanity");

        object? marshalled = await MarshalAsync(On(_root), result);

        var envelope = JsonNode.Parse((string)marshalled!)!.AsObject();
        var pointer = envelope["largeResult"]!.AsObject();
        Assert.That(pointer.ContainsKey("omitted"), Is.False);
        Assert.That(pointer["totalRecords"]!.GetValue<int>(), Is.EqualTo(300), "only the declared list forms the sequence");
        Assert.That(envelope["successData"]!["notes"]!.AsArray(), Has.Count.EqualTo(100), "a list outside the sequence is returned whole");
        Assert.That(envelope["successData"]!["records"]!.AsArray(), Has.Count.EqualTo(pointer["returned"]!.GetValue<int>()));
        Assert.That(pointer["returned"]!.GetValue<int>(), Is.InRange(1, 299));
    }

    // plan_wire_result_marshaller.md Step 8 slice 1: Build returns every error inline and the marshaller pages them.
    [Test]
    public async Task On_BuildResultWithTwoThousandErrors_PagesErrors_AndTheWarningsStayOutsideTheSequence()
    {
        var errors = Enumerable.Range(1, 2000)
            .Select(i => new DiagnosticInfo(
                "CS0246", "Error", $"The type or namespace name 'Missing{i}' could not be found (are you missing a using directive or an assembly reference?)",
                $"RoslynSentinel.Core/Services/File{i % 40}.cs", i, 1, i, 2, "Core"))
            .ToList();
        var warnings = Enumerable.Range(1, 5)
            .Select(i => new DiagnosticInfo("CS0168", "Warning", $"The variable 'v{i}' is declared but never used", "RoslynSentinel.Core/W.cs", i, 1, i, 2, "Core"))
            .ToList();
        var build = new BuildResult(
            Outcome: BuildOutcome.Failed,
            Level: BuildVerifyLevel.fullBuild,
            ProjectsCompiled: ["Core"],
            DiagnosticsComplete: true,
            ErrorCount: errors.Count,
            WarningCount: warnings.Count,
            Errors: errors,
            Warnings: warnings,
            ErrorSummary: [],
            WarningSummary: [],
            StdoutTail: null,
            StderrTail: null,
            Duration: TimeSpan.FromSeconds(3));
        var result = new SentinelCallToolResult<object> { IsError = true, SuccessData = build };
        Assert.That(FullText(result).Length, Is.GreaterThan(500_000), "fixture sanity: a build of this size is far over the budget");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (envelope, pointer, _) = await MarshalPagedAsync(result);
        clock.Stop();

        // Reported, not asserted: the slice acceptance asks for the marshal time of a 2,000-error build to be measured.
        TestContext.Out.WriteLine($"Marshal time for {errors.Count} errors (wire text over {FullText(result).Length} chars): {clock.ElapsedMilliseconds} ms");

        Assert.That(pointer["totalRecords"]!.GetValue<int>(), Is.EqualTo(2000), "only the declared errors list forms the sequence, so warnings do not add to the total");
        int returned = envelope["successData"]!["errors"]!.AsArray().Count;
        Assert.That(returned, Is.InRange(1, 1999));
        Assert.That(pointer["returned"]!.GetValue<int>(), Is.EqualTo(returned));
        Assert.That(envelope["hasMoreData"]!.GetValue<bool>(), Is.True);
        Assert.That(pointer.ContainsKey("omitted"), Is.False);
        Assert.That(envelope["successData"]!["warnings"]!.AsArray(), Has.Count.EqualTo(5), "warnings are outside the sequence and returned whole");
        Assert.That(envelope["successData"]!["errorCount"]!.GetValue<int>(), Is.EqualTo(2000));
    }

    // Step 8 (wire tests of the carried result): a failed envelope whose exception carries a red BuildResult pages its errors by record.
    [Test]
    public async Task ExceptionWithLongErrorList_IsPagedByRecord()
    {
        const int errorCount = 500;
        var errors = Enumerable.Range(1, errorCount)
            .Select(i => new DiagnosticInfo(
                "CS0246", "Error", $"The type or namespace name 'Missing{i}' could not be found (are you missing a using directive or an assembly reference?)",
                $"RoslynSentinel.Core/Services/File{i % 40}.cs", i, 1, i, 2, "Core"))
            .ToList();
        var build = new BuildResult(
            Outcome: BuildOutcome.Failed,
            Level: BuildVerifyLevel.fullBuild,
            ProjectsCompiled: ["Core"],
            DiagnosticsComplete: true,
            ErrorCount: errors.Count,
            WarningCount: 0,
            Errors: errors,
            Warnings: [],
            ErrorSummary: [],
            WarningSummary: [],
            StdoutTail: null,
            StderrTail: null,
            Duration: TimeSpan.FromSeconds(3));
        var result = SentinelCallToolResult<object>.Fail(
            new ResultError(FailureCode.BuildFailed, "build failed"),
            new BuildFailedException(build));

        var (envelope, pointer, _) = await MarshalPagedAsync(result);

        Assert.That(envelope["isError"]!.GetValue<bool>(), Is.True);
        Assert.That(envelope["errorData"]!["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.BuildFailed));
        Assert.That(pointer["resultId"], Is.Not.Null, "the full envelope is stored under a result id");
        Assert.That(pointer["totalRecords"]!.GetValue<int>(), Is.EqualTo(errorCount));
        Assert.That(pointer["returned"]!.GetValue<int>(), Is.LessThan(errorCount));
        Assert.That(envelope["successData"]!["errorCount"]!.GetValue<int>(), Is.EqualTo(errorCount));
    }

    // ---- store failure ----

    [Test]
    public async Task On_NoSolutionRoot_ReturnsTheFittedResultWithOmittedAndAWarning_AndNoResultId()
    {
        object? marshalled = await MarshalAsync(On(solutionRoot: null), BigSearch(400));

        var envelope = JsonNode.Parse((string)marshalled!)!.AsObject();
        Assert.That(envelope.First().Key, Is.EqualTo("largeResult"), "the pointer leads the envelope in the failure branch too");
        Assert.That(((string)marshalled!).Length, Is.LessThanOrEqualTo(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)));
        var pointer = envelope["largeResult"]!.AsObject();
        Assert.That(pointer.ContainsKey("resultId"), Is.False);
        Assert.That(pointer["writtenToFile"]!.GetValue<bool>(), Is.False);
        Assert.That(pointer.ContainsKey("omitted"), Is.False);
        Assert.That(pointer["returned"]!.GetValue<int>(), Is.InRange(1, 399));
        Assert.That(pointer["totalRecords"]!.GetValue<int>(), Is.EqualTo(400));
        Assert.That(pointer["message"]!.GetValue<string>(), Does.Contain("not retrievable"));
        Assert.That(envelope["successData"]!["otherData"]!.AsArray(), Has.Count.EqualTo(2), "the tool's own items are kept");
        Assert.That(envelope["successData"]!["regexResults"]!.AsArray().Count, Is.LessThan(400));
    }

    [Test]
    public async Task On_StoreThrows_ReturnsTheFittedResultWithoutAResultId_AndLogsAtErrorLevel()
    {
        // A solution root that is a file: creating <root>/.roslynsentinel/largeresults fails with an IOException.
        string fileAsRoot = Path.Combine(_root, "not-a-directory");
        await File.WriteAllTextAsync(fileAsRoot, "x");
        var logger = new CapturingLogger<ToolResultMarshaller>();

        object? marshalled = await MarshalAsync(On(fileAsRoot, logger), BigSearch(400));

        var envelope = JsonNode.Parse((string)marshalled!)!.AsObject();
        Assert.That(envelope["largeResult"]!.AsObject().ContainsKey("resultId"), Is.False);
        Assert.That(envelope["largeResult"]!["returned"]!.GetValue<int>(), Is.GreaterThan(0));
        Assert.That(envelope["largeResult"]!["message"]!.GetValue<string>(), Does.Contain("could not be written"));
        Assert.That(logger.Entries.Count(e => e.Level == LogLevel.Error), Is.EqualTo(1));
        Assert.That(((string)marshalled!), Does.Not.Contain(fileAsRoot), "no internal path in tool-visible output");
    }

    private static List<OtherDataItem> ManyItems() =>
        Enumerable.Range(1, 600)
            .Select(i => new OtherDataItem("PinnedWarning", $"observation {i} about a file that this write touched", FindingSeverity.Caution))
            .ToList();

    [Test]
    public async Task ManyItems_KeepsChangeIdAndStatus()
    {
        var result = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new { changeId = "abc12345", status = "applied", otherData = ManyItems() },
        };

        string text = (string)(await MarshalAsync(On(_root), result))!;

        Assert.That(text.Length, Is.LessThanOrEqualTo(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)));
        var envelope = JsonNode.Parse(text)!.AsObject();
        Assert.That(envelope["successData"]!["changeId"]!.GetValue<string>(), Is.EqualTo("abc12345"));
        Assert.That(envelope["successData"]!["status"]!.GetValue<string>(), Is.EqualTo("applied"));
        string resultId = envelope["largeResult"]!["resultId"]!.GetValue<string>();
        var stored = JsonNode.Parse(File.ReadAllText(StoredFileFor(resultId)!))!["Data"]!["successData"]!;
        Assert.That(stored["otherData"]!.AsArray(), Has.Count.EqualTo(600), "the stored copy holds the whole successData");
    }

    // A dictionary of numbers has no list or string to cut, so cutting otherData alone cannot bring the response under the threshold.
    [Test]
    public async Task ManyItems_StillOverThresholdAfterTheCut_ReturnsTheFullTextForTheBackstop()
    {
        var result = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new
            {
                changeId = "abc12345",
                counts = Enumerable.Range(1, 3000).ToDictionary(i => $"file{i}", i => i),
                otherData = ManyItems(),
            },
        };

        string text = (string)(await MarshalAsync(On(_root), result))!;

        Assert.That(text, Is.EqualTo(FullText(result)), "the offload filter stores what it is given, so it must not be given the cut copy");
    }

    // ---- sequence paging (proposal_sequence_pager.md slice 5) ----

    private static List<object> Hits(string prefix, int count) =>
        Enumerable.Range(1, count)
            .Select(i => (object)new { id = prefix + i, file = $"src/Some/Path/File{i}.cs", preview = "some preview text padding to make the hit sizeable" })
            .ToList();

    private async Task<(JsonObject Envelope, JsonObject Pointer, string Text)> MarshalPagedAsync(object result, ToolResultMarshaller? marshaller = null)
    {
        object? marshalled = await MarshalAsync(marshaller ?? On(_root), result);
        string text = (string)marshalled!;
        var envelope = JsonNode.Parse(text)!.AsObject();
        Assert.That(envelope.First().Key, Is.EqualTo("largeResult"));
        Assert.That(text.Length, Is.LessThanOrEqualTo(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)));
        return (envelope, envelope["largeResult"]!.AsObject(), text);
    }

    [Test]
    public async Task On_TwoLargeLists_BothAppearInTheFirstPage_WithTheCursorAndMessage()
    {
        var summary = new { total = 550, note = "pinned summary" };
        var result = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new { callers = Hits("c", 300), implementations = Hits("i", 250), summary },
        };
        Assert.That(FullText(result).Length, Is.GreaterThan(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)), "fixture sanity");

        var (envelope, pointer, _) = await MarshalPagedAsync(result);

        int callers = envelope["successData"]!["callers"]!.AsArray().Count;
        int implementations = envelope["successData"]!["implementations"]!.AsArray().Count;
        Assert.That(callers, Is.GreaterThan(10));
        Assert.That(Math.Abs(callers - implementations), Is.LessThanOrEqualTo(1), "interleaved: neither list is starved");
        Assert.That(pointer["returned"]!.GetValue<int>(), Is.EqualTo(callers + implementations));
        Assert.That(pointer["nextOffset"]!.GetValue<int>(), Is.EqualTo(callers + implementations));
        Assert.That(pointer["totalRecords"]!.GetValue<int>(), Is.EqualTo(550));
        Assert.That(pointer.ContainsKey("omitted"), Is.False);
        Assert.That(envelope["successData"]!["summary"]!["note"]!.GetValue<string>(), Is.EqualTo("pinned summary"));

        string resultId = pointer["resultId"]!.GetValue<string>();
        Assert.That(
            pointer["message"]!.GetValue<string>(),
            Is.EqualTo($"INCOMPLETE: {callers + implementations} of 550 records returned. Call GetLargeResult(reason: \"page through the stored result\", resultId: \"{resultId}\", offset: {callers + implementations}) for the next page."));
    }

    [Test]
    public async Task On_ReadFileLikeStringResult_PagesByLines_WithTheFileLineRange()
    {
        string source = string.Concat(Enumerable.Range(1, 3000).Select(i => $"var line{i} = {i};\r\n"));
        var result = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new { filePath = "src/F.cs", startLine = 10, endLine = 3009, totalLines = 4000, source },
        };

        var (envelope, pointer, _) = await MarshalPagedAsync(result);

        string shown = envelope["successData"]!["source"]!.GetValue<string>();
        int lines = pointer["returned"]!.GetValue<int>();
        Assert.That(lines, Is.InRange(1, 2999));
        Assert.That(source, Does.StartWith(shown));
        Assert.That(ResultPager.SplitLines(shown), Has.Count.EqualTo(lines));
        Assert.That(envelope["successData"]!["filePath"]!.GetValue<string>(), Is.EqualTo("src/F.cs"));
        Assert.That(pointer["totalRecords"]!.GetValue<int>(), Is.EqualTo(3000));
        Assert.That(pointer["nextOffset"]!.GetValue<int>(), Is.EqualTo(lines));
        string resultId = pointer["resultId"]!.GetValue<string>();
        Assert.That(
            pointer["message"]!.GetValue<string>(),
            Is.EqualTo($"INCOMPLETE: lines 1-{lines} of 3000 returned (file lines 10-{9 + lines}). Call {LargeResultHints.FetchCall(resultId, offset: lines)} for the next page."));

        var wrapper = JsonNode.Parse(File.ReadAllText(StoredFileFor(resultId)!))!.AsObject();
        Assert.That(wrapper["Sequence"]!["Kind"]!.GetValue<string>(), Is.EqualTo("Lines"));
        Assert.That(wrapper["Sequence"]!["MaxUnitChars"]!.GetValue<int>(), Is.EqualTo(SequencePager.DefaultMaxUnitChars));
    }

    [Test]
    public async Task On_ALineSequenceWithoutAStartLine_OmitsTheFileRange()
    {
        string source = string.Concat(Enumerable.Range(1, 3000).Select(i => $"var line{i} = {i};\r\n"));
        var result = new SentinelCallToolResult<object> { IsError = false, SuccessData = new { signature = "void M()", source } };

        var (_, pointer, _) = await MarshalPagedAsync(result);

        Assert.That(pointer["message"]!.GetValue<string>(), Does.StartWith("INCOMPLETE: lines 1-").And.Not.Contain("file lines"));
    }

    [Test]
    public async Task On_ADictionaryOfStrings_HasNoSequence_AndKeepsTheFitPath()
    {
        var files = Enumerable.Range(1, 30).ToDictionary(i => $"File{i}.cs", i => new string((char)('a' + (i % 26)), 1_000));
        var result = new SentinelCallToolResult<object> { IsError = false, SuccessData = new { contents = files } };
        Assert.That(FullText(result).Length, Is.GreaterThan(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)), "fixture sanity");

        var (_, pointer, _) = await MarshalPagedAsync(result);

        Assert.That(pointer["omitted"]!.AsArray(), Is.Not.Empty);
        Assert.That(pointer.ContainsKey("returned"), Is.False);
        Assert.That(pointer.ContainsKey("nextOffset"), Is.False);
        Assert.That(pointer["message"]!.GetValue<string>(), Does.Contain("path: "));
    }

    [Test]
    public async Task On_OverBudgetFit_SetsSizeCharsToTheFullTextLength_AndSizeBytesIsNoSmaller()
    {
        var files = Enumerable.Range(1, 30).ToDictionary(i => $"File{i}.cs", i => new string((char)('a' + (i % 26)), 1_000));
        var result = new SentinelCallToolResult<object> { IsError = false, SuccessData = new { contents = files } };
        string fullText = FullText(result);
        Assert.That(fullText.Length, Is.GreaterThan(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)), "fixture sanity");

        var (_, pointer, _) = await MarshalPagedAsync(result);

        Assert.That(pointer["omitted"]!.AsArray(), Is.Not.Empty, "Fit path: the cut is listed in omitted");
        Assert.That(pointer.ContainsKey("returned"), Is.False, "Fit path: no sequence");
        long sizeChars = pointer["sizeChars"]!.GetValue<long>();
        long sizeBytes = pointer["sizeBytes"]!.GetValue<long>();
        Assert.That(sizeChars, Is.EqualTo(fullText.Length), "sizeChars counts the full wire text, not the fitted inline text");
        Assert.That(sizeChars, Is.LessThanOrEqualTo(sizeBytes), "UTF-8 bytes are never fewer than UTF-16 chars");
    }

    [Test]
    public async Task On_ASequenceThatFitsWhole_ButAnOversizePartOutsideIt_FallsBackToFit()
    {
        var result = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new { items = new[] { "one", "two", "three" }, contents = new Dictionary<string, string> { ["big.cs"] = new string('z', 30_000) } },
        };

        var (_, pointer, _) = await MarshalPagedAsync(result);

        Assert.That(pointer["omitted"]!.AsArray(), Is.Not.Empty, "nothing is paged by sequence, so the old cut applies");
        Assert.That(pointer.ContainsKey("returned"), Is.False);
    }

    [Test]
    public async Task On_AnOversizeRecord_IsLoggedAsAContractViolation_AndStillPages()
    {
        var records = Hits("r", 30);
        records.Insert(0, new { id = "huge", file = "x.cs", preview = new string('p', (int)(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default) * 1.25) + 1_000) });
        var result = new SentinelCallToolResult<object> { IsError = false, SuccessData = new { items = records } };
        var logger = new CapturingLogger<ToolResultMarshaller>();

        object? marshalled = await MarshalAsync(On(_root, logger), result);

        var envelope = JsonNode.Parse((string)marshalled!)!.AsObject();
        Assert.That(envelope["largeResult"]!["returned"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(envelope["largeResult"]!["nextOffset"]!.GetValue<int>(), Is.EqualTo(1));
        var warning = logger.Entries.Single(e => e.Level == LogLevel.Warning);
        Assert.That(warning.Message, Does.Contain("Probe").And.Contain("successData.items[0]"));
    }

    // Decided 4 (G2): a sequence that is exactly one oversize unit is returned alone, whole - no cut, no omitted, no new resultId.
    [Test]
    public async Task On_OneOversizeRecord_FirstResponseIsReturnedAlone_WithoutOmittedOrAStore()
    {
        var result = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new { items = new[] { new { id = "huge", file = "x.cs", preview = new string('p', (int)(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default) * 1.25) + 1_000) } } },
        };
        var logger = new CapturingLogger<ToolResultMarshaller>();
        using var signal = OversizeUnitSignal.Open();

        object? marshalled = await MarshalAsync(On(_root, logger), result);

        Assert.That(marshalled, Is.EqualTo(FullText(result)), "the text is returned unchanged");
        Assert.That(marshalled as string, Does.Not.Contain("largeResult").And.Not.Contain("omitted"));
        Assert.That(signal.Raised, Is.True, "the offload filter is told to leave it alone");
        var warning = logger.Entries.Single(e => e.Level == LogLevel.Warning);
        Assert.That(warning.Message, Does.Contain("Probe").And.Contain("successData.items[0]"));
        Assert.That(Directory.Exists(Path.Combine(_root, ".roslynsentinel", "largeresults")), Is.False, "nothing was stored");
    }

    // Stage 1 item 3: a GetLargeResult page (AlreadyPaged hint) that one oversize unit leaves over budget is never re-paged.
    [Test]
    public async Task On_APageMarkedAlreadyPaged_IsReturnedUnchanged_EvenOverBudget_WithoutANewResultId()
    {
        var result = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new { path = "successData.items", offset = 3, returned = 1, total = 40, unit = "records", items = Hits("r", 200) },
            Paging = new PagingHints(AlreadyPaged: true),
        };
        Assert.That(FullText(result).Length, Is.GreaterThan(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)), "fixture sanity");
        using var signal = OversizeUnitSignal.Open();

        object? marshalled = await MarshalAsync(On(_root), result);

        Assert.That(marshalled, Is.EqualTo(FullText(result)));
        Assert.That(signal.Raised, Is.True);
        Assert.That(Directory.Exists(Path.Combine(_root, ".roslynsentinel", "largeresults")), Is.False, "no second resultId is minted");
    }

    // G12 end to end through the marshaller: an empty attributes list beside a large source no longer wins the sequence.
    [Test]
    public async Task On_MethodSourceLikeResult_WithAnEmptyAttributesList_PagesByLines_WithFileRangeFromTheEnvelope()
    {
        string source = string.Concat(Enumerable.Range(1, 1500).Select(i => $"    var value{i} = Compute({i});\r\n"));
        var result = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new
            {
                readScope = new { lineCount = 1500, returnedFromLine = 1540, returnedToLine = 3039, isComplete = true },
                signature = "void Big()",
                source,
                attributes = new List<string>(),
            },
        };

        var (envelope, pointer, _) = await MarshalPagedAsync(result);

        int lines = pointer["returned"]!.GetValue<int>();
        Assert.That(lines, Is.InRange(1, 1499));
        Assert.That(pointer["nextOffset"]!.GetValue<int>(), Is.EqualTo(lines));
        Assert.That(pointer["totalRecords"]!.GetValue<int>(), Is.EqualTo(1500));
        Assert.That(pointer.ContainsKey("omitted"), Is.False);
        Assert.That(pointer["message"]!.GetValue<string>(), Does.Contain($"(file lines 1540-{1539 + lines})"));
        Assert.That(source, Does.StartWith(envelope["successData"]!["source"]!.GetValue<string>()));
        JsonNode read = envelope["successData"]!["readScope"]!;
        Assert.That(read["isComplete"]!.GetValue<bool>(), Is.False);
        Assert.That(read["returnedFromLine"]!.GetValue<int>(), Is.EqualTo(1540));
        Assert.That(read["returnedToLine"]!.GetValue<int>(), Is.EqualTo(1539 + lines));
        Assert.That(read["lineCount"]!.GetValue<int>(), Is.EqualTo(1500), "the member's total is not a page fact");
    }

    // A ResultPager.Fit cut (here: the parts outside the sequence are over budget alone) must not leave the result calling itself complete.
    [Test]
    public async Task On_FitCutReadLikeResult_IsMarkedIncomplete_AndTheRangeMatchesTheKeptLines()
    {
        static string Lines(int count) => string.Concat(Enumerable.Range(1, count).Select(i => $"    var value{i} = Compute({i});\r\n"));
        var result = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new
            {
                readScope = new
                {
                    returnedFromLine = 1540,
                    returnedToLine = 3039,
                    isComplete = true
                },
                startLine = 1540,
                endLine = 3039,
                source = Lines(1500),
                extra = new
                {
                    first = Lines(400),
                    second = Lines(400)
                },
            },
        };

        var marshalled = JsonNode.Parse((string)(await MarshalAsync(On(_root), result))!)!.AsObject();

        JsonNode cut = marshalled["largeResult"]!["omitted"]!.AsArray().Single(p => p!["path"]!.GetValue<string>() == "successData.source")!;
        int kept = cut["returned"]!.GetValue<int>();
        Assert.That(kept, Is.InRange(1, 1499), "fixture sanity: the source was cut");
        JsonNode data = marshalled["successData"]!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(data["readScope"]!["isComplete"]!.GetValue<bool>(), Is.False);
            Assert.That(data["readScope"]!["returnedFromLine"]!.GetValue<int>(), Is.EqualTo(1540));
            Assert.That(data["readScope"]!["returnedToLine"]!.GetValue<int>(), Is.EqualTo(1539 + kept));
            Assert.That(data["startLine"]!.GetValue<int>(), Is.EqualTo(1540));
            Assert.That(data["endLine"]!.GetValue<int>(), Is.EqualTo(1539 + kept));
        }
    }

    [Test]
    public async Task On_FitCutMemberView_IsMarkedIncomplete_AndKeepsTheMemberExtent()
    {
        string source = string.Concat(Enumerable.Range(1, 1500).Select(i => $"    var value{i} = Compute({i});\r\n"));
        var result = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new { member = new { source, memberStartLine = 10, memberEndLine = 1509, returnedStartLine = 10, returnedEndLine = 1509, isComplete = true } },
        };

        var marshalled = JsonNode.Parse((string)(await MarshalAsync(On(_root), result))!)!.AsObject();

        Assert.That(marshalled["largeResult"]!["omitted"]!.AsArray(), Is.Not.Empty, "fixture sanity: Fit cut the nested source");
        JsonNode member = marshalled["successData"]!["member"]!;
        int kept = marshalled["largeResult"]!["omitted"]![0]!["returned"]!.GetValue<int>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(member["isComplete"]!.GetValue<bool>(), Is.False);
            Assert.That(member["memberStartLine"]!.GetValue<int>(), Is.EqualTo(10));
            Assert.That(member["memberEndLine"]!.GetValue<int>(), Is.EqualTo(1509));
            Assert.That(member["returnedStartLine"]!.GetValue<int>(), Is.EqualTo(10));
            Assert.That(member["returnedEndLine"]!.GetValue<int>(), Is.EqualTo(9 + kept));
        }
    }

    // ---- the second reader ----

    [Test]
    public async Task ResolveOffloadedResult_OnAnEnvelopePointer_ReturnsTheFullStoredEnvelope()
    {
        var big = BigSearch(400);
        object? marshalled = await MarshalAsync(On(_root), big);
        string toolText = (string)marshalled!;
        var pointerBlock = JsonNode.Parse(toolText)!["largeResult"]!.AsObject();
        Assert.That(pointerBlock["resultId"], Is.Not.Null, "the pointer names the stored result");
        Assert.That(pointerBlock.ContainsKey("filePath"), Is.False, "stored results are addressed by resultId only");

        string? resolved = SubAgentEvalResult.ResolveOffloadedResult(toolText, _root);

        Assert.That(resolved, Is.Not.Null.And.Not.EqualTo(toolText), "the pointer was followed");
        var full = JsonNode.Parse(resolved!)!.AsObject();
        Assert.That(full["successData"]!["regexResults"]!.AsArray(), Has.Count.EqualTo(400));
        Assert.That(JsonNode.DeepEquals(full, JsonNode.Parse(FullText(big))), Is.True, "Data is the envelope object, unwrapped");
    }

    [Test]
    public async Task ResolveOffloadedResult_OnAnEnvelopeFileHoldingAnErrorEnvelope_ReturnsItWhole()
    {
        string errorEnvelope = FullText(new SentinelCallToolResult<object>
        {
            IsError = true,
            ErrorData = new ResultError(FailureCode.NotFound, "snippet not found", "detail", ["one", "two"]),
        });
        var stored = await LargeResultHelper.StoreEnvelopeAsync(errorEnvelope, _root, CancellationToken.None);
        Assert.That(stored.offloaded, Is.True);

        // Both pointer shapes the reader follows: the typed largeResult.resultId and the backstop's offloaded + resultId.
        string typedPointer = new JsonObject { ["largeResult"] = new JsonObject { ["resultId"] = stored.resultId } }.ToJsonString();
        string backstopPointer = new JsonObject { ["offloaded"] = true, ["resultId"] = stored.resultId }.ToJsonString();

        foreach (string pointer in new[] { typedPointer, backstopPointer })
        {
            string? resolved = SubAgentEvalResult.ResolveOffloadedResult(pointer, _root);

            Assert.That(JsonNode.DeepEquals(JsonNode.Parse(resolved!), JsonNode.Parse(errorEnvelope)), Is.True, pointer);
        }
    }

    [Test]
    public async Task EnvelopeFiles_ShareTheRetentionAndNamingOfOtherResultTypes()
    {
        var stored = await LargeResultHelper.StoreEnvelopeAsync("{\"isError\":false,\"successData\":[1]}", _root, CancellationToken.None);

        string name = Path.GetFileName(stored.filePath.ToString());
        Assert.That(name, Does.Match(@"^largeresult_\d{8}T\d{6}Z_" + stored.resultId + @"\.json$"));
        Assert.That(Path.GetDirectoryName(stored.filePath.ToString()), Does.EndWith(Path.Combine(".roslynsentinel", "largeresults")));

        Assert.That(LargeResultHelper.SweepExpired(_root, TimeSpan.FromDays(LargeResultHelper.RetentionDays)), Is.EqualTo(0), "fresh file kept");
        Assert.That(LargeResultHelper.SweepExpired(_root, TimeSpan.FromDays(-1)), Is.EqualTo(1), "an expired Envelope file is swept like any other");
    }

    [Test]
    public async Task StoreEnvelopeAsync_WithNoSolutionRoot_FailsClosed()
    {
        var stored = await LargeResultHelper.StoreEnvelopeAsync("{\"a\":1}", null, CancellationToken.None);

        Assert.That(stored.offloaded, Is.False);
        Assert.That(stored.resultId, Is.Null);
    }

    // ---- the hooked-tool registry (read by the offload filter's miss detector) ----

    [Test]
    public void IsHooked_IsTrueOnlyForToolsBuiltByTheReplicaFactory()
    {
        MethodInfo method = typeof(SentinelToolFactoryParityTests.ParityStaticProbe).GetMethod(nameof(SentinelToolFactoryParityTests.ParityStaticProbe.Echo))!;
        Assert.That(SentinelToolFactory.IsHooked("HookedRegistryProbe"), Is.False);

        _ = SentinelToolFactory.Create(method, method.DeclaringType!, new McpServerToolCreateOptions { Name = "HookedRegistryProbe" });

        Assert.That(SentinelToolFactory.IsHooked("HookedRegistryProbe"), Is.True);
        Assert.That(SentinelToolFactory.IsHooked("NeverBuiltAnywhere"), Is.False);
        Assert.That(SentinelToolFactory.IsHooked(null), Is.False);
    }

    // ---- inline budget classes (plan_inline_budget_classes.md Step 11b) ----

    [InlineBudget(InlineBudgetClass.Whole)]
    private static void WholeMethodTarget()
    {
    }

    private static readonly MethodInfo WholeMethod = typeof(ToolResultMarshallerOnModeTests).GetMethod(nameof(WholeMethodTarget), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static async Task<object?> MarshalWithAsync(ToolResultMarshaller marshaller, MethodInfo method, object? result) =>
        await marshaller.MarshalAsync("Probe", method, result, typeof(object), Wire, TestContext.CurrentContext.CancellationToken);

    // A success result whose wire text is exactly targetChars long: the padding is sized from the same result with an empty payload.
    private static SentinelCallToolResult<object> SuccessOfWireLength(int targetChars)
    {
        SentinelCallToolResult<object> Make(string pad) => new() { IsError = false, SuccessData = new { payload = pad } };
        return Make(new string('x', targetChars - FullText(Make(string.Empty)).Length));
    }

    // An error-only result (IsError, no SuccessData) whose wire text is exactly targetChars long.
    private static SentinelCallToolResult<object> ErrorOfWireLength(int targetChars)
    {
        SentinelCallToolResult<object> Make(string pad) => new() { IsError = true, ErrorData = new ResultError(FailureCode.Exception, pad) };
        return Make(new string('x', targetChars - FullText(Make(string.Empty)).Length));
    }

    // Smallest list length (from 1) whose wire text is at least minChars long, for a result whose list grows by one fixed-size record.
    private static SentinelCallToolResult<object> AtLeastWireLength(int minChars, Func<int, SentinelCallToolResult<object>> makeWithCount)
    {
        int one = FullText(makeWithCount(1)).Length;
        int perRecord = FullText(makeWithCount(2)).Length - one;
        return makeWithCount(1 + Math.Max(0, (minChars - one + perRecord - 1) / perRecord));
    }

    // A success result with a cuttable list directly under successData.
    private static SentinelCallToolResult<object> SequenceOfAtLeast(int minChars) =>
        AtLeastWireLength(minChars, count => new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new { regexResults = Enumerable.Range(1, count).Select(_ => (object)new { filePath = "RoslynSentinel.Common/Detail.cs", preview = new string('p', 200) }).ToList() },
        });

    // An error-only result with a cuttable list in ErrorData.StructuredDetail and a short message.
    private static SentinelCallToolResult<object> ErrorWithDetailAtLeast(int minChars) =>
        AtLeastWireLength(minChars, count => new SentinelCallToolResult<object>
        {
            IsError = true,
            ErrorData = new ResultError(
                FailureCode.Exception,
                "short error",
                StructuredDetail: Enumerable.Range(1, count).Select(_ => (object)new { path = "RoslynSentinel.Common/Detail.cs", note = new string('n', 200) }).ToList()),
        });

    [Test]
    public async Task InlineWithinTolerance()
    {
        int threshold = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);
        var result = SuccessOfWireLength(threshold - 1);
        Assert.That(FullText(result).Length, Is.EqualTo(threshold - 1), "fixture sanity");
        Assert.That(threshold - 1, Is.GreaterThan(LargeResultHelper.BudgetChars(InlineBudgetClass.Default)), "fixture sanity: over the budget, under the tolerance");

        object? marshalled = await MarshalWithAsync(On(_root), AnyMethod, result);

        Assert.That(marshalled, Is.TypeOf<string>());
        Assert.That(JsonNode.Parse((string)marshalled!)!.AsObject().ContainsKey("largeResult"), Is.False);
    }

    [Test]
    public async Task PagedAboveTolerance()
    {
        int threshold = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);
        var result = SequenceOfAtLeast(threshold + 1);
        Assert.That(FullText(result).Length, Is.GreaterThan(threshold), "fixture sanity");

        object? marshalled = await MarshalWithAsync(On(_root), AnyMethod, result);

        Assert.That(marshalled, Is.TypeOf<string>());
        string text = (string)marshalled!;
        Assert.That(JsonNode.Parse(text)!.AsObject().ContainsKey("largeResult"), Is.True);
        Assert.That(text.Length, Is.LessThanOrEqualTo(threshold));
    }

    [Test]
    public async Task WholeMethodInline()
    {
        int lower = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);
        int upper = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Whole);
        var result = SuccessOfWireLength((lower + upper) / 2);
        Assert.That(FullText(result).Length, Is.GreaterThan(lower).And.LessThan(upper), "fixture sanity: between the Default and Whole thresholds");

        object? marshalled = await MarshalWithAsync(On(_root), WholeMethod, result);

        Assert.That(marshalled, Is.TypeOf<string>());
        Assert.That(JsonNode.Parse((string)marshalled!)!.AsObject().ContainsKey("largeResult"), Is.False);
    }

    [Test]
    public async Task ErrorOnlyFailureInline()
    {
        int lower = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);
        int upper = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Whole);
        var result = ErrorOfWireLength((lower + upper) / 2);
        Assert.That(FullText(result).Length, Is.GreaterThan(lower).And.LessThan(upper), "fixture sanity: between the Default and Whole thresholds");

        object? marshalled = await MarshalWithAsync(On(_root), AnyMethod, result);

        Assert.That(marshalled, Is.TypeOf<string>());
        Assert.That(JsonNode.Parse((string)marshalled!)!.AsObject().ContainsKey("largeResult"), Is.False);
    }

    [Test]
    public async Task ErrorOnlyAboveWholeIsCutButKeepsMessage()
    {
        int whole = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Whole);
        var result = ErrorWithDetailAtLeast(whole + 1);
        Assert.That(FullText(result).Length, Is.GreaterThan(whole), "fixture sanity");

        object? marshalled = await MarshalWithAsync(On(_root), AnyMethod, result);

        var envelope = JsonNode.Parse((string)marshalled!)!.AsObject();
        Assert.That(envelope.ContainsKey("largeResult"), Is.True);
        Assert.That(envelope[WireKeys.ErrorData]?["message"], Is.Not.Null, "the message survives the cut");
    }

    [Test]
    public async Task HonoursConfiguredDefault()
    {
        int stockThreshold = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);
        InlineBudgetOptions.Configure([$"{InlineBudgetOptions.BudgetCharsSetting.Flag}={2 * InlineBudgetOptions.StockBudgetChars}"]);
        int configuredThreshold = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);
        Assert.That(configuredThreshold, Is.GreaterThan(stockThreshold), "fixture sanity: the configured default raised the threshold");
        var result = SuccessOfWireLength((stockThreshold + configuredThreshold) / 2);

        object? marshalled = await MarshalWithAsync(On(_root), AnyMethod, result);

        Assert.That(marshalled, Is.TypeOf<string>());
        Assert.That(JsonNode.Parse((string)marshalled!)!.AsObject().ContainsKey("largeResult"), Is.False);
    }

    [Test]
    public async Task MarshalSetsSignalThreshold()
    {
        int defaultThreshold = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);
        int wholeThreshold = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Whole);
        var marshaller = On(_root);
        int? defaultSet;
        int? wholeSet;
        int? errorSet;
        using (var signal = InlineBudgetSignal.Open())
        {
            await MarshalWithAsync(marshaller, AnyMethod, SuccessOfWireLength(defaultThreshold - 1));
            defaultSet = signal.ThresholdChars;
        }

        using (var signal = InlineBudgetSignal.Open())
        {
            await MarshalWithAsync(marshaller, WholeMethod, SuccessOfWireLength(defaultThreshold - 1));
            wholeSet = signal.ThresholdChars;
        }

        using (var signal = InlineBudgetSignal.Open())
        {
            await MarshalWithAsync(marshaller, AnyMethod, ErrorOfWireLength(defaultThreshold - 1));
            errorSet = signal.ThresholdChars;
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(defaultSet, Is.EqualTo(defaultThreshold), "a Default result");
            Assert.That(wholeSet, Is.EqualTo(wholeThreshold), "an attributed Whole method");
            Assert.That(errorSet, Is.EqualTo(wholeThreshold), "an error-only result takes the Whole class");
        }
    }
}

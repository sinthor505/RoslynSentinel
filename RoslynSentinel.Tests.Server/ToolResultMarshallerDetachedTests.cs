using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.Paging;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Tools.Core.Hints;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// proposal_side_stores_never_inline.md slice 2: payloads declared with <c>SentinelCallToolResult.Detach</c> or
/// <c>ToolCallContext.Detach</c> are grafted at <c>successData.&lt;name&gt;</c>, stored as one Envelope and moved out of the text by
/// <see cref="ToolResultMarshaller"/> in mode <c>on</c>, before the budget check; the other modes drop them.
/// </summary>
[TestFixture]
[Category("SentinelToolFactory")]
public class ToolResultMarshallerDetachedTests
{
    private const string Name = "fullResults";
    private const string Marker = "STACKTRACE-MARKER";

    private static readonly JsonSerializerOptions Wire = McpJsonUtilities.DefaultOptions;
    private static readonly MethodInfo AnyMethod = typeof(ToolResultMarshallerDetachedTests).GetMethod(nameof(AnyMethodTarget), BindingFlags.NonPublic | BindingFlags.Static)!;

    private string _root = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "rs-detach-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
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

    [InlineBudget(InlineBudgetClass.Whole)]
    private static void WholeMethodTarget()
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

    private static ToolResultMarshaller Marshaller(string? solutionRoot, ResultMarshallerMode mode = ResultMarshallerMode.On, ILogger<ToolResultMarshaller>? logger = null) =>
        new(logger ?? NullLogger<ToolResultMarshaller>.Instance, () => solutionRoot, () => mode);

    private static async Task<string> MarshalAsync(ToolResultMarshaller marshaller, object result) =>
        (string)(await marshaller.MarshalAsync("Probe", AnyMethod, result, typeof(object), Wire, TestContext.CurrentContext.CancellationToken))!;

    private static async Task<string> MarshalAsync(ToolResultMarshaller marshaller, MethodInfo method, object result) =>
        (string)(await marshaller.MarshalAsync("Probe", method, result, typeof(object), Wire, TestContext.CurrentContext.CancellationToken))!;

    // A result whose serialized size is exactly padChars more than PaddedSummary(0): the padding is the only variable part.
    private static SentinelCallToolResult<object> PaddedSummary(int padChars) =>
        new()
        {
            IsError = false,
            SuccessData = new
            {
                passed = 120,
                padding = new string('x', padChars),
                otherData = PinnedItems(),
            },
        };

    private static List<OtherDataItem> PinnedItems() => [new("PinnedStatus", "pinned status message", FindingSeverity.Info)];

    private static string FullText(object result) =>
        JsonSerializer.Serialize(result, Wire.GetTypeInfo(typeof(object)));

    // A small RunTest-like result: a few inline fields and one projected row.
    private static SentinelCallToolResult<object> Summary() =>
        new()
        {
            IsError = false,
            SuccessData = new { passed = 120, failed = 7, results = new List<string> { "projected row" }, otherData = PinnedItems() },
        };

    private static List<object> Rows(int count) =>
        Enumerable.Range(1, count)
            .Select(i => (object)new { id = i, name = $"Tests.Case{i}", stackTrace = $"{Marker}-{i} at Some.Namespace.Type.Method()" })
            .ToList();

    private static SentinelCallToolResult<object> BigSearch(int count) =>
        new()
        {
            IsError = false,
            SuccessData = new
            {
                literalResults = new List<string>(),
                regexResults = Enumerable.Range(1, count)
                    .Select(i => new { filePath = $"RoslynSentinel.Common/File{i}.cs", line = i, preview = $"var value{i} = Compute({i});" })
                    .ToList(),
                otherData = PinnedItems(),
            },
        };

    private IEnumerable<string> StoredFiles() =>
        Directory.Exists(Path.Combine(_root, ".roslynsentinel", "largeresults"))
            ? Directory.EnumerateFiles(Path.Combine(_root, ".roslynsentinel", "largeresults"), "largeresult_*.json")
            : [];

    private JsonObject StoredWrapper(string resultId) =>
        JsonNode.Parse(File.ReadAllText(StoredFiles().Single(f => f.EndsWith($"_{resultId}.json", StringComparison.Ordinal))))!.AsObject();

    // ---- under budget ----

    [Test]
    public async Task Detach_UnderBudget_LeavesAPointerAndNoPayload_AndStoresTheFullTreeForPathPaging()
    {
        var result = Summary();
        result.Detach(Name, Rows(7));

        string text = await MarshalAsync(Marshaller(_root), result);

        Assert.That(text, Does.Not.Contain(Marker), "the payload is not in the wire text");
        var envelope = JsonNode.Parse(text)!.AsObject();
        Assert.That(envelope.First().Key, Is.EqualTo("largeResult"));
        Assert.That(envelope["successData"]!.AsObject().ContainsKey(Name), Is.False, "no empty shell is left behind");
        Assert.That(envelope["successData"]!["passed"]!.GetValue<int>(), Is.EqualTo(120));
        Assert.That(envelope["successData"]!["results"]!.AsArray(), Has.Count.EqualTo(1), "the inline projection is untouched");
        Assert.That(envelope["successData"]!["otherData"]![0]!["source"]!.GetValue<string>(), Is.EqualTo("PinnedStatus"));

        var pointer = envelope["largeResult"]!.AsObject();
        Assert.That(pointer["resultType"]!.GetValue<string>(), Is.EqualTo("Envelope"));
        Assert.That(pointer["writtenToFile"]!.GetValue<bool>(), Is.True);
        string resultId = pointer["resultId"]!.GetValue<string>();
        string message = pointer["message"]!.GetValue<string>();
        Assert.That(message, Does.Contain(LargeResultHints.FetchCall(resultId, path: "successData." + Name)));
        Assert.That(message, Does.Not.Contain("cut to fit").And.Not.Contain("INCOMPLETE"));
        var omitted = pointer["omitted"]!.AsArray();
        Assert.That(omitted, Has.Count.EqualTo(1));
        Assert.That(omitted[0]!["path"]!.GetValue<string>(), Is.EqualTo("successData." + Name));
        Assert.That(omitted[0]!["total"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(omitted[0]!["returned"]!.GetValue<int>(), Is.EqualTo(0));
        Assert.That(omitted[0]!["unit"]!.GetValue<string>(), Is.EqualTo(ResultPager.UnitItems), "the unit ResultPager.MoveOut writes for every array");

        // What GetLargeResult(path: successData.fullResults) pages: the stored Envelope's Data holds the rows in full.
        JsonObject wrapper = StoredWrapper(resultId);
        Assert.That(wrapper["Type"]!.GetValue<string>(), Is.EqualTo("Envelope"));
        Assert.That(wrapper["Omitted"]!.AsArray(), Has.Count.EqualTo(1));
        Assert.That(wrapper.ContainsKey("Sequence"), Is.False, "a path-addressed file, not a sequence file");
        var rows = ResultPager.SelectNode(wrapper["Data"]!, "successData." + Name) as JsonArray;
        Assert.That(rows, Is.Not.Null);
        Assert.That(rows!, Has.Count.EqualTo(7));
        Assert.That(rows[6]!["stackTrace"]!.GetValue<string>(), Does.StartWith($"{Marker}-7"));
        Assert.That(wrapper["Data"]!["successData"]!["passed"]!.GetValue<int>(), Is.EqualTo(120), "the rest of the envelope is stored too");
    }

    // proposal_side_stores_never_inline.md slice 3: RunTest returns its projected TestRunResult inline and detaches the
    // unprojected rows as "fullResults". The inline text keeps the capped digest; the stored Envelope holds the full rows.
    [Test]
    public async Task Detach_RunTestShapedResult_StoresTheUnprojectedRowsAndKeepsTheirStackTracesOutOfTheText()
    {
        string fullStack = string.Join("\n", Enumerable.Range(1, 8).Select(i => $"   at {Marker}-{i} Some.Type.Method{i}()"));
        string fullMessage = "distinct solitary failure " + new string('x', 600);
        var unprojected = new RoslynSentinel.Engines.BuildTest.TestRunResult(
            Outcome: RoslynSentinel.Engines.BuildTest.TestRunOutcome.TestsFailed,
            ExitCode: 1,
            TotalCount: 1,
            PassedCount: 0,
            FailedCount: 1,
            SkippedCount: 0,
            FailureSummary: [],
            Results: [new RoslynSentinel.Engines.BuildTest.TestCaseResult("Tests.Failing.AlwaysFails", TestOutcome.Failed, TimeSpan.FromMilliseconds(5), fullMessage, fullStack, "captured output")],
            StdoutTail: null,
            StderrTail: null,
            Duration: TimeSpan.FromSeconds(1));
        var projected = RoslynSentinel.Engines.BuildTest.TestRunResultProjector.Project(unprojected, TestResultsFilter.failed, includeOutput: false);
        var result = new SentinelCallToolResult<object> { IsError = true, SuccessData = projected };
        result.Detach(Name, unprojected.Results.ToList());

        string text = await MarshalAsync(Marshaller(_root), result);

        Assert.That(text, Does.Contain("Tests.Failing.AlwaysFails"), "the inline digest still names the failed test");
        Assert.That(text, Does.Not.Contain($"{Marker}-5"), "the unprojected stack trace lines are not in the wire text");
        Assert.That(text, Does.Not.Contain("captured output"));
        var envelope = JsonNode.Parse(text)!.AsObject();
        var pointer = envelope["largeResult"]!.AsObject();
        string resultId = pointer["resultId"]!.GetValue<string>();
        Assert.That(resultId, Is.Not.Empty);
        Assert.That(pointer["message"]!.GetValue<string>(), Does.StartWith($"Stored, not inline: {Name} (1 records)."));
        Assert.That(envelope["successData"]!.AsObject().ContainsKey(Name), Is.False);

        var rows = ResultPager.SelectNode(StoredWrapper(resultId)["Data"]!, "successData." + Name) as JsonArray;
        Assert.That(rows!, Has.Count.EqualTo(1));
        Assert.That(rows[0]!["errorStackTrace"]!.GetValue<string>(), Is.EqualTo(fullStack));
        Assert.That(rows[0]!["errorMessage"]!.GetValue<string>(), Is.EqualTo(fullMessage));
        Assert.That(rows[0]!["output"]!.GetValue<string>(), Is.EqualTo("captured output"));
    }

    [Test]
    public async Task Detach_OnTheCallContext_IsHandledLikeADetachOnTheResult()
    {
        var context = new ToolCallContext(null, null, "Probe", "test reason", 0);
        string text;
        try
        {
            OperationContext.Set(context);
            ToolCallContext.Current!.Detach(Name, Rows(4));

            text = await MarshalAsync(Marshaller(_root), Summary());
        }
        finally
        {
            OperationContext.Set(null);
        }

        Assert.That(text, Does.Not.Contain(Marker));
        var pointer = JsonNode.Parse(text)!["largeResult"]!.AsObject();
        Assert.That(pointer["message"]!.GetValue<string>(), Does.StartWith($"Stored, not inline: {Name} (4 records)."));
        var rows = ResultPager.SelectNode(StoredWrapper(pointer["resultId"]!.GetValue<string>())["Data"]!, "successData." + Name) as JsonArray;
        Assert.That(rows!, Has.Count.EqualTo(4));
    }

    // proposal_side_stores_never_inline.md slice 4: a real apply detaches {path, text} rows as "changedFiles" on the call context
    // (ValidateAndApplyHelper.RecordChangedFiles); the AppliedChangeSummary stays compact and the stored Envelope holds the text.
    [Test]
    public async Task Detach_ChangedFilesFromARealApply_StoresPathAndTextRowsAndKeepsTheFileTextOutOfTheText()
    {
        const string FileText = "namespace Demo; public class Edited { public virtual int Target() => 1; }";
        var path = new FilePathWrapper("Demo/Edited.cs", validated: true);
        var summary = new AppliedChangeSummary(
            ChangeId: "abc12345",
            AffectedFiles: [path],
            Description: "test",
            DryRun: false,
            ChangedContent: null,
            Validated: true);
        var result = new SentinelCallToolResult<object> { IsError = false, SuccessData = summary };
        string text;
        IReadOnlyList<IEngineHint> facts;
        try
        {
            OperationContext.Set(new ToolCallContext(null, null, "Probe", "test reason", 0));
            ValidateAndApplyHelper.RecordChangedFiles(new Dictionary<FilePathWrapper, string> { { path, FileText } });
            facts = summary.Facts;

            text = await MarshalAsync(Marshaller(_root), result);
        }
        finally
        {
            OperationContext.Set(null);
        }

        Assert.That(text, Does.Not.Contain(FileText), "the file text is not in the wire text");
        var envelope = JsonNode.Parse(text)!.AsObject();
        Assert.That(envelope.First().Key, Is.EqualTo("largeResult"));
        Assert.That(envelope["successData"]!.AsObject().ContainsKey("changedFiles"), Is.False, "no empty shell is left behind");
        Assert.That(envelope["successData"]!["changeId"]!.GetValue<string>(), Is.EqualTo("abc12345"), "the compact summary stays inline");
        var pointer = envelope["largeResult"]!.AsObject();
        string resultId = pointer["resultId"]!.GetValue<string>();
        Assert.That(resultId, Is.Not.Empty);
        Assert.That(pointer["message"]!.GetValue<string>(), Does.Contain(LargeResultHints.FetchCall(resultId, path: "successData.changedFiles")));
        Assert.That(facts, Is.EqualTo(new IEngineHint[] { new UndoChangeHint("abc12345"), new RoslynSentinel.Engines.Core.NotFound.ReadTargetHint(path.ToString()) }), "the summary offers the undo and the read of the written file");

        var rows = ResultPager.SelectNode(StoredWrapper(resultId)["Data"]!, "successData.changedFiles") as JsonArray;
        Assert.That(rows!, Has.Count.EqualTo(1));
        Assert.That(rows[0]!["path"]!.GetValue<string>(), Is.EqualTo((string)path));
        Assert.That(rows[0]!["text"]!.GetValue<string>(), Is.EqualTo(FileText));
    }

    // D4: delivery reads the recorded rows from the base context, so rows recorded on a plain OperationContext are stored too.
    [Test]
    public async Task ChangedFilesRecordedOnAPlainOperationContext_AreStoredAsTheChangedFilesPayload()
    {
        const string FileText = "namespace Demo; public class Plain { }";
        var result = Summary();
        string text;
        try
        {
            OperationContext.Set(new OperationContext(null, null, "Probe", "test reason", 0));
            OperationContext.Current!.RecordChangedFiles([new ChangedFile("Demo/Plain.cs", FileText)]);

            text = await MarshalAsync(Marshaller(_root), result);
        }
        finally
        {
            OperationContext.Set(null);
        }

        Assert.That(text, Does.Not.Contain(FileText), "the file text is not in the wire text");
        var pointer = JsonNode.Parse(text)!["largeResult"]!.AsObject();
        string resultId = pointer["resultId"]!.GetValue<string>();
        var rows = ResultPager.SelectNode(StoredWrapper(resultId)["Data"]!, "successData.changedFiles") as JsonArray;
        Assert.That(rows!, Has.Count.EqualTo(1));
        Assert.That(rows[0]!["path"]!.GetValue<string>(), Is.EqualTo("Demo/Plain.cs"));
        Assert.That(rows[0]!["text"]!.GetValue<string>(), Is.EqualTo(FileText));
    }

    [Test]
    public async Task Detach_AStringPayload_IsStoredAsLines()
    {
        var result = Summary();
        result.Detach("log", "line one\nline two\nline three\n");

        string text = await MarshalAsync(Marshaller(_root), result);

        var pointer = JsonNode.Parse(text)!["largeResult"]!.AsObject();
        Assert.That(pointer["omitted"]![0]!["unit"]!.GetValue<string>(), Is.EqualTo(ResultPager.UnitLines));
        Assert.That(pointer["message"]!.GetValue<string>(), Does.StartWith("Stored, not inline: log (3 lines)."));
        var stored = ResultPager.SelectNode(StoredWrapper(pointer["resultId"]!.GetValue<string>())["Data"]!, "successData.log");
        Assert.That(stored!.GetValue<string>(), Is.EqualTo("line one\nline two\nline three\n"));
    }

    [Test]
    public async Task Detach_AnEmptyPayload_StoresNothingAndLeavesTheTextAlone()
    {
        var result = Summary();
        result.Detach(Name, new List<object>());

        string text = await MarshalAsync(Marshaller(_root), result);

        Assert.That(text, Is.EqualTo(FullText(result)));
        Assert.That(StoredFiles(), Is.Empty);
    }

    [Test]
    public async Task Detach_OnAResultWithNoSuccessData_DropsThePayloadAndDoesNotThrow()
    {
        var failure = new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(FailureCode.NotFound, "nothing there") };
        failure.Detach(Name, Rows(3));
        var logger = new CapturingLogger<ToolResultMarshaller>();

        string text = await MarshalAsync(Marshaller(_root, logger: logger), failure);

        Assert.That(text, Is.EqualTo(FullText(failure)));
        Assert.That(StoredFiles(), Is.Empty);
        Assert.That(logger.Entries.Count(e => e.Level == LogLevel.Warning), Is.EqualTo(1));
    }

    // ---- over budget: the detached entry plus the normal cut ----

    [Test]
    public async Task Detach_WhenTheRemainderIsAlsoOverBudget_KeepsTheUsualPageAndAppendsTheDetachedPointer()
    {
        // Enough records that the remainder is over the Default offload threshold; measured, not guessed.
        int count = 1;
        while (FullText(BigSearch(count)).Length <= LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default))
        {
            count++;
        }

        var result = BigSearch(count);
        result.Detach(Name, Rows(7));

        string text = await MarshalAsync(Marshaller(_root), result);

        Assert.That(text.Length, Is.LessThanOrEqualTo(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)));
        Assert.That(text, Does.Not.Contain(Marker));
        var envelope = JsonNode.Parse(text)!.AsObject();
        Assert.That(envelope.First().Key, Is.EqualTo("largeResult"));
        var pointer = envelope["largeResult"]!.AsObject();
        string pagedId = pointer["resultId"]!.GetValue<string>();

        // The usual sequence page of the remainder: cursor fields and its own message.
        int returned = pointer["returned"]!.GetValue<int>();
        Assert.That(returned, Is.InRange(1, count - 1));
        Assert.That(pointer["nextOffset"]!.GetValue<int>(), Is.EqualTo(returned));
        string message = pointer["message"]!.GetValue<string>();
        Assert.That(message, Does.StartWith($"INCOMPLETE: {returned} of {count} records returned."));

        // Two files: the paged remainder (a sequence file, payload-free) and the detached payload (path-addressed).
        Assert.That(StoredFiles().Count(), Is.EqualTo(2));
        JsonObject pagedWrapper = StoredWrapper(pagedId);
        Assert.That(pagedWrapper.ContainsKey("Sequence"), Is.True);
        Assert.That(pagedWrapper["Data"]!["successData"]!.AsObject().ContainsKey(Name), Is.False);

        string detachedSentence = message[message.IndexOf("Stored, not inline:", StringComparison.Ordinal)..];
        Assert.That(detachedSentence, Does.StartWith($"Stored, not inline: {Name} (7 records)."));
        string detachedId = StoredFiles()
            .Select(f => Path.GetFileNameWithoutExtension(f).Split('_').Last())
            .Single(id => id != pagedId);
        Assert.That(detachedSentence, Is.EqualTo($"Stored, not inline: {Name} (7 records). {LargeResultHints.FetchCall(detachedId, path: "successData." + Name)}"));
        var rows = ResultPager.SelectNode(StoredWrapper(detachedId)["Data"]!, "successData." + Name) as JsonArray;
        Assert.That(rows!, Has.Count.EqualTo(7));
    }

    // ---- remainder bounds: the remainder is judged against the offload threshold, not the budget ----

    [Test]
    public async Task RemainderUsesThreshold()
    {
        int budget = LargeResultHelper.BudgetChars(InlineBudgetClass.Default);
        int threshold = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);
        // Midway between the budget and the threshold: over the budget, under the threshold.
        int padChars = (budget + threshold) / 2 - FullText(PaddedSummary(0)).Length;
        var result = PaddedSummary(padChars);
        result.Detach(Name, Rows(7));
        Assert.That(FullText(result).Length, Is.GreaterThan(budget).And.LessThanOrEqualTo(threshold), "the remainder sits between the budget and the threshold");

        string text = await MarshalAsync(Marshaller(_root), result);

        Assert.That(text, Does.Not.Contain(Marker));
        var envelope = JsonNode.Parse(text)!.AsObject();
        Assert.That(envelope["successData"]!["padding"]!.GetValue<string>(), Has.Length.EqualTo(padChars), "the remainder is returned inline, not cut");
        Assert.That(envelope["successData"]!.AsObject().ContainsKey(Name), Is.False);
        var pointer = envelope["largeResult"]!.AsObject();
        string message = pointer["message"]!.GetValue<string>();
        Assert.That(message, Does.StartWith($"Stored, not inline: {Name} (7 records)."));
        Assert.That(message, Does.Not.Contain("INCOMPLETE"));
        Assert.That(StoredFiles().Count(), Is.EqualTo(1), "only the detached payload is stored; the remainder is not");
    }

    [Test]
    public async Task AtThreshold_StaysInline()
    {
        int threshold = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);
        // The largest search result still within the threshold: the room left is less than one row, so less than the largeResult block.
        int count = 1;
        while (FullText(BigSearch(count + 1)).Length <= threshold)
        {
            count++;
        }

        var result = BigSearch(count);
        result.Detach(Name, Rows(7));

        string text = await MarshalAsync(Marshaller(_root), result);

        Assert.That(text.Length, Is.LessThanOrEqualTo(threshold), "over the threshold the offload filter would replace the response with a bare pointer");
        var envelope = JsonNode.Parse(text)!.AsObject();
        Assert.That(envelope["successData"]!["regexResults"]!.AsArray(), Is.Not.Empty);
        Assert.That(envelope["largeResult"]!["resultId"]!.GetValue<string>(), Is.Not.Empty);
    }

    [Test]
    public async Task WholeMethodWithDetachedPayload()
    {
        int threshold = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);
        int wholeThreshold = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Whole);
        // Midway between the Default and the Whole threshold: over the Default threshold, under the Whole one.
        int padChars = (threshold + wholeThreshold) / 2 - FullText(PaddedSummary(0)).Length;
        var result = PaddedSummary(padChars);
        result.Detach(Name, Rows(7));
        Assert.That(FullText(result).Length, Is.GreaterThan(threshold).And.LessThanOrEqualTo(wholeThreshold), "the remainder sits between the Default and the Whole threshold");
        MethodInfo wholeMethod = typeof(ToolResultMarshallerDetachedTests).GetMethod(nameof(WholeMethodTarget), BindingFlags.NonPublic | BindingFlags.Static)!;

        string text = await MarshalAsync(Marshaller(_root), wholeMethod, result);

        Assert.That(text, Does.Not.Contain(Marker));
        var envelope = JsonNode.Parse(text)!.AsObject();
        Assert.That(envelope["successData"]!["padding"]!.GetValue<string>(), Has.Length.EqualTo(padChars), "the Whole-class remainder is returned inline, not cut");
        Assert.That(envelope["successData"]!.AsObject().ContainsKey(Name), Is.False);
        var pointer = envelope["largeResult"]!.AsObject();
        string resultId = pointer["resultId"]!.GetValue<string>();
        Assert.That(resultId, Is.Not.Empty);
        Assert.That(pointer["message"]!.GetValue<string>(), Does.StartWith($"Stored, not inline: {Name} (7 records)."));
        Assert.That(StoredFiles().Count(), Is.EqualTo(1), "only the detached payload is stored; the remainder is not");
        var rows = ResultPager.SelectNode(StoredWrapper(resultId)["Data"]!, "successData." + Name) as JsonArray;
        Assert.That(rows!, Has.Count.EqualTo(7));
    }

    // ---- failures ----

    [Test]
    public async Task Detach_NoSolutionRoot_EmitsAnUnstoredPointerWithAWarning_AndNoPayload()
    {
        var result = Summary();
        result.Detach(Name, Rows(7));

        string text = await MarshalAsync(Marshaller(solutionRoot: null), result);

        Assert.That(text, Does.Not.Contain(Marker));
        var envelope = JsonNode.Parse(text)!.AsObject();
        Assert.That(envelope.First().Key, Is.EqualTo("largeResult"));
        var pointer = envelope["largeResult"]!.AsObject();
        Assert.That(pointer.ContainsKey("resultId"), Is.False);
        Assert.That(pointer["writtenToFile"]!.GetValue<bool>(), Is.False);
        Assert.That(pointer["omitted"]![0]!["path"]!.GetValue<string>(), Is.EqualTo("successData." + Name));
        Assert.That(pointer["message"]!.GetValue<string>(), Does.Contain("no solution is loaded").And.Contain("not retrievable"));
        Assert.That(envelope["successData"]!["passed"]!.GetValue<int>(), Is.EqualTo(120));
    }

    [Test]
    public async Task Detach_StoreThrows_StillReturnsTheResultWithoutThePayload_AndAWarning()
    {
        // A solution root that is a file: creating <root>/.roslynsentinel/largeresults fails with an IOException.
        string fileAsRoot = Path.Combine(_root, "not-a-directory");
        await File.WriteAllTextAsync(fileAsRoot, "x");
        var logger = new CapturingLogger<ToolResultMarshaller>();
        var result = Summary();
        result.Detach(Name, Rows(7));

        string text = await MarshalAsync(Marshaller(fileAsRoot, logger: logger), result);

        Assert.That(text, Does.Not.Contain(Marker));
        Assert.That(text, Does.Not.Contain(fileAsRoot), "no internal path in tool-visible output");
        var envelope = JsonNode.Parse(text)!.AsObject();
        Assert.That(envelope["largeResult"]!.AsObject().ContainsKey("resultId"), Is.False);
        Assert.That(envelope["largeResult"]!["message"]!.GetValue<string>(), Does.Contain("could not be written"));
        Assert.That(envelope["successData"]!["failed"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(logger.Entries.Count(e => e.Level == LogLevel.Error), Is.EqualTo(1));
    }

    // ---- other modes and absent context ----

    [TestCase(ResultMarshallerMode.Passthrough)]
    [TestCase(ResultMarshallerMode.Off)]
    public async Task Detach_InAModeOtherThanOn_DropsThePayloadAndStoresNothing(ResultMarshallerMode mode)
    {
        var result = Summary();
        result.Detach(Name, Rows(7));
        var context = new ToolCallContext(null, null, "Probe", "test reason", 0);
        string text;
        try
        {
            OperationContext.Set(context);
            context.Detach("other", Rows(2));

            text = await MarshalAsync(Marshaller(_root, mode), result);
        }
        finally
        {
            OperationContext.Set(null);
        }

        Assert.That(text, Is.EqualTo(FullText(result)), "byte-identical to what the SDK would send for the result alone");
        Assert.That(text, Does.Not.Contain(Marker));
        Assert.That(StoredFiles(), Is.Empty);
    }

    [Test]
    public async Task DetachCurrent_WithNoContext_IsANoOpThatDoesNotThrow()
    {
        OperationContext.Set(null);

        Assert.DoesNotThrow(() => ToolCallContext.DetachCurrent(Name, Rows(3)));
        Assert.DoesNotThrow(() => ToolCallContext.DetachCurrent("not.a.valid.name", new Dictionary<string, string>()), "a no-op validates nothing");

        var result = Summary();
        string text = await MarshalAsync(Marshaller(_root), result);
        Assert.That(text, Is.EqualTo(FullText(result)));
        Assert.That(StoredFiles(), Is.Empty);
    }

    // ---- refused payloads ----

    [Test]
    public void Detach_RefusesAPayloadThatIsNotAListOrString([Values("dictionary", "number", "object")] string kind)
    {
        object payload = kind switch
        {
            "dictionary" => new Dictionary<string, string> { ["a.cs"] = "text" },
            "number" => 42,
            _ => new { a = 1 },
        };
        var result = Summary();
        var context = new ToolCallContext(null, null, "Probe", "test reason", 0);

        Assert.That(() => result.Detach(Name, payload), Throws.InstanceOf<ArgumentException>());
        Assert.That(() => context.Detach(Name, payload), Throws.InstanceOf<ArgumentException>());
        Assert.That(result.Detached, Is.Empty);
        Assert.That(context.Detached, Is.Empty);
    }

    [Test]
    public void Detach_RefusesABadNameANullPayloadAndADuplicate()
    {
        var result = Summary();
        var context = new ToolCallContext(null, null, "Probe", "test reason", 0);
        var rows = Rows(1);

        foreach (string bad in new[] { "", " ", "a.b", "x[0]" })
        {
            Assert.That(() => result.Detach(bad, rows), Throws.InstanceOf<ArgumentException>(), $"name '{bad}'");
            Assert.That(() => context.Detach(bad, rows), Throws.InstanceOf<ArgumentException>(), $"name '{bad}'");
        }

        Assert.That(() => result.Detach(Name, null!), Throws.InstanceOf<ArgumentException>());

        result.Detach(Name, rows);
        context.Detach(Name, rows);
        Assert.That(() => result.Detach(Name, rows), Throws.InstanceOf<ArgumentException>());
        Assert.That(() => context.Detach(Name, rows), Throws.InstanceOf<ArgumentException>());
        Assert.That(result.Detached, Has.Count.EqualTo(1));
        Assert.That(context.Detached, Has.Count.EqualTo(1));
    }

    [Test]
    public void Detached_IsNeverSerialized()
    {
        var result = Summary();
        result.Detach(Name, Rows(3));

        string text = FullText(result);

        Assert.That(text, Does.Not.Contain(Marker).And.Not.Contain("detached").And.Not.Contain("Detached"));
    }
}

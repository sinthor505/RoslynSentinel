using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The server loop latch (proposal_loop_latch.md): <see cref="ToolLoopLatch"/> state, the <see cref="LoopLatchFilter"/> that
/// drives it, the <see cref="LoopLatchOptions"/> flag, and the loopLatch field of McpServerStatus. No live model and no
/// running server: the filter logic is exercised through its seam with scripted results. The harness side
/// (LoopLatchIgnored) is in Tests.ModelEval's LoopLatchRunnerTests.
/// </summary>
// LoopLatchOptions is process-wide static state, so the fixture must not overlap another fixture that flips it.
[TestFixture]
[NonParallelizable]
public class LoopLatchTests
{
    private const string NextStepSentence = "use RenameSymbol(symbolName: \"Foo\") instead of editing the text.";

    [SetUp]
    public void SetUp() => LoopLatchOptions.Configure(["--loop-latch"]);

    [TearDown]
    public void TearDown() => LoopLatchOptions.Configure([]);

    // ---- ToolLoopLatch state ----

    [Test]
    public void TwoSameWayFailures_LatchTheTool_AndOnlyTheSecondReportsTheTrip()
    {
        var latch = new ToolLoopLatch();

        var first = latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, "no match");
        Assert.That(first, Is.False);
        Assert.That(latch.TryRefuse("a", "ReplaceSnippet"), Is.Null, "one failure does not latch");

        var second = latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, "no match");
        Assert.That(second, Is.True);
        Assert.That(latch.TryRefuse("a", "ReplaceSnippet"), Does.StartWith("ReplaceSnippet is DISABLED until another tool succeeds"));
        Assert.That(latch.TryRefuse("a", "ReadFile"), Is.Null, "only the looping tool is restricted");
    }

    [Test]
    public void AlternatingArgumentErrorsOfTheSameCode_Count_BecauseArgumentsAreNotPartOfTheKey()
    {
        var latch = new ToolLoopLatch();

        latch.RecordOutcome(null, "ReplaceSnippet", false, FailureCode.InvalidArgument, "'oldContent' is required");
        latch.RecordOutcome(null, "ReplaceSnippet", false, FailureCode.InvalidArgument, "'newContent' is required");

        Assert.That(latch.TryRefuse(null, "ReplaceSnippet"), Is.Not.Null);
    }

    [Test]
    public void TwoFailuresWithDifferentErrorCodes_DoNotLatch()
    {
        var latch = new ToolLoopLatch();

        latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, "x");
        latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.InvalidArgument, "y");

        Assert.That(latch.TryRefuse("a", "ReplaceSnippet"), Is.Null);
        Assert.That(latch.Snapshot(), Is.Empty);
    }

    [Test]
    public void CompileGateRejections_AreTheSameWayOnlyWithTheSameFirstDiagnosticId()
    {
        var differentIds = new ToolLoopLatch();
        differentIds.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.ValidationFailed, "ReplaceSnippet validate failed: CS0103 name does not exist");
        differentIds.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.ValidationFailed, "ReplaceSnippet validate failed: CS1002 ; expected");
        Assert.That(differentIds.TryRefuse("a", "ReplaceSnippet"), Is.Null);

        var sameId = new ToolLoopLatch();
        sameId.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.ValidationFailed, "ReplaceSnippet validate failed: CS0103 name does not exist in Foo");
        sameId.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.ValidationFailed, "ReplaceSnippet validate failed: CS0103 name does not exist in Bar");
        Assert.That(sameId.TryRefuse("a", "ReplaceSnippet"), Is.Not.Null);

        Assert.That(ToolLoopLatch.FirstDiagnosticId(FailureCode.NotFound, "CS0103 here"), Is.Null, "only compile-gate rejections key on a diagnostic id");
    }

    [Test]
    public void SuccessOfAnotherTool_ReleasesTheLatch_AndClearsTheFailureStreak()
    {
        var latch = new ToolLoopLatch();
        latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, "x");
        latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, "x");
        Assume.That(latch.TryRefuse("a", "ReplaceSnippet"), Is.Not.Null);

        latch.RecordOutcome("a", "ReadFile", true, null, null);

        Assert.That(latch.TryRefuse("a", "ReplaceSnippet"), Is.Null);
        latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, "x");
        Assert.That(latch.TryRefuse("a", "ReplaceSnippet"), Is.Null, "the earlier failures no longer count once a success intervened");
    }

    [Test]
    public void FailureOfAnotherTool_DoesNotReleaseTheLatch()
    {
        var latch = new ToolLoopLatch();
        latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, "x");
        latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, "x");

        latch.RecordOutcome("a", "ReadFile", false, FailureCode.NotFound, "no file");

        Assert.That(latch.TryRefuse("a", "ReplaceSnippet"), Is.Not.Null);
    }

    [Test]
    public void LatchIsPerAgent_OneAgentsLoopDoesNotBlockAnother_AndNoIdSharesTheDefaultKey()
    {
        var latch = new ToolLoopLatch();
        latch.RecordOutcome("agent-a", "ReplaceSnippet", false, FailureCode.NotFound, "x");
        latch.RecordOutcome("agent-a", "ReplaceSnippet", false, FailureCode.NotFound, "x");

        Assert.That(latch.TryRefuse("agent-a", "ReplaceSnippet"), Is.Not.Null);
        Assert.That(latch.TryRefuse("agent-b", "ReplaceSnippet"), Is.Null, "agent B is not latched by agent A's loop");
        Assert.That(latch.TryRefuse(null, "ReplaceSnippet"), Is.Null);

        // A success by agent B does not release agent A either.
        latch.RecordOutcome("agent-b", "ReadFile", true, null, null);
        Assert.That(latch.TryRefuse("agent-a", "ReplaceSnippet"), Is.Not.Null);

        latch.RecordOutcome(null, "Build", false, FailureCode.BuildFailed, "x");
        latch.RecordOutcome("  ", "Build", false, FailureCode.BuildFailed, "x");
        Assert.That(latch.TryRefuse(null, "Build"), Is.Not.Null, "null and blank ids share the default key");
        Assert.That(latch.Snapshot().Select(s => (s.AgentId, s.Tool)),
            Is.EqualTo(new[] { ("agent-a", "ReplaceSnippet"), (ToolLoopLatch.DefaultAgentKey, "Build") }.OrderBy(t => t.Item1, StringComparer.Ordinal)));
    }

    [Test]
    public void Refusal_WithANextStep_QuotesItVerbatim()
    {
        var latch = new ToolLoopLatch();
        var message = "ReplaceSnippet: no match for the snippet.\nNext step: " + NextStepSentence + "\nMore detail.";
        latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, message);
        latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, message);

        Assert.That(latch.TryRefuse("a", "ReplaceSnippet"), Is.EqualTo(
            "ReplaceSnippet is DISABLED until another tool succeeds: it failed the same way 2 times. Next step from its last failure: " + NextStepSentence));
    }

    [Test]
    public void Refusal_WithANextStepNamingTheLatchedTool_DropsItAndNamesTheReadTools()
    {
        var latch = new ToolLoopLatch();
        var message = "ReplaceSnippet: no match.\nNext step: widen oldContent and call ReplaceSnippet again.";
        latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, message);
        latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, message);

        var refusal = latch.TryRefuse("a", "ReplaceSnippet");
        Assert.That(refusal, Is.EqualTo(
            "ReplaceSnippet is DISABLED until another tool succeeds: it failed the same way 2 times. "
            + "Read the current code first with ReadFile, GetFileOutline, GetMethodSource or Search, then choose a different approach."));
        Assert.That(refusal, Does.Not.Contain("widen"));
    }

    [Test]
    public void Refusal_WithoutANextStep_PointsAtTheCallableReadTools_AndNamesNoOther()
    {
        var latch = new ToolLoopLatch();
        latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, "no match");
        latch.RecordOutcome("a", "ReplaceSnippet", false, FailureCode.NotFound, "no match");

        Assert.That(latch.TryRefuse("a", "ReplaceSnippet"), Is.EqualTo(
            "ReplaceSnippet is DISABLED until another tool succeeds: it failed the same way 2 times. "
            + "Read the current code first with ReadFile, GetFileOutline, GetMethodSource or Search, then choose a different approach."));

        var onlyOutline = latch.TryRefuse("a", "ReplaceSnippet", tool => tool == "GetFileOutline");
        Assert.That(onlyOutline, Does.Contain("Read the current code first with GetFileOutline, then"));
        Assert.That(onlyOutline, Does.Not.Contain("ReadFile").And.Not.Contain("Search"));

        var none = latch.TryRefuse("a", "ReplaceSnippet", _ => false);
        Assert.That(none, Does.EndWith("Read the current code first, then choose a different approach."));
    }

    [Test]
    public void Refusal_ForALatchedReadTool_DoesNotPointBackAtThatTool()
    {
        var text = ToolLoopLatch.BuildRefusal("ReadFile", 2, null);

        Assert.That(text, Does.Contain("with GetFileOutline, GetMethodSource or Search,"));
        Assert.That(text.Replace("ReadFile is DISABLED", ""), Does.Not.Contain("ReadFile"));
    }

    // ---- LoopLatchFilter ----

    [Test]
    public async Task Filter_RefusesTheThirdCallWithoutRunningIt_AsATargetIneligibleFailureBody()
    {
        var latch = new ToolLoopLatch();
        var runs = 0;
        ValueTask<CallToolResult> Failing()
        {
            runs++;
            return ValueTask.FromResult(ErrorBody(FailureCode.NotFound, "ReplaceSnippet: nothing matched. Next step: " + NextStepSentence));
        }

        await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, Failing);
        await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, Failing);
        var refused = await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, Failing);

        Assert.That(runs, Is.EqualTo(2), "the refused call must not execute");
        Assert.That(refused.IsError, Is.True);
        Assert.That(ToolTelemetryRecorder.ExtractErrorCode(refused), Is.EqualTo(FailureCode.TargetIneligible));
        var text = ((TextContentBlock)refused.Content![0]).Text;
        Assert.That(LoopLatchRefusal.RefusalMessage("ReplaceSnippet", text), Does.EndWith("Next step from its last failure: " + NextStepSentence));
        Assert.That(LoopLatchRefusal.IsRefusalBody("Search", text), Is.False, "a refusal belongs to one tool");
    }

    [Test]
    public async Task Filter_AnotherToolSucceeding_LiftsTheRefusal()
    {
        var latch = new ToolLoopLatch();
        var failing = () => ValueTask.FromResult(ErrorBody(FailureCode.NotFound, "x"));
        var ok = () => ValueTask.FromResult(new CallToolResult { IsError = false });
        await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, failing);
        await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, failing);
        Assume.That(LoopLatchRefusal.IsRefusalBody("ReplaceSnippet", Text(await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, failing))), Is.True);

        await LoopLatchFilter.InvokeAsync(latch, "a", "ReadFile", null, ok);

        var ran = false;
        await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, () =>
        {
            ran = true;
            return ValueTask.FromResult(new CallToolResult { IsError = false });
        });
        Assert.That(ran, Is.True);
    }

    [Test]
    public async Task Filter_PlainTextRejections_CountAsTheSameWay()
    {
        // The argument validator's rejections are plain text with no error code: two of them latch the tool.
        var latch = new ToolLoopLatch();
        var rejection = () => ValueTask.FromResult(new CallToolResult
        {
            IsError = true,
            Content = [new TextContentBlock { Text = "Missing required parameter 'oldContent' for tool 'ReplaceSnippet'." }],
        });

        await LoopLatchFilter.InvokeAsync(latch, null, "ReplaceSnippet", null, rejection);
        await LoopLatchFilter.InvokeAsync(latch, null, "ReplaceSnippet", null, rejection);

        Assert.That(latch.TryRefuse(null, "ReplaceSnippet"), Is.Not.Null);
    }

    [Test]
    public async Task Filter_FlagOff_IsAPureBypass_NothingIsRecordedOrRefused()
    {
        LoopLatchOptions.Configure([]);
        Assume.That(LoopLatchOptions.Enabled, Is.False, "ROSLYNSENTINEL_LOOP_LATCH must not be set for this test");
        var latch = new ToolLoopLatch();
        var runs = 0;
        ValueTask<CallToolResult> Failing()
        {
            runs++;
            return ValueTask.FromResult(ErrorBody(FailureCode.NotFound, "x"));
        }

        for (var i = 0; i < 4; i++)
        {
            var result = await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, Failing);
            Assert.That(LoopLatchRefusal.IsRefusalBody("ReplaceSnippet", Text(result)), Is.False);
        }

        Assert.That(runs, Is.EqualTo(4));
        Assert.That(latch.TryRefuse("a", "ReplaceSnippet"), Is.Null);
        Assert.That(latch.Snapshot(), Is.Empty);
    }

    [Test]
    public async Task Filter_ReadOnlyCallOfTheLatchedTool_IsRefusedToo()
    {
        var latch = new ToolLoopLatch();
        var failing = () => ValueTask.FromResult(ErrorBody(FailureCode.NotFound, "x"));
        await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, failing);
        await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, failing);

        // The filter sees only the tool name, so a validate-only call is refused like any other (no validate exception).
        var validateOnly = await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, () => throw new InvalidOperationException("must not run"));

        Assert.That(validateOnly.IsError, Is.True);
    }

    // ---- Failure NextCall hint ----

    [Test]
    [Category("MessageTextSubject")]
    public async Task Filter_FailureWithANextCallHint_RefusalQuotesTheHintedCall()
    {
        var latch = new ToolLoopLatch();
        var runs = 0;
        ValueTask<CallToolResult> Failing()
        {
            runs++;
            return ValueTask.FromResult(ErrorBodyWithHint(FailureCode.NotFound, "ReplaceSnippet: nothing matched.", "RenameSymbol", new { symbolName = "Foo" }));
        }

        await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, Failing);
        await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, Failing);
        var refused = await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, Failing);

        Assert.That(runs, Is.EqualTo(2), "the refused call must not execute");
        Assert.That(refused.IsError, Is.True);
        Assert.That(ToolTelemetryRecorder.ExtractErrorCode(refused), Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(LoopLatchRefusal.RefusalMessage("ReplaceSnippet", Text(refused)), Does.Contain("RenameSymbol(symbolName: \"Foo\")"));
    }

    [Test]
    public async Task Filter_FailureWithANextCallHintNamingTheLatchedTool_RefusalDropsTheCall()
    {
        var latch = new ToolLoopLatch();
        ValueTask<CallToolResult> Failing() => ValueTask.FromResult(ErrorBodyWithHint(FailureCode.NotFound, "ReplaceSnippet: nothing matched.", "ReplaceSnippet", new { filePath = "A.cs" }));

        await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, Failing);
        await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, Failing);
        var refused = await LoopLatchFilter.InvokeAsync(latch, "a", "ReplaceSnippet", null, Failing);

        Assert.That(ToolTelemetryRecorder.ExtractErrorCode(refused), Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(LoopLatchRefusal.RefusalMessage("ReplaceSnippet", Text(refused)), Does.Not.Contain("ReplaceSnippet(").And.Not.Contain("A.cs"));
    }

    [Test]
    [Category("MessageTextSubject")]
    public void ReadFailure_MessageWithoutNextStepLine_GetsTheHintedCall_AndDiagnosticTextDoesNot()
    {
        var (code, message, diagnosticText) = LoopLatchFilter.ReadFailure(ErrorBodyWithHint(FailureCode.NotFound, "Diagnosis only.", "RenameSymbol", new { symbolName = "Foo" }));

        Assert.That(code, Is.EqualTo(FailureCode.NotFound));
        Assert.That(message, Is.EqualTo("Diagnosis only.\nNext step: RenameSymbol(symbolName: \"Foo\")"));
        Assert.That(diagnosticText, Is.EqualTo("Diagnosis only."));
    }

    [Test]
    [Category("MessageTextSubject")]
    public void ReadFailure_MessageWithANextStepLine_IsUnchanged()
    {
        var (_, message, _) = LoopLatchFilter.ReadFailure(ErrorBodyWithHint(FailureCode.NotFound, "Diagnosis.\nNext step: Search again.", "RenameSymbol", new { symbolName = "Foo" }));

        Assert.That(message, Is.EqualTo("Diagnosis.\nNext step: Search again."));
    }

    [Test]
    public void ReadHintCall_QuotesStringsWithEscapes_AndKeepsOtherValuesRawInWireOrder()
    {
        var body = @"{""hints"":[{""kind"":""NextCall"",""tool"":""Search"",""arguments"":{""query"":""a\""b\\c\r\nd"",""maxResults"":5,""exactMatch"":true,""contextSnippet"":null}}]}";

        Assert.That(NextStepText.ReadHintCall(body), Is.EqualTo(@"Search(query: ""a\""b\\c\r\nd"", maxResults: 5, exactMatch: true, contextSnippet: null)"));
    }

    [Test]
    public void ReadHintCall_SkipsNonNextCallHintsAndEmptyToolHints()
    {
        var body = @"{""hints"":[{""kind"":""Other"",""tool"":""A""},{""kind"":""NextCall"",""tool"":"""",""arguments"":{}},{""kind"":""NextCall"",""tool"":""B"",""arguments"":{""x"":1}}]}";

        Assert.That(NextStepText.ReadHintCall(body), Is.EqualTo("B(x: 1)"));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("plain text")]
    [TestCase("[1,2]")]
    [TestCase(@"{""hints"":[{""kind"":""Other"",""tool"":""A""}]}")]
    public void ReadHintCall_BlankPlainNonObjectOrWithoutANextCall_IsNull(string body)
    {
        Assert.That(NextStepText.ReadHintCall(body), Is.Null);
    }

    // ---- options ----

    [TestCase("--loop-latch", true)]
    [TestCase("--loop-latch=true", true)]
    [TestCase("--loop-latch=1", true)]
    [TestCase("--loop-latch=on", true)]
    [TestCase("--loop-latch=false", false)]
    [TestCase("--loop-latch=0", false)]
    [TestCase("--loop-latch=maybe", false)]
    public void Configure_ParsesTheFlag(string arg, bool expected)
    {
        LoopLatchOptions.Configure([arg]);

        Assert.That(LoopLatchOptions.Enabled, Is.EqualTo(expected));
    }

    [Test]
    public void Configure_BareFlagFollowedByAnotherOption_StaysOn_AndSeparateFalseTurnsItOff()
    {
        LoopLatchOptions.Configure(["--loop-latch", "--transport=stdio"]);
        Assert.That(LoopLatchOptions.Enabled, Is.True);

        LoopLatchOptions.Configure(["--loop-latch", "false"]);
        Assert.That(LoopLatchOptions.Enabled, Is.False);
    }

    [Test]
    public void Configure_NoFlag_IsOffByDefault()
    {
        LoopLatchOptions.Configure([]);

        Assume.That(Environment.GetEnvironmentVariable("ROSLYNSENTINEL_LOOP_LATCH"), Is.Null.Or.Empty);
        Assert.That(LoopLatchOptions.Enabled, Is.False);
    }

    // ---- McpServerStatus ----

    [Test]
    public void McpServerStatus_LoopLatch_IsPresentOnlyWhileTheFlagIsOn()
    {
        using var manager = FakeWorkspaceManager.ReadWrite();
        var latch = new ToolLoopLatch();
        latch.RecordOutcome("agent-a", "ReplaceSnippet", false, FailureCode.NotFound, "x");
        latch.RecordOutcome("agent-a", "ReplaceSnippet", false, FailureCode.NotFound, "x");

        var on = StatusFor(manager, latch).LoopLatch;
        Assert.That(on, Is.Not.Null);
        Assert.That(on!.Single(), Is.EqualTo(new LoopLatchAgentState("agent-a", "ReplaceSnippet", 2, FailureCode.NotFound)));

        LoopLatchOptions.Configure([]);
        Assume.That(LoopLatchOptions.Enabled, Is.False);
        Assert.That(StatusFor(manager, latch).LoopLatch, Is.Null, "flag off: the field is omitted");

        LoopLatchOptions.Configure(["--loop-latch"]);
        Assert.That(StatusFor(manager, new ToolLoopLatch()).LoopLatch, Is.Empty, "flag on, nothing latched: an empty list");
    }

    [Test]
    public void FilterRegistration_LoopLatchSitsNinth_OutsideArgumentValidation()
    {
        var names = RoslynSentinelServiceExtensionsBasic.CallToolFilterNames;

        Assert.That(names[8], Is.EqualTo("LoopLatch"));
        Assert.That(names.ToList().IndexOf("LoopLatch"), Is.LessThan(names.ToList().IndexOf("ArgumentValidation")));
    }

    private static McpServerStatusResult StatusFor(IWorkspaceManager manager, ToolLoopLatch latch)
    {
        var tools = new ServerStatusTools(
            manager,
            new ActiveToolSurface("test", new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), null),
            new StoppedByScriptMarker(WasFound: false, Details: null),
            loopLatch: latch,
            reloadFailureProvider: manager.LoadTracking);

        var result = (SentinelCallToolResult<McpServerStatusResult>)tools.McpServerStatusTool("test reason");
        return result.SuccessData!;
    }

    private static CallToolResult ErrorBody(string code, string message) => new()
    {
        IsError = true,
        Content = [new TextContentBlock
        {
            Text = System.Text.Json.JsonSerializer.Serialize(new { isError = true, errorData = new { errorCode = code, message } }),
        }],
    };

    private static CallToolResult ErrorBodyWithHint(string code, string message, string tool, object arguments) => new()
    {
        IsError = true,
        Content = [new TextContentBlock
        {
            Text = System.Text.Json.JsonSerializer.Serialize(new
            {
                isError = true,
                errorData = new { errorCode = code, message },
                hints = new[] { new { kind = "NextCall", text = "call it", tool, arguments } },
            }),
        }],
    };

    private static string Text(CallToolResult result) => ((TextContentBlock)result.Content![0]).Text;
}

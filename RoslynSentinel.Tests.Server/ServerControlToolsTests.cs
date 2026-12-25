// ServerControlTools -> tests for McpServerControl (process lifecycle and test instances).

using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.Core.CallArgs;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("ServerControlTools")] // sentinel:auto-category
[Category("McpServerControlOperation")] // sentinel:auto-category
[Category("McpServerStopConfirmation")] // sentinel:auto-category
public class ServerControlToolsTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private ServerControlTools _tools = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _tools = new ServerControlTools(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    // McpServerControlTool: the stop path is exercised through ServerControlTools.ControlServerResult with an injected
    // exit action, so these tests never call Environment.Exit on the test host.

    [Test]
    public async Task McpServerControl_GetServerStatus_ReportsRunning()
    {
        var result = await _tools.McpServerControlTool(reason: "test message", operation: McpServerControlOperation.GetServerStatus);
        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData as string, Does.StartWith("Running."));
    }

    [Test]
    public async Task McpServerControl_ListTestInstances_ReturnsPayloadNestedUnderSuccessData()
    {
        var result = await _tools.McpServerControlTool(reason: "test message", operation: McpServerControlOperation.ListTestInstances);

        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData, Is.TypeOf<System.Text.Json.JsonElement>());
        var payload = (System.Text.Json.JsonElement)result.SuccessData!;
        Assert.That(payload.GetProperty("instances").GetArrayLength(), Is.EqualTo(0));
    }

    [Test]
    public async Task McpServerControl_StopTestInstanceUnknownPid_MapsIsErrorJsonToErrorEnvelope()
    {
        var result = await _tools.McpServerControlTool(
            reason: "test message", operation: McpServerControlOperation.StopTestInstance, pid: 99999991);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        // The mapper appends the not-found fallback fact after the tool's own facts.
        Assert.That(result.ErrorData!.Facts, Has.Count.EqualTo(2));
        Assert.That(result.ErrorData!.Facts[0], Is.InstanceOf<RoslynSentinel.Engines.BuildTest.TestInstanceHint>());
        Assert.That(((RoslynSentinel.Engines.BuildTest.TestInstanceHint)result.ErrorData!.Facts[0]).Key, Is.EqualTo(RoslynSentinel.Engines.BuildTest.TestInstanceHintKey.InstanceNotTracked));
        Assert.That(result.ErrorData!.Facts[1], Is.InstanceOf<RoslynSentinel.Common.NotFound.TargetNotFoundHint>());
    }

    [Test]
    public void LaunchedTestInstance_EnvelopeAndLegacySerialization_HaveTheSamePropertyNames()
    {
        // Every nullable field is set, so null omission is exercised on both serializers too.
        var sample = new LaunchedTestInstance(
            Url: "http://127.0.0.1:51234/mcp",
            Pid: 777,
            SolutionPath: @"C:\repo\RoslynSentinel.slnx",
            WorkingDir: @"C:\repo\.roslynsentinel\test-instances\777",
            BuildSource: new TestInstanceBuildSource(@"C:\repo\.roslynsentinel\build\out", DateTime.UtcNow, "abc1234", false, true),
            LogPaths: new TestInstanceLogPaths(@"C:\repo\out.txt", @"C:\repo\err.txt", @"C:\repo\logs"),
            HowToCall: new TestInstanceHowToCall("note", "tools/list", "tools/call"),
            Toolset: "claude-lean");

        var wire = JsonSerializer.Serialize(sample, SentinelToolFactory.WireSerializerOptions);
        var legacy = JsonSerializer.Serialize(sample, ServerControlTools.TestInstanceJson);

        using var wireDocument = JsonDocument.Parse(wire);
        using var legacyDocument = JsonDocument.Parse(legacy);
        var wireNames = new SortedSet<string>(StringComparer.Ordinal);
        var legacyNames = new SortedSet<string>(StringComparer.Ordinal);
        CollectPropertyPaths(wireDocument.RootElement, string.Empty, wireNames);
        CollectPropertyPaths(legacyDocument.RootElement, string.Empty, legacyNames);

        Assert.That(wireNames, Is.EquivalentTo(legacyNames));
    }

    private static void CollectPropertyPaths(JsonElement element, string path, ISet<string> into)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var child = path + "." + property.Name;
                    into.Add(child);
                    CollectPropertyPaths(property.Value, child, into);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectPropertyPaths(item, path + "[]", into);
                }
                break;
        }
    }

    // The surfaces passed to the replaced launch; empty when the tool refused before launching.
    private static List<TestInstanceSurface> CaptureLaunches(ServerControlTools tools)
    {
        var surfaces = new List<TestInstanceSurface>();
        tools.LaunchOverride = (_, surface, _, _) =>
        {
            surfaces.Add(surface);
            return Task.FromResult(new LaunchedTestInstance(
                "http://127.0.0.1:51234/mcp",
                777,
                @"C:\repo\RoslynSentinel.slnx",
                @"C:\repo\wd",
                new TestInstanceBuildSource(@"C:\repo\out", DateTime.UtcNow, null, null, false),
                new TestInstanceLogPaths(@"C:\repo\out.txt", @"C:\repo\err.txt", @"C:\repo\logs"),
                new TestInstanceHowToCall("note", "tools/list", "tools/call"),
                surface.ReportedToolset));
        };
        return surfaces;
    }

    [Test]
    public async Task LaunchTestInstance_UnknownToolset_RefusedWithCandidates()
    {
        var launches = CaptureLaunches(_tools);

        var result = await _tools.McpServerControlTool(
            reason: "test message", operation: McpServerControlOperation.LaunchTestInstance, toolset: "claude-lea");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        var detail = (UnknownToolsetDetail)result.ErrorData!.StructuredDetail!.Single();
        Assert.That(detail.Toolset, Is.EqualTo("claude-lea"));
        Assert.That(detail.Candidates, Does.Contain(ToolSurfaceNames.ClaudeLean));
        Assert.That(launches, Is.Empty);
    }

    [Test]
    public async Task LaunchTestInstance_ToolsetList_PassedToTheLaunch()
    {
        var launches = CaptureLaunches(_tools);

        var result = await _tools.McpServerControlTool(
            reason: "test message", operation: McpServerControlOperation.LaunchTestInstance,
            toolset: " Claude-Lean, subagenteval,claude-lean,");

        Assert.That(result.IsError, Is.False);
        Assert.That(launches, Is.EqualTo(new[] { new TestInstanceSurface(TestInstanceSurfaceKind.Toolset, "Claude-Lean, subagenteval,claude-lean,") }));
    }

    // The ready call exists only in the message text, so the wording is the behaviour under test here and below.
    [Category("MessageTextSubject")]
    [TestCase("claude-lean,subagentevl", "claude-lean,subagenteval", "subagentevl")]
    [TestCase(" Claude-Lea , subagenteval,claude-lea", "claude-lean,subagenteval,claude-lean", "Claude-Lea")]
    [TestCase("claude-lea,subagentevl", "claude-lean,subagenteval", "claude-lea|subagentevl")]
    public async Task LaunchTestInstance_ToolsetListWithUnknownEntries_RetryIsAccepted(string given, string corrected, string unknown)
    {
        var launches = CaptureLaunches(_tools);

        var refused = await _tools.McpServerControlTool(
            reason: "test message", operation: McpServerControlOperation.LaunchTestInstance, toolset: given);

        Assert.That(refused.IsError, Is.True);
        Assert.That(launches, Is.Empty);
        var details = refused.ErrorData!.StructuredDetail!.Cast<UnknownToolsetDetail>().ToList();
        Assert.That(details.Select(d => d.Toolset), Is.EqualTo(unknown.Split('|')));
        var retry = System.Text.RegularExpressions.Regex.Match(refused.ErrorData!.Message, "toolset: \"([^\"]*)\"");
        Assert.That(retry.Success, Is.True, "the refusal carries a ready call");
        Assert.That(retry.Groups[1].Value, Is.EqualTo(corrected));

        var accepted = await _tools.McpServerControlTool(
            reason: "test message", operation: McpServerControlOperation.LaunchTestInstance, toolset: retry.Groups[1].Value);

        Assert.That(accepted.IsError, Is.False);
        Assert.That(launches, Has.Count.EqualTo(1));
    }

    [Category("MessageTextSubject")]
    [TestCase("claude-lea,qqqqqqqqqqqqqqqq")]
    [TestCase(" , ")]
    [TestCase(",")]
    public async Task LaunchTestInstance_ToolsetListWithNothingSimilar_OffersNoRetry(string given)
    {
        var launches = CaptureLaunches(_tools);

        var result = await _tools.McpServerControlTool(
            reason: "test message", operation: McpServerControlOperation.LaunchTestInstance, toolset: given);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Not.Contain("toolset: \""));
        var details = result.ErrorData!.StructuredDetail!.Cast<UnknownToolsetDetail>().ToList();
        Assert.That(details, Is.Not.Empty);
        Assert.That(details.SelectMany(d => d.Candidates), Is.Not.Empty);
        Assert.That(launches, Is.Empty);
    }

    [Test]
    public async Task LaunchTestInstance_ToolsetAndTools_Refused()
    {
        var launches = CaptureLaunches(_tools);

        var result = await _tools.McpServerControlTool(
            reason: "test message", operation: McpServerControlOperation.LaunchTestInstance,
            toolset: ToolSurfaceNames.ClaudeLean, tools: "ReadFile");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(launches, Is.Empty);
    }

    [Test]
    public async Task LaunchTestInstance_DefaultSurface_ReportsToolset()
    {
        var none = new HashSet<string>();
        var parent = new ActiveToolSurface(string.Empty, none, none, none, none,
            toolsetName: ToolSurfaceNames.PlanStepRunner, source: ToolSurfaceSource.Shipped);
        var tools = new ServerControlTools(_workspaceManager, activeToolSurface: parent);
        var launches = CaptureLaunches(tools);

        var result = await tools.McpServerControlTool(
            reason: "test message", operation: McpServerControlOperation.LaunchTestInstance);

        Assert.That(result.IsError, Is.False);
        Assert.That(launches, Is.EqualTo(new[] { new TestInstanceSurface(TestInstanceSurfaceKind.Toolset, ToolSurfaceNames.PlanStepRunner) }));
        var launched = (LaunchedTestInstance)result.SuccessData!;
        Assert.That(launched.Toolset, Is.EqualTo(ToolSurfaceNames.PlanStepRunner));
    }

    [TestCase(ToolSurfaceSource.File, "my-file-set")]
    [TestCase(ToolSurfaceSource.Inline, ToolSurfaceNames.Inline)]
    [TestCase(ToolSurfaceSource.ModeAlias, "all")]
    public async Task LaunchTestInstance_DefaultSurface_ParentWithoutShippedToolset_UsesClaudeLean(ToolSurfaceSource source, string parentToolset)
    {
        var none = new HashSet<string>();
        var parent = new ActiveToolSurface(parentToolset, none, none, none, none, toolsetName: parentToolset, source: source);
        var tools = new ServerControlTools(_workspaceManager, activeToolSurface: parent);
        var launches = CaptureLaunches(tools);

        var result = await tools.McpServerControlTool(
            reason: "test message", operation: McpServerControlOperation.LaunchTestInstance);

        Assert.That(result.IsError, Is.False);
        Assert.That(launches, Is.EqualTo(new[] { new TestInstanceSurface(TestInstanceSurfaceKind.Toolset, ToolSurfaceNames.ClaudeLean) }));
    }

    [Test]
    public void ControlServer_StopWithoutConfirmation_RefusesAndNamesParameterAndValue()
    {
        var exitScheduled = false;

        var result = ControlServer(
            McpServerControlOperation.StopServer, confirmServerStop: null, () => exitScheduled = true);

        Assert.That(exitScheduled, Is.False, "an unconfirmed stop must not schedule a process exit");
        Assert.That(result, Does.StartWith("Refused"));
        Assert.That(result, Does.Contain("confirmServerStop"));
        Assert.That(result, Does.Contain("ConfirmServerStop"));
    }

    [Test]
    public void ControlServer_StopWithConfirmation_SchedulesExit()
    {
        var exitScheduled = false;

        var result = ControlServer(
            McpServerControlOperation.StopServer,
            ServerControlTools.McpServerStopConfirmation.ConfirmServerStop,
            () => exitScheduled = true);

        Assert.That(exitScheduled, Is.True);
        Assert.That(result, Does.StartWith("Stopping."));
    }

    [Test]
    public void ControlServer_StopWithLoadedSolution_TellsCallerToRespawnAndReloadThatPath()
    {
        var result = ControlServer(
            McpServerControlOperation.StopServer,
            ServerControlTools.McpServerStopConfirmation.ConfirmServerStop,
            () => { },
            loadedSolutionPath: @"C:\repo\My.slnx");

        Assert.That(result, Does.Contain("next tool call"));
        Assert.That(result, Does.Contain("LoadSolution(reason:"));
        Assert.That(result, Does.Contain("solutionPath: "));
        Assert.That(result, Does.Contain("My.slnx"));
    }

    [Test]
    public void ControlServer_StopWithNoSolutionLoaded_StillTellsCallerToLoadSolution()
    {
        var result = ControlServer(
            McpServerControlOperation.StopServer,
            ServerControlTools.McpServerStopConfirmation.ConfirmServerStop,
            () => { });

        Assert.That(result, Does.Contain("no solution loaded: call LoadSolution(reason:"));
        Assert.That(result, Does.Contain("before any other tool."));
    }

    [Test]
    public void ControlServer_StatusWithConfirmation_DoesNotScheduleExit()
    {
        var exitScheduled = false;

        ControlServer(
            McpServerControlOperation.GetServerStatus,
            ServerControlTools.McpServerStopConfirmation.ConfirmServerStop,
            () => exitScheduled = true);

        Assert.That(exitScheduled, Is.False);
    }

    [Test]
    public async Task McpServerControlTool_WithoutConfirmation_RefusesRegardlessOfRespawn()
    {
        // The instance path reads the policy from SentinelHostOptions; an unconfirmed stop must still refuse
        // (and so never schedule the real process exit) under respawn none.
        var tools = new ServerControlTools(_workspaceManager, new SentinelHostOptions { Respawn = RespawnPolicy.None });

        var result = await tools.McpServerControlTool(
            reason: "test message", operation: McpServerControlOperation.StopServer);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.ConfirmationRequired));
        Assert.That(result.ErrorData!.Message, Does.StartWith("Refused"));
    }

    [Test]
    public void ControlServer_StopWithRespawnAuto_KeepsTheVsCodeRespawnText()
    {
        var result = ControlServer(
            McpServerControlOperation.StopServer,
            ServerControlTools.McpServerStopConfirmation.ConfirmServerStop,
            () => { },
            loadedSolutionPath: @"C:\repo\My.slnx",
            respawn: RespawnPolicy.Auto);

        Assert.That(result, Does.StartWith("Stopping. VS Code will rebuild the server binary and spawn a fresh instance on your next tool call. "));
        Assert.That(result, Does.Contain("LoadSolution(reason:"));
        Assert.That(result, Does.Contain("solutionPath: "));
        Assert.That(result, Does.Contain("My.slnx"));
        Assert.That(result, Does.EndWith("before any other tool."));
        Assert.That(result, Does.Not.Contain("LaunchTestInstance"));
    }

    [Test]
    public void ControlServer_StopWithRespawnNone_SaysInstanceStaysDownAndNamesLaunchTestInstance()
    {
        var exitScheduled = false;

        var result = ControlServer(
            McpServerControlOperation.StopServer,
            ServerControlTools.McpServerStopConfirmation.ConfirmServerStop,
            () => exitScheduled = true,
            loadedSolutionPath: @"C:\repo\My.slnx",
            respawn: RespawnPolicy.None);

        Assert.That(exitScheduled, Is.True);
        Assert.That(result, Does.StartWith("Stopping."));
        Assert.That(result, Does.Contain("stays down"));
        Assert.That(result, Does.Contain("LaunchTestInstance"));
        Assert.That(result, Does.Not.Contain("VS Code"), "none must not promise a VS Code respawn");
        Assert.That(result, Does.Not.Contain("next tool call"));
    }

    [Test]
    public void McpServerControl_ConfirmParameter_IsOptionalSingleValueEnum()
    {
        // The guard must be visible in the emitted schema as a one-value enum, not a magic string.
        var parameter = typeof(ServerControlTools).GetMethod(nameof(ServerControlTools.McpServerControlTool))!
            .GetParameters()
            .Single(p => p.Name == "confirmServerStop");

        Assert.That(Nullable.GetUnderlyingType(parameter.ParameterType), Is.EqualTo(typeof(ServerControlTools.McpServerStopConfirmation)));
        Assert.That(parameter.HasDefaultValue, Is.True);
        Assert.That(Enum.GetNames<ServerControlTools.McpServerStopConfirmation>(), Is.EqualTo(new[] { "ConfirmServerStop" }));
    }

    private static string NewStateDir() => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    private static void DeleteStateDir(string dir)
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static ToolsetService CreateToolsetService()
    {
        var options = Options.Create(new McpServerOptions { ToolCollection = new McpServerPrimitiveCollection<McpServerTool>() });
        return new ToolsetService(
            new ToolSurfaceController(options),
            new TestDeclaredToolCatalog());
    }

    [Test]
    public void StopServer_WithToolsets_AddsToCurrentSets()
    {
        var stateDir = NewStateDir();
        try
        {
            var store = new TabToolsetStateStore(stateDir, sessionId: null)
            {
                ConfiguredEnabledTools = new[] { "RunTest" },
            };
            var service = CreateToolsetService();

            var line = ServerControlTools.ApplyStopToolsets(store, service, keepToolsets: true, added: new[] { "FileTools" });

            Assert.That(store.Load()!.EnabledToolSets, Is.EqualTo(new[] { "GetFileOutline", "ReadFile", "RunTest" }));
            Assert.That(line, Does.Contain("after restart"));
            Assert.That(line, Does.Contain("ReadFile"));
            Assert.That(line, Does.Contain("RunTest"));
        }
        finally
        {
            DeleteStateDir(stateDir);
        }
    }

    [Test]
    public void StopServer_Default_SavesCurrentSets()
    {
        var stateDir = NewStateDir();
        try
        {
            var store = new TabToolsetStateStore(stateDir, sessionId: null)
            {
                ConfiguredEnabledTools = new[] { "ReadFile" },
            };
            var service = CreateToolsetService();

            ServerControlTools.ApplyStopToolsets(store, service, keepToolsets: true, added: Array.Empty<string>());

            Assert.That(store.Load()!.EnabledToolSets, Is.EqualTo(new[] { "ReadFile" }));
        }
        finally
        {
            DeleteStateDir(stateDir);
        }
    }

    [Test]
    public void StopServer_KeepToolsetsFalse_ClearsState()
    {
        var stateDir = NewStateDir();
        try
        {
            var store = new TabToolsetStateStore(stateDir, sessionId: null);
            store.Save(new[] { "ReadFile" }, Array.Empty<string>());
            var service = CreateToolsetService();

            var line = ServerControlTools.ApplyStopToolsets(store, service, keepToolsets: false, added: Array.Empty<string>());

            Assert.That(File.Exists(Path.Combine(stateDir, TabToolsetStateStore.FileName)), Is.False);
            Assert.That(store.Load(), Is.Null);
            Assert.That(line, Does.Contain("configured --additional-tools"));
        }
        finally
        {
            DeleteStateDir(stateDir);
        }
    }

    [Test]
    public void StopServer_KeepFalseWithToolsets_IsConfiguredPlusList()
    {
        var stateDir = NewStateDir();
        try
        {
            var store = new TabToolsetStateStore(stateDir, sessionId: null)
            {
                ConfiguredEnabledTools = new[] { "RunTest" },
            };
            var service = CreateToolsetService();

            ServerControlTools.ApplyStopToolsets(store, service, keepToolsets: false, added: new[] { "FileTools" });

            Assert.That(store.Load()!.EnabledToolSets, Is.EqualTo(new[] { "GetFileOutline", "ReadFile", "RunTest" }));
        }
        finally
        {
            DeleteStateDir(stateDir);
        }
    }

    [Test]
    public async Task StopServer_UnknownToolset_InvalidArgumentListsValidNames()
    {
        var tools = new ServerControlTools(_workspaceManager, toolsetService: CreateToolsetService());

        var result = await tools.McpServerControlTool(
            reason: "test message",
            operation: McpServerControlOperation.StopServer,
            confirmServerStop: ServerControlTools.McpServerStopConfirmation.ConfirmServerStop,
            additionalTools: "FileTools,notASet");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("'notASet'"));
        Assert.That(result.ErrorData!.Message, Does.Not.Contain("'FileTools'"));
        Assert.That(result.ErrorData!.Message, Does.Contain("The server was not stopped"));
    }

    // The names are checked before the confirmation guard, so an unconfirmed call shows the check and stops nothing.
    [TestCase("FileTools", FailureCode.ConfirmationRequired)]
    [TestCase("notASet", FailureCode.InvalidArgument)]
    public async Task AdditionalTools_ClassName_IsAccepted(string name, string expected)
    {
        var tools = new ServerControlTools(_workspaceManager, toolsetService: CreateToolsetService());

        var result = await tools.McpServerControlTool(
            reason: "test message",
            operation: McpServerControlOperation.StopServer,
            confirmServerStop: null,
            additionalTools: name);

        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(expected));
    }

    [Test]
    public async Task StopServer_WithoutConfirmation_DoesNotTouchState()
    {
        var stateDir = NewStateDir();
        try
        {
            var store = new TabToolsetStateStore(stateDir, sessionId: null);
            var service = CreateToolsetService();
            var tools = new ServerControlTools(_workspaceManager, tabToolsetState: store, toolsetService: service);

            var result = await tools.McpServerControlTool(
                reason: "test message",
                operation: McpServerControlOperation.StopServer,
                confirmServerStop: null,
                additionalTools: "FileTools");

            Assert.That(result.IsError, Is.True);
            Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.ConfirmationRequired));
            Assert.That(File.Exists(Path.Combine(stateDir, TabToolsetStateStore.FileName)), Is.False);
        }
        finally
        {
            DeleteStateDir(stateDir);
        }
    }

    [Test]
    public void StopServer_NoTabStateDir_SaysOptionsHadNoEffect()
    {
        var line = ServerControlTools.ApplyStopToolsets(null, null, keepToolsets: false, added: Array.Empty<string>());
        Assert.That(line, Does.Contain("had no effect"));

        var quiet = ServerControlTools.ApplyStopToolsets(null, null, keepToolsets: true, added: Array.Empty<string>());
        Assert.That(quiet, Is.Empty);
    }

    // The text a caller reads: the success data, or the refusal message.
    private static string TextOf(SentinelCallToolResult<string> result) => result.IsError ? result.ErrorData!.Message : result.SuccessData!;

    private static string ControlServer(
        McpServerControlOperation operation,
        ServerControlTools.McpServerStopConfirmation? confirmServerStop,
        Action scheduleExit,
        string? loadedSolutionPath = null,
        RespawnPolicy respawn = RespawnPolicy.Auto) =>
        TextOf(ServerControlTools.ControlServerResult(operation, confirmServerStop, scheduleExit, loadedSolutionPath, respawn));
}

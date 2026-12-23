using System.Text.Json;

using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ErrorPolicy;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;

namespace RoslynSentinel.Tests.Server;

// Pins the transport stamp's workspaceVersion property through the real call filter chain (WireGoldenRig).
[TestFixture]
[NonParallelizable]
// writes Environment.SetEnvironmentVariable (ROSLYNSENTINEL_RESULT_MARSHALLER), Program.isFreshStartup and StartupSettings.LastReport (ConfigureAll)
public sealed class TransportStampFilterTests
{
    private const string NotesSource =
        "namespace Contoso.Core;\n\npublic class Notes\n{\n    public int Count = 1;\n}\n";

    private static readonly (string FileName, string Content)[] Files =
    [
        ("Notes.cs", NotesSource),
    ];

    private string? savedMarshaller;
    private bool savedFreshStartup;

    [SetUp]
    public void SetUp()
    {
        savedMarshaller = Environment.GetEnvironmentVariable(ResultMarshallerOptions.EnvVarName);
        savedFreshStartup = Program.isFreshStartup;
        Environment.SetEnvironmentVariable(ResultMarshallerOptions.EnvVarName, "on");
        Program.isFreshStartup = false;
        StartupSettings.ConfigureAll([], Array.Empty<StartupSetting>(), SettingScope.Server | SettingScope.ServerStdio, true);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(ResultMarshallerOptions.EnvVarName, savedMarshaller);
        Program.isFreshStartup = savedFreshStartup;
        StartupSettings.ConfigureAll([], Array.Empty<StartupSetting>(), SettingScope.Server | SettingScope.ServerStdio, true);
    }

    [Test]
    public async Task WorkspaceVersion_FollowsTheWorkspace()
    {
        await using var rig = await WireGoldenRig.StartAsync("TransportStamp", Files);
        string notes = rig.DocumentPath("Notes.cs");

        WireCapture before = await rig.CallAsync("ReadFile.before", "ReadFile", new() { ["filePath"] = notes });

        WireCapture apply = await rig.CallAsync("ReplaceSnippet.apply", "ReplaceSnippet", new()
        {
            ["action"] = "apply",
            ["filePath"] = notes,
            ["oldContent"] = "public int Count = 1;",
            ["newContent"] = "public int Count = 2;",
        });
        Assert.That(apply.IsError, Is.Not.True, "ReplaceSnippet apply should succeed so the workspace advances");

        WireCapture after = await rig.CallAsync("ReadFile.after", "ReadFile", new() { ["filePath"] = notes });

        Assert.That(ReadWorkspaceVersion(after), Is.GreaterThan(ReadWorkspaceVersion(before)));
    }

    /// <summary>Reads the top-level workspaceVersion property of a capture's first text block (a JSON object body).</summary>
    private static int ReadWorkspaceVersion(WireCapture capture)
    {
        Assert.That(capture.Blocks, Is.Not.Empty, capture.GoldenName + ": no text block");
        using JsonDocument document = JsonDocument.Parse(capture.Blocks[0]);
        Assert.That(document.RootElement.TryGetProperty("workspaceVersion", out JsonElement version), Is.True, capture.GoldenName + ": no workspaceVersion property");
        return version.GetInt32();
    }
}

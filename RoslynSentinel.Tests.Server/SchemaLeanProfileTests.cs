// Coverage for proposal_reduce_tool_schema_token_cost.md Step 2 (slice 2a): the "lean" schema profile
// hides autoStage/returnDiff/validateOnApply/lineBefore/lineAfter from the top level of tools/list
// input schemas, while the server still accepts those names at call time (the snapshot's HiddenParameters) and the
// ambiguous-target errors still name lineBefore/lineAfter. Same in-process MCP host shape as
// SchemaDataTagOptionTests.cs; no solution load is needed.
using System.IO.Pipelines;
using System.Text.Json;

using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Server.Advanced;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[NonParallelizable] // mutates the process-wide SchemaOptions
public class SchemaLeanProfileTests
{
    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "Workspace", "Refactor" };

    private static readonly string[] LeanHidden = ["returnDiff", "validateOnApply", "lineBefore", "lineAfter"];

    [SetUp]
    public void SetUp() => ResetStatics();

    [TearDown]
    public void TearDown() => ResetStatics();

    private static void ResetStatics()
    {
        // The profile is process-static; reset it so each test starts from Full.
        SchemaOptions.Configure([]);
    }

    private static async Task<T> WithClientAsync<T>(string[] startupArgs, Func<McpClient, Task<T>> action)
    {
        SchemaOptions.Configure(startupArgs);

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, ActiveModes);

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        using var host = hostBuilder.Build();
        var hostRun = host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        await using var client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
        var result = await action(client);
        await host.StopAsync();
        await hostRun;
        return result;
    }

    private static Task<List<(string Name, JsonElement InputSchema)>> ListInputSchemasAsync(params string[] startupArgs) =>
        WithClientAsync(startupArgs, async client =>
        {
            var tools = await client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);

            // Clone so the elements outlive the client/host disposal.
            return tools.Select(t => (t.Name, t.ProtocolTool.InputSchema.Clone())).ToList();
        });

    // Same host as ListInputSchemasAsync, but also returns the host's ToolSurfaceController snapshot. The controller's
    // first read forces the snapshot build, so it is read after the client has listed tools and before the host is disposed.
    private static async Task<(List<(string Name, JsonElement InputSchema)> Schemas, RoslynSentinel.Common.ToolSurfaceSnapshot Snapshot)> ListInputSchemasWithSnapshotAsync(params string[] startupArgs)
    {
        SchemaOptions.Configure(startupArgs);

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, ActiveModes);

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        using var host = hostBuilder.Build();
        var hostRun = host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        await using var client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
        var tools = await client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);

        // Clone so the elements outlive the client/host disposal.
        var schemas = tools.Select(t => (t.Name, t.ProtocolTool.InputSchema.Clone())).ToList();
        var snapshot = host.Services.GetRequiredService<RoslynSentinel.Common.ToolSurfaceController>().Current;
        await host.StopAsync();
        await hostRun;
        return (schemas, snapshot);
    }

    private static List<JsonElement> SchemasFor(List<(string Name, JsonElement InputSchema)> schemas, string toolName)
    {
        var found = schemas.Where(s => s.Name == toolName).Select(s => s.InputSchema).ToList();
        Assert.That(found, Is.Not.Empty, $"{toolName} should be listed in modes {string.Join("/", ActiveModes)}.");
        return found;
    }

    private static HashSet<string> TopLevelProperties(JsonElement schema) =>
        schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> RequiredNames(JsonElement schema) =>
        schema.TryGetProperty("required", out var required) && required.ValueKind == JsonValueKind.Array
            ? required.EnumerateArray().Select(e => e.GetString()!).ToHashSet(StringComparer.Ordinal)
            : [];

    private static string CallText(CallToolResult result) =>
        string.Join("\n", result.Content.OfType<TextContentBlock>().Select(c => c.Text));

    // ---- schema shape ----

    [TestCase("ReplaceSnippet")]
    [TestCase("Member")]
    [TestCase("MethodSignature")]
    public async Task Lean_TopLevelProperties_LackTheFourBoilerplateNames(string toolName)
    {
        var schemas = await ListInputSchemasAsync("--schema-profile=lean");

        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Lean));
        foreach (var schema in SchemasFor(schemas, toolName))
        {
            var properties = TopLevelProperties(schema);
            var required = RequiredNames(schema);
            foreach (var hidden in LeanHidden)
            {
                Assert.That(properties, Does.Not.Contain(hidden), $"{toolName} top-level properties should not carry '{hidden}' under Lean.");
                Assert.That(required, Does.Not.Contain(hidden), $"{toolName} required[] should not carry '{hidden}' under Lean.");
            }
        }
    }

    [Test]
    public async Task Lean_LeavesDryRunContextSnippetAndReasonUntouched()
    {
        var schemas = await ListInputSchemasAsync("--schema-profile=lean");

        foreach (var schema in SchemasFor(schemas, "Member"))
        {
            var properties = TopLevelProperties(schema);
            Assert.That(properties, Does.Contain("dryRun"));
            Assert.That(properties, Does.Contain("contextSnippet"));
            Assert.That(properties, Does.Contain("reason"));
        }
    }

    [Test]
    public async Task Lean_DoesNotTouchNestedBatchEditItemSchemas()
    {
        var schemas = await ListInputSchemasAsync("--schema-profile=lean");

        foreach (var schema in SchemasFor(schemas, "ReplaceSnippet"))
        {
            var items = schema.GetProperty("properties").GetProperty("batchEdits").GetRawText();
            Assert.That(items, Does.Contain("filePath"), "batchEdits items keep their own filePath under Lean (Lean hides only top-level names).");
        }
    }

    [Test]
    public async Task Full_ReplaceSnippetAndMember_KeepTheBoilerplateNames()
    {
        var schemas = await ListInputSchemasAsync("--schema-profile=full");

        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full));
        foreach (var schema in SchemasFor(schemas, "ReplaceSnippet"))
        {
            Assert.That(TopLevelProperties(schema), Is.SupersetOf(new[] { "returnDiff", "validateOnApply" }));
        }

        foreach (var schema in SchemasFor(schemas, "Member"))
        {
            Assert.That(TopLevelProperties(schema), Is.SupersetOf(new[] { "returnDiff", "lineBefore", "lineAfter" }));
        }

        foreach (var schema in SchemasFor(schemas, "MethodSignature"))
        {
            Assert.That(TopLevelProperties(schema).Intersect(LeanHidden), Is.Not.Empty, "Full keeps at least one boilerplate name on MethodSignature.");
        }
    }

    [Test]
    public async Task Default_WithoutFlag_IsFull()
    {
        var schemas = await ListInputSchemasAsync();

        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full));
        foreach (var schema in SchemasFor(schemas, "ReplaceSnippet"))
        {
            Assert.That(TopLevelProperties(schema), Does.Contain("returnDiff"));
        }
    }

    // ---- snapshot HiddenParameters + call-time acceptance ----

    [Test]
    public async Task Full_RegistersNoHiddenParams()
    {
        var (_, snapshot) = await ListInputSchemasWithSnapshotAsync("--schema-profile=full");

        foreach (var row in snapshot.Tools)
        {
            Assert.That(row.HiddenParameters, Is.Empty, $"Full must not hide any parameter on {row.Name}.");
        }
    }

    [Test]
    public async Task Lean_RegistersExactlyTheStrippedNames()
    {
        var (_, snapshot) = await ListInputSchemasWithSnapshotAsync("--schema-profile=lean");

        // Snapshot and validator match tool names ordinally, so no case-insensitive lookup is pinned here.
        var replaceSnippetHidden = snapshot.Find("ReplaceSnippet")!.HiddenParameters;
        Assert.That(replaceSnippetHidden, Does.Contain("returnDiff"));
        Assert.That(replaceSnippetHidden, Does.Contain("validateOnApply"));
        // ReplaceSnippetTool has no autoStage parameter, so it must not be hidden for it.
        Assert.That(replaceSnippetHidden, Does.Not.Contain("autoStage"));
        Assert.That(snapshot.Find("Member")!.HiddenParameters, Does.Contain("returnDiff"));
        // Never hides names that stay in the schema.
        Assert.That(replaceSnippetHidden, Does.Not.Contain("dryRun"));
        Assert.That(replaceSnippetHidden, Does.Not.Contain("reason"));
    }

    [Test]
    public async Task Lean_CallPassingHiddenReturnDiff_IsNotRejectedAsUnknown()
    {
        var text = await WithClientAsync(["--schema-profile=lean"], async client =>
        {
            var result = await client.CallToolAsync(
                "ReplaceSnippet",
                new Dictionary<string, object?>
                {
                    ["reason"] = "Verify hidden returnDiff is accepted",
                    ["action"] = "validate",
                    ["returnDiff"] = true,
                },
                cancellationToken: TestContext.CurrentContext.CancellationToken);
            return CallText(result);
        });

        // Whatever the tool then does (no solution is loaded here, so it may well report an error), it
        // must not be the validator's "Unknown parameter" rejection.
        Assert.That(text, Is.Not.Empty);
        Assert.That(text, Does.Not.Contain("Unknown parameter"), text);
    }

    [Test]
    public async Task ToolsList_ReadTools_CarryReadOnlyHint_AndGitDoesNot()
    {
        var tools = await WithClientAsync(Array.Empty<string>(), async client =>
        {
            var listed = await client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);

            // Clone the value out so it outlives the client/host disposal.
            return listed.Select(t => (t.Name, ReadOnly: t.ProtocolTool.Annotations?.ReadOnlyHint)).ToList();
        });

        var readOnlyByName = tools.ToDictionary(t => t.Name, t => t.ReadOnly);

        foreach (var name in new[] { "ReadFile", "GetFileOutline", "Search", "GetDiagnostics", "GetWorkspaceHealth" })
        {
            Assert.That(readOnlyByName, Does.ContainKey(name), $"{name} should be listed by tools/list.");
            Assert.That(readOnlyByName[name], Is.EqualTo(true), $"{name} should advertise annotations.readOnlyHint = true.");
        }

        // Git is multi-operation, so it must not claim read-only. Member is checked too when it is listed.
        // If neither is listed in this harness, only the positive assertions above apply.
        foreach (var name in new[] { "Git", "Member" }.Where(readOnlyByName.ContainsKey))
        {
            Assert.That(readOnlyByName[name], Is.Not.EqualTo(true), $"{name} is multi-operation and must not advertise readOnlyHint = true.");
        }

        // Advanced-only tool: asserted only when it is listed in this harness.
        foreach (var name in new[] { "GetComprehensiveHealthReport" }.Where(readOnlyByName.ContainsKey))
        {
            Assert.That(readOnlyByName[name], Is.EqualTo(true), $"{name} should advertise annotations.readOnlyHint = true.");
        }

        // Generate* tools return generated content, not solution information, so they must not claim read-only.
        // When no Generate* tool is listed this loop passes vacuously.
        foreach (var name in readOnlyByName.Keys.Where(k => k.StartsWith("Generate", StringComparison.Ordinal)))
        {
            Assert.That(readOnlyByName[name], Is.Not.EqualTo(true), $"{name} returns generated content, not solution information, so it must not advertise readOnlyHint = true.");
        }
    }

    [Test]
    public async Task Lean_CallPassingValidateOnApplyFalse_IsRefused()
    {
        var text = await WithClientAsync(["--schema-profile=lean"], async client =>
        {
            var result = await client.CallToolAsync(
                "ReplaceSnippet",
                new Dictionary<string, object?>
                {
                    ["reason"] = "Verify validateOnApply false is refused on lean",
                    ["action"] = "validate",
                    ["validateOnApply"] = false,
                },
                cancellationToken: TestContext.CurrentContext.CancellationToken);
            return CallText(result);
        });

        Assert.That(text, Does.Contain("validateOnApply"), text);
        Assert.That(text, Does.Contain("Nothing was executed"), text);
    }

    [Test]
    public async Task Lean_CallPassingValidateOnApplyTrue_IsNotRefused()
    {
        var text = await WithClientAsync(["--schema-profile=lean"], async client =>
        {
            var result = await client.CallToolAsync(
                "ReplaceSnippet",
                new Dictionary<string, object?>
                {
                    ["reason"] = "Verify hidden validateOnApply true is accepted",
                    ["action"] = "validate",
                    ["validateOnApply"] = true,
                },
                cancellationToken: TestContext.CurrentContext.CancellationToken);
            return CallText(result);
        });

        Assert.That(text, Does.Not.Contain("is not available for tool"), text);
    }

    [Test]
    public async Task Full_CallPassingValidateOnApplyFalse_IsNotRefused()
    {
        var text = await WithClientAsync(["--schema-profile=full"], async client =>
        {
            var result = await client.CallToolAsync(
                "ReplaceSnippet",
                new Dictionary<string, object?>
                {
                    ["reason"] = "Verify validateOnApply false stays accepted on full",
                    ["action"] = "validate",
                    ["validateOnApply"] = false,
                },
                cancellationToken: TestContext.CurrentContext.CancellationToken);
            return CallText(result);
        });

        Assert.That(text, Does.Not.Contain("is not available for tool"), text);
    }

    [Test]
    public async Task Lean_GenuinelyUnknownParam_IsStillRejected_AndHiddenNamesAreNotAdvertised()
    {
        var text = await WithClientAsync(["--schema-profile=lean"], async client =>
        {
            var result = await client.CallToolAsync(
                "ReplaceSnippet",
                new Dictionary<string, object?>
                {
                    ["reason"] = "Verify unknown params are still rejected",
                    ["action"] = "validate",
                    ["returnDiff"] = true,
                    ["bogusParam"] = 1,
                },
                cancellationToken: TestContext.CurrentContext.CancellationToken);
            Assert.That(result.IsError, Is.True);
            return CallText(result);
        });

        Assert.That(text, Does.Contain("Unknown parameter 'bogusParam'"), text);
        Assert.That(text, Does.Not.Contain("'returnDiff'"), "A hidden-but-accepted name is not an unknown parameter.");

        // The "This tool accepts only: ..." list is built from the emitted schema, so hidden names stay out of it.
        var acceptsOnly = text[text.IndexOf("accepts only:", StringComparison.Ordinal)..];
        foreach (var hidden in LeanHidden)
        {
            Assert.That(acceptsOnly, Does.Not.Contain(hidden), $"'{hidden}' must not be advertised in the accepts-only list.");
        }
    }

    // ---- SchemaOptions parsing ----

    [Test]
    public void Configure_Absent_LeavesProfileFull()
    {
        SchemaOptions.Configure([]);
        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full));
    }

    [TestCase("--schema-profile=lean")]
    [TestCase("--schema-profile=LEAN")]
    [TestCase("--schema-profile= lean ")]
    public void Configure_InlineLean_SelectsLean(string arg)
    {
        SchemaOptions.Configure([arg]);
        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Lean));
    }

    [Test]
    public void Configure_SeparateValueForm_SelectsLean()
    {
        SchemaOptions.Configure(["--schema-profile", "lean"]);
        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Lean));
    }

    [TestCase("--schema-profile=full")]
    [TestCase("--schema-profile=bogus")]
    [TestCase("--schema-profile=")]
    [TestCase("--schema-profile")]
    public void Configure_FullInvalidOrBare_KeepsFull_WithoutThrowing(string arg)
    {
        Assert.DoesNotThrow(() => SchemaOptions.Configure([arg]));
        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full));
    }

    [Test]
    public void Configure_BogusProfile_KeepsFullAndReportsOneInvalidValueProblem()
    {
        var problems = StartupSettings.ConfigureGroup(typeof(SchemaOptions), ["--schema-profile=bogus"]);

        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full));
        Assert.That(problems, Has.Count.EqualTo(1));
        Assert.That(problems[0].Kind, Is.EqualTo(ConfigurationProblemKind.InvalidValue));
        Assert.That(problems[0].Flag, Is.EqualTo("--schema-profile"));
        Assert.That(problems[0].RawValue, Is.EqualTo("bogus"));
    }

    [Test]
    public void Configure_BareProfileFlagFollowedByAnotherFlag_DoesNotConsumeItAsValue()
    {
        SchemaOptions.Configure(["--schema-profile", "--emit-datatags"]);
        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full));
        Assert.That(SchemaOptions.EmitDataTags, Is.True);
    }

    [Test]
    public void Configure_EnvironmentVariable_IsUsedWhenNoFlag_AndFlagWins()
    {
        const string envName = "ROSLYNSENTINEL_SCHEMA_PROFILE";
        var previous = Environment.GetEnvironmentVariable(envName);
        try
        {
            Environment.SetEnvironmentVariable(envName, "lean");

            SchemaOptions.Configure([]);
            Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Lean));

            SchemaOptions.Configure(["--schema-profile=full"]);
            Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full), "The flag takes precedence over the environment variable.");

            Environment.SetEnvironmentVariable(envName, "nonsense");
            SchemaOptions.Configure([]);
            Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full), "An invalid environment value keeps Full.");
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, previous);
        }
    }

    // ---- ambiguous-target errors name the (hidden-in-Lean) disambiguation parameters ----

    [Test]
    public void AmbiguousSnippetError_NamesLineBeforeAndLineAfter()
    {
        var ex = Assert.Throws<ToolAmbiguousMatchException>(
            () => SnippetLookup.ResolveOrThrow(SourceText.From("int x = 1; int y = 1;"), "int"));

        Assert.That(ex!.Message, Does.Contain("lineBefore"));
        Assert.That(ex.Message, Does.Contain("lineAfter"));
    }

    [Test]
    public void StillAmbiguousSnippetError_NamesLineBeforeAndLineAfter()
    {
        var text = SourceText.From("// same\nint x = 1;\n// end\n// same\nint x = 2;\n// end");
        var result = SnippetLookup.Resolve(text, "int x", "same", "end");
        Assert.That(result.Outcome, Is.EqualTo(SnippetMatchOutcome.StillAmbiguous));
        var ex = SnippetErrorFormatter.Build(result, text, "int x", "contextSnippet");

        Assert.That(ex.Message, Does.Contain("lineBefore"));
        Assert.That(ex.Message, Does.Contain("lineAfter"));
    }
}

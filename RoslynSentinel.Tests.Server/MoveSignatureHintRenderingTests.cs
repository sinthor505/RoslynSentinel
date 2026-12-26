using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The move, signature, rename and cref routes end to end: each case calls the real tool and renders through the real route
/// (CallToolFailureHandler for a thrown refusal, RenderingResultMarshaller for a returned result), then replays the
/// rendered arguments against the tool. Asserts error codes, hint tool names and argument values, never wording.
/// </summary>
[TestFixture]
public class MoveSignatureHintRenderingTests
{
    private const string ProjectName = "InMemoryProject";

    private static readonly JsonSerializerOptions ReplayOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private ServiceProvider _rendering = null!;

    [SetUp]
    public void SetUp()
    {
        OperationContext.Set(null);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRendering();
        _rendering = services.BuildServiceProvider();
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _rendering.Dispose();
    }

    [Test]
    public async Task MoveMemberRefusal_UnmovedCompanion_RendersRetryThatMovesBoth()
    {
        const string source =
            "namespace TestProj;\n\npublic static class Source\n{\n    public static int Twice(int x) => Scale(x);\n\n    private static int Scale(int x) => x * 2;\n}\n\npublic static class Target\n{\n}\n";
        using var workspace = InMemoryWorkspace.Create(("Sample.cs", source));
        var path = workspace.PathOf("Sample.cs");
        var tools = Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        SetCall("MoveMember", new()
        {
            ["sourceFilePath"] = path,
            ["sourceClassName"] = "Source",
            ["memberNames"] = new[] { "Twice" },
            ["targetClassName"] = "Target",
        });

        using var wire = await RunAsync("MoveMember", async () => await tools.MoveMemberTool(reason: "test message", path, "Source", ["Twice"], "Target"));

        AssertErrorCode(wire, FailureCode.InvalidArgument);
        var arguments = SingleCall(wire, "MoveMember");
        Assert.That(arguments.GetProperty("sourceFilePath").GetString(), Does.EndWith("Sample.cs"));
        Assert.That(arguments.GetProperty("sourceClassName").GetString(), Is.EqualTo("Source"));
        Assert.That(arguments.GetProperty("targetClassName").GetString(), Is.EqualTo("Target"));
        var memberNames = Replay<string[]>(arguments.GetProperty("memberNames"));
        Assert.That(memberNames, Is.EquivalentTo(new[] { "Twice", "Scale" }));

        using var replay = await RunAsync("MoveMember", async () => await tools.MoveMemberTool(reason: "test message", path, "Source", memberNames, "Target"));

        AssertSucceeded(replay);
        var moved = workspace.ReadText("Sample.cs");
        Assert.That(moved.IndexOf("Scale(int x) =>", StringComparison.Ordinal), Is.GreaterThan(moved.IndexOf("class Target", StringComparison.Ordinal)), moved);
    }

    [Test]
    public async Task RenameSymbol_BlockedFileRename_RendersSyncCallWithTargetTypeName()
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", "namespace TestProj;\n\npublic class Calc\n{\n}\n"));
        // The taken-name check looks at the disk, so the blocking file exists only there.
        var blocker = workspace.PathOf("StandardCalc.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(blocker)!);
        File.WriteAllText(blocker, "// blocks the file rename\n");
        try
        {
            var rename = Support.Basic.TestTools.RefactoringSignatureTools(workspace.Manager);
            var structural = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
            SetCall("RenameSymbol", new() { ["projectName"] = ProjectName, ["docCommentId"] = "T:TestProj.Calc", ["newName"] = "StandardCalc" });

            using var wire = await RunAsync("RenameSymbol", async () => await rename.RenameSymbolTool(reason: "test message", newName: "StandardCalc", projectName: ProjectName, docCommentId: "T:TestProj.Calc"));

            AssertSucceeded(wire);
            var arguments = SingleCall(wire, "SyncTypeAndFilename");
            var filePath = arguments.GetProperty("filePath").GetString()!;
            var targetTypeName = arguments.GetProperty("targetTypeName").GetString();
            Assert.That(filePath, Does.EndWith("Calc.cs"));
            Assert.That(targetTypeName, Is.EqualTo("StandardCalc"));

            // The call is for after the blocking file is out of the way, as the finding beside it says.
            File.Delete(blocker);
            using var replay = await RunAsync("SyncTypeAndFilename", async () => await structural.SyncTypeAndFilenameTool(reason: "test message", filePath, targetTypeName));

            AssertSucceeded(replay);
            Assert.That(workspace.ReadText("StandardCalc.cs"), Does.Contain("class StandardCalc"));
        }
        finally
        {
            if (File.Exists(blocker))
            {
                File.Delete(blocker);
            }
        }
    }

    [Test]
    public async Task RenameSymbol_AmbiguousSnippet_RendersOneCallPerCandidate()
    {
        const string source =
            "namespace TestProj;\n\npublic static class Api\n{\n    public static string Find(string? containingType = null) => containingType ?? \"\";\n\n    public static string Run(string? containingType = null)\n        => Find(containingType: containingType);\n}\n";
        using var workspace = InMemoryWorkspace.Create(("Api.cs", source));
        var path = workspace.PathOf("Api.cs");
        const string snippet = "Find(containingType: containingType)";
        var tools = Support.Basic.TestTools.RefactoringSignatureTools(workspace.Manager);
        SetCall("RenameSymbol", new()
        {
            ["newName"] = "Scope",
            ["filePath"] = path,
            ["contextSnippet"] = snippet,
            ["symbolName"] = "containingType",
        });

        using var wire = await RunAsync("RenameSymbol", async () => await tools.RenameSymbolTool(reason: "test message", newName: "Scope", filePath: path, contextSnippet: snippet, symbolName: "containingType"));

        AssertErrorCode(wire, FailureCode.Ambiguous);
        var calls = new List<string>();
        CollectCalls(wire.RootElement, calls);
        Assert.That(calls, Has.Count.EqualTo(2), wire.RootElement.ToString());
        Assert.That(calls, Has.All.StartsWith("RenameSymbol(").And.All.Contain("newName: \"Scope\"").And.All.Contain("symbolName: \"containingType\""));
        Assert.That(calls, Has.Exactly(1).Contains("public static string Find("), wire.RootElement.ToString());
        Assert.That(calls, Has.Exactly(1).Contains("public static string Run("), wire.RootElement.ToString());
    }

    [Test]
    public async Task ChangeSignature_SignatureMissInContainer_RendersRetryThatApplies()
    {
        const string source =
            "public class First\n{\n    public int Run(int a) => a;\n}\n\npublic class Second\n{\n    public int Run(string s) => s.Length;\n}\n";
        using var workspace = InMemoryWorkspace.Create(("Sample.cs", source));
        var path = workspace.PathOf("Sample.cs");
        var tools = Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        ChangeSignatureParameterInput[] parameters = [new(OriginalIndex: 0), new(Name: "t", Type: "int", DefaultValue: "0")];
        SetCall("ChangeSignature", new()
        {
            ["filePath"] = path,
            ["methodName"] = "Run(double)",
            ["parameters"] = parameters,
            ["containerName"] = "Second",
        });

        using var wire = await RunAsync("ChangeSignature", async () => await tools.ChangeSignatureTool(reason: "test message", path, "Run(double)", parameters, containerName: "Second"));

        AssertErrorCode(wire, FailureCode.NotFound);
        var arguments = SingleCall(wire, "ChangeSignature");
        var methodName = arguments.GetProperty("methodName").GetString()!;
        var containerName = arguments.GetProperty("containerName").GetString();
        Assert.That(methodName, Is.EqualTo("Run(string)"));
        Assert.That(containerName, Is.EqualTo("Second"));
        var replayed = Replay<ChangeSignatureParameterInput[]>(arguments.GetProperty("parameters"));

        using var replay = await RunAsync("ChangeSignature", async () => await tools.ChangeSignatureTool(reason: "test message", arguments.GetProperty("filePath").GetString()!, methodName, replayed, containerName: containerName));

        AssertSucceeded(replay);
        Assert.That(workspace.ReadText("Sample.cs"), Does.Contain("Run(string s, int t"));
    }

    [Test]
    public async Task ChangeSignature_SignatureMissWithSharedSignature_RendersOneAcceptedCallPerCandidate()
    {
        const string source =
            "public class First\n{\n    public int Run(int a) => a;\n}\n\npublic class Second\n{\n    public int Run(int a) => a;\n}\n";
        ChangeSignatureParameterInput[] parameters = [new(OriginalIndex: 0), new(Name: "t", Type: "int", DefaultValue: "0")];
        using var workspace = InMemoryWorkspace.Create(("Sample.cs", source));
        var path = workspace.PathOf("Sample.cs");
        var tools = Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        SetCall("ChangeSignature", new() { ["filePath"] = path, ["methodName"] = "Run(double)", ["parameters"] = parameters });

        using var wire = await RunAsync("ChangeSignature", async () => await tools.ChangeSignatureTool(reason: "test message", path, "Run(double)", parameters));

        AssertErrorCode(wire, FailureCode.NotFound);
        Assert.That(HintTools(wire), Does.Not.Contain("ChangeSignature"), wire.RootElement.ToString());
        var calls = new List<string>();
        CollectCalls(wire.RootElement, calls);
        Assert.That(calls, Has.Count.EqualTo(2), wire.RootElement.ToString());

        foreach (var containerName in new[] { "First", "Second" })
        {
            var call = calls.Single(c => c.Contains($"containerName: \"{containerName}\"", StringComparison.Ordinal));
            Assert.That(call, Does.StartWith("ChangeSignature(").And.Contain("methodName: \"Run(int)\""));

            using var fresh = InMemoryWorkspace.Create(("Sample.cs", source));
            var freshPath = fresh.PathOf("Sample.cs");
            var freshTools = Support.Basic.TestTools.CoreRefactoringTools(fresh.Manager);

            using var replay = await RunAsync("ChangeSignature", async () => await freshTools.ChangeSignatureTool(reason: "test message", freshPath, "Run(int)", parameters, containerName: containerName));

            AssertSucceeded(replay);
        }
    }

    [Test]
    public async Task QualifyCrefs_DryRun_RendersApplyCall()
    {
        const string source =
            "namespace TestProj;\n\npublic class Alpha\n{\n    public int Count { get; set; }\n\n    /// <summary>Reads <see cref=\"Count\"/>.</summary>\n    public void Use() { }\n}\n";
        using var workspace = InMemoryWorkspace.Create(("Alpha.cs", source));
        using var container = TestTools.ToolContainer(workspace.Manager);
        var tools = ActivatorUtilities.CreateInstance<QualifyCrefsTools>(container);
        SetCall("QualifyCrefs", new() { ["scope"] = nameof(ScopeLevel.solution) });

        using var wire = await RunAsync("QualifyCrefs", async () => await tools.QualifyCrefsTool(reason: "test message", ScopeLevel.solution));

        AssertSucceeded(wire);
        var arguments = SingleCall(wire, "QualifyCrefs");
        Assert.That(arguments.GetProperty("scope").GetString(), Is.EqualTo(nameof(ScopeLevel.solution)));
        Assert.That(arguments.GetProperty("dryRun").ToString(), Is.EqualTo("false").IgnoreCase);

        using var replay = await RunAsync("QualifyCrefs", async () => await tools.QualifyCrefsTool(reason: "test message", ScopeLevel.solution, dryRun: false));

        AssertSucceeded(replay);
        Assert.That(workspace.ReadText("Alpha.cs"), Does.Contain("cref=\"Alpha.Count\""));
    }

    [Test]
    public async Task RetargetForwarderCallers_UnresolvedHolder_RendersDeriveRetryThatResolves()
    {
        const string source =
            "namespace TestProj;\n\npublic class Target\n{\n    public void M(int x)\n    {\n    }\n}\n\npublic class Old\n{\n    private readonly Target _target = new Target();\n\n    [System.Obsolete(\"Use Target.M\")] public void M(int x) => _target.M(x);\n}\n\npublic class Caller\n{\n    private readonly Old _old = new Old();\n\n    public void Run()\n    {\n        _old.M(1);\n    }\n}\n";
        using var workspace = InMemoryWorkspace.Create(("Sample.cs", source));
        var path = workspace.PathOf("Sample.cs");
        var tools = Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        SetCall("RetargetForwarderCallers", new() { ["filePath"] = path, ["className"] = "Old" });

        using var wire = await RunAsync("RetargetForwarderCallers", async () => await tools.RetargetForwarderCallersTool(reason: "test message", path, "Old"));

        AssertSucceeded(wire);
        var arguments = SingleCall(wire, "RetargetForwarderCallers");
        Assert.That(arguments.GetProperty("className").GetString(), Is.EqualTo("Old"));
        Assert.That(arguments.GetProperty("deriveInitializers").ToString(), Is.EqualTo("true").IgnoreCase);

        using var replay = await RunAsync("RetargetForwarderCallers", async () => await tools.RetargetForwarderCallersTool(reason: "test message", arguments.GetProperty("filePath").GetString()!, "Old", deriveInitializers: true));

        AssertSucceeded(replay);
        Assert.That(workspace.ReadText("Sample.cs"), Does.Not.Contain("_old.M(1)"));
    }

    private static void SetCall(string toolName, Dictionary<string, object> arguments) =>
        OperationContext.Set(new ToolCallContext(null, null, toolName, "test message", 0)
        {
            Arguments = arguments.ToDictionary(pair => pair.Key, pair => JsonSerializer.SerializeToElement(pair.Value, ReplayOptions)),
        });

    private static T Replay<T>(JsonElement argument) =>
        (argument.ValueKind == JsonValueKind.String
            ? JsonSerializer.Deserialize<T>(argument.GetString()!, ReplayOptions)
            : argument.Deserialize<T>(ReplayOptions))!;

    // A thrown refusal renders in CallToolFailureHandler; a returned result renders in RenderingResultMarshaller.
    private async Task<JsonDocument> RunAsync(string toolName, Func<Task<object>> call)
    {
        object payload;
        try
        {
            payload = await call();
        }
        catch (SentinelException ex)
        {
            var failure = CallToolFailureHandler.ToFailureResult(ex, toolName, _rendering);
            return JsonDocument.Parse(failure.Content.OfType<TextContentBlock>().Single().Text);
        }

        var envelope = payload as IErrorItemsEnvelope ?? SentinelCallToolResult<object>.Ok(payload);
        var marshaller = new RenderingResultMarshaller(
            new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance),
            _rendering.GetRequiredService<FactRenderDispatcher>(),
            null);
        var wire = await marshaller.MarshalAsync(
            toolName, null!, envelope, envelope.GetType(), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
        return JsonDocument.Parse((string)wire!);
    }

    private static JsonElement SingleCall(JsonDocument wire, string toolName)
    {
        Assert.That(wire.RootElement.TryGetProperty("hints", out var hints), Is.True, "no hints: " + wire.RootElement);
        var calls = hints.EnumerateArray()
            .Where(hint => hint.TryGetProperty("tool", out var tool) && tool.GetString() == toolName)
            .ToList();
        Assert.That(calls, Has.Count.EqualTo(1), "hints: " + wire.RootElement);
        return calls[0].GetProperty("arguments");
    }

    private static List<string?> HintTools(JsonDocument wire) =>
    !wire.RootElement.TryGetProperty("hints", out var hints)
        ? []
        : hints.EnumerateArray().Select(hint => hint.TryGetProperty("tool", out var tool) ? tool.GetString() : null).ToList();

    // Every "call" string in the body: the candidate rows of an ambiguity refusal carry their retry there.
    private static void CollectCalls(JsonElement element, List<string> found)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name == "call" && property.Value.ValueKind == JsonValueKind.String)
                {
                    found.Add(property.Value.GetString()!);
                }
                else
                {
                    CollectCalls(property.Value, found);
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                CollectCalls(item, found);
            }
        }
    }

    private static void AssertErrorCode(JsonDocument wire, string code)
    {
        Assert.That(wire.RootElement.TryGetProperty("errorData", out var error), Is.True, "not an error: " + wire.RootElement);
        Assert.That(error.GetProperty("errorCode").GetString(), Is.EqualTo(code), wire.RootElement.ToString());
    }

    private static void AssertSucceeded(JsonDocument wire) =>
        Assert.That(
            !wire.RootElement.TryGetProperty("errorData", out var error) || error.ValueKind == JsonValueKind.Null,
            Is.True,
            wire.RootElement.ToString());
}

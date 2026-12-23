using System.IO.Pipelines;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Harness;
using RoslynSentinel.Tools.Advanced;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>
/// Covers <see cref="EditArmToolSurface"/> without a model: the value parser, the per-arm hide sets, and the tool list an
/// in-process MCP server offers for each arm. The in-process-server tests that go through the environment-reading
/// Register methods set the arm variable, so they are not parallelizable.
/// </summary>
[TestFixture]
public class EditArmToolSurfaceTests
{
    private static readonly string[] OtherLeanTools = ["Member", "ReadFile", "Build", "RunTest"];

    [Test]
    public void Parse_UnsetEmptyOrWhitespace_IsDefault()
    {
        foreach (var value in new string?[] { null, "", "   " })
        {
            Assert.That(EditArmToolSurface.Parse(value), Is.EqualTo(EditArm.Default), $"value '{value}'");
        }
    }

    [TestCase("ReplaceSnippet", EditArm.ReplaceSnippet)]
    [TestCase("ReplaceRange", EditArm.ReplaceRange)]
    [TestCase("EditSnippets", EditArm.EditSnippets)]
    [TestCase("replacerange", EditArm.ReplaceRange)]
    [TestCase("EDITSNIPPETS", EditArm.EditSnippets)]
    [TestCase("  ReplaceSnippet  ", EditArm.ReplaceSnippet)]
    public void Parse_ArmNames_AreTrimmedAndCaseInsensitive(string value, EditArm expected) =>
        Assert.That(EditArmToolSurface.Parse(value), Is.EqualTo(expected));

    [TestCase("Replace")]
    [TestCase("ReplaceRanges")]
    [TestCase("Default")]
    [TestCase("bogus")]
    public void Parse_UnknownValue_ThrowsNamingTheValidValues(string value)
    {
        var ex = Assert.Throws<ArgumentException>(() => EditArmToolSurface.Parse(value));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Does.Contain("ReplaceSnippet"));
            Assert.That(ex.Message, Does.Contain("ReplaceRange"));
            Assert.That(ex.Message, Does.Contain("EditSnippets"));
        }
    }

    [Test]
    public void ArmHiddenTools_AreTheOtherEditTools()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(EditArmToolSurface.ArmHiddenTools(EditArm.Default), Is.Empty);
            Assert.That(EditArmToolSurface.ArmHiddenTools(EditArm.ReplaceSnippet), Is.EquivalentTo(new[] { "ReplaceRange" }));
            Assert.That(EditArmToolSurface.ArmHiddenTools(EditArm.ReplaceRange), Is.EquivalentTo(new[] { "ReplaceSnippet" }));
            Assert.That(EditArmToolSurface.ArmHiddenTools(EditArm.EditSnippets), Is.EquivalentTo(new[] { "ReplaceSnippet", "ReplaceRange" }));
        }
    }

    [Test]
    public void ArmHiddenTools_ReturnsAFreshCaseInsensitiveSetPerCall()
    {
        var first = EditArmToolSurface.ArmHiddenTools(EditArm.ReplaceSnippet);
        first.Add("Other");
        var second = EditArmToolSurface.ArmHiddenTools(EditArm.ReplaceSnippet);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(second, Does.Not.Contain("Other"));
            // NUnit's Does.Contain compares with its own ordinal equality, not the set's comparer.
            var ignoresCase = second.Contains("replacerange");
            Assert.That(ignoresCase, Is.True);
        }
    }

    [TestCase("lean")]
    [TestCase("full")]
    public void Resolve_IsTheBaseSurfaceMinusTheArmsExcludes_PlusEditSnippetsForThatArm(string toolsetValue)
    {
        var baseNames = ModelEvalSurface.Resolve(ChainEvalToolSurface.BaseToolsetName(toolsetValue)).EnabledToolNames;

        foreach (var arm in Enum.GetValues<EditArm>())
        {
            var expected = baseNames.Except(EditArmToolSurface.ArmHiddenTools(arm));
            if (arm == EditArm.EditSnippets)
            {
                expected = expected.Append("EditSnippets");
            }

            Assert.That(EditArmToolSurface.Resolve(arm, toolsetValue).EnabledToolNames, Is.EquivalentTo(expected), $"arm {arm}");
        }
    }

    [Test]
    public void ResolveBasic_IsEvalLeanPlusAdditionsMinusTheArmsExcludes_PlusEditSnippetsForThatArm()
    {
        var baseNames = ModelEvalSurface.Resolve(ToolSurfaceNames.EvalLean).EnabledToolNames;

        foreach (var arm in Enum.GetValues<EditArm>())
        {
            var expected = baseNames.Append("ListAll").Except(EditArmToolSurface.ArmHiddenTools(arm));
            if (arm == EditArm.EditSnippets)
            {
                expected = expected.Append("EditSnippets");
            }

            Assert.That(EditArmToolSurface.ResolveBasic(arm, "ListAll").EnabledToolNames, Is.EquivalentTo(expected), $"arm {arm}");
        }
    }

    [TestCase(EditArm.Default, new[] { "ReplaceSnippet", "ReplaceRange" }, new[] { "EditSnippets" })]
    [TestCase(EditArm.ReplaceSnippet, new[] { "ReplaceSnippet" }, new[] { "ReplaceRange", "EditSnippets" })]
    [TestCase(EditArm.ReplaceRange, new[] { "ReplaceRange" }, new[] { "ReplaceSnippet", "EditSnippets" })]
    [TestCase(EditArm.EditSnippets, new[] { "EditSnippets" }, new[] { "ReplaceSnippet", "ReplaceRange" })]
    public async Task AdvancedSurface_UnderLean_OffersExactlyTheArmsEditTools(EditArm arm, string[] offeredEdit, string[] absentEdit)
    {
        var names = await ListOfferedNamesAsync(
            (mcpBuilder, services) => mcpBuilder.AddRoslynSentinelToolsAdvanced(
                services,
                EditArmToolSurface.Resolve(arm, "lean")));

        AssertEditTools(names, offeredEdit, absentEdit);
        Assert.That(OtherLeanTools.Where(n => !names.Contains(n)), Is.Empty, "other lean tools that are not offered");
    }

    [TestCase("", new[] { "ReplaceSnippet", "ReplaceRange" }, new[] { "EditSnippets" })]
    [TestCase("ReplaceSnippet", new[] { "ReplaceSnippet" }, new[] { "ReplaceRange", "EditSnippets" })]
    [TestCase("ReplaceRange", new[] { "ReplaceRange" }, new[] { "ReplaceSnippet", "EditSnippets" })]
    [TestCase("EditSnippets", new[] { "EditSnippets" }, new[] { "ReplaceSnippet", "ReplaceRange" })]
    [NonParallelizable]
    public async Task RegisterAdvanced_ReadsTheArmVariable(string armValue, string[] offeredEdit, string[] absentEdit)
    {
        var names = await WithEnvironmentAsync(
            armValue,
            "lean",
            () => ListOfferedNamesAsync(EditArmToolSurface.RegisterAdvanced));

        AssertEditTools(names, offeredEdit, absentEdit);
        Assert.That(OtherLeanTools.Where(n => !names.Contains(n)), Is.Empty, "other lean tools that are not offered");
    }

    [TestCase("", new[] { "ReplaceSnippet", "ReplaceRange" }, new[] { "EditSnippets" })]
    [TestCase("ReplaceSnippet", new[] { "ReplaceSnippet" }, new[] { "ReplaceRange", "EditSnippets" })]
    [TestCase("ReplaceRange", new[] { "ReplaceRange" }, new[] { "ReplaceSnippet", "EditSnippets" })]
    [TestCase("EditSnippets", new[] { "EditSnippets" }, new[] { "ReplaceSnippet", "ReplaceRange" })]
    [NonParallelizable]
    public async Task RegisterBasic_ReadsTheArmVariable(string armValue, string[] offeredEdit, string[] absentEdit)
    {
        var names = await WithEnvironmentAsync(
            armValue,
            null,
            () => ListOfferedNamesAsync(EditArmToolSurface.RegisterBasicWith("ListAll")));

        AssertEditTools(names, offeredEdit, absentEdit);
        Assert.That(
            names,
            Is.EquivalentTo(EditArmToolSurface.ResolveBasic(EditArmToolSurface.Parse(armValue), "ListAll").EnabledToolNames));
    }

    [Test]
    public void ArmTextRewrites_OnlyTheArmsThatHideReplaceSnippetHaveAny()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(EditArmToolSurface.ArmTextRewrites(EditArm.Default), Is.Empty);
            Assert.That(EditArmToolSurface.ArmTextRewrites(EditArm.ReplaceSnippet), Is.Empty);
            Assert.That(EditArmToolSurface.ArmTextRewrites(EditArm.EditSnippets), Is.Not.Empty);
            Assert.That(EditArmToolSurface.ArmTextRewrites(EditArm.ReplaceRange), Is.Not.Empty);
        }
    }

    /// <summary>
    /// todo-punchlist #52: under the ReplaceRange arm no served tool text may name ReplaceSnippet, a tool that arm cannot call
    /// (the ReplaceRange description, ReadFile's showLineEndings description). The arm variable value that selects it is
    /// ROSLYNSENTINEL_MODELEVAL_EDIT_ARM=ReplaceRange; the Advanced cases cover the plain surface and the lean one.
    /// </summary>
    [TestCase("basic", null)]
    [TestCase("advanced", null)]
    [TestCase("advanced", "lean")]
    [NonParallelizable]
    public async Task ReplaceRangeArm_ServedToolText_NamesNoReplaceSnippet(string flavor, string? toolsetValue)
    {
        Action<IMcpServerBuilder, IServiceCollection> register = flavor == "basic"
            ? EditArmToolSurface.RegisterBasic
            : EditArmToolSurface.RegisterAdvanced;

        var tools = await WithEnvironmentAsync("ReplaceRange", toolsetValue, () => ListOfferedToolsAsync(register));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(tools.Select(t => t.Name), Does.Contain("ReplaceRange").And.Contain("ReadFile"));
            Assert.That(tools.Select(t => t.Name), Does.Not.Contain("ReplaceSnippet"));
            foreach (var tool in tools)
            {
                Assert.That(ModelVisibleText([tool]), Does.Not.Contain("ReplaceSnippet"), $"tool {tool.Name}");
            }

            var replaceRange = tools.Single(t => t.Name == "ReplaceRange").ProtocolTool.Description;
            Assert.That(replaceRange, Does.Contain("not the whole block. Compile-checked before writing, except .cs files in no project."));
            var readFileText = ModelVisibleText([tools.Single(t => t.Name == "ReadFile")]);
            Assert.That(readFileText, Does.Contain("never paste it into ReplaceRange"));
        }
    }

    /// <summary>The default surface (variable unset) keeps its text: the same two tool texts still name ReplaceSnippet.</summary>
    [TestCase("basic", null)]
    [TestCase("advanced", "lean")]
    [NonParallelizable]
    public async Task DefaultArm_ServedToolText_IsUnchanged(string flavor, string? toolsetValue)
    {
        Action<IMcpServerBuilder, IServiceCollection> register = flavor == "basic"
            ? EditArmToolSurface.RegisterBasic
            : EditArmToolSurface.RegisterAdvanced;

        var tools = await WithEnvironmentAsync("", toolsetValue, () => ListOfferedToolsAsync(register));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                tools.Single(t => t.Name == "ReplaceRange").ProtocolTool.Description,
                Does.Contain("You send only the first and last line(s), not the whole block; use ReplaceSnippet for small exact text. Compile-checked before writing, except .cs files in no project."));
            Assert.That(ModelVisibleText([tools.Single(t => t.Name == "ReadFile")]), Does.Contain("never paste it into ReplaceSnippet."));
        }
    }

    [Test]
    [NonParallelizable]
    public void RegisterAdvanced_UnknownArmValue_Throws()
    {
        var saved = Environment.GetEnvironmentVariable(EditArmToolSurface.EnvVar);
        try
        {
            Environment.SetEnvironmentVariable(EditArmToolSurface.EnvVar, "bogus");
            var services = new ServiceCollection();

            Assert.Throws<ArgumentException>(() => EditArmToolSurface.RegisterAdvanced(services.AddMcpServer(), services));
        }
        finally
        {
            Environment.SetEnvironmentVariable(EditArmToolSurface.EnvVar, saved);
        }
    }

    private static void AssertEditTools(HashSet<string> names, string[] offeredEdit, string[] absentEdit)
    {
        using (Assert.EnterMultipleScope())
        {
            foreach (var name in offeredEdit)
            {
                Assert.That(names, Does.Contain(name), $"{name} must be offered");
            }

            foreach (var name in absentEdit)
            {
                Assert.That(names, Does.Not.Contain(name), $"{name} must not be offered");
            }
        }
    }

    private static async Task<T> WithEnvironmentAsync<T>(string armValue, string? toolsetValue, Func<Task<T>> action)
    {
        var savedArm = Environment.GetEnvironmentVariable(EditArmToolSurface.EnvVar);
        var savedToolset = Environment.GetEnvironmentVariable(ChainEvalToolSurface.ToolsetEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(EditArmToolSurface.EnvVar, armValue);
            Environment.SetEnvironmentVariable(ChainEvalToolSurface.ToolsetEnvVar, toolsetValue);
            return await action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(EditArmToolSurface.EnvVar, savedArm);
            Environment.SetEnvironmentVariable(ChainEvalToolSurface.ToolsetEnvVar, savedToolset);
        }
    }

    private static async Task<HashSet<string>> ListOfferedNamesAsync(Action<IMcpServerBuilder, IServiceCollection> register) =>
        (await ListOfferedToolsAsync(register)).Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // Every model-visible text of the served tools: the tool description plus the input and output schema text (parameter descriptions).
    private static string ModelVisibleText(IEnumerable<McpClientTool> tools) =>
        string.Join(
            "\n",
            tools.Select(t => $"{t.Name}: {t.ProtocolTool.Description} {t.ProtocolTool.InputSchema.GetRawText()} {t.ProtocolTool.OutputSchema?.GetRawText()}"));

    // Same in-process server wiring as ChainEvalToolSurfaceLeanTests.ListOfferedToolsAsync, with the registration supplied by the caller.
    private static async Task<IList<McpClientTool>> ListOfferedToolsAsync(Action<IMcpServerBuilder, IServiceCollection> register)
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.WithTasks(
            new InMemoryMcpTaskStore(),
            o => o.ExecutionModeSelector = TaskEnabledToolsHelper.SelectExecutionMode);
        register(mcpBuilder, services);
        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        var host = hostBuilder.Build();
        _ = host.RunAsync();

        McpClient? client = null;
        try
        {
            var clientTransport = new StreamClientTransport(
                serverInput: clientToServer.Writer.AsStream(),
                serverOutput: serverToClient.Reader.AsStream(),
                loggerFactory: NullLoggerFactory.Instance);

            client = await McpClient.CreateAsync(
                clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
            var tools = await client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);
            return tools;
        }
        finally
        {
            if (client is not null)
            {
                await client.DisposeAsync();
            }

            await host.StopAsync();
            host.Dispose();
        }
    }
}

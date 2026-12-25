using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using RoslynSentinel.Common.Llm;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Advanced.SubAgent;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Harness;

[TestFixture]
public class SubAgentChildToolsetTests
{
    private static ToolsetResolveResult ResolveChildToolset(IReadOnlyList<string> args)
    {
        // Resolve the shipped file named by the emitted --toolset flag, the way ToolsetSurfaceParityTests does.
        var flag = args.Single(a => a.StartsWith("--toolset=", StringComparison.Ordinal));
        return ToolsetResolver.Resolve(ToolsetFileLoader.LoadShipped(flag["--toolset=".Length..]), ToolSurfaceSource.Shipped,
            ToolsetFileLoader.TryLoadShipped, DeclaredToolCatalog.Instance);
    }

    private static List<string> SubAgentToolNames() =>
        DeclaredToolCatalog.Instance.ClassByTool
            .Where(pair => pair.Value is "SubAgentTools" or "SubAgentEvalTools")
            .Select(pair => pair.Key)
            .ToList();

    [Test]
    [Category("SubAgentChildServerLauncher")] // sentinel:auto-category
    public void ChildToolset_ResolvesToTheClaudeLeanSurface_WithoutSubAgentToolsOrWriteFile()
    {
        var resolved = ResolveChildToolset(SubAgentChildArguments.ChildServerArguments());
        var subAgentTools = SubAgentToolNames();

        using (Assert.EnterMultipleScope())
        {
            // Asserted first so the exclusion check cannot pass vacuously on a catalog that lost the SubAgent tools.
            Assert.That(subAgentTools, Is.Not.Empty);
            Assert.That(resolved.EnabledToolNames, Does.Contain("Build"));
            Assert.That(resolved.EnabledToolNames, Does.Contain("RunTest"));
            Assert.That(resolved.EnabledToolNames, Does.Contain("LoadSolution"));
            Assert.That(resolved.EnabledToolNames, Does.Not.Contain("WriteFile"));
            Assert.That(resolved.EnabledToolNames.Intersect(subAgentTools), Is.Empty);
        }
    }

    [Test]
    [Category("SubAgentChildServerLauncher")] // sentinel:auto-category
    public void ChildToolset_LocksTheSubAgentToolsAndWriteFile()
    {
        // Locked names cannot be enabled at runtime, so a client cannot re-add the recursion guard.
        var resolved = ResolveChildToolset(SubAgentChildArguments.ChildServerArguments());
        var excluded = SubAgentToolNames().Append("WriteFile").ToList();

        Assert.That(resolved.LockedToolNames, Is.SupersetOf(excluded));
    }

    [Test]
    public void LaunchException_IsInTheFamily_AndKeepsItsDetail()
    {
        var inner = new InvalidOperationException("inner cause");
        var ex = new SubAgentLaunchException(FailureCode.Exception, "launch failed", "build log tail", inner);

        Assert.That(ex, Is.InstanceOf<RoslynSentinel.Common.ErrorVocabulary.SentinelException>());
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Exception));
        Assert.That(ex.InnerException, Is.SameAs(inner));
        Assert.That(ex.StructuredDetail, Is.Not.Null);
        Assert.That(ex.StructuredDetail, Has.Count.EqualTo(1));
        Assert.That(ex.StructuredDetail![0], Is.EqualTo("build log tail"));

        var error = RoslynSentinel.Services.Core.ToolErrorMapper.ToResultError(ex, "Launch");
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.Exception));

        var wire = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(error, RoslynSentinel.Common.Envelope.WireJson.Options))!.AsObject();
        var structured = wire["structuredDetail"]!.AsArray();
        Assert.That(structured, Has.Count.EqualTo(1));
        Assert.That(structured[0]!.GetValue<string>(), Is.EqualTo("build log tail"));
    }
}

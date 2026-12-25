using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The hint routes of two ReplaceSnippet refusals that the other render tests do not reach: an oversized edit (InvalidArgument
/// with OversizedEditHint) and an edit that empties the file of its only type (TargetIneligible with NoTypeLeftHint). Each case
/// calls the real tool, throws, and renders through CallToolFailureHandler, the route a thrown refusal takes. Asserts the error
/// code, the ready calls in hints[] (tool name and argument values) and the unchanged file; never wording.
/// The compile-rejection route is already covered by EditImpactHintRenderingTests, so it is not repeated here.
/// The render harness is the one of FileToolHintRenderingTests, copied because its helpers are private.
/// </summary>
[TestFixture]
public class FileEditHintRenderingTests
{
    private const string Source = "namespace Shop;\n\npublic class A\n{\n    public int X;\n}\n";
    private const string OneLineTypeSource = "namespace Shop;\n\npublic class A { public int X; }\n";

    private FakeWorkspaceManager _workspace = null!;
    private string _tempDir = null!;
    private string _path = null!;
    private ServiceProvider _tools = null!;
    private ServiceProvider _rendering = null!;

    [SetUp]
    public void SetUp()
    {
        OperationContext.Set(null);
        _workspace = FakeWorkspaceManager.ReadWrite();
        _tempDir = Path.Combine(Path.GetTempPath(), "FileEditHint_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _path = Path.Combine(_tempDir, "A.cs");

        _tools = TestTools.ToolContainer(_workspace);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRendering();
        services.AddSingleton<ISolutionCandidateSource>(new NoCandidates());
        _rendering = services.BuildServiceProvider();
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _tools.Dispose();
        _rendering.Dispose();
        _workspace.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    // 400 member declarations: over the snippet line bound and classed as several members, so the Member routes are the ones named.
    [Test]
    public async Task ReplaceSnippet_OversizedMultiMemberEdit_ThrowsInvalidArgumentAndRendersTheMemberCalls()
    {
        LoadSource(Source);
        var oversized = string.Join("\n", Enumerable.Repeat("    public int Y;", 400));

        using var wire = await RefusedAsync(() => Create<WorkspaceTools>().ReplaceSnippetTool(
            "test message", ProposedChangeAction.apply, _path, "public int X;", oversized));

        AssertErrorCode(wire, FailureCode.InvalidArgument);
        var operations = CallsTo(wire, "Member").Select(call => call.GetProperty("arguments").GetProperty("operation").GetString()).ToList();
        Assert.That(operations, Is.EqualTo(new[] { "addMember", "replace" }));
        Assert.That(SingleCall(wire, "WriteFile").GetProperty("operation").GetString(), Is.EqualTo("ReplaceFile"));
        Assert.That(File.ReadAllText(_path), Is.EqualTo(Source), "A refused edit must write nothing.");
    }

    [Test]
    public async Task ReplaceSnippet_EmptiesTheOnlyType_ThrowsTargetIneligibleAndRendersTheRemovalCalls()
    {
        LoadSource(OneLineTypeSource);

        using var wire = await RefusedAsync(() => Create<WorkspaceTools>().ReplaceSnippetTool(
            "test message", ProposedChangeAction.apply, _path, "public class A { public int X; }", string.Empty));

        AssertErrorCode(wire, FailureCode.TargetIneligible);
        Assert.Multiple(() =>
        {
            Assert.That(SingleCall(wire, "DeleteFile").GetProperty("filePath").GetString(), Does.EndWith("A.cs"));
            var remove = SingleCall(wire, "Member");
            Assert.That(remove.GetProperty("operation").GetString(), Is.EqualTo("remove"));
            Assert.That(remove.GetProperty("memberName").GetString(), Is.EqualTo("A"));
            Assert.That(remove.GetProperty("filePath").GetString(), Does.EndWith("A.cs"));
            Assert.That(SingleCall(wire, "WriteFile").GetProperty("operation").GetString(), Is.EqualTo("ReplaceFile"));
        });
        Assert.That(File.ReadAllText(_path), Is.EqualTo(OneLineTypeSource), "A refused edit must write nothing.");
    }

    private T Create<T>() => ActivatorUtilities.CreateInstance<T>(_tools);

    private void LoadSource(string source)
    {
        _workspace.SolutionPath = Path.Combine(_tempDir, "Test.sln");
        File.WriteAllText(_path, source);
        _workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(_tempDir, "TestProj.csproj"), [("A.cs", source, _path)]));
    }

    // A thrown refusal renders in CallToolFailureHandler, the route a thrown error takes.
    private async Task<JsonDocument> RefusedAsync(Func<Task> call)
    {
        Exception? thrown = null;
        try
        {
            await call();
        }
        catch (Exception ex)
        {
            thrown = ex;
        }

        Assert.That(thrown, Is.Not.Null, "the edit must be refused");
        var failure = CallToolFailureHandler.ToFailureResult(thrown!, "ReplaceSnippet", _rendering);
        return JsonDocument.Parse(failure.Content.OfType<TextContentBlock>().Single().Text);
    }

    private static List<JsonElement> CallsTo(JsonDocument wire, string toolName)
    {
        if (!wire.RootElement.TryGetProperty("hints", out var hints))
        {
            return [];
        }

        return hints.EnumerateArray()
            .Where(hint => hint.TryGetProperty("tool", out var tool) && tool.GetString() == toolName)
            .ToList();
    }

    private static JsonElement SingleCall(JsonDocument wire, string toolName)
    {
        var calls = CallsTo(wire, toolName);
        Assert.That(calls, Has.Count.EqualTo(1), "hints: " + wire.RootElement);
        return calls[0].GetProperty("arguments");
    }

    private static void AssertErrorCode(JsonDocument wire, string code)
    {
        Assert.That(wire.RootElement.TryGetProperty("errorData", out var error), Is.True, "not an error: " + wire.RootElement);
        Assert.That(error.GetProperty("errorCode").GetString(), Is.EqualTo(code), wire.RootElement.ToString());
    }

    private sealed class NoCandidates : ISolutionCandidateSource
    {
        public SolutionCandidates GetSolutionCandidates() => new(null, []);
    }
}

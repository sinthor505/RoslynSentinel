using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The Member refusals whose next step is a fact: each case calls the real tool and renders the thrown error through
/// CallToolFailureHandler. Asserts error codes, hint tool names and argument values, never wording.
/// </summary>
[TestFixture]
public class MemberEditHintRenderingTests
{
    private const string FileName = "Sample.cs";

    private const string ImplementedInterface =
        "namespace TestProj;\n\npublic interface IGreeter\n{\n    string Greet();\n}\n\npublic class Greeter : IGreeter\n{\n    public string Greet() => \"hello\";\n}\n";

    private const string CalledClassMember =
        "namespace TestProj;\n\npublic class Greeter\n{\n    public string Greet() => \"hello\";\n\n    public string Use() => Greet();\n}\n";

    private const string SharedMethod =
        "namespace TestProj;\n\npublic static class Shared\n{\n    public static int Twice(int x) => x * 2;\n}\n";

    private const string Consumer =
        "using static TestProj.Shared;\n\nnamespace TestProj;\n\npublic class Consumer\n{\n    public int Use() => Twice(2);\n\n    private static int Twice(int x) => x * 2;\n}\n";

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
    public async Task RemoveRefusal_UsedOnlyThroughImplementer_RendersSkipPrecheckRetry()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, ImplementedInterface));

        using var wire = await RemoveAsync(workspace, "IGreeter", "Greet");

        AssertErrorCode(wire, FailureCode.TargetIneligible);
        var arguments = SingleCall(wire, "Member");
        Assert.That(arguments.GetProperty("filePath").GetString(), Does.EndWith(FileName));
        Assert.That(arguments.GetProperty("skipPrecheck").ToString(), Is.EqualTo("true").IgnoreCase);
    }

    [Test]
    public async Task RemoveRefusal_ClassMemberWithCaller_OffersNoRetry()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, CalledClassMember));

        using var wire = await RemoveAsync(workspace, "Greeter", "Greet");

        AssertErrorCode(wire, FailureCode.TargetIneligible);
        Assert.That(Calls(wire, "Member"), Is.Empty, "hints: " + wire.RootElement);
    }

    [Test]
    public async Task RemoveRefusal_SharedMethodRoute_RendersApplyCallThenRepeat()
    {
        using var workspace = InMemoryWorkspace.Create(("Shared.cs", SharedMethod), (FileName, Consumer));

        using var wire = await RemoveAsync(workspace, "Consumer", "Twice");

        AssertErrorCode(wire, FailureCode.TargetIneligible);
        var replace = SingleCall(wire, "SemanticFindReplace");
        Assert.That(replace.GetProperty("mode").GetString(), Is.EqualTo("apply"));
        Assert.That(replace.GetProperty("factory").GetString(), Is.EqualTo("M:TestProj.Shared.Twice(System.Int32)"));
        Assert.That(SingleCall(wire, "Member").GetProperty("filePath").GetString(), Does.EndWith(FileName));
    }

    [Test]
    public async Task AddTopLevelTypeWithContainer_RendersAddMemberRetry()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, CalledClassMember));
        const string source = "public class Nested\n{\n}\n";
        var path = workspace.PathOf(FileName);
        SetCall(new()
        {
            ["filePath"] = path,
            ["operation"] = "addTopLevelType",
            ["containerName"] = "Greeter",
            ["newMemberSource"] = source,
        });
        var tools = TestTools.RefactoringStructuralTools(workspace.Manager);

        using var wire = await RunAsync(async () => await tools.MemberTool(reason: "test message", path, MemberAction.addTopLevelType, "Greeter", newMemberSource: source));

        AssertErrorCode(wire, FailureCode.InvalidArgument);
        var arguments = SingleCall(wire, "Member");
        Assert.That(arguments.GetProperty("operation").GetString(), Is.EqualTo(nameof(MemberAction.addMember)));
        Assert.That(arguments.GetProperty("filePath").GetString(), Does.EndWith(FileName));
    }

    private static void SetCall(Dictionary<string, string> arguments) =>
        OperationContext.Set(new ToolCallContext(null, null, "Member", "test message", 0)
        {
            Arguments = arguments.ToDictionary(pair => pair.Key, pair => JsonSerializer.SerializeToElement(pair.Value)),
        });

    private async Task<JsonDocument> RemoveAsync(InMemoryWorkspace workspace, string containerName, string memberName)
    {
        var path = workspace.PathOf(FileName);
        SetCall(new()
        {
            ["filePath"] = path,
            ["operation"] = "remove",
            ["containerName"] = containerName,
            ["memberName"] = memberName,
        });
        var tools = TestTools.RefactoringStructuralTools(workspace.Manager);
        return await RunAsync(async () => await tools.MemberTool(reason: "test message", path, MemberAction.remove, containerName, memberName: memberName));
    }

    // A refusal is thrown, so it renders in CallToolFailureHandler.
    private async Task<JsonDocument> RunAsync(Func<Task<object>> call)
    {
        try
        {
            var result = await call();
            throw new AssertionException("expected a thrown refusal, got " + result);
        }
        catch (SentinelException ex)
        {
            var failure = CallToolFailureHandler.ToFailureResult(ex, "Member", _rendering);
            return JsonDocument.Parse(failure.Content.OfType<TextContentBlock>().Single().Text);
        }
    }

    private static List<JsonElement> Calls(JsonDocument wire, string toolName) =>
        !wire.RootElement.TryGetProperty("hints", out var hints)
            ? []
            : hints.EnumerateArray()
                .Where(hint => hint.TryGetProperty("tool", out var tool) && tool.GetString() == toolName)
                .Select(hint => hint.GetProperty("arguments"))
                .ToList();

    private static JsonElement SingleCall(JsonDocument wire, string toolName)
    {
        var calls = Calls(wire, toolName);
        Assert.That(calls, Has.Count.EqualTo(1), "hints: " + wire.RootElement);
        return calls[0];
    }

    private static void AssertErrorCode(JsonDocument wire, string code) =>
        Assert.That(wire.RootElement.GetProperty("errorData").GetProperty("errorCode").GetString(), Is.EqualTo(code), wire.RootElement.ToString());
}

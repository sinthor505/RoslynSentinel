using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("AmbiguousNameTarget")]
public sealed class ChangeSignatureSignatureMatchingTests
{
    private static readonly string Annotated = "#nullable enable\npublic class Worker\n{\n    public Worker(System.Action<string>? log, string? name) { }\n    public Worker(int seed) { }\n}\n".ReplaceLineEndings("\r\n");

    private static readonly ChangeSignatureParameterInput[] SwapTwo = [new(OriginalIndex: 1), new(OriginalIndex: 0)];

    [Test]
    public async Task SignatureWithoutAnnotations_ChangesTheAnnotatedOverload()
    {
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", Annotated));
        var tools = Tools(workspace);

        var result = await tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Worker(System.Action<string>, string)", parameters: SwapTwo);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Refactor.cs"), Does.Contain("Worker(string? name, System.Action<string>? log)"));
    }

    [Test]
    public async Task ValueTypeWithoutQuestionMark_DoesNotSelectNullableOverload()
    {
        var original = "public class Worker\n{\n    public void Run(int? a) { }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = Tools(workspace);

        var result = await ServiceError.ExpectAsync(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run(int)", parameters: [new(OriginalIndex: 0), new(Name: "t", Type: "int", DefaultValue: "0")]));

        Assert.That(result?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original));
    }

    [Test]
    public async Task SignatureMiss_RetriesOnlyTheOverloadThatHasTheIndexes_AndTheRetryApplies()
    {
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", Annotated));
        var tools = Tools(workspace);
        var path = workspace.PathOf("Refactor.cs");

        var result = await ServiceError.ExpectAsync(() => tools.ChangeSignatureTool(reason: "test message", filePath: path, methodName: "Worker(double, double)", parameters: SwapTwo));

        Assert.That(result?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var retry = result!.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Set["methodName"], Is.EqualTo("Worker(System.Action<string>?, string?)"));
        var rows = result.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(rows, Has.Count.EqualTo(2));
        Assert.That(rows.Where(r => r.Selections is { Count: > 0 }).Select(r => r.Selections![0].Name), Is.EqualTo(new[] { "Worker(System.Action<string>?, string?)" }), "The one-parameter overload has no call that takes these indexes.");

        var replay = await tools.ChangeSignatureTool(reason: "test message", filePath: path, methodName: retry.Set["methodName"], parameters: SwapTwo);

        Assert.That(ServiceError.IsError(replay), Is.False);
        Assert.That(workspace.ReadText("Refactor.cs"), Does.Contain("Worker(string? name, System.Action<string>? log)").And.Contain("Worker(int seed)"));
    }

    [Test]
    public async Task SignatureMiss_SeveralOverloadsFit_EachRowNamesItsOwnParameterTypes()
    {
        var original = "public class Worker\n{\n    public int Run(int a) => a;\n    public int Run(string s) => s.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = Tools(workspace);
        var path = workspace.PathOf("Refactor.cs");
        ChangeSignatureParameterInput[] parameters = [new(OriginalIndex: 0), new(Name: "t", Type: "int", DefaultValue: "0")];

        var result = await ServiceError.ExpectAsync(() => tools.ChangeSignatureTool(reason: "test message", filePath: path, methodName: "Run(double)", parameters: parameters));

        Assert.That(result!.Facts.OfType<RetryInputsHint>(), Is.Empty, "Picking one of two overloads would be a guess.");
        var rows = result.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(rows.Select(r => r.Selections![0].Name), Is.EqualTo(new[] { "Run(int)", "Run(string)" }));

        var selection = rows[1].Selections![0];
        var replay = await tools.ChangeSignatureTool(reason: "test message", filePath: path, methodName: selection.Name!, parameters: parameters, containerName: selection.ContainerName, contextSnippet: selection.ContextSnippet);

        Assert.That(ServiceError.IsError(replay), Is.False);
        Assert.That(workspace.ReadText("Refactor.cs"), Does.Contain("Run(string s, int t").And.Contain("public int Run(int a) => a;"));
    }

    [Test]
    public async Task SignatureMiss_NoOverloadHasTheIndexes_OffersNoCall()
    {
        var original = "public class Worker\n{\n    public int Run(int a) => a;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = Tools(workspace);

        var result = await ServiceError.ExpectAsync(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run(double, double)", parameters: SwapTwo));

        Assert.That(result?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result!.Facts.OfType<RetryInputsHint>(), Is.Empty);
        Assert.That(result.StructuredDetail!.Cast<AmbiguousCandidate>().Single().Selections, Is.Null);
    }

    [Test]
    public async Task GetMethodSource_SignatureWithoutAnnotations_ReadsTheAnnotatedOverload()
    {
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", Annotated));
        var reads = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceReadNavigation;

        var result = await reads.GetMethodSource(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Worker(System.Action<string>, string)");

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(((RoslynSentinel.Services.Core.Navigation.MethodSourceResult)result).Source, Does.Contain("string? name"));
    }

    private static CoreRefactoringService Tools(InMemoryWorkspace workspace) =>
        RoslynSentinel.Tests.Support.Basic.TestServices.Create<CoreRefactoringService>(workspace.Manager);
}

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("AmbiguousNameTarget")]
public class AmbiguousChangeSignatureHintTests
{
    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_OverloadsWithoutSnippet_AmbiguousHintIsAValidChangeSignatureCall()
    {
        var original = "public class Worker\n{\n    public int Run(int a, int b) => a - b;\n    public int Run(string s, string t) => s.Length - t.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0)]));
        Assert.That(result?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var rows = result.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(rows, Has.Count.EqualTo(2), "One row per overload.");
        Assert.That(rows.SelectMany(r => r.Selections!).Select(s => s.ContextSnippet), Has.Some.StartsWith("public int Run(int a, int b)"), "The row for this overload must offer its declaration line.");
        Assert.That(ToolCallHint.Validate("ChangeSignature", ("contextSnippet", "x")), Is.Empty, "contextSnippet must be a real ChangeSignature parameter.");
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    // ChangeSignature_OverloadsWithoutSnippet validates a hint against the real tool catalog, which comes from the
    // server hooks (idempotent; the hook tests that clear them are NonParallelizable and never run beside this fixture).
    [OneTimeSetUp]
    public void InstallToolSurfaceHooks() => RoslynSentinel.Server.Advanced.ToolSurfaceHooks.Install();
}

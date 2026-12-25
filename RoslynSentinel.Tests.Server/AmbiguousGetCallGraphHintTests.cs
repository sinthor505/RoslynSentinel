using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("AmbiguousNameTarget")]
public class AmbiguousGetCallGraphHintTests
{
    [Test]
    [Category("IntelligenceTools")]
    [TestCase("forward")]
    [TestCase("reverse")]
    [TestCase("tree")]
    public async Task GetCallGraph_OverloadsWithoutSnippet_AmbiguousHintIsAValidGetCallGraphCall(string direction)
    {
        var original = "public class Worker\n{\n    public int Run(int a) => Add(a);\n    public int Run(string s) => Add(s.Length);\n    private int Add(int x) => x + 1;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.GetCallGraphTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run", direction: direction));
        Assert.That(result?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var rows = result.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(rows, Has.Count.EqualTo(2), "One row per overload.");
        Assert.That(rows.SelectMany(r => r.Selections!).Select(s => s.ContextSnippet), Has.Some.StartsWith("public int Run(int a)"), "The row for this overload must offer its declaration line.");
        Assert.That(ToolCallHint.Validate("GetCallGraph", ("contextSnippet", "x"), ("direction", direction)), Is.Empty, "contextSnippet must be a real GetCallGraph parameter.");
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    // GetCallGraph_OverloadsWithoutSnippet validates a hint against the real tool catalog, which comes from the
    // server hooks (idempotent; the hook tests that clear them are NonParallelizable and never run beside this fixture).
    [OneTimeSetUp]
    public void InstallToolSurfaceHooks() => RoslynSentinel.Server.Advanced.ToolSurfaceHooks.Install();
}

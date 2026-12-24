using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// Tool-level tests of ExtractClassWithForwarders on InMemoryWorkspace: dry run versus run, refusal mapping to
// TargetIneligible, warning and error-policy pass-through, and the all-or-nothing compile gate.
// Asserts are structured fields (error code, refusal reason, warning kind, file paths, file text), never message text.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("ExtractClassWithForwarders")]
public sealed class ExtractClassWithForwardersToolTests
{
    private const string SourceWithHelper = """
        namespace N;

        public class Tool
        {
            private readonly int _seed;

            public Tool(int seed)
            {
                _seed = seed;
            }

            public int Valid() => _seed + Helper();

            private int Helper() => _seed * 2;
        }
        """;

    [Test]
    public async Task Tool_DryRunWritesNothing_RunWritesBoth()
    {
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", SourceWithHelper));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var original = workspace.ReadText("Tool.cs");

        var dry = await TestCall.Run(() => tools.ExtractClassWithForwardersTool(reason: "test message", filePath: workspace.PathOf("Tool.cs"), className: "Tool", methodNames: ["Valid"], targetClassName: "ToolImpl", dryRun: true, returnDiff: true));
        Assert.That(dry.IsError, Is.False, $"error: {dry.ErrorData?.Message}");
        Assert.That(dry.SuccessData!.Applied.DryRun, Is.True);
        Assert.That(dry.SuccessData.Applied.Diff, Is.Not.Null.And.Not.Empty, "returnDiff must return the diff of the dry run.");
        Assert.That(workspace.ReadText("Tool.cs"), Is.EqualTo(original), "A dry run must not write the source.");
        Assert.That(DocumentExists(workspace, "ToolImpl.cs"), Is.False, "A dry run must not create the Impl file.");

        var run = await TestCall.Run(() => tools.ExtractClassWithForwardersTool(reason: "test message", filePath: workspace.PathOf("Tool.cs"), className: "Tool", methodNames: ["Valid"], targetClassName: "ToolImpl"));
        Assert.That(run.IsError, Is.False, $"error: {run.ErrorData?.Message}");
        Assert.That(run.SuccessData!.Applied.DryRun, Is.False);
        Assert.That(DocumentExists(workspace, "ToolImpl.cs"), Is.True, "The run must create the Impl file.");
        Assert.That(workspace.ReadText("Tool.cs"), Is.Not.EqualTo(original), "The run must change the source (forwarder left in place).");
    }

    [Test]
    public async Task Tool_StripAttributes_RemovesListedAttributeFromImplOnly()
    {
        const string source = """
            namespace N;

            public class Tool
            {
                [Marker("x")]
                public int Valid() => 1;
            }
            """;
        const string attribute = """
            using System;

            namespace N;

            public class MarkerAttribute : Attribute { public MarkerAttribute(string tag) { } }
            """;
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", source), ("Marker.cs", attribute));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var run = await TestCall.Run(() => tools.ExtractClassWithForwardersTool(reason: "test message", filePath: workspace.PathOf("Tool.cs"), className: "Tool", methodNames: ["Valid"], targetClassName: "ToolImpl", stripAttributes: "Marker"));

        Assert.That(run.IsError, Is.False, $"error: {run.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Tool.cs"), Does.Contain("[Marker(\"x\")]"), "The source forwarder keeps its attributes.");
        Assert.That(workspace.ReadText("ToolImpl.cs"), Does.Not.Contain("Marker"), "The listed attribute is removed from the Impl.");
    }

    [Test]
    public async Task Tool_RefusalMapsToTargetIneligibleCode()
    {
        const string staticSource = """
            namespace N;

            public static class Helpers
            {
                public static int Get() => 1;
            }
            """;
        using var workspace = InMemoryWorkspace.Create(("Helpers.cs", staticSource));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var original = workspace.ReadText("Helpers.cs");

        var result = await TestCall.Run(() => tools.ExtractClassWithForwardersTool(reason: "test message", filePath: workspace.PathOf("Helpers.cs"), className: "Helpers", methodNames: ["Get"], targetClassName: "HelpersImpl"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        var details = result.ErrorData?.StructuredDetail?.OfType<ExtractionRefusalDetail>().ToList();
        Assert.That(details, Is.Not.Null.And.Count.EqualTo(1), "The refusal must carry exactly one ExtractionRefusalDetail.");
        Assert.That(details![0].Reason, Is.EqualTo(ExtractionRefusalReason.StaticSource));
        Assert.That(workspace.ReadText("Helpers.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    public async Task Tool_PassesWarningsAndErrorPolicyThrough()
    {
        const string source = """
            namespace N;

            public class Tool
            {
                private readonly int _seed;

                public Tool(int seed)
                {
                    _seed = seed;
                }

                public int Valid() => _seed + 1;

                public IEnumerable<int> Items()
                {
                    yield return _seed;
                }
            }
            """;
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", source));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var sourcePath = workspace.PathOf("Tool.cs");
        var implPath = workspace.PathOf("ToolImpl.cs");

        var result = await TestCall.Run(() => tools.ExtractClassWithForwardersTool(reason: "test message", filePath: sourcePath, className: "Tool", methodNames: ["Valid", "Items"], targetClassName: "ToolImpl", errorPolicy: ExtractionErrorPolicy.keepValid));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");

        var warnings = result.SuccessData!.Warnings;
        Assert.That(warnings, Has.Some.Matches<ExtractionWarning>(w => w.Kind == ExtractionWarningKind.LeftBehindMember && w.MemberName == "Items"), "The ineligible iterator must be reported as a LeftBehindMember warning.");

        var affected = result.SuccessData.Applied.AffectedFiles.Select(f => f.Absolute).ToList();
        Assert.That(affected, Does.Contain(sourcePath), "The applied change must list the source file.");
        Assert.That(affected, Does.Contain(implPath), "The applied change must list the Impl file.");
    }

    [Test]
    public async Task Tool_GateFailure_WritesNothing()
    {
        const string sourceFile = """
            namespace N;

            public class Source
            {
                public int Run(int x) => Sink.Use(this, x);
            }
            """;
        const string sinkFile = """
            namespace N;

            public static class Sink
            {
                public static int Use(Source source, int x) => source is null ? x : x + 1;
            }
            """;
        using var workspace = InMemoryWorkspace.Create(("Source.cs", sourceFile), ("Sink.cs", sinkFile));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var original = workspace.ReadText("Source.cs");

        // The copy in SourceImpl passes SourceImpl where Sink.Use takes Source, so the compile gate rejects the whole change.
        var result = await TestCall.Run(() => tools.ExtractClassWithForwardersTool(reason: "test message", filePath: workspace.PathOf("Source.cs"), className: "Source", methodNames: ["Run"], targetClassName: "SourceImpl"));
        Assert.That(result.IsError, Is.True, "A change whose Impl copy does not compile must be an error.");
        Assert.That(result.ErrorData?.ErrorCode, Is.Not.EqualTo(FailureCode.TargetIneligible), "A compile-gate failure is not a refusal.");
        Assert.That(DocumentExists(workspace, "SourceImpl.cs"), Is.False, "A gate failure must not create the Impl file.");
        Assert.That(workspace.ReadText("Source.cs"), Is.EqualTo(original), "A gate failure must not write the source.");
    }

    [Test]
    public async Task Tool_ImplFile_KeepsOnlyUsingsItNeeds()
    {
        // The IBox<Tool> parameter is the ILogger<Source> shape; Queries is used only through query syntax and Docs only by a cref.
        const string source = """
            using System.Globalization;
            using System.Text;
            using Docs;
            using Queries;

            namespace N;

            public class Tool
            {
                private readonly IBox<Tool> _box;

                public Tool(IBox<Tool> box)
                {
                    _box = box;
                }

                /// <summary>See <see cref="DocOnly"/>.</summary>
                public string Valid()
                {
                    var doubled = from n in new Numbers() select n * 2;
                    return new StringBuilder().Append(doubled).Append(_box).ToString();
                }

                public string Other() => CultureInfo.InvariantCulture.Name;
            }
            """;
        const string support = """
            namespace N
            {
                public class Numbers { }

                public interface IBox<T> { }
            }

            namespace Queries
            {
                public static class NumberQueries
                {
                    public static int Select(this N.Numbers source, System.Func<int, int> selector) => selector(1);
                }
            }

            namespace Docs
            {
                public class DocOnly { }
            }
            """;
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", source), ("Support.cs", support));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var run = await TestCall.Run(() => tools.ExtractClassWithForwardersTool(reason: "test message", filePath: workspace.PathOf("Tool.cs"), className: "Tool", methodNames: ["Valid"], targetClassName: "ToolImpl"));

        Assert.That(run.IsError, Is.False, $"error: {run.ErrorData?.Message}");
        var impl = workspace.ReadText("ToolImpl.cs");
        Assert.That(impl, Does.Not.Contain("using System.Globalization;"), "Only the member left in the source used this using.");
        Assert.That(impl, Does.Contain("using System.Text;"));
        Assert.That(impl, Does.Contain("using Queries;"), "Query syntax binds to the extension method of this namespace.");
        Assert.That(impl, Does.Contain("using Docs;"), "The doc-comment cref needs this using.");
        Assert.That(workspace.ReadText("Tool.cs"), Does.Contain("using System.Globalization;"), "The source keeps its usings.");

        var compilation = await workspace.Manager.CurrentSolution!.Projects.Single().GetCompilationAsync();
        var errors = compilation!.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).ToList();
        Assert.That(errors, Is.Empty);
    }

    private static bool DocumentExists(InMemoryWorkspace workspace, string relativePath)
    {
        var solution = workspace.Manager.CurrentSolution ?? throw new InvalidOperationException("No solution.");
        return solution.GetDocumentIdsWithFilePath(workspace.PathOf(relativePath)).Any();
    }
}

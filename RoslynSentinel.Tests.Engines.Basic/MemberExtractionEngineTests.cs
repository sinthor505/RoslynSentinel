using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Extraction;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// The engine's ExtractAsync end to end: the result is a change set whose applied solution compiles (the sentinel class
/// and the new impl class together), and the error policy decides between refusing the whole call and leaving the
/// invalid members behind with a warning. A name that does not exist is a not-found error under both policies.
/// </summary>
[TestFixture]
public class MemberExtractionEngineTests
{
    private const string AttributesSource = """
        using System;

        [AttributeUsage(AttributeTargets.Class)]
        public class McpServerToolTypeAttribute : Attribute { }

        [AttributeUsage(AttributeTargets.Method)]
        public class McpServerToolAttribute : Attribute { }
        """;

    private const string NamedArgumentsToolsSource = """
        namespace N;

        [McpServerToolType]
        public class NamedArgumentsTools
        {
            private const string Marker = "marker";
            private readonly string _prefix;
            private readonly string _suffix;
            private readonly int _limit;
            private readonly bool _verbose;
            private readonly ILog<NamedArgumentsTools> _log;

            public NamedArgumentsTools(string prefix, string suffix, int limit, bool verbose, ILog<NamedArgumentsTools> log)
            {
                _log = log;
                _prefix = prefix;
                _suffix = suffix;
                _limit = limit;
                _verbose = verbose;
            }

            [McpServerTool]
            public string Run(string input)
            {
                _log.Info(input);
                return Helper(input) + Marker + _limit + _verbose;
            }

            private string Helper(string text) => _prefix + text + _suffix;
        }

        public interface ILog<T>
        {
            void Info(string message);
        }
        """;

    private const string CallerSource = """
        namespace N;

        public static class NamedArgumentsCaller
        {
            public static string Call() => new NamedArgumentsTools("a", "b", 1, true, null!).Run("x");
        }
        """;

    private const string ErrorPolicyToolSource = """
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

            public string Name { get; } = "tool";
        }
        """;

    [Test]
    public async Task Extract_NamedArgumentsShape_EndToEnd()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("NamedArgumentsTools.cs", NamedArgumentsToolsSource),
            ("Caller.cs", CallerSource),
            ("Attributes.cs", AttributesSource));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);
        var engine = new MemberExtractionEngine(workspace.Manager);

        var result = await engine.ExtractAsync(
            new FilePathWrapper(workspace.PathOf("NamedArgumentsTools.cs")),
            "NamedArgumentsTools",
            new[] { "Run" },
            "NamedArgumentsImpl",
            ExtractionErrorPolicy.rejectAll,
            ct);

        var sourcePath = workspace.PathOf("NamedArgumentsTools.cs");
        var implPath = workspace.PathOf("NamedArgumentsImpl.cs");
        Assert.That(result.Changes.Keys.Select(k => k.Absolute), Is.EquivalentTo(new[] { sourcePath, implPath }));

        var s2 = ApplyChanges(s0, result.Changes);
        var compilation = await s2.Projects.Single().GetCompilationAsync(ct);
        var errors = compilation!.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.That(errors, Is.Empty, "the applied change set must compile without errors");

        var beforeCompilation = await s0.Projects.Single().GetCompilationAsync(ct);
        Assert.That(ConstructorSignature(compilation, "N.NamedArgumentsTools"),
            Is.EqualTo(ConstructorSignature(beforeCompilation!, "N.NamedArgumentsTools")),
            "the sentinel class constructor parameters must be unchanged");

        var implType = compilation.GetTypeByMetadataName("N.NamedArgumentsImpl")
            ?? throw new InvalidOperationException("N.NamedArgumentsImpl was not found in the applied solution.");
        var implRun = implType.GetMembers("Run").OfType<IMethodSymbol>().Single();
        var callers = (await SymbolFinder.FindCallersAsync(implRun, s2, ct)).ToList();
        Assert.That(callers, Has.Count.EqualTo(1), "the impl method should have exactly one caller");
        Assert.That(callers[0].CallingSymbol.ContainingType.Name, Is.EqualTo("NamedArgumentsTools"));
        Assert.That(callers[0].CallingSymbol.Name, Is.EqualTo("Run"));

        Assert.That(result.Warnings, Is.Empty);
    }

    [Test]
    public async Task ErrorPolicy_RejectAllVsKeepValid()
    {
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", ErrorPolicyToolSource));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);
        var engine = new MemberExtractionEngine(workspace.Manager);
        var source = new FilePathWrapper(workspace.PathOf("Tool.cs"));

        var rejected = await Assert.ThrowsAsync<ExtractionRefusedException>(async () =>
            await engine.ExtractAsync(source, "Tool", new[] { "Valid", "Items" }, "ToolImpl", ExtractionErrorPolicy.rejectAll, ct));
        Assert.That(rejected!.Reason, Is.EqualTo(ExtractionRefusalReason.UnsupportedMethodShape));

        var result = await engine.ExtractAsync(source, "Tool", new[] { "Valid", "Items" }, "ToolImpl", ExtractionErrorPolicy.keepValid, ct);
        Assert.That(result.Warnings, Has.Count.EqualTo(1));
        Assert.That(result.Warnings[0].Kind, Is.EqualTo(ExtractionWarningKind.LeftBehindMember));
        Assert.That(result.Warnings[0].MemberName, Is.EqualTo("Items"));
        var implPath = workspace.PathOf("ToolImpl.cs");
        Assert.That(result.Changes.Keys.Select(k => k.Absolute), Does.Contain(implPath));

        var s2 = ApplyChanges(s0, result.Changes);
        var implRoot = (await s2.Projects.Single().Documents.Single(d => d.FilePath == implPath).GetSyntaxRootAsync(ct))!;
        Assert.That(implRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text),
            Does.Contain("Valid"), "the valid method must be extracted into the impl class");

        var sourceRoot = (await s2.Projects.Single().Documents.Single(d => d.FilePath == source.Absolute).GetSyntaxRootAsync(ct))!;
        var items = sourceRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "Items");
        Assert.That(items.Body, Is.Not.Null, "the left-behind iterator must stay in the source class with its body");

        foreach (var policy in new[] { ExtractionErrorPolicy.rejectAll, ExtractionErrorPolicy.keepValid })
        {
            var missing = await Assert.ThrowsAsync<NotFoundException>(async () =>
                await engine.ExtractAsync(source, "Tool", new[] { "Valid", "Missing" }, "ToolImpl", policy, ct));
            Assert.That(missing!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Method), $"missing name under {policy}");
        }
    }

    private static Solution ApplyChanges(Solution solution, DocumentChangeSet changes)
    {
        var projectId = solution.Projects.Single().Id;
        foreach (var (path, text) in changes)
        {
            var sourceText = SourceText.From(text);
            var documentId = solution.GetDocumentIdsWithFilePath(path.Absolute).SingleOrDefault();
            solution = documentId is null
                ? solution.AddDocument(DocumentId.CreateNewId(projectId), Path.GetFileName(path.Absolute), sourceText, filePath: path.Absolute)
                : solution.WithDocumentText(documentId, sourceText);
        }

        return solution;
    }

    private static List<(string Name, string Type)> ConstructorSignature(Compilation compilation, string metadataName)
    {
        var type = compilation.GetTypeByMetadataName(metadataName)
            ?? throw new InvalidOperationException($"Type '{metadataName}' was not found in the compilation.");
        var ctor = type.Constructors.Single(c => !c.IsStatic);
        return ctor.Parameters.Select(p => (p.Name, p.Type.ToDisplayString())).ToList();
    }
}

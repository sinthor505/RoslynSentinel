using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.Extraction;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// The impl-copy step of ExtractClassWithForwarders: the copy of the sentinel class drops the MCP tool attributes,
/// keeps only the members reachable from the listed root methods, and renames self-references to the target class.
/// </summary>
[TestFixture]
public class MemberExtractionImplCopyTests
{
    private const string ToolClass = """
        [McpServerToolType]
        public class Tool
        {
            private const int Limit = 3;
            private readonly string _prefix;
            private readonly string _suffix;
            private readonly int _ignored;
            private readonly string _unusedByRun;

            public Tool(string prefix, string suffix, int ignored, string unusedByRun)
            {
                _prefix = prefix;
                _suffix = suffix;
                _ignored = ignored;
                _unusedByRun = unusedByRun;
            }

            /// <summary>Runs the tool; see <see cref="Tool"/>.</summary>
            [McpServerTool, Description("x")]
            public string Run([Description("p")] string input)
            {
                var kind = typeof(Tool).Name + nameof(Tool);
                return Helper(input) + _suffix + Limit + kind;
            }

            private string Helper(string text) => _prefix + text;

            public string Other() => OnlyOther() + _unusedByRun;

            private string OnlyOther() => "other";
        }
        """;

    private const string AttributesSource = """
        using System;

        [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Parameter)]
        public class McpServerToolTypeAttribute : Attribute { }

        [AttributeUsage(AttributeTargets.Method)]
        public class McpServerToolAttribute : Attribute { }

        [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Parameter)]
        public class DescriptionAttribute : Attribute
        {
            public DescriptionAttribute(string text) { }
        }
        """;

    [Test]
    public async Task ImplCopy_StripsToolsAttributesAndRenamesSelfReferences()
    {
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", ToolFile(fileScoped: true)), ("Attributes.cs", AttributesSource));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);

        var (s2, impl, sentinel) = await AddImplAsync(s0, ct);
        var root = (await impl.GetSyntaxRootAsync(ct))!;

        var forbidden = new[] { "McpServerToolType", "McpServerToolTypeAttribute", "McpServerTool", "McpServerToolAttribute", "Description", "DescriptionAttribute" };
        var attributeNames = root.DescendantNodes(descendIntoTrivia: true).OfType<AttributeSyntax>().Select(a => a.Name.ToString()).ToList();
        Assert.That(attributeNames.Intersect(forbidden), Is.Empty);

        var implClass = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single();
        Assert.That(implClass.Identifier.Text, Is.EqualTo("ToolImpl"));
        Assert.That(implClass.Members.OfType<ConstructorDeclarationSyntax>().Select(c => c.Identifier.Text).ToList(), Is.EqualTo(new[] { "ToolImpl" }));

        var typeOfOperands = root.DescendantNodes().OfType<TypeOfExpressionSyntax>().Select(t => t.Type.ToString()).ToList();
        Assert.That(typeOfOperands, Is.EqualTo(new[] { "ToolImpl" }));

        var nameofOperands = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "nameof")
            .Select(i => i.ArgumentList.Arguments.Single().Expression.ToString())
            .ToList();
        Assert.That(nameofOperands, Is.EqualTo(new[] { "ToolImpl" }));

        var crefs = root.DescendantNodes(descendIntoTrivia: true).OfType<CrefSyntax>().Select(c => c.ToString()).ToList();
        Assert.That(crefs, Is.EqualTo(new[] { "ToolImpl" }));

        Assert.That(root.DescendantTokens(descendIntoTrivia: true).Where(t => t.ValueText == sentinel).ToList(), Is.Empty);

        var compilation = await s2.Projects.Single().GetCompilationAsync(ct);
        var errors = compilation!.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.That(errors, Is.Empty);
    }

    [Test]
    public async Task ImplCopy_KeepsOnlyMembersReachableFromListedMethods()
    {
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", ToolFile(fileScoped: true)), ("Attributes.cs", AttributesSource));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);

        var (s2, impl, _) = await AddImplAsync(s0, ct);
        var root = (await impl.GetSyntaxRootAsync(ct))!;
        var implClass = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single();

        var methods = implClass.Members.OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text).ToList();
        Assert.That(methods, Is.EquivalentTo(new[] { "Run", "Helper" }));

        var fields = implClass.Members.OfType<FieldDeclarationSyntax>()
            .SelectMany(f => f.Declaration.Variables)
            .Select(v => v.Identifier.Text)
            .ToList();
        Assert.That(fields, Is.EquivalentTo(new[] { "Limit", "_prefix", "_suffix" }));

        var constructors = implClass.Members.OfType<ConstructorDeclarationSyntax>().ToList();
        Assert.That(constructors, Has.Count.EqualTo(1));
        Assert.That(constructors[0].ParameterList.Parameters, Has.Count.EqualTo(4));

        var tokens = root.DescendantTokens().Select(t => t.ValueText).ToList();
        Assert.That(tokens, Does.Not.Contain("_ignored"));
        Assert.That(tokens, Does.Not.Contain("_unusedByRun"));
        Assert.That(tokens, Does.Not.Contain("OnlyOther"));

        var compilation = await s2.Projects.Single().GetCompilationAsync(ct);
        var errors = compilation!.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.That(errors, Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ImplCopy_WorksWithFileScopedAndBlockNamespaces(bool fileScoped)
    {
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", ToolFile(fileScoped)), ("Attributes.cs", AttributesSource));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);

        var (s2, impl, _) = await AddImplAsync(s0, ct);
        var root = (await impl.GetSyntaxRootAsync(ct))!;

        var hasFileScoped = root.DescendantNodes().OfType<FileScopedNamespaceDeclarationSyntax>().Any();
        var hasBlock = root.DescendantNodes().OfType<NamespaceDeclarationSyntax>().Any();
        Assert.That(hasFileScoped, Is.EqualTo(fileScoped));
        Assert.That(hasBlock, Is.EqualTo(!fileScoped));

        var compilation = await s2.Projects.Single().GetCompilationAsync(ct);
        var errors = compilation!.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.That(errors, Is.Empty);
    }

    private static string ToolFile(bool fileScoped) =>
        fileScoped
            ? "namespace N;\n\n" + ToolClass
            : "namespace N\n{\n" + ToolClass + "\n}\n";

    private static async Task<(Solution Solution, Document Impl, string Sentinel)> AddImplAsync(Solution s0, CancellationToken ct)
    {
        var tool = await FindTypeAsync(s0, "N.Tool", ct);
        var sentinel = ExtractionSolutionOps.NewSentinelName("Tool", new HashSet<string>());
        var s1 = await ExtractionSolutionOps.RenameTypeAsync(s0, tool, sentinel, ct);

        var sentinelType = await FindTypeAsync(s1, "N." + sentinel, ct);
        var docId = s1.GetDocument(sentinelType.Locations[0].SourceTree)!.Id;
        var s2 = await ExtractionSolutionOps.AddImplDocumentAsync(s1, docId, sentinel, "ToolImpl", new[] { "Run" }, ct);

        var impl = s2.Projects.Single().Documents.Single(d => d.Name == "ToolImpl.cs");
        return (s2, impl, sentinel);
    }

    private static async Task<INamedTypeSymbol> FindTypeAsync(Solution solution, string metadataName, CancellationToken ct)
    {
        var compilation = await solution.Projects.Single().GetCompilationAsync(ct);
        return compilation!.GetTypeByMetadataName(metadataName)
            ?? throw new InvalidOperationException($"Type '{metadataName}' was not found in the solution.");
    }
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.Extraction;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// The forwarder step of ExtractClassWithForwarders: the sentinel class keeps its tool attributes, signatures and
/// constructor parameters, its listed methods become expression-bodied calls into the impl field, and the impl field
/// is assigned at the end of the constructor (or initialized inline when the class has no constructor).
/// </summary>
[TestFixture]
public class MemberExtractionForwarderTests
{
    private const string AttributedTool = """
        [McpServerToolType]
        public class Tool
        {
            private readonly string _a;
            private readonly int _b;

            public Tool(string a, int b)
            {
                _a = a;
                _b = b;
            }

            [McpServerTool, Description("x")]
            public async System.Threading.Tasks.Task<string> Load(string a, int b)
            {
                await System.Threading.Tasks.Task.Delay(1);
                return _a + a + b + _b;
            }

            [McpServerTool]
            public void Run()
            {
                System.Console.Write(_a);
            }
        }
        """;

    private const string OverloadsTool = """
        public class Tool
        {
            public int Run(int x) { return x + 1; }

            public string Run(string s) { return s; }
        }
        """;

    private const string StaticTool = """
        public class Tool
        {
            public static int Count(int x) => x * 2;
        }
        """;

    private const string BlockCtorTool = """
        public class Tool
        {
            private readonly int _x;

            public Tool(int x)
            {
                _x = x;
            }

            public int Get() => _x;
        }
        """;

    private const string ExprCtorTool = """
        public class Tool
        {
            private readonly int _x;

            public Tool(int x) => _x = x;

            public int Get() => _x;
        }
        """;

    private const string NoCtorTool = """
        public class Tool
        {
            private const int Limit = 3;

            public int Get() => Limit;
        }
        """;

    private const string GenericRefTool = """
        public class Tool
        {
            public T Echo<T>(T value) => value;

            public void Fill(ref int a, out int b, in int c)
            {
                b = a + c;
            }
        }
        """;

    private const string EscapedNamesTool = """
        public class Tool
        {
            private readonly string _a;

            public Tool(string a, int @event)
            {
                _a = a;
            }

            public string Run(string? @ref) => _a + @ref;
        }
        """;

    // Repo-specific attributes on a method and its parameters: only a caller-supplied stripAttributes list removes them from the Impl.
    private const string RepoAttributesTool = """
        namespace N;

        public class Tool
        {
            [Produces("json")]
            public string Run([Consumes("path")] string path, [ToolOption("dry")] bool dry = false) => path;
        }
        """;

    private const string RepoAttributeDefinitions = """
        using System;

        namespace N;

        public class ProducesAttribute : Attribute { public ProducesAttribute(string tag) { } }

        public class ConsumesAttribute : Attribute { public ConsumesAttribute(string tag) { } }

        public class ToolOptionAttribute : Attribute { public ToolOptionAttribute(string tag) { } }
        """;

    // [Description] is the only use of System.ComponentModel, and the Impl copy loses it.
    private const string ComponentModelOnlyDescriptionTool = """
        using System.ComponentModel;

        namespace N;

        public class Tool
        {
            [Description("run it")]
            public string Run([Description("the path")] string path) => path;
        }
        """;

    // The test workspace references neither System.ComponentModel.Primitives nor System.ObjectModel, so the BCL's ComponentModel types never bind there;
    // the fixture declares its own System.ComponentModel types (Description attribute, Notifier) so the engine's semantic check sees real symbols.
    private const string ComponentModelDefinitions = """
        using System;

        namespace System.ComponentModel
        {
            public class DescriptionAttribute : Attribute { public DescriptionAttribute(string text) { } }

            public class Notifier { }
        }
        """;

    // The body also names Notifier (System.ComponentModel), so the Impl copy still needs the using.
    private const string ComponentModelStillUsedTool = """
        using System.ComponentModel;

        namespace N;

        public class Tool
        {
            [Description("run it")]
            public string Run([Description("the path")] string path)
            {
                Notifier notifier = new Notifier();
                return notifier == null ? path : string.Empty;
            }
        }
        """;

    private const string EscapedMethodNamesTool = """
        public class Tool
        {
            public string @class(string a) => a;

            public @T Echo<@T>(@T value) => value;

            public @T Pick<@T>(@T value) where @T : class => value;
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
    public async Task Forwarders_KeepAttributesAndSignature_DropAsync()
    {
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", ToolFile(AttributedTool)), ("Attributes.cs", AttributesSource));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);

        var (s2, s3, sentinel, docId) = await ForwardAsync(s0, new[] { "Load", "Run" }, ct);
        var before = await SentinelClassAsync(s2, docId, sentinel, ct);
        var after = await SentinelClassAsync(s3, docId, sentinel, ct);

        var load = Method(after, "Load");
        var loadBefore = Method(before, "Load");
        Assert.That(AttributeNames(load), Is.EqualTo(new[] { "McpServerTool", "Description" }));
        Assert.That(load.Modifiers.Any(SyntaxKind.AsyncKeyword), Is.False, "Load should no longer be async");
        Assert.That(load.ParameterList.ToString(), Is.EqualTo(loadBefore.ParameterList.ToString()));
        Assert.That(load.ReturnType.ToString(), Is.EqualTo(loadBefore.ReturnType.ToString()));

        var run = Method(after, "Run");
        var runBefore = Method(before, "Run");
        Assert.That(AttributeNames(run), Is.EqualTo(new[] { "McpServerTool" }));
        Assert.That(run.ParameterList.ToString(), Is.EqualTo(runBefore.ParameterList.ToString()));
        Assert.That(run.ReturnType.ToString(), Is.EqualTo("void"));

        foreach (var method in new[] { load, run })
        {
            Assert.That(method.ExpressionBody, Is.Not.Null, $"{method.Identifier.Text} should have an expression body");
            Assert.That(method.Body, Is.Null, $"{method.Identifier.Text} should have no block body");
        }

        var ctor = after.Members.OfType<ConstructorDeclarationSyntax>().Single();
        var ctorBefore = before.Members.OfType<ConstructorDeclarationSyntax>().Single();
        Assert.That(ctor.ParameterList.ToString(), Is.EqualTo(ctorBefore.ParameterList.ToString()));
        AssertImplAssignmentIsLast(ctor, new[] { "a", "b" });

        var implField = after.Members.OfType<FieldDeclarationSyntax>()
            .Single(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "_impl"));
        Assert.That(implField.Declaration.Type.ToString(), Is.EqualTo("ToolImpl"));

        await AssertNoErrorsAsync(s3, ct);
    }

    [TestCase("overloads")]
    [TestCase("static")]
    [TestCase("block-ctor")]
    [TestCase("expr-ctor")]
    [TestCase("no-ctor")]
    [TestCase("generic-ref")]
    public async Task Forwarders_HandleOverloadsStaticCtorShapesAndRefParameters(string shape)
    {
        var (body, roots) = Shape(shape);
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", ToolFile(body)), ("Attributes.cs", AttributesSource));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);

        var (_, s3, sentinel, docId) = await ForwardAsync(s0, roots, ct);
        var cls = await SentinelClassAsync(s3, docId, sentinel, ct);

        var forwarders = cls.Members.OfType<MethodDeclarationSyntax>().Where(m => roots.Contains(m.Identifier.Text)).ToList();
        Assert.That(forwarders, Is.Not.Empty);
        foreach (var method in forwarders)
        {
            Assert.That(method.ExpressionBody, Is.Not.Null, $"{method.Identifier.Text} should be expression-bodied");
            Assert.That(method.Body, Is.Null, $"{method.Identifier.Text} should have no block body");
        }

        switch (shape)
        {
            case "overloads":
            {
                Assert.That(forwarders, Has.Count.EqualTo(2));
                break;
            }
            case "static":
            {
                var call = Method(cls, "Count").ExpressionBody!.Expression as InvocationExpressionSyntax;
                var receiver = (call?.Expression as MemberAccessExpressionSyntax)?.Expression.ToString();
                Assert.That(receiver, Is.EqualTo("ToolImpl"));
                break;
            }
            case "block-ctor":
            case "expr-ctor":
            {
                AssertImplAssignmentIsLast(cls.Members.OfType<ConstructorDeclarationSyntax>().Single(), new[] { "x" });
                break;
            }
            case "no-ctor":
            {
                Assert.That(cls.Members.OfType<ConstructorDeclarationSyntax>(), Is.Empty);
                var implDeclarator = cls.Members.OfType<FieldDeclarationSyntax>()
                    .SelectMany(f => f.Declaration.Variables)
                    .Single(v => v.Identifier.Text == "_impl");
                var initializer = implDeclarator.Initializer?.Value as ObjectCreationExpressionSyntax;
                Assert.That(initializer?.Type.ToString(), Is.EqualTo("ToolImpl"));
                break;
            }
            case "generic-ref":
            {
                var echo = Method(cls, "Echo");
                Assert.That(echo.TypeParameterList?.Parameters.Count, Is.EqualTo(1));
                Assert.That(echo.ReturnType.ToString(), Is.EqualTo("T"));
                var fill = Method(cls, "Fill");
                Assert.That(fill.ParameterList.Parameters.Select(p => p.Modifiers.ToString()).ToList(), Is.EqualTo(new[] { "ref", "out", "in" }));
                break;
            }
            default:
                Assert.Fail($"Unknown shape '{shape}'.");
                break;
        }

        await AssertNoErrorsAsync(s3, ct);
    }

    [Test]
    public async Task Forwarders_EscapedParameterNames_KeepAtPrefix()
    {
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", ToolFile(EscapedNamesTool)), ("Attributes.cs", AttributesSource));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);

        var (_, s3, sentinel, docId) = await ForwardAsync(s0, new[] { "Run" }, ct);
        var cls = await SentinelClassAsync(s3, docId, sentinel, ct);

        var run = Method(cls, "Run");
        Assert.That(run.ParameterList.ToString(), Does.Contain("@ref"));
        Assert.That(run.ExpressionBody!.Expression.ToString(), Does.Contain("(@ref)"), "the forwarded call must pass the escaped parameter name");
        AssertImplAssignmentIsLast(cls.Members.OfType<ConstructorDeclarationSyntax>().Single(), new[] { "a", "@event" });

        await AssertNoErrorsAsync(s3, ct);
    }

    [Test]
    public async Task Forwarders_EscapedMethodAndTypeParameterNames_KeepAtPrefix()
    {
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", ToolFile(EscapedMethodNamesTool)), ("Attributes.cs", AttributesSource));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);

        var (_, s3, sentinel, docId) = await ForwardAsync(s0, new[] { "class", "Echo", "Pick" }, ct);
        var cls = await SentinelClassAsync(s3, docId, sentinel, ct);

        Assert.That(Method(cls, "@class").ExpressionBody!.Expression.ToString(), Is.EqualTo("_impl.@class(a)"));
        Assert.That(Method(cls, "Echo").ExpressionBody!.Expression.ToString(), Is.EqualTo("_impl.Echo<@T>(value)"));
        Assert.That(Method(cls, "Pick").ExpressionBody!.Expression.ToString(), Is.EqualTo("_impl.Pick<@T>(value)"));

        await AssertNoErrorsAsync(s3, ct);
    }

    [TestCase(ComponentModelOnlyDescriptionTool, false)]
    [TestCase(ComponentModelStillUsedTool, true)]
    public async Task Extract_ComponentModelUsing_RemovedFromImplOnlyWhenUnused(string sourceText, bool implKeepsUsing)
    {
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", sourceText), ("ComponentModel.cs", ComponentModelDefinitions));
        var ct = CancellationToken.None;
        var engine = new MemberExtractionEngine(workspace.Manager);
        var sourcePath = workspace.PathOf("Tool.cs");
        var implPath = workspace.PathOf("ToolImpl.cs");

        var result = await engine.ExtractAsync(new FilePathWrapper(sourcePath), "Tool", new[] { "Run" }, "ToolImpl", ExtractionErrorPolicy.rejectAll, ct);

        var texts = new Dictionary<string, string>();
        foreach (var (path, text) in result.Changes)
        {
            texts[path.Absolute] = text.ToString();
        }

        const string usingText = "using System.ComponentModel;";
        Assert.That(texts[sourcePath], Does.Contain(usingText), "the source wrapper keeps its [Description] attributes and their using");
        Assert.That(texts[implPath].Contains(usingText), Is.EqualTo(implKeepsUsing));
        Assert.That(texts[implPath].TrimStart('\r', '\n'), Is.EqualTo(texts[implPath]), "the Impl file must not start with a blank line");
    }

    [TestCase(null, false)]
    [TestCase("Produces,Consumes,ToolOption", true)]
    [TestCase("ProducesAttribute, ConsumesAttribute ,ToolOptionAttribute", true)]
    public async Task Extract_StripAttributes_RemovesListedAttributesFromImplOnly(string? stripAttributes, bool stripped)
    {
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", RepoAttributesTool), ("Attrs.cs", RepoAttributeDefinitions));
        var ct = CancellationToken.None;
        var engine = new MemberExtractionEngine(workspace.Manager);
        var sourcePath = workspace.PathOf("Tool.cs");
        var implPath = workspace.PathOf("ToolImpl.cs");

        var result = await engine.ExtractAsync(new FilePathWrapper(sourcePath), "Tool", new[] { "Run" }, "ToolImpl", ExtractionErrorPolicy.rejectAll, ct, stripAttributes);

        var texts = new Dictionary<string, string>();
        foreach (var (path, text) in result.Changes)
        {
            texts[path.Absolute] = text.ToString();
        }

        // The wrapper in the source keeps every attribute.
        var sourceAttributes = CSharpSyntaxTree.ParseText(texts[sourcePath]).GetRoot().DescendantNodes().OfType<AttributeSyntax>().Select(a => a.Name.ToString()).ToList();
        Assert.That(sourceAttributes, Is.EquivalentTo(new[] { "Produces", "Consumes", "ToolOption" }));

        var implRoot = CSharpSyntaxTree.ParseText(texts[implPath]).GetRoot();
        var implAttributes = implRoot.DescendantNodes().OfType<AttributeSyntax>().Select(a => a.Name.ToString()).ToList();
        if (!stripped)
        {
            Assert.That(implAttributes, Is.EquivalentTo(new[] { "Produces", "Consumes", "ToolOption" }));
            return;
        }

        Assert.That(implAttributes, Is.Empty);
        var run = implRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "Run");
        Assert.That(run.ParameterList.ToString(), Is.EqualTo("(string path, bool dry = false)"));

        // The method keeps the class-member indent, directly under the opening brace, instead of the removed list's indent plus its own.
        var lines = texts[implPath].Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var runLine = lines.FindIndex(l => l.Contains("public string Run("));
        Assert.That(lines[runLine], Does.Match("^ {4}public string Run\\("));
        Assert.That(lines[runLine - 1].Trim(), Is.EqualTo("{"));
    }

    private static (string Body, string[] Roots) Shape(string shape) => shape switch
    {
        "overloads" => (OverloadsTool, new[] { "Run" }),
        "static" => (StaticTool, new[] { "Count" }),
        "block-ctor" => (BlockCtorTool, new[] { "Get" }),
        "expr-ctor" => (ExprCtorTool, new[] { "Get" }),
        "no-ctor" => (NoCtorTool, new[] { "Get" }),
        "generic-ref" => (GenericRefTool, new[] { "Echo", "Fill" }),
        _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown shape."),
    };

    private static string ToolFile(string body) => "namespace N;\n\n" + body + "\n";

    private static async Task<(Solution S2, Solution S3, string Sentinel, DocumentId DocId)> ForwardAsync(
        Solution s0, IReadOnlyList<string> roots, CancellationToken ct)
    {
        var tool = await FindTypeAsync(s0, "N.Tool", ct);
        var sentinel = ExtractionSolutionOps.NewSentinelName("Tool", new HashSet<string>());
        var s1 = await ExtractionSolutionOps.RenameTypeAsync(s0, tool, sentinel, ct);

        var sentinelType = await FindTypeAsync(s1, "N." + sentinel, ct);
        var docId = s1.GetDocument(sentinelType.Locations[0].SourceTree)!.Id;
        var s2 = await ExtractionSolutionOps.AddImplDocumentAsync(s1, docId, sentinel, "ToolImpl", roots, ct);
        var s3 = await ExtractionSolutionOps.ForwardMethodsAsync(s2, docId, sentinel, roots, "ToolImpl", "_impl", "\n", ct);
        return (s2, s3, sentinel, docId);
    }

    private static async Task<ClassDeclarationSyntax> SentinelClassAsync(Solution solution, DocumentId docId, string sentinel, CancellationToken ct)
    {
        var root = (await solution.GetDocument(docId)!.GetSyntaxRootAsync(ct))!;
        return root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == sentinel);
    }

    private static MethodDeclarationSyntax Method(ClassDeclarationSyntax cls, string name) =>
        cls.Members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == name);

    private static List<string> AttributeNames(MemberDeclarationSyntax member) =>
        member.AttributeLists.SelectMany(l => l.Attributes).Select(a => a.Name.ToString()).ToList();

    private static void AssertImplAssignmentIsLast(ConstructorDeclarationSyntax ctor, IReadOnlyList<string> argumentNames)
    {
        Assert.That(ctor.Body, Is.Not.Null, "constructor should have a block body");
        var last = ctor.Body!.Statements.Last();
        var assignment = (last as ExpressionStatementSyntax)?.Expression as AssignmentExpressionSyntax;
        Assert.That(assignment, Is.Not.Null, $"last constructor statement was '{last}'");
        Assert.That(assignment!.Left.ToString(), Is.EqualTo("_impl"));
        var creation = assignment.Right as ObjectCreationExpressionSyntax;
        Assert.That(creation, Is.Not.Null, $"right side of the impl assignment was '{assignment.Right}'");
        Assert.That(creation!.Type.ToString(), Is.EqualTo("ToolImpl"));
        Assert.That(creation.ArgumentList!.Arguments.Select(a => a.Expression.ToString()).ToList(), Is.EqualTo(argumentNames));
    }

    private static async Task AssertNoErrorsAsync(Solution solution, CancellationToken ct)
    {
        var compilation = await solution.Projects.Single().GetCompilationAsync(ct);
        var errors = compilation!.GetDiagnostics(ct)
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString())
            .ToList();
        Assert.That(errors, Is.Empty);
    }

    private static async Task<INamedTypeSymbol> FindTypeAsync(Solution solution, string metadataName, CancellationToken ct)
    {
        var compilation = await solution.Projects.Single().GetCompilationAsync(ct);
        return compilation!.GetTypeByMetadataName(metadataName)
            ?? throw new InvalidOperationException($"Type '{metadataName}' was not found in the solution.");
    }
}

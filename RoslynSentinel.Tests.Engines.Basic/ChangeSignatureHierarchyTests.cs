using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>ChangeSignature rewrites every declaration of a member: overrides, base declarations, interface members and implementations.</summary>
[TestFixture]
[Category("ChangeSignatureResult")]
public class ChangeSignatureHierarchyTests
{
    private const string Eol = "\r\n";

    private static string Lines(params string[] lines) => string.Join(Eol, lines) + Eol;

    private static (string Name, string Content) RunInterface(string parameters) =>
        ("IRun.cs", Lines("public interface IRun", "{", $"    void Run({parameters});", "}"));

    private static async Task<ChangeSignatureResult> ChangeAsync(InMemoryWorkspace workspace, string fileName, string methodName, ChangeSignatureOldSignature oldSignature, params SignatureParameterSpec[] parameters)
    {
        return await new RoslynSentinel.Engines.Basic.SignatureEdit.ChangeSignatureEngine(workspace.Manager).ChangeSignatureAsync(workspace.PathOf(fileName), methodName, parameters, oldSignature: oldSignature);
    }

    private static Solution Apply(Solution original, ChangeSignatureResult result)
    {
        var solution = original;
        foreach (var (path, text) in result.Changes)
        {
            solution = solution.WithDocumentText(solution.GetDocumentIdsWithFilePath(path.ToString()).Single(), SourceText.From(text));
        }

        return solution;
    }

    private static async Task<List<Diagnostic>> DiagnosticsAsync(Solution solution)
    {
        var compilation = await solution.Projects.Single().GetCompilationAsync();
        return compilation!.GetDiagnostics().ToList();
    }

    private static async Task AssertCompilesAsync(Solution solution)
    {
        var errors = (await DiagnosticsAsync(solution)).Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString());
        Assert.That(errors, Is.Empty);
    }

    // The declared symbol of every method declaration with the given name (explicit implementations included).
    private static async Task<List<IMethodSymbol>> DeclarationsAsync(Solution solution, string methodName)
    {
        var symbols = new List<IMethodSymbol>();
        foreach (var document in solution.Projects.Single().Documents)
        {
            var root = await document.GetSyntaxRootAsync();
            var model = await document.GetSemanticModelAsync();
            symbols.AddRange(root!.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(method => method.Identifier.Text == methodName)
                .Select(method => (IMethodSymbol)model!.GetDeclaredSymbol(method)!));
        }

        return symbols;
    }

    // Which logical parameter every written argument of every call of the method binds to.
    private static async Task<List<string>> BindingsAsync(Solution solution, string methodName)
    {
        var bindings = new List<string>();
        foreach (var document in solution.Projects.Single().Documents)
        {
            var root = await document.GetSyntaxRootAsync();
            var model = await document.GetSemanticModelAsync();
            foreach (var invocation in root!.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (model!.GetOperation(invocation) is not IInvocationOperation operation || operation.TargetMethod.Name != methodName)
                {
                    continue;
                }

                bindings.AddRange(operation.Arguments.Select(argument =>
                    $"{document.Name}: {operation.TargetMethod.ContainingType.Name}: {argument.Value.Syntax} -> {argument.Parameter!.Name}"));
            }
        }

        return bindings;
    }

    // The value every parameter of every call of the method receives, written or defaulted: "call index: parameter=value".
    private static async Task<List<string>> ArgumentValuesAsync(Solution solution, string methodName)
    {
        var values = new List<string>();
        foreach (var document in solution.Projects.Single().Documents)
        {
            var root = await document.GetSyntaxRootAsync();
            var model = await document.GetSemanticModelAsync();
            var calls = root!.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Select(invocation => model!.GetOperation(invocation) as IInvocationOperation)
                .Where(operation => operation?.TargetMethod.Name == methodName)
                .ToList();
            for (var index = 0; index < calls.Count; index++)
            {
                values.AddRange(calls[index]!.Arguments.Select(argument => $"{index}: {argument.Parameter!.Name}={argument.Value.ConstantValue.Value}"));
            }
        }

        return values;
    }

    private static async Task<TargetIneligibleException> AssertRefused(Func<Task<ChangeSignatureResult>> change)
    {
        var refusal = await Assert.ThrowsAsync<TargetIneligibleException>(() => change());
        Assert.That(refusal!.ErrorCode, Is.EqualTo(RoslynSentinel.Common.ResultContract.FailureCode.TargetIneligible));
        return refusal;
    }

    [Test]
    public async Task SameTypeReorder_Virtual_RewritesOverridesAndBindsAsBefore()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Base.cs", Lines("public class Base", "{", "    public virtual int Sub(int a, int b) => a - b;", "}")),
            ("Derived.cs", Lines("public class Derived : Base", "{", "    public override int Sub(int a, int b) => base.Sub(a, b);", "}")),
            ("Caller.cs", Lines("public class Caller", "{", "    public void Use(Base x, Derived d)", "    {", "        x.Sub(3, 5);", "        d.Sub(7, 9);", "    }", "}")));
        var original = workspace.Manager.CurrentSolution!;
        var before = await BindingsAsync(original, "Sub");

        var result = await ChangeAsync(workspace, "Base.cs", "Sub", ChangeSignatureOldSignature.auto, new ExistingParameterSpec(1), new ExistingParameterSpec(0));

        var changed = Apply(original, result);
        await AssertCompilesAsync(changed);
        var declarations = await DeclarationsAsync(changed, "Sub");
        Assert.That(declarations, Has.Count.EqualTo(2));
        foreach (var declaration in declarations)
        {
            Assert.That(declaration.Parameters.Select(p => p.Name), Is.EqualTo(new[] { "b", "a" }), declaration.ToDisplayString());
        }

        Assert.That(await BindingsAsync(changed, "Sub"), Is.EquivalentTo(before));
    }

    [TestCase("add", "a,b,c,d")]
    [TestCase("remove", "a,b")]
    [TestCase("reorder", "c,a,b")]
    public async Task InterfaceAndImplementations_AllRewritten(string change, string expectedNames)
    {
        SignatureParameterSpec[] parameters = change switch
        {
            "add" => [new ExistingParameterSpec(0), new ExistingParameterSpec(1), new ExistingParameterSpec(2), new NewParameterSpec("d", "int", "0")],
            "remove" => [new ExistingParameterSpec(0), new ExistingParameterSpec(1)],
            _ => [new ExistingParameterSpec(2), new ExistingParameterSpec(0), new ExistingParameterSpec(1)],
        };
        using var workspace = InMemoryWorkspace.Create(
            RunInterface("int a, string b, bool c"),
            ("Runner.cs", Lines("public class Runner : IRun", "{", "    public void Run(int a, string b, bool c) { }", "}")),
            ("Other.cs", Lines("public class Other : IRun", "{", "    void IRun.Run(int a, string b, bool c) { }", "}")),
            ("Caller.cs", Lines("public class Caller", "{", "    public void Use(IRun i, Runner r)", "    {", "        i.Run(1, \"x\", true);", "        r.Run(2, \"y\", false);", "    }", "}")));
        var original = workspace.Manager.CurrentSolution!;

        var result = await ChangeAsync(workspace, "IRun.cs", "Run", ChangeSignatureOldSignature.auto, parameters);

        var changed = Apply(original, result);
        await AssertCompilesAsync(changed);
        var declarations = await DeclarationsAsync(changed, "Run");
        Assert.That(declarations, Has.Count.EqualTo(3));
        foreach (var declaration in declarations)
        {
            Assert.That(string.Join(",", declaration.Parameters.Select(p => p.Name)), Is.EqualTo(expectedNames), declaration.ToDisplayString());
        }
    }

    [Test]
    public async Task MetadataMemberInHierarchy_IsRefused()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Item.cs", Lines("public class Item : System.IComparable<Item>", "{", "    public int CompareTo(Item other) => 0;", "}")));


        await AssertRefused(() => ChangeAsync(workspace, "Item.cs", "CompareTo", ChangeSignatureOldSignature.auto, new ExistingParameterSpec(0), new NewParameterSpec("depth", "int", "0")));
    }

    // A virtual member takes no wrapper at all; a non-virtual implicit implementation could, but not across two declarations.
    [TestCase("virtual")]
    [TestCase("interface")]
    public async Task MethodGroupReference_HierarchyIsRefused(string kind)
    {
        var declarations = kind == "virtual"
            ? new[]
            {
                ("Contract.cs", Lines("public class Contract", "{", "    public virtual void Run(int a, string b) { }", "}")),
                ("Runner.cs", Lines("public class Runner : Contract", "{", "    public override void Run(int a, string b) { }", "}")),
            }
            : new[]
            {
                ("Contract.cs", Lines("public interface Contract", "{", "    void Run(int a, string b);", "}")),
                ("Runner.cs", Lines("public class Runner : Contract", "{", "    public void Run(int a, string b) { }", "}")),
            };
        var caller = ("Caller.cs", Lines("public class Caller", "{", "    public void Use(Runner r)", "    {", "        System.Action<int, string> f = r.Run;", "    }", "}"));
        using var workspace = InMemoryWorkspace.Create([.. declarations, caller]);


        var refusal = await AssertRefused(() => ChangeAsync(workspace, "Runner.cs", "Run", ChangeSignatureOldSignature.auto, new ExistingParameterSpec(1), new ExistingParameterSpec(0)));

        Assert.That(refusal.StructuredDetail!.Cast<SkippedCallSite>().Count(), Is.EqualTo(1));
    }

    [Test]
    public async Task ImplicitImplementation_KeepWrapper_IsRefused()
    {
        using var workspace = InMemoryWorkspace.Create(
            RunInterface("int a"),
            ("Runner.cs", Lines("public class Runner : IRun", "{", "    public void Run(int a) { }", "}")));


        var refusal = await AssertRefused(() => ChangeAsync(workspace, "Runner.cs", "Run", ChangeSignatureOldSignature.keepAsDeprecatedWrapper, new ExistingParameterSpec(0), new NewParameterSpec("b", "int", "0")));

        Assert.That(refusal.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single().Set["oldSignature"], Is.EqualTo("remove"));
    }

    [Test]
    public async Task BaseCallPassingRemovedParameter_IsNotABodyUse()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Base.cs", Lines("public class Base", "{", "    public virtual int Pick(int a, int b) => a;", "}")),
            ("Derived.cs", Lines("public class Derived : Base", "{", "    public override int Pick(int a, int b) => base.Pick(a, b);", "}")));
        var original = workspace.Manager.CurrentSolution!;

        var result = await ChangeAsync(workspace, "Base.cs", "Pick", ChangeSignatureOldSignature.auto, new ExistingParameterSpec(0));

        var changed = Apply(original, result);
        await AssertCompilesAsync(changed);
        var declarations = await DeclarationsAsync(changed, "Pick");
        Assert.That(declarations.Select(d => d.Parameters.Length), Is.EqualTo(new[] { 1, 1 }));
    }

    [Test]
    public async Task DeclaringFileWithoutCallSites_IsWritten()
    {
        using var workspace = InMemoryWorkspace.Create(
            RunInterface("int a, string b"),
            ("Runner.cs", Lines("public class Runner : IRun", "{", "    public void Run(int a, string b) { }", "}")));

        var result = await ChangeAsync(workspace, "IRun.cs", "Run", ChangeSignatureOldSignature.auto, new ExistingParameterSpec(1), new ExistingParameterSpec(0));

        Assert.That(result.Changes.Keys.Select(path => Path.GetFileName(path.ToString())), Is.EquivalentTo(new[] { "IRun.cs", "Runner.cs" }));
    }

    [Test]
    public async Task ExplicitImplementation_GetsNoDefault()
    {
        using var workspace = InMemoryWorkspace.Create(
            RunInterface("int a"),
            ("Runner.cs", Lines("public class Runner : IRun", "{", "    void IRun.Run(int a) { }", "}")),
            ("Caller.cs", Lines("public class Caller", "{", "    public void Use(IRun i) => i.Run(1);", "}")));
        var original = workspace.Manager.CurrentSolution!;

        var result = await ChangeAsync(workspace, "IRun.cs", "Run", ChangeSignatureOldSignature.auto, new ExistingParameterSpec(0), new NewParameterSpec("b", "int", "0"));

        var changed = Apply(original, result);
        await AssertCompilesAsync(changed);
        var declarations = await DeclarationsAsync(changed, "Run");
        Assert.That(declarations.Single(d => d.ContainingType.Name == "IRun").Parameters[1].HasExplicitDefaultValue, Is.True);
        Assert.That(declarations.Single(d => d.ContainingType.Name == "Runner").Parameters[1].HasExplicitDefaultValue, Is.False);
        Assert.That((await DiagnosticsAsync(changed)).Select(d => d.Id), Does.Not.Contain("CS1066"));
    }

    // Both projects compile Base.cs and Derived.cs, so a call in project B binds a symbol of B, not the changed one of project A.
    [Test]
    public async Task LinkedDeclarationCalledFromOtherProject_UsesItsOwnNames()
    {
        var baseFile = ("Base.cs", Lines("public class Base", "{", "    public virtual void Run(int a = 1, int b = 10) { }", "}"));
        var derivedFile = ("Derived.cs", Lines("public class Derived : Base", "{", "    public override void Run(int x = 2, int y = 11) { }", "}"));
        using var workspace = InMemoryWorkspace.Create(baseFile, derivedFile);
        var solution = workspace.Manager.CurrentSolution!;
        var first = solution.Projects.Single();
        var secondId = ProjectId.CreateNewId();
        solution = solution.AddProject(ProjectInfo.Create(secondId, VersionStamp.Default, "Second", "Second", LanguageNames.CSharp,
            compilationOptions: first.CompilationOptions, parseOptions: first.ParseOptions, metadataReferences: first.MetadataReferences));
        var callerFile = ("Caller.cs", Lines("public class Caller", "{", "    public void Use(Derived d)", "    {", "        d.Run(y: 5);", "        d.Run(7);", "    }", "}"));
        foreach (var (name, content) in new[] { baseFile, derivedFile, callerFile })
        {
            solution = solution.AddDocument(DocumentId.CreateNewId(secondId), name, SourceText.From(content), filePath: workspace.PathOf(name));
        }

        workspace.Manager.SetTestSolution(solution);

        var result = await ChangeAsync(workspace, "Base.cs", "Run", ChangeSignatureOldSignature.auto, new ExistingParameterSpec(1), new ExistingParameterSpec(0));

        Assert.That(result.SkippedCallSites, Is.Empty);
        var changed = solution;
        foreach (var (path, text) in result.Changes)
        {
            foreach (var documentId in solution.GetDocumentIdsWithFilePath(path.ToString()))
            {
                changed = changed.WithDocumentText(documentId, SourceText.From(text));
            }
        }

        var compilation = await changed.GetProject(secondId)!.GetCompilationAsync();
        Assert.That(compilation!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()), Is.Empty);
        var caller = compilation.SyntaxTrees.Single(tree => Path.GetFileName(tree.FilePath) == "Caller.cs");
        var model = compilation.GetSemanticModel(caller);
        var values = (await caller.GetRootAsync()).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .SelectMany((invocation, index) => ((IInvocationOperation)model.GetOperation(invocation)!).Arguments
                .Select(argument => $"{index}: {argument.Parameter!.Name}={argument.Value.ConstantValue.Value}"));
        Assert.That(values, Is.EquivalentTo(new[] { "0: x=2", "0: y=5", "1: x=7", "1: y=11" }));
    }

    // Temporary guard: goes away when each call site uses the names and defaults of the declaration it binds to.
    [TestCase("override")]
    [TestCase("interface")]
    [TestCase("explicit")]
    [TestCase("partial")]
    public async Task DifferingNamesAndDefaults_UseBoundDeclaration(string kind)
    {
        const string first = "int a, int b = 10, int c = 20, int d = 30";
        const string second = "int x, int y = 11, int z = 21, int w = 31";
        var declarations = kind switch
        {
            "override" => new[]
            {
                ("First.cs", Lines("public class First", "{", $"    public virtual void Run({first}) {{ }}", "}")),
                ("Second.cs", Lines("public class Second : First", "{", $"    public override void Run({second}) {{ }}", "}")),
            },
            "interface" => new[]
            {
                ("First.cs", Lines("public interface First", "{", $"    void Run({first});", "}")),
                ("Second.cs", Lines("public class Second : First", "{", $"    public void Run({second}) {{ }}", "}")),
            },
            "explicit" => new[]
            {
                ("First.cs", Lines("public interface First", "{", $"    void Run({first});", "}")),
                ("Second.cs", Lines("public class Second : First", "{", "    void First.Run(int x, int y, int z, int w) { }", "}")),
            },
            _ => new[]
            {
                ("First.cs", Lines("public partial class First", "{", $"    public partial void Run({first});", "}")),
                ("Second.cs", Lines("public partial class First", "{", "    public partial void Run(int x, int y, int z, int w) { }", "}")),
            },
        };
        var calls = new List<string>
        {
            "        f.Run(1);",
            "        f.Run(c: 3, a: 4);",
            "        f.Run(5, d: 6);",
        };
        var secondType = "First";
        if (kind is "override" or "interface")
        {
            secondType = "Second";
            calls.AddRange(["        s.Run(2);", "        s.Run(z: 7, x: 8);", "        s.Run(9, w: 12);", "        s.Run(13, y: 14, z: 15);"]);
        }

        var caller = ("Caller.cs", Lines(["public class Caller", "{", $"    public void Use(First f, {secondType} s)", "    {", .. calls, "    }", "}"]));
        using var workspace = InMemoryWorkspace.Create([.. declarations, caller]);
        var original = workspace.Manager.CurrentSolution!;
        await AssertCompilesAsync(original);
        // Arguments of the removed parameter (c, or z where the call binds to the second declaration) go away; all others must stay.
        var expected = (await ArgumentValuesAsync(original, "Run")).Where(binding => !binding.Contains(" c=") && !binding.Contains(" z=")).ToList();

        var result = await ChangeAsync(workspace, "First.cs", "Run", ChangeSignatureOldSignature.auto, new ExistingParameterSpec(1), new ExistingParameterSpec(0), new ExistingParameterSpec(3));

        var changed = Apply(original, result);
        await AssertCompilesAsync(changed);
        Assert.That(await ArgumentValuesAsync(changed, "Run"), Is.EquivalentTo(expected));
    }
}

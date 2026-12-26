using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// ChangeSignature shapes that were refused or left something behind: a new constructor parameter whose type names the class,
/// a target-typed new in a project that sees a retargeted copy of the constructor, the removed parameter's doc tag, and the
/// removal of a constructor's only parameter.
/// </summary>
[TestFixture]
[Category("BasicRefactoringEngine")]
[Category("ChangeSignatureRemovalGaps")]
public class ChangeSignatureRemovalGapTests
{
    private const string Eol = "\r\n";

    private static string Lines(params string[] lines) => string.Join(Eol, lines) + Eol;

    private static Task<ChangeSignatureResult> ChangeAsync(InMemoryWorkspace workspace, string fileName, string methodName, params SignatureParameterSpec[] parameters) =>
        new ChangeSignatureEngine(workspace.Manager).ChangeSignatureAsync(workspace.PathOf(fileName), methodName, parameters, null, null, null, CancellationToken.None, ChangeSignatureOldSignature.remove);

    private static string ChangedText(ChangeSignatureResult result, string fileName) =>
        result.Changes.Single(kv => kv.Key.ToString().EndsWith(fileName, StringComparison.Ordinal)).Value;

    [Test]
    public async Task AddConstructorParameterTypedByTheClass_IsNotCountedAsACall()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("ILog.cs", Lines("namespace Example;", "", "public interface ILog<T> { }")),
            ("Widget.cs", Lines("namespace Example;", "", "public class Widget", "{", "    public Widget(int a) { }", "}")),
            ("Maker.cs", Lines("namespace Example;", "", "public class Maker", "{", "    public Widget Make() => new Widget(1);", "}")));

        var result = await ChangeAsync(workspace, "Widget.cs", "Widget", new ExistingParameterSpec(0), new NewParameterSpec("log", "ILog<Widget>", "null"));

        Assert.That(ChangedText(result, "Widget.cs"), Does.Contain("public Widget(int a, ILog<Widget> log = null)"));
    }

    [Test]
    public async Task RemoveParameter_TargetTypedNewInProjectWithRetargetedSymbols_IsRewritten()
    {
        using var workspace = InMemoryWorkspace.CreateTwoProject(
            "Upstream",
            [("Widget.cs", Lines("namespace Example;", "", "public class Widget", "{", "    public Widget(int a, string b) { }", "    public Shared.Marker? Mark;", "}"))],
            "Downstream",
            [("Maker.cs", Lines("namespace Example;", "", "public class Maker", "{", "    public static Widget Make() => new(1, \"a\");", "}"))]);

        // Two versions of one reference make Downstream see a retargeted copy of Upstream's symbols.
        var solution = workspace.Manager.CurrentSolution!;
        var upstream = solution.Projects.Single(p => p.Name == "Upstream").Id;
        var downstream = solution.Projects.Single(p => p.Name == "Downstream").Id;
        solution = solution
            .AddMetadataReference(upstream, SharedLibrary("1.0.0.0"))
            .AddMetadataReference(downstream, SharedLibrary("2.0.0.0"));
        workspace.Manager.SetTestSolution(solution);
        await AssertDownstreamSeesACopyAsync(solution, downstream, upstream);

        var result = await ChangeAsync(workspace, "Upstream/Widget.cs", "Widget", new ExistingParameterSpec(0));

        Assert.That(ChangedText(result, "Maker.cs"), Does.Contain("new(1);"));
    }

    [Test]
    public async Task RemoveParameter_DeletesItsParamTagAndRewritesParamref()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Saver.cs", Lines("namespace Example;", "", "public class Saver", "{", "    /// <summary>Saves <paramref name=\"b\"/>.</summary>", "    /// <param name=\"a\">The first.</param>", "    /// <param name=\"b\">The second.</param>", "    public void Save(int a, int b) { }", "}")));

        var result = await ChangeAsync(workspace, "Saver.cs", "Save", new ExistingParameterSpec(0));

        Assert.That(ChangedText(result, "Saver.cs"), Is.EqualTo(Lines("namespace Example;", "", "public class Saver", "{", "    /// <summary>Saves <c>b</c>.</summary>", "    /// <param name=\"a\">The first.</param>", "    public void Save(int a) { }", "}")));
    }

    [Test]
    public async Task RemoveParameterAsync_OnlyParameter_DeletesItsParamTag()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Saver.cs", Lines("namespace Example;", "", "public class Saver", "{", "    /// <summary>Saves.</summary>", "    /// <param name=\"a\">The first.</param>", "    public void Save(int a) { }", "}")));

        var result = await new ChangeSignatureEngine(workspace.Manager).RemoveParameterAsync(workspace.PathOf("Saver.cs"), "Save", "a");

        Assert.That(ChangedText(result, "Saver.cs"), Is.EqualTo(Lines("namespace Example;", "", "public class Saver", "{", "    /// <summary>Saves.</summary>", "    public void Save() { }", "}")));
    }

    [Test]
    public async Task RemoveOnlyConstructorParameter_RewritesCallsAndThisInitializer()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Widget.cs", Lines("namespace Example;", "", "public class Widget", "{", "    public Widget(int a) { }", "    public Widget(string s) : this(1) { }", "}")),
            ("Maker.cs", Lines("namespace Example;", "", "public class Maker", "{", "    public static Widget Make() => new(2);", "}")));

        var result = await new ChangeSignatureEngine(workspace.Manager).ChangeSignatureAsync(workspace.PathOf("Widget.cs"), "Widget", [], "public Widget(int a)", null, null, CancellationToken.None, ChangeSignatureOldSignature.remove);

        Assert.That(ChangedText(result, "Widget.cs"), Does.Contain("public Widget(string s) : this() { }"));
        Assert.That(ChangedText(result, "Maker.cs"), Does.Contain("new();"));
    }

    private static MetadataReference SharedLibrary(string version)
    {
        var source = $"[assembly: System.Reflection.AssemblyVersion(\"{version}\")] namespace Shared {{ public class Marker {{ }} }}";
        var compilation = CSharpCompilation.Create("Shared", [CSharpSyntaxTree.ParseText(source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Assert.That(emitted.Success, Is.True, string.Join(Environment.NewLine, emitted.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    // Without this the retargeting test could pass for the wrong reason.
    private static async Task AssertDownstreamSeesACopyAsync(Solution solution, ProjectId downstream, ProjectId upstream)
    {
        var upstreamCompilation = (await solution.GetProject(upstream)!.GetCompilationAsync())!;
        var source = upstreamCompilation.GetTypeByMetadataName("Example.Widget")!.InstanceConstructors.Single();
        var compilation = (await solution.GetProject(downstream)!.GetCompilationAsync())!;
        var tree = compilation.SyntaxTrees.Single(t => t.FilePath.EndsWith("Maker.cs", StringComparison.Ordinal));
        var creation = (await tree.GetRootAsync()).DescendantNodes().OfType<ImplicitObjectCreationExpressionSyntax>().Single();
        var bound = compilation.GetSemanticModel(tree).GetSymbolInfo(creation).Symbol;
        Assert.That(bound, Is.Not.Null);
        Assert.That(SymbolEqualityComparer.Default.Equals(bound, source), Is.False);
    }
}
